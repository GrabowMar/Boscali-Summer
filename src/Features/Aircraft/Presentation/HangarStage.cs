using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The aircraft itself. Drag turns it, the wheel zooms, and the camera looks slightly aside so that the aircraft stands
// in the free part of the screen. Lines run from a station's tile to its pylons.
internal sealed class HangarStage : MonoBehaviour, IDragHandler, IScrollHandler, IPointerEnterHandler, IPointerExitHandler
{
    private const float DegreesPerUnit = .28f, HeightPerUnit = .0022f, Settle = 5f;
    // The aircraft stands a little above the middle, clear of the station tiles. In a free part narrower than Room
    // screen heights it stands further away than in the game's own menu.
    private const float Lift = 56f, Room = 1.15f, Furthest = 1.9f;
    // Units of the screen that a metre takes at a viewing distance of 1: 540 / tan(25 degrees) / 1.4 with the game's camera, and 15% to spare.
    private const float Metre = 950f;
    // An airfield's own camera that stands further away than this shows the field, not the aircraft.
    private const float Overview = 100f;
    // How far the middle of what is seen can be from the aircraft's own middle, in radians.
    private const float Uneven = .15f;

    private static HangarStage live;
    private static Quaternion before, after;
    private static float usual, fitted;
    private static bool turned;

    private HangarScreen screen;
    private AircraftSelectionMenu menu;
    private RectTransform rect;
    private AvVector lines;
    private float yaw, pitch, sight, distance, zoom = 1f;
    private bool drawn;
    private Transform subject;
    private Vector3 middle, size;
    private WeaponSelector lastDrawnStation;
    private Vector2 lastTile;
    private readonly System.Collections.Generic.List<Vector2> lastPylons = new(8);
    private readonly System.Collections.Generic.List<Vector2> curPylons = new(8);
    private int lastColorHash;

    // The pointer is over the aircraft's part of the screen and not over a panel.
    internal bool Pointed { get; private set; }
    internal Vector3 Middle => middle;
    internal Vector3 Size => size;

    public static HangarStage Create(HangarScreen screen, AircraftSelectionMenu menu)
    {
        RectTransform rect = AvLay.Child(screen.Root, "Stage");
        var catcher = AvLay.Solid(rect, "Catcher", Color.clear);
        AvLay.Fill(catcher.rectTransform);
        catcher.raycastTarget = true;
        var stage = catcher.gameObject.AddComponent<HangarStage>();
        stage.screen = screen;
        stage.menu = menu;
        stage.rect = rect;
        stage.lines = AvVector.Create(rect, "Pylons", 400);
        live = stage;
        return stage;
    }

    public void Place(float width, float height) => AvLay.Place(rect, 0f, 0f, width, height);

    public void Release()
    {
        if (live == this) live = null;
    }

    private static CameraSelectionState View =>
        SceneSingleton<CameraStateManager>.i != null ? SceneSingleton<CameraStateManager>.i.selectionState : null;

    // The game has just set the viewing distance for this aircraft. The wheel works around it.
    public void NewAircraft()
    {
        FindMiddle(HangarConsole.Live);
        if (View == null) return;
        distance = View.viewDistance;
        zoom = 1f;
        if (screen.Shown) StepBack(true);
    }

