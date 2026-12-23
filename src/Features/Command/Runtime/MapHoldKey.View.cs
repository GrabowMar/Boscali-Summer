using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

// The game's map while the quick map holds it: moving it in and out, aiming it, and the lines drawn over it.
internal sealed partial class MapHoldKey
{
    /// <summary>Everything about the game's map that the quick map changes.</summary>
    private struct Held
    {
        public bool Taken, Active, Stale, BackOn;
        public CameraBaseState View;
        public Transform Parent;
        public int Sibling;
        public Vector2 AnchorMin, AnchorMax, Pivot, Size, BackSize;
        public Vector3 Position, Scale, PictureScale, PicturePosition;
        public Quaternion Rotation, PictureRotation;
        public Color BackColor, PictureColor;
    }

    private Held held;

    private void Take(DynamicMap map)
    {
        RectTransform frame = map.mapRectTransform;
        Transform picture = map.mapImage.transform;
        Image image = map.mapImage.GetComponent<Image>();
        held = new Held
        {
            Taken = true,
            Active = map.gameObject.activeSelf,
            View = SceneSingleton<CameraStateManager>.i != null ? SceneSingleton<CameraStateManager>.i.currentState : null,
            Parent = frame.parent,
            Sibling = frame.GetSiblingIndex(),
            AnchorMin = frame.anchorMin,
            AnchorMax = frame.anchorMax,
            Pivot = frame.pivot,
            Size = frame.sizeDelta,
            Position = frame.anchoredPosition3D,
            Scale = frame.localScale,
            Rotation = frame.localRotation,
            BackSize = map.backgroundRectTransform.sizeDelta,
            BackOn = map.mapBackground.enabled,
            BackColor = map.mapBackground.color,
            PictureScale = picture.localScale,
            PicturePosition = picture.localPosition,
            PictureRotation = picture.localRotation,
            PictureColor = image != null ? image.color : Color.white
        };
        frame.SetParent(screen.MapHost, false);
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, .5f);
        frame.anchoredPosition3D = Vector3.zero;
        frame.localScale = Vector3.one;
        frame.localRotation = Quaternion.identity;
        map.gameObject.SetActive(true);
    }

    /// <summary>Puts the game's map back. If the game has moved it meanwhile (big map, spawn), its layout stands.</summary>
    private void Give(DynamicMap map)
    {
        if (!held.Taken) return;
        held.Taken = false;
        if (map == null || map.mapImage == null || map.mapBackground == null) return;
        bool ours = map.transform.parent == screen.MapHost;
        Transform picture = map.mapImage.transform;
        picture.localScale = held.PictureScale; // the big map keeps its own zoom here
        if (map.mapImage.TryGetComponent(out Image image)) image.color = held.PictureColor;
        map.mapBackground.color = held.BackColor;

        // The game never sets anchors or pivot, so those are ours to undo even when it has moved the map itself.
        RectTransform frame = map.mapRectTransform;
        Vector3 placed = frame.position;
        frame.anchorMin = held.AnchorMin;
        frame.anchorMax = held.AnchorMax;
        frame.pivot = held.Pivot;
        frame.position = placed;
        if (!ours || held.Parent == null) return;

        frame.SetParent(held.Parent, false);
        frame.SetSiblingIndex(held.Sibling);
        frame.sizeDelta = held.Size;
        frame.anchoredPosition3D = held.Position;
        frame.localScale = held.Scale;
        frame.localRotation = held.Rotation;
        map.backgroundRectTransform.sizeDelta = held.BackSize;
        map.mapBackground.enabled = held.BackOn;
        picture.localPosition = held.PicturePosition;
        picture.localRotation = held.PictureRotation;
        if (map.airbaseIconLookup != null && !DynamicMap.mapMaximized)
            foreach (AirbaseMapIcon icon in map.airbaseIconLookup.Values)
                if (icon != null && icon.gameObject.activeSelf) icon.gameObject.SetActive(false);
        Reshow(map);
    }

    // The minimap as the game had it. If it changed its mind meanwhile (a view switch), its rule for the view now stands.
    private void Reshow(DynamicMap map)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (cameras == null || (!held.Stale && cameras.currentState == held.View))
        {
            map.gameObject.SetActive(held.Active && !held.Stale);
            return;
        }
        map.gameObject.SetActive(cameras.currentState == cameras.cockpitState && Flown() != null);
        if (cameras.currentState == cameras.chaseState) cameras.chaseState.CheckHUD();
    }

    private void Frame(DynamicMap map)
    {
        Aircraft aircraft = Flown();
        bool choosing = Choosing(map);
        ShowOverlays = ActiveOverlays;
        ShowAirfields = ShowOverlays || choosing;
        screen.Layout(settings.QuickMapSize.Value);
        Arrange(map);
        Aim(map, aircraft);
        SampleField(aircraft);

        input.Pointer(screen.Root, PointerAt ?? (Vector2)Input.mousePosition, Input.GetMouseButtonDown(0));
        if (shown == null) return;
        HandleMapKeys(map);
        Feed(ReadPointer());
        if (shown == null) return;

        Draw(map, aircraft, choosing);
        if (Time.unscaledTime < nextStatus) return;
        nextStatus = Time.unscaledTime + StatusInterval;
        screen.Present(Collect(map, aircraft, choosing));
    }

    private void Arrange(DynamicMap map)
    {
        float side = screen.Side;
        Vector2 inner = Vector2.one * (side - 20f), outer = Vector2.one * side;
        if (map.mapRectTransform.sizeDelta != inner) map.mapRectTransform.sizeDelta = inner;
        if (map.backgroundRectTransform.sizeDelta != outer) map.backgroundRectTransform.sizeDelta = outer;
        if (!map.gameObject.activeSelf) // the game hid it (a view switch, the aircraft gone): what it was no longer counts
        {
            held.Stale = true;
            map.gameObject.SetActive(true);
        }
        if (!map.mapBackground.enabled) map.mapBackground.enabled = true;

        // The setting runs 20..90; a map you read needs to stay mostly solid.
        float alpha = Mathf.Lerp(.6f, 1f, Mathf.InverseLerp(.2f, .9f, settings.QuickMapOpacity.Value));
        Color back = map.backgroundMaximized;
        back.a = alpha;
        if (map.mapBackground.color != back) map.mapBackground.color = back;
        if (map.mapImage.TryGetComponent(out Image image))
        {
            Color picture = held.PictureColor;
            picture.a = alpha;
            if (image.color != picture) image.color = picture;
        }
    }

    private void Aim(DynamicMap map, Aircraft aircraft)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Vector3 anchor = aircraft != null ? aircraft.GlobalPosition().AsVector3()
            : cameras != null ? cameras.transform.position.ToGlobalPosition().AsVector3() : Vector3.zero;
        float heading = aircraft != null ? aircraft.transform.eulerAngles.y : 0f;
        float ahead = aircraft != null
            ? QuickMapMath.LookAheadMetres(screen.Side, map.mapDisplayFactor, view.Zoom, view.NorthUp) : 0f;
        view.Track(anchor.x, anchor.z, heading, ahead);
        view.Clamp(map.mapDimension * .5f);
        Apply(map);
    }

    // The game centres its own minimized map in Update; this runs after it.
    private void Apply(DynamicMap map)
    {
        Transform picture = map.mapImage.transform;
        float back = map.mapBackground.transform.localScale.x;
        Quaternion turn = Quaternion.Euler(0f, 0f, view.Rotation);
        Vector3 scale = Vector3.one * view.Zoom;
        Vector3 at = turn * new Vector3(-view.X, -view.Z, 0f) * (map.mapDisplayFactor * view.Zoom * back);
        if (picture.localScale != scale) picture.localScale = scale;
        if (picture.localRotation != turn) picture.localRotation = turn;
        if (picture.localPosition != at) picture.localPosition = at;

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (map.viewIndicator == null || cameras == null) return;
        Vector3 eye = cameras.transform.position.ToGlobalPosition().AsVector3() * map.mapDisplayFactor;
        map.viewIndicator.transform.localPosition = new Vector3(eye.x, eye.z, 0f);
        map.viewIndicator.transform.eulerAngles = new Vector3(0f, 0f, view.Rotation - cameras.transform.eulerAngles.y);
    }

    private static void RefreshIcons(DynamicMap map)
    {
        Transform picture = map.mapImage.transform;
        float inverse = 1f / Mathf.Max(.1f, picture.localScale.x);
        foreach (MapIcon icon in map.mapIcons)
            if (icon != null) icon.UpdateIcon(map.mapDisplayFactor, inverse, picture, false);
        if (map.airbaseIconLookup == null) return;
        foreach (AirbaseMapIcon icon in map.airbaseIconLookup.Values)
            if (icon != null) icon.UpdateIcon(map.mapDisplayFactor, inverse, picture, false);
    }

    /// <summary>A ground point as a position in the map square, measured from its middle.</summary>
    internal Vector2 OnSquare(DynamicMap map, float x, float z) =>
        screen.OverlayHost.InverseTransformPoint(map.mapImage.transform.TransformPoint(
            new Vector3(x * map.mapDisplayFactor, z * map.mapDisplayFactor, 0f)));

    /// <summary>The ground point under a screen point, as east and north metres.</summary>
    internal Vector2 Ground(DynamicMap map, Vector2 screenPoint)
    {
        Vector3 local = map.mapImage.transform.InverseTransformPoint(screenPoint);
        return new Vector2(local.x, local.y) / map.mapDisplayFactor;
    }

    private void Draw(DynamicMap map, Aircraft aircraft, bool choosing)
    {
        RectTransform host = screen.OverlayHost;
        overlay.Ensure(host);
        var scene = new QuickMapOverlay.Scene
        {
            Side = screen.Side,
            Rotation = view.Rotation,
            PxPerMetre = map.mapDisplayFactor * view.Zoom * map.mapBackground.transform.localScale.x,
            Imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial,
            Extras = ShowOverlays,
            Flying = aircraft != null
        };
        if (aircraft != null)
        {
            GlobalPosition own = aircraft.GlobalPosition();
            scene.Own = OnSquare(map, own.x, own.z);
            scene.Heading = aircraft.transform.eulerAngles.y;
            if (ShowOverlays && TryCue(out GlobalPosition fix, out string label, out bool offOnly))
            {
                scene.Cue = label;
                scene.CueAt = OnSquare(map, fix.x, fix.z);
                scene.CueWhenOffMap = offOnly;
            }
        }
        GridLabels grid = map.gridLabels;
        if (grid != null && grid.listHorizontal != null && grid.listVertical != null)
        {
            Vector2 first = OnSquare(map, -grid.offsetX + 5000f, grid.offsetY - 5000f);
            scene.GridX = first.x;
            scene.GridY = first.y;
            scene.GridStep = 10000f * scene.PxPerMetre;
            scene.Columns = grid.listHorizontal.Length;
            scene.Rows = grid.listVertical.Length;
        }
        overlay.Present(scene);

        if (!ShowAirfields) { airfields.Hide(); return; }
        GameplayUI ui = choosing ? SceneSingleton<GameplayUI>.i : null;
        Vector2? pointer = hoverAt.HasValue ? (Vector2)host.InverseTransformPoint(hoverAt.Value) : (Vector2?)null;
        airfields.Show(map, host, ui != null ? ui.homeAirbase : NearestField, true, pointer);
    }

    // The player's own fix first: the landing zone, then a range mark, then the return field.
    private bool TryCue(out GlobalPosition fix, out string label, out bool offOnly)
    {
        offOnly = false;
        if (LandingZoneState.TryGetLocal(out fix)) { label = "Landing zone"; return true; }
        if (MfdMapInteractions.Mark is GlobalPosition mark) { fix = mark; label = "Range mark"; return true; }
        Airbase field = NearestField;
        if (field != null && field.center != null)
        {
            fix = field.center.GlobalPosition();
            bool pinned = field == returnField;
            label = pinned ? "Return field" : "Nearest airfield";
            offOnly = !pinned; // the circle already marks it when it is on the map
            return true;
        }
        label = null;
        return false;
    }

    private void HandleMapKeys(DynamicMap map)
    {
        if (InputFieldChecker.InsideInputField || MapTool.Typing()) return;
        float notches = 0f;
        if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) notches += 1f;
        if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) notches -= 1f;
        if (notches != 0f) ZoomStep(notches);
        if (Input.GetKeyDown(KeyCode.N)) ToggleNorth();
        if (Input.GetKeyDown(KeyCode.Home)) Recentre();
    }

    internal void Recentre() => view.Recentre();

    internal void ToggleNorth()
    {
        view.SetNorthUp(!view.NorthUp);
        if (!NorthUpOverride.HasValue) settings.QuickMapNorthUp.Value = view.NorthUp;
    }

    internal void ZoomStep(float notches) =>
        view.ZoomAt(view.X, view.Z, QuickMapMath.StepZoom(view.Zoom, notches));
}
