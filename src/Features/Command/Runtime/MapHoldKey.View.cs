using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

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
        public Image PictureImage;
        public int Sibling;
        public Vector2 AnchorMin, AnchorMax, Pivot, Size, BackSize;
        public Vector3 Position, Scale, PictureScale, PicturePosition;
        public Quaternion Rotation, PictureRotation;
        public Color BackColor, PictureColor;
        public RectMask2D[] Masks;
        public Vector2Int[] Softness;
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
            PictureImage = image,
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
        // The game's own mask fades the map's edge, also at the screen's edge; a graphic heeds only the mask nearest to it.
        held.Masks = map.mapImage.GetComponentsInParent<RectMask2D>(true);
        held.Softness = System.Array.ConvertAll(held.Masks, m => m.softness);
        map.gameObject.SetActive(true);
    }

    /// <summary>Puts the game's map back. If the game has moved it meanwhile (big map, spawn), its layout stands.</summary>
    private void Give(DynamicMap map)
    {
        if (!held.Taken) return;
        held.Taken = false;
        for (int i = 0; i < held.Masks.Length; i++)
            if (held.Masks[i] != null) held.Masks[i].softness = held.Softness[i];
        Image pictureImage = held.PictureImage;
        held.PictureImage = null;
        if (map == null || map.mapImage == null || map.mapBackground == null) return;
        bool ours = map.transform.parent == screen.MapHost;
        Transform picture = map.mapImage.transform;
        picture.localScale = held.PictureScale; // the big map keeps its own zoom here
        if (pictureImage != null) pictureImage.color = held.PictureColor;
        else if (map.mapImage.TryGetComponent(out Image fallbackImage)) fallbackImage.color = held.PictureColor;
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
        screen.Layout(cachedQuickMapSize, Hunted(aircraft));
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
        bool canChoose = false;
        string note = aircraft != null ? null : Grounded(map, choosing, out canChoose);
        screen.Present(view.NorthUp, note, canChoose, HasSelection(map, aircraft));
    }

    private void Arrange(DynamicMap map)
    {
        Vector2 outer = screen.Size;
        if (map.mapRectTransform.sizeDelta != outer) map.mapRectTransform.sizeDelta = outer;
        if (map.backgroundRectTransform.sizeDelta != outer) map.backgroundRectTransform.sizeDelta = outer;
        foreach (RectMask2D mask in held.Masks)
            if (mask != null && mask.softness != screen.Softness) mask.softness = screen.Softness;
        if (!map.gameObject.activeSelf) // the game hid it (a view switch, the aircraft gone): what it was no longer counts
        {
            held.Stale = true;
            map.gameObject.SetActive(true);
        }
        if (!map.mapBackground.enabled) map.mapBackground.enabled = true;

        // The setting runs 20..90 %. The terrain picture carries the map, the backing under it only dims; symbols stay
        // solid. The game blends in linear space, where low alphas look far more see-through than they sound: below
        // this, sunlit clouds wash the map out.
        float solid = Mathf.InverseLerp(.2f, .9f, cachedQuickMapOpacity);
        float terrain = Mathf.Lerp(.55f, .95f, solid);
        // Dark glass and not the game's grey, which turns milky over a bright sky.
        var back = new Color(.004f, .02f, .01f, Mathf.Lerp(.45f, .9f, solid));
        if (map.mapBackground.color != back) map.mapBackground.color = back;
        Image image = held.PictureImage;
        if (image != null)
        {
            Color picture = held.PictureColor;
            picture.a = terrain;
            if (image.color != picture) image.color = picture;
        }
    }

    private void Aim(DynamicMap map, Aircraft aircraft)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Vector3 anchor = aircraft != null ? aircraft.GlobalPosition().AsVector3()
            : cameras != null ? cameras.transform.position.ToGlobalPosition().AsVector3() : Vector3.zero;
        float heading = aircraft != null ? aircraft.transform.eulerAngles.y : 0f;
        float whole = WholeZoom(map); // further out would only show more nothing around the map
        if (view.Zoom < whole) view.ZoomMiddle(whole);
        float ahead = aircraft != null
            ? QuickMapMath.LookAheadMetres(screen.Size.y, map.mapDisplayFactor, view.Zoom, view.NorthUp) : 0f;
        view.Track(anchor.x, anchor.z, heading, ahead);
        float pxPerMetre = Mathf.Max(1e-6f, map.mapDisplayFactor * view.Zoom * map.mapBackground.transform.localScale.x);
        Vector2 half = PictureSize(map) * .5f / Mathf.Max(1e-6f, map.mapDisplayFactor); // metres
        view.Clamp(half.x, half.y, screen.Size.x * .5f / pxPerMetre, screen.Size.y * .5f / pxPerMetre);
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
        Vector3 indicatorPos = new Vector3(eye.x, eye.z, 0f);
        if (map.viewIndicator.transform.localPosition != indicatorPos)
            map.viewIndicator.transform.localPosition = indicatorPos;
        float indicatorZ = view.Rotation - cameras.transform.eulerAngles.y;
        if (Mathf.Abs(Mathf.DeltaAngle(map.viewIndicator.transform.eulerAngles.z, indicatorZ)) > 0.05f)
            map.viewIndicator.transform.eulerAngles = new Vector3(0f, 0f, indicatorZ);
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
            Size = screen.Size,
            Foot = QuickMapScreen.Foot,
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
            if (ShowOverlays && TryCue(aircraft, out GlobalPosition fix, out string label, out bool circled))
            {
                scene.Cue = label;
                scene.CueAt = OnSquare(map, fix.x, fix.z);
                scene.CueCircled = circled;
            }
        }
        GridLabels grid = map.gridLabels;
        // With a missile in the air the HUD is back, and its top row stands where the letters do.
        if (!Hunted(aircraft) && grid != null && grid.listHorizontal != null && grid.listVertical != null)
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

    // The player's own fix first: the landing zone, then a range mark, then the return field, each with how far and
    // which way it is. Written 4 times a second, so the frame makes no garbage.
    private bool TryCue(Aircraft own, out GlobalPosition fix, out string label, out bool circled)
    {
        circled = false;
        label = null;
        string what;
        if (LandingZoneState.TryGetLocal(out fix)) what = "Landing zone";
        else if (MfdMapInteractions.Mark is GlobalPosition mark) { fix = mark; what = "Range mark"; }
        else if (NearestField != null && NearestField.center != null)
        {
            fix = NearestField.center.GlobalPosition();
            circled = true; // the airfield's circle marks the spot
            what = NearestField == returnField ? "Return field" : "Nearest airfield";
        }
        else return false;
        if (what != cueWhat || Time.unscaledTime >= nextCue)
        {
            cueWhat = what;
            nextCue = Time.unscaledTime + StatusInterval;
            cueLabel = what + " · " + Away(Me(own), fix.x, fix.z);
        }
        label = cueLabel;
        return true;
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

    internal void ZoomStep(float notches) => view.ZoomMiddle(QuickMapMath.StepZoom(view.Zoom, notches));
}