    // The game turns the camera round the aircraft's origin, which is seldom its middle.
    // Measured in the aircraft's own axes: a box along the world's axes grows towards the wings when it stands at an angle.
    // Only solid parts count. The afterburner flame is a long mesh that the game puts out a moment after this.
    private void FindMiddle(HangarConsole model)
    {
        subject = model.Preview != null ? model.Preview.transform : null;
        if (subject == null) return;
        Matrix4x4 home = subject.worldToLocalMatrix;
        Bounds box = default;
        bool any = false;
        foreach (Transform piece in model.Menu.aircraftPreview)
        {
            if (piece == null || !piece.gameObject.activeInHierarchy || !piece.TryGetComponent(out MeshRenderer shell) || !shell.enabled) continue;
            if (shell.sharedMaterial == null || shell.sharedMaterial.renderQueue > (int)RenderQueue.GeometryLast) continue;
            Matrix4x4 own = home * shell.localToWorldMatrix;
            Vector3 low = shell.localBounds.min, high = shell.localBounds.max;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 at = own.MultiplyPoint3x4(new Vector3((corner & 1) == 0 ? low.x : high.x, (corner & 2) == 0 ? low.y : high.y, (corner & 4) == 0 ? low.z : high.z));
                if (any) box.Encapsulate(at);
                else box = new Bounds(at, Vector3.zero);
                any = true;
            }
        }
        middle = box.center;
        size = box.size;
    }

    // The game's own view into a cargo hold, for the holds that have one. Null looks at the aircraft again.
    internal static void LookInside(WeaponSelector station)
    {
        if (View != null) View.SetOverrideView(station != null ? station.hardpointSet.hardpoints[0].editorCameraPoint : null);
    }

    // The angles at which the aircraft begins and ends across the view, by its nose, its tail and its wing tips.
    private bool Outline(Transform eye, out float low, out float high)
    {
        low = float.PositiveInfinity;
        high = float.NegativeInfinity;
        if (subject == null) return false;
        for (int i = 0; i < 4; i++)
        {
            float half = i % 2 == 0 ? .5f : -.5f;
            Vector3 tip = i < 2 ? new Vector3(size.x * half, 0f, 0f) : new Vector3(0f, 0f, size.z * half);
            Vector3 at = eye.InverseTransformPoint(subject.TransformPoint(middle + tip));
            // Beside or behind the camera.
            if (at.z <= Mathf.Abs(at.x) * .5f) return false;
            float angle = Mathf.Atan2(at.x, at.z);
            low = Mathf.Min(low, angle);
            high = Mathf.Max(high, angle);
        }
        return true;
    }

    // The game goes by the size its data gives, which leaves out rotor blades. The measured size must fit too.
    private float Away => Mathf.Clamp(Mathf.Max(Room * HangarScreen.Height, Metre * Mathf.Max(size.x, size.z) / distance) / (screen.StageRight - screen.FreeLeft), 1f, Furthest);

    // Sets the distance that fits the free part. The game's own menu gets its own view back.
    public void StepBack(bool on)
    {
        if (View == null || distance <= 0f) return;
        View.viewDistance = on ? distance * Away * zoom : distance;
        Transform own = menu != null && menu.airbase != null ? menu.airbase.fixedCameraTransform : null;
        if (own == null || subject == null) return;
        // Instead of an overview of the field, the game's turning camera shows the aircraft.
        bool turning = on && (own.position - subject.position).sqrMagnitude > Overview * Overview;
        View.fixedTarget = !turning;
        View.target = turning ? subject : own;
    }

    public void OnPointerEnter(PointerEventData e) => Pointed = true;
    public void OnPointerExit(PointerEventData e) => Pointed = false;

    public void OnDrag(PointerEventData e)
    {
        CameraSelectionState view = View;
        if (view == null || e.button == PointerEventData.InputButton.Middle) return;
        Vector2 moved = rect.InverseTransformVector(e.delta);
        view.manualViewMode = true;
        view.orbitalAngle += moved.x * DegreesPerUnit;
        view.cameraHeight = Mathf.Clamp01(view.cameraHeight - moved.y * HeightPerUnit);
    }

    public void OnScroll(PointerEventData e)
    {
        if (distance <= 0f) return;
        zoom = Mathf.Clamp(zoom * (1f - .12f * Mathf.Clamp(e.scrollDelta.y, -3f, 3f)), .5f / Away, 1.8f / Away);
        StepBack(true);
    }

    public void OrbitByStick(float dx, float dy, float dt)
    {
        CameraSelectionState view = View;
        if (view == null) return;
        view.manualViewMode = true;
        view.orbitalAngle += dx * 95f * dt;
        view.cameraHeight = Mathf.Clamp01(view.cameraHeight - dy * 0.65f * dt);
    }

    // ---- the camera, called around the game's own update ----

    // The game turns the camera from where it was, so our turn must be gone before it does.
    internal static void BeforeCamera(CameraStateManager cam)
    {
        if (cam == null) return;
        if (turned && cam.transform.rotation == after) cam.transform.rotation = before;
        if (turned && cam.mainCamera != null && cam.mainCamera.fieldOfView == fitted) cam.mainCamera.fieldOfView = usual;
        turned = false;
    }

    internal static void AfterCamera(CameraStateManager cam)
    {
        if (live == null || !live.screen.Shown || cam == null || cam.mainCamera == null || cam.selectionState == null) return;
        if (live.screen.Inspect.Walk.On)
        {
            live.screen.Inspect.Walk.Eyes(cam);
            return;
        }
        live.Turn(cam);
        live.Draw(cam.mainCamera);
    }

    private void Turn(CameraStateManager cam)
    {
        // A camera set by the cargo view already frames its subject.
        if (cam.selectionState.overrideView != null) return;
        float ease = AvMotion.ReducedMotion ? 1f : 1f - Mathf.Exp(-Settle * Time.unscaledDeltaTime);
        usual = fitted = cam.mainCamera.fieldOfView;
        float up = Mathf.Tan(usual * .5f * Mathf.Deg2Rad), rise = 0f;
        Vector3 to = subject != null ? cam.transform.InverseTransformPoint(subject.TransformPoint(middle)) : Vector3.forward;
        bool seen = Outline(cam.transform, out float first, out float last);
        if (seen && cam.selectionState.fixedTarget)
        {
            // The camera in a ship's hangar stays where it is. It cannot step back, so it sees more or less instead.
            float fit = Mathf.Clamp((Mathf.Tan(last) - Mathf.Tan(first)) * HangarScreen.Height / (1.6f * (screen.StageRight - screen.FreeLeft)) * zoom, .01f, .8f);
            up = sight = sight > 0f ? Mathf.Lerp(sight, fit, ease) : fit;
            cam.mainCamera.fieldOfView = 2f * Mathf.Atan(up) * Mathf.Rad2Deg;
            fitted = cam.mainCamera.fieldOfView;
            rise = Mathf.Atan2(to.y, to.z);
        }
        float aside = Mathf.Atan(((screen.FreeLeft + screen.StageRight) / screen.Width - 1f) * up * cam.mainCamera.aspect);
        float home = (to.z > 0f ? Mathf.Atan2(to.x, to.z) : 0f) - aside, turn = home;
        // The end nearer to the edge of the view is drawn larger, so the turn itself moves the middle of what is seen.
        // A few steps find it. Close up the ends are out of view, and the aircraft's own middle counts.
        for (int step = 0; seen && step < 4; step++)
            turn = Mathf.Clamp(turn + .75f * (Mathf.Atan((Mathf.Tan(first - turn) + Mathf.Tan(last - turn)) * .5f) - aside), home - Uneven, home + Uneven);
        yaw = Mathf.Lerp(yaw, turn * Mathf.Rad2Deg, ease);
        pitch = Mathf.Lerp(pitch, (Mathf.Atan(2f * Lift / HangarScreen.Height * up) - rise) * Mathf.Rad2Deg, ease);
        before = cam.transform.rotation;
        cam.transform.rotation = before * Quaternion.Euler(pitch, yaw, 0f);
        after = cam.transform.rotation;
        turned = true;
    }

    private void Draw(Camera eye)
    {
        // From inside a hold there are no pylons to point at.
        WeaponSelector station = View != null && View.overrideView != null ? null : screen.Stations.Marked;
        AvQuadBuffer q = lines.Buffer;
        if (station == null || station.hardpointSet == null)
        {
            if (!drawn) return;
            drawn = false;
            lastDrawnStation = null;
            lastPylons.Clear();
            q.Clear();
            lines.Commit();
            return;
        }
        Vector2 tile = screen.Stations.MarkedTop;
        Canvas canvas = lines.canvas.rootCanvas;
        Camera view = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        curPylons.Clear();
        foreach (Hardpoint pylon in station.hardpointSet.hardpoints)
        {
            if (pylon == null || pylon.transform == null) continue;
            Vector3 at = eye.WorldToScreenPoint(pylon.transform.position);
            if (at.z <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, at, view, out Vector2 local)) continue;
            curPylons.Add(local - rect.rect.min);
        }
        int colorHash = AvInk.Select.GetHashCode();
        if (drawn && station == lastDrawnStation && colorHash == lastColorHash &&
            (tile - lastTile).sqrMagnitude < 0.0625f && curPylons.Count == lastPylons.Count)
        {
            bool same = true;
            for (int i = 0; i < curPylons.Count; i++)
                if ((curPylons[i] - lastPylons[i]).sqrMagnitude >= 0.0625f) { same = false; break; }
            if (same) return;
        }
        drawn = true;
        lastDrawnStation = station;
        lastTile = tile;
        lastColorHash = colorHash;
        lastPylons.Clear();
        lastPylons.AddRange(curPylons);
        q.Clear();
        Rgba ink = AvInk.Select.ToRgba(), faint = AvInk.Select.WithAlpha(.45f).ToRgba();
        Vector2 nearest = default;
        float best = float.PositiveInfinity;
        for (int i = 0; i < curPylons.Count; i++)
        {
            Vector2 local = curPylons[i];
            AvStrokes.Ring(q, local.x, local.y, 9f, 24, 1.5f, ink);
            AvStrokes.Ring(q, local.x, local.y, 1.5f, 10, 3f, ink);
            float far = (local - tile).sqrMagnitude;
            if (far >= best) continue;
            best = far;
            nearest = local;
        }
        if (best < float.PositiveInfinity)
        {
            Vector2 toward = (nearest - tile).normalized * 9f;
            AvStrokes.Line(q, tile.x, tile.y, nearest.x - toward.x, nearest.y - toward.y, 1.25f, faint);
        }
        lines.Commit();
    }
}
