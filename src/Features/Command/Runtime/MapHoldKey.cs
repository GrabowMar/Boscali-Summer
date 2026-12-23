using System.Collections.Generic;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

[DefaultExecutionOrder(120)]
internal sealed class MapHoldKey : MonoBehaviour, ISceneService
{
    private const float CenterLiftShare = 0.055f;
    private const float BaseRefreshInterval = 0.5f;

    internal static MapHoldKey Live { get; private set; }
    internal static bool ShowOverlays { get; private set; }

    private readonly QuickMapOverlay overlay = new QuickMapOverlay();
    private readonly AirfieldMapLayer airfields = new AirfieldMapLayer();

    private CommandSettings settings;
    private DynamicMap grown;
    private Image image;
    private float imageAlpha = 1f, savedScale = 2f;
    private bool savedBgEnabled;
    private Color savedBgColor;
    private Vector3 restWorldPos;

    private float progress;
    private float zoom = QuickMapMath.DefaultZoom;
    private bool northUp, zoomInitialized;
    private bool heldLastFrame;
    private bool showingAirbases;
    private float nextBaseSample;
    private Airbase cachedBase;
    private Airbase returnField;
    private string cachedBaseName = "", cachedGrid = "";
    private float cachedBaseDist = float.NaN;
    private int cachedBaseBearing;
    private float settledEased = float.NaN, settledSide = float.NaN, settledOpacity = float.NaN, settledScale = float.NaN;
    private Vector3 settledLiftPos;

    internal bool? HoldOverride { get; set; }
    internal float? ZoomOverride { get; set; }
    internal bool? NorthUpOverride { get; set; }
    internal bool? OverlaysOverride { get; set; }

    internal bool Active => progress > 0.01f && grown != null;
    internal float Progress => progress;
    internal float ActiveZoom => Mathf.Clamp(ZoomOverride ?? zoom, QuickMapMath.MinZoom, QuickMapMath.MaxZoom);
    internal bool ActiveNorthUp => NorthUpOverride ?? northUp;
    internal bool ActiveOverlays => OverlaysOverride ?? settings?.QuickMapOverlays.Value ?? true;
    internal float LastSidePx { get; private set; }
    internal float LastRingStepMetres => overlay.LastRingStepMetres;
    internal string LastNearestBase => overlay.LastNearestBase;
    internal string LastGrid => overlay.LastGrid;

    internal Airbase ReturnField(FactionHQ hq)
    {
        if (returnField == null || returnField.disabled || returnField.center == null ||
            hq == null || returnField.CurrentHQ != hq)
            returnField = null;
        return returnField;
    }

    internal void PinReturnField(Airbase field)
    {
        returnField = field;
        nextBaseSample = 0f;
        cachedBase = null;
        cachedBaseName = "";
    }

    public void Configure(CommandSettings config)
    {
        settings = config;
        Live = this;
    }

    private void LateUpdate()
    {
        if (settings == null) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        MarkFlatMap(map);
        Aircraft aircraft = null;
        bool want = map != null && Wanted(map, out aircraft);

        if (grown != null && (map == null || grown != map || DynamicMap.mapMaximized))
        {
            RestoreImmediate();
            return;
        }

        if (want && grown == null) CaptureRestState(map);

        if (want)
        {
            if (!heldLastFrame)
            {
                northUp = settings.QuickMapNorthUp.Value;
                if (!zoomInitialized) { zoom = QuickMapMath.DefaultZoom; zoomInitialized = true; }
                nextBaseSample = 0f;
            }
            HandleLiveControls();
        }
        heldLastFrame = want;

        if (grown == null) return;

        bool instant = settings.Ui.AvionicsReducedMotion.Value || HoldOverride.HasValue;
        float dur = want ? QuickMapMath.OpenSeconds : QuickMapMath.CloseSeconds;
        if (instant) progress = want ? 1f : 0f;
        else progress = Mathf.MoveTowards(progress, want ? 1f : 0f, Time.unscaledDeltaTime / dur);

        if (progress <= 0.001f && !want)
        {
            RestoreImmediate();
            return;
        }

        PresentFrame(grown, aircraft, want);
    }

    /// <summary>The flat map's airfield circle or name under a screen point.</summary>
    internal AirbaseMapIcon AirfieldAt(DynamicMap map, Vector2 screen) =>
        airfields.At(screen, MapUiPointer.UiCamera(map.maximizedMapCanvas));

    // The 3D chart draws its own airfields; the flat big map gets the same circles here.
    private void MarkFlatMap(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null || MfdTerrainRelief.IsDrawing ||
            GameManager.gameState == GameState.Editor)
        {
            if (grown == null) airfields.Hide();
            return;
        }
        RectTransform frame = map.mapBackground.rectTransform;
        bool pointed = RectTransformUtility.ScreenPointToLocalPointInRectangle(frame, Input.mousePosition,
            MapUiPointer.UiCamera(map.maximizedMapCanvas), out Vector2 mouse);
        Vector2 at = mouse - frame.rect.center; // the layer's origin is the middle of the frame
        GameplayUI ui = map.ShouldShowAirbase() ? SceneSingleton<GameplayUI>.i : null;
        airfields.Show(map, frame, ui != null ? ui.homeAirbase : null, false, pointed ? at : (Vector2?)null);
    }

    internal bool HandlesKeys()
    {
        if (this == null || !isActiveAndEnabled || settings == null) return false;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        return map != null && (grown == null || grown == map) && Wanted(map, out _);
    }

    private bool Wanted(DynamicMap map, out Aircraft aircraft)
    {
        aircraft = null;
        if (DynamicMap.mapMaximized || !map.gameObject.activeInHierarchy) return false;
        if (!GameManager.GetLocalAircraft(out aircraft) || aircraft == null || aircraft.disabled) return false;
        if (HoldOverride.HasValue) return HoldOverride.Value;
        KeyCode key = settings.MapHoldKey.Value;
        if (key == KeyCode.None || !Input.GetKey(key)) return false;
        if (InputFieldChecker.InsideInputField || !CockpitOverlayGate.NotSuppressed() || MapTool.Typing()) return false;
        return true;
    }

    private void CaptureRestState(DynamicMap map)
    {
        grown = map;
        image = map.mapImage != null ? map.mapImage.GetComponent<Image>() : null;
        imageAlpha = image != null ? image.color.a : 1f;
        savedScale = map.mapImage != null ? Mathf.Max(0.1f, map.mapImage.transform.localScale.x) : 2f;
        savedBgEnabled = map.mapBackground != null && map.mapBackground.enabled;
        savedBgColor = map.mapBackground != null ? map.mapBackground.color : Color.black;
        restWorldPos = map.transform.position;
    }

    private void HandleLiveControls()
    {
        float notches = 0f;
        float scroll = Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            notches += scroll;
            CancelCameraWheelZoom(scroll);
        }
        if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) notches += 1f;
        if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) notches -= 1f;
        if (Mathf.Abs(notches) > 0.001f)
        {
            zoom = QuickMapMath.StepZoom(zoom, notches);
            if (ZoomOverride.HasValue) ZoomOverride = zoom;
        }
        if (Input.GetKeyDown(KeyCode.N))
        {
            northUp = !northUp;
            if (NorthUpOverride.HasValue) NorthUpOverride = northUp;
        }
    }

    private static void CancelCameraWheelZoom(float scroll)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return;
        if (cam.currentState is CameraCockpitState cockpit)
        {
            cockpit.FOVAdjustment += 5f * scroll;
        }
        else if (cam.currentState is CameraOrbitState orbit)
        {
            orbit.viewDistAdjust += 0.05f * scroll * 10f;
        }
    }

    private void PresentFrame(DynamicMap map, Aircraft aircraft, bool opening)
    {
        Canvas canvas = map.GetComponentInParent<Canvas>();
        if (canvas == null) return;

        float eased = QuickMapMath.Ease(progress, opening);
        MapTool.QuickMapActive = true;
        ShowOverlays = ActiveOverlays && eased > 0.15f;

        var screen = (RectTransform)canvas.rootCanvas.transform;
        float scale = Mathf.Max(1e-4f, map.mapRectTransform.lossyScale.y);
        float sizeShare = Mathf.Clamp(settings.QuickMapSize.Value, 0.50f, 0.90f);
        float targetSide = screen.rect.height * screen.lossyScale.y * sizeShare / scale;
        float curSide = Mathf.Lerp(map.mapScaleMinimized, targetSide, eased);
        LastSidePx = curSide;

        float opacity = Mathf.Clamp(settings.QuickMapOpacity.Value, 0.20f, 0.90f);
        float targetZoom = ActiveZoom;
        float appliedScale = Mathf.Lerp(savedScale, targetZoom, eased);
        Vector3 liftedCenter = screen.position + Vector3.up * (screen.rect.height * screen.lossyScale.y * CenterLiftShare);

        RectTransform mapRect = map.mapRectTransform;
        bool frameLayoutSettled = !float.IsNaN(settledEased) && Mathf.Approximately(settledEased, eased) &&
            Mathf.Abs(settledSide - curSide) < 0.01f && Mathf.Approximately(settledOpacity, opacity) &&
            Mathf.Approximately(settledScale, appliedScale) && settledLiftPos == liftedCenter;

        if (!frameLayoutSettled)
        {
            settledEased = eased;
            settledSide = curSide;
            settledOpacity = opacity;
            settledScale = appliedScale;
            settledLiftPos = liftedCenter;

            Vector2 nextSize = Vector2.one * curSide;
            if (mapRect.sizeDelta != nextSize) mapRect.sizeDelta = nextSize;
            Vector2 nextBgSize = nextSize + new Vector2(20f, 20f);
            if (map.backgroundRectTransform.sizeDelta != nextBgSize) map.backgroundRectTransform.sizeDelta = nextBgSize;

            Vector3 nextPos = Vector3.Lerp(restWorldPos, liftedCenter, eased);
            if (map.transform.position != nextPos) map.transform.position = nextPos;

            if (image != null)
            {
                float targetAlpha = imageAlpha * Mathf.Lerp(1f, opacity, eased);
                if (!Mathf.Approximately(image.color.a, targetAlpha))
                {
                    Color c = image.color;
                    c.a = targetAlpha;
                    image.color = c;
                }
            }
            if (map.mapBackground != null)
            {
                if (!map.mapBackground.enabled) map.mapBackground.enabled = true;
                Color nextBgColor = new Color(0.015f, 0.045f, 0.035f, Mathf.Clamp(opacity * 0.72f, 0.18f, 0.65f) * eased);
                if (map.mapBackground.color != nextBgColor) map.mapBackground.color = nextBgColor;
            }

            Vector3 nextScale = Vector3.one * appliedScale;
            if (map.mapImage != null && map.mapImage.transform.localScale != nextScale)
                map.mapImage.transform.localScale = nextScale;
        }

        bool useNorth = ActiveNorthUp;
        float heading = aircraft != null ? aircraft.transform.eulerAngles.y : 0f;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Transform camT = cameras != null ? cameras.transform : null;
        Camera view = ShowOverlays && cameras != null ? cameras.mainCamera : null;
        float viewHeading = heading;
        float halfFov = 0f;
        if (view != null && !view.orthographic)
        {
            Vector3 look = view.transform.forward;
            if (look.x * look.x + look.z * look.z > .001f && view.aspect > 0f && view.fieldOfView > 0f)
            {
                viewHeading = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                halfFov = Camera.VerticalToHorizontalFieldOfView(view.fieldOfView, view.aspect) * .5f;
            }
        }
        Vector3 origin = default;
        if (aircraft != null && map.mapImage != null && camT != null)
        {
            origin = camT.position.ToGlobalPosition().AsVector3();
            Vector3 camWorld = origin * map.mapDisplayFactor;
            Vector3 fwd = aircraft.transform.forward;
            fwd.y = 0f;
            Vector3 fwdNorm = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            float lookAhead = Mathf.Lerp(QuickMapMath.CornerLookAheadMetres,
                QuickMapMath.LookAheadMetres(curSide, map.mapDisplayFactor, appliedScale, useNorth), eased);
            Vector3 focus = useNorth ? camWorld : camWorld + lookAhead * map.mapDisplayFactor * fwdNorm;

            float rotZ = Mathf.LerpAngle(heading, useNorth ? 0f : heading, eased);
            map.mapImage.transform.eulerAngles = new Vector3(0f, 0f, rotZ);
            float bgScale = map.mapBackground != null ? map.mapBackground.transform.localScale.x : 1f;
            map.mapImage.transform.localPosition = appliedScale * bgScale * (map.mapImage.transform.right * -focus.x + map.mapImage.transform.up * -focus.z);
            if (map.viewIndicator != null)
            {
                map.viewIndicator.transform.localPosition = new Vector3(camWorld.x, camWorld.z, 0f);
                map.viewIndicator.transform.eulerAngles = new Vector3(0f, 0f, rotZ - viewHeading);
            }
        }

        SyncAirbaseVisibility(map, appliedScale);
        SampleTelemetry(map, aircraft);

        string cue = null;
        Vector2 offset = default;
        if (ShowOverlays && aircraft != null && !aircraft.disabled && map.mapImage != null && camT != null)
            cue = NavigationFix(origin, out offset);
        var navigation = new QuickMapOverlay.Navigation(viewHeading, halfFov, cue, offset);
        bool imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial;
        overlay.Present(mapRect, eased, curSide, appliedScale, map.mapDisplayFactor,
            useNorth, imperial, heading, cachedGrid, cachedBaseName, cachedBaseDist, cachedBaseBearing, navigation);
        // The ringed circle is the field the RTB line below names.
        if (ShowOverlays && overlay.Layer != null) airfields.Show(map, overlay.Layer, cachedBase, true, null);
        else airfields.Hide();
    }

    // The local pilot's chosen fix takes precedence over the return field. Only a single
    // reference is shown, so the flight chart never grows a second set of map contacts.
    private string NavigationFix(Vector3 origin, out Vector2 offset)
    {
        GlobalPosition fix;
        string label;
        if (LandingZoneState.TryGetLocal(out fix)) label = "LZ";
        else if (MfdMapInteractions.Mark is GlobalPosition mark) { fix = mark; label = "MRK"; }
        else if (showingAirbases && cachedBase != null && cachedBase.center != null)
        {
            fix = cachedBase.center.GlobalPosition();
            label = cachedBase == returnField ? "PIN" : "RTB";
        }
        else { offset = default; return null; }
        offset = new Vector2(fix.x - origin.x, fix.z - origin.z);
        return label;
    }

    private void SyncAirbaseVisibility(DynamicMap map, float appliedScale)
    {
        bool show = ShowOverlays && SceneSingleton<MapOptions>.i != null && SceneSingleton<MapOptions>.i.showAirbaseIcon;
        if (show == showingAirbases) return;
        showingAirbases = show;
        Dictionary<Airbase, AirbaseMapIcon> lookup = map.airbaseIconLookup;
        if (lookup == null || map.mapImage == null) return;
        float invScale = 1f / Mathf.Max(0.1f, appliedScale);
        foreach (AirbaseMapIcon icon in lookup.Values)
            if (icon != null) icon.UpdateIcon(map.mapDisplayFactor, invScale, map.mapImage.transform, false);
    }

    private void SampleTelemetry(DynamicMap map, Aircraft aircraft)
    {
        float now = Time.unscaledTime;
        if (aircraft == null || aircraft.disabled)
        {
            cachedBase = null;
            cachedBaseName = cachedGrid = "";
            cachedBaseDist = float.NaN;
            return;
        }
        if (now >= nextBaseSample)
        {
            nextBaseSample = now + BaseRefreshInterval;
            cachedGrid = map.gridLabels != null ? map.gridLabels.GetGridPosition(aircraft.GlobalPosition()) : "";
            if (aircraft.NetworkHQ != null)
            {
                Airbase found = ReturnField(aircraft.NetworkHQ);
                if (found == null)
                {
                    var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false };
                    found = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
                }
                if (found != cachedBase)
                {
                    cachedBase = found;
                    cachedBaseName = found != null ? MfdAirbaseFormatter.Format(found) : "";
                }
            }
        }
        if (cachedBase != null && !cachedBase.disabled && cachedBase.center != null &&
            aircraft.NetworkHQ != null && cachedBase.CurrentHQ == aircraft.NetworkHQ)
        {
            Vector3 to = cachedBase.center.position - aircraft.transform.position;
            cachedBaseDist = new Vector2(to.x, to.z).magnitude;
            cachedBaseBearing = QuickMapMath.BearingDeg(to.x, to.z);
        }
        else
        {
            cachedBase = null;
            cachedBaseName = "";
            cachedBaseDist = float.NaN;
            cachedBaseBearing = 0;
        }
    }

    private void RestoreImmediate()
    {
        DynamicMap map = grown;
        grown = null;
        progress = 0f;
        heldLastFrame = false;
        MapTool.QuickMapActive = false;
        ShowOverlays = false;
        showingAirbases = false;
        LastSidePx = 0f;
        settledEased = settledSide = settledOpacity = settledScale = float.NaN;
        settledLiftPos = Vector3.zero;
        overlay.Hide();
        airfields.Hide();

        if (image != null)
        {
            Color c = image.color;
            c.a = imageAlpha;
            image.color = c;
        }
        image = null;

        if (map == null || DynamicMap.mapMaximized) return;
        map.transform.localPosition = Vector3.zero;
        map.mapRectTransform.sizeDelta = Vector2.one * map.mapScaleMinimized;
        map.backgroundRectTransform.sizeDelta = map.mapRectTransform.sizeDelta + new Vector2(20f, 20f);
        if (map.mapImage != null) map.mapImage.transform.localScale = Vector3.one * savedScale;
        if (map.mapBackground != null)
        {
            map.mapBackground.enabled = savedBgEnabled;
            map.mapBackground.color = savedBgColor;
        }
        Dictionary<Airbase, AirbaseMapIcon> lookup = map.airbaseIconLookup;
        if (lookup != null)
            foreach (AirbaseMapIcon icon in lookup.Values)
                if (icon != null && icon.gameObject.activeSelf) icon.gameObject.SetActive(false);
    }

    public void ResetForScene()
    {
        RestoreImmediate();
        HoldOverride = null;
        ZoomOverride = null;
        NorthUpOverride = null;
        OverlaysOverride = null;
        zoom = QuickMapMath.DefaultZoom;
        zoomInitialized = false;
        returnField = null;
        cachedBase = null;
        cachedBaseName = cachedGrid = "";
        airfields.Destroy();
        overlay.Destroy();
    }

    private void OnDisable() => RestoreImmediate();

    private void OnDestroy()
    {
        if (Live == this) Live = null;
        ResetForScene();
    }
}
