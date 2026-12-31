using System;
using NuclearOption.MissionEditorScripts;
using NuclearOption.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// The V map: the game's own map, wide and see-through, over the flight view. A tap opens and closes it, a hold shows
/// it until the key is let go. While it is open the game's map is moved into the screen, so
/// symbols, selection, fog of war and front lines are the game's; closing puts it back as it was.
/// </summary>
[DefaultExecutionOrder(120)]
internal sealed partial class MapHoldKey : MonoBehaviour, ISceneService
{
    private const float PeekSeconds = .3f;
    private const float StatusInterval = .25f;

    internal static MapHoldKey Live { get; private set; }
    internal static bool ShowOverlays { get; private set; }
    /// <summary>Read by the airfield icon patch: the quick map shows airfields like the big map does.</summary>
    internal static bool ShowAirfields { get; private set; }

    private readonly AirfieldMapLayer airfields = new AirfieldMapLayer();
    private readonly QuickMapScreen screen = new QuickMapScreen();
    private readonly QuickMapOverlay overlay = new QuickMapOverlay();
    private readonly QuickMapView view = new QuickMapView();
    private readonly WindowInput input = new WindowInput();

    private CommandSettings settings;
    private KeyCode cachedMapHoldKey = KeyCode.V;
    private float cachedQuickMapSize = 0.95f;
    private float cachedQuickMapOpacity = 0.58f;
    private bool cachedQuickMapOverlays = true;
    private bool settingsHooked;
    private DynamicMap shown;
    private float zoom, openedAt, waitingSince, nextStatus, nextCue; // zoom 0: not opened yet
    private string cueWhat, cueLabel;
    private bool peeking, backToBigMap;
    private Airbase returnField;
    private QuickMapActions? actions;

    internal bool? HoldOverride { get; set; }
    internal float? ZoomOverride { get; set; }
    internal bool? NorthUpOverride { get; set; }
    internal bool? OverlaysOverride { get; set; }

    internal bool Active => shown != null;
    internal float ActiveZoom => view.Zoom;
    internal bool ActiveNorthUp => view.NorthUp;
    internal bool ActiveOverlays => OverlaysOverride ?? cachedQuickMapOverlays;
    internal Vector2 LastSizePx => shown != null ? screen.Size * screen.Scale : Vector2.zero;
    internal float LastRingStepMetres => overlay.LastRingStepMetres;
    internal QuickMapView View => view;
    internal QuickMapScreen Screen => screen;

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
        nextStatus = 0f;
        ForgetNearestField();
    }

    public void Configure(CommandSettings config)
    {
        UnhookSettings();
        settings = config;
        HookSettings();
        Live = this;
    }

    private void HookSettings()
    {
        if (settings == null || settingsHooked) return;
        settingsHooked = true;
        RefreshCachedSettings();
        if (settings.MapHoldKey != null) settings.MapHoldKey.SettingChanged += OnSettingChanged;
        if (settings.QuickMapSize != null) settings.QuickMapSize.SettingChanged += OnSettingChanged;
        if (settings.QuickMapOpacity != null) settings.QuickMapOpacity.SettingChanged += OnSettingChanged;
        if (settings.QuickMapOverlays != null) settings.QuickMapOverlays.SettingChanged += OnSettingChanged;
    }

    private void UnhookSettings()
    {
        if (!settingsHooked || settings == null) { settingsHooked = false; return; }
        settingsHooked = false;
        if (settings.MapHoldKey != null) settings.MapHoldKey.SettingChanged -= OnSettingChanged;
        if (settings.QuickMapSize != null) settings.QuickMapSize.SettingChanged -= OnSettingChanged;
        if (settings.QuickMapOpacity != null) settings.QuickMapOpacity.SettingChanged -= OnSettingChanged;
        if (settings.QuickMapOverlays != null) settings.QuickMapOverlays.SettingChanged -= OnSettingChanged;
    }

    private void OnSettingChanged(object sender, EventArgs args) => RefreshCachedSettings();

    private void RefreshCachedSettings()
    {
        if (settings == null) return;
        cachedMapHoldKey = settings.MapHoldKey != null ? settings.MapHoldKey.Value : KeyCode.None;
        cachedQuickMapSize = settings.QuickMapSize != null ? settings.QuickMapSize.Value : 0.95f;
        cachedQuickMapOpacity = settings.QuickMapOpacity != null ? settings.QuickMapOpacity.Value : 0.58f;
        cachedQuickMapOverlays = settings.QuickMapOverlays == null || settings.QuickMapOverlays.Value;
    }

    private void LateUpdate()
    {
        if (settings == null) return;
        input.Tick();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (shown == null && !ReferenceEquals(shown, null)) Close(); // the mission took the map: give the mouse back
        HandleKey(map);
        if (shown == null) return;
        bool cancelled = MapTool.CancelPressed();
        if (cancelled) QuickMapCancelPatch.Swallow();
        if (cancelled || map != shown || !CanShow(map) || DynamicMap.mapMaximized || map.transform.parent != screen.MapHost)
        {
            Close();
            return;
        }
        input.Keep();
        Frame(map);
    }

    private void HandleKey(DynamicMap map)
    {
        if (HoldOverride.HasValue)
        {
            if (HoldOverride.Value && shown == null) Open(map);
            else if (!HoldOverride.Value && shown != null) Close();
            return;
        }
        KeyCode key = cachedMapHoldKey;
        if (key == KeyCode.None) return;
        if (Input.GetKeyDown(key) && !InputFieldChecker.InsideInputField && !MapTool.Typing())
        {
            waitingSince = 0f;
            if (shown != null) Close();
            // An airframe that uses the key for its own view gets the map only while it stays held.
            else if (AircraftCapabilityState.OwnViewKey?.Invoke(Flown()) == key) waitingSince = Time.unscaledTime;
            else if (Open(map)) { peeking = true; openedAt = Time.unscaledTime; }
            return;
        }
        if (waitingSince > 0f)
        {
            if (!Input.GetKey(key)) waitingSince = 0f;
            else if (Time.unscaledTime - waitingSince >= PeekSeconds)
            {
                openedAt = waitingSince;
                waitingSince = 0f;
                peeking = Open(map);
            }
        }
        if (peeking && !Input.GetKey(key))
        {
            peeking = false;
            // A quick tap leaves it open.
            if (Time.unscaledTime - openedAt >= PeekSeconds) Close();
        }
    }

    /// <summary>The aircraft you are sitting in: none once you have ejected, walk the deck or your aircraft is dead.</summary>
    private static Aircraft Flown() =>
        GameManager.GetLocalAircraft(out Aircraft aircraft) && !aircraft.disabled && !OnFootState.Walking &&
        !GameManager.GetLocalPilotDismounted(out _) ? aircraft : null;

    private static bool Hunted(Aircraft aircraft) =>
        aircraft != null && aircraft.GetMissileWarningSystem() is MissileWarning warning && warning != null && warning.IsWarning();

    /// <summary>Whether a click on an airfield picks where you spawn. The wing patches the game's test true while a
    /// wingman recovers, so what the game's own click asks is asked too.</summary>
    private static bool Choosing(DynamicMap map)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        return map.ShouldShowAirbase() && (hud == null || hud.aircraft == null || hud.aircraft.disabled) &&
            GameManager.gameResolution != GameResolution.Defeat;
    }

    private static bool CanShow(DynamicMap map) =>
        map != null && map.mapImage != null && map.mapBackground != null &&
        GameManager.gameState is GameState.SinglePlayer or GameState.Multiplayer &&
        !GameplayUI.GameIsPaused && !PlayerSettings.cinematicMode && DynamicMap.AllowedToOpen &&
        !LeaderboardMenu.IsOpen() && MissionPrompt.Active == null;

    private bool Open(DynamicMap map)
    {
        if (!CanShow(map)) return false;
        backToBigMap = DynamicMap.mapMaximized;
        if (backToBigMap) map.Minimize();
        KeyCode key = settings.MapHoldKey.Value;
        screen.Ensure(map.gameObject.scene, Actions(), key == KeyCode.None ? "" : key.ToString());
        screen.Show(settings.Ui.AvionicsReducedMotion.Value);
        screen.Layout(settings.QuickMapSize.Value, Hunted(Flown())); // the map's size decides the opening zoom
        Take(map);
        input.Take();
        view.Open(ZoomOverride ?? OpenZoom(map), NorthUpOverride ?? settings.QuickMapNorthUp.Value);
        shown = map;
        MapTool.QuickMapActive = true;
        nextStatus = 0f;
        ForgetNearestField();
        Frame(map);
        if (shown == null) return false;
        overlay.Dress();
        RefreshIcons(map);
        VisorSound.Play(VisorClip.MapOpen);
        return true;
    }

    // The picture in the game's map units: 900 square for an 81.92 km map, larger or oblong for the others
    // (mapDimension stays 81.92 km on every map).
    private static Vector2 PictureSize(DynamicMap map) => ((RectTransform)map.mapImage.transform).rect.size;

    // The zoom at which the whole map is in the window.
    private float WholeZoom(DynamicMap map)
    {
        Vector2 span = PictureSize(map) * map.mapBackground.transform.localScale.x;
        return span.x > 0f && span.y > 0f ? Mathf.Min(screen.Size.x / span.x, screen.Size.y / span.y) : 0f;
    }

    // In flight 81.92 km of ground around you fill a 16:9 window, a wider one shows more (then the zoom you left it at). Without an aircraft
    // the whole map shows, which is what picking where to start needs.
    private float OpenZoom(DynamicMap map)
    {
        float whole = WholeZoom(map);
        if (Flown() == null) return whole > 0f ? whole : QuickMapMath.DefaultZoom;
        if (zoom > 0f) return zoom;
        float across = map.mapDimension * map.mapDisplayFactor * map.mapBackground.transform.localScale.x;
        return across > 0f ? Mathf.Max(QuickMapMath.DefaultZoom, Mathf.Min(screen.Size.x, screen.Size.y * 1.8f) / across) : QuickMapMath.DefaultZoom;
    }

    private QuickMapActions Actions() => actions ??= new QuickMapActions
    {
        Recentre = Recentre,
        ToggleNorth = ToggleNorth,
        ZoomIn = () => ZoomStep(1f),
        ZoomOut = () => ZoomStep(-1f),
        Close = Close,
        ClearSelection = ClearTargets,
        ChooseAircraft = ChooseAircraft
    };

    internal void Close()
    {
        DynamicMap map = shown;
        if (ReferenceEquals(map, null) && !screen.Visible) return;
        shown = null;
        peeking = false;
        waitingSince = 0f;
        if (Flown() != null) zoom = view.Zoom;
        MapTool.QuickMapActive = false;
        ShowOverlays = ShowAirfields = false;
        pressed = dragging = false;
        lastHoverScanPos = new Vector2(-1e6f, -1e6f);
        nextHoverScan = 0f;
        airfields.Hide();
        screen.Hide();
        input.GiveBack();
        Give(map);
        if (Flown() != null) VisorSound.Play(VisorClip.MapClose);
        if (backToBigMap && map != null && !DynamicMap.mapMaximized && CanShow(map) && Flown() == null)
            map.Maximize();
        backToBigMap = false;
        // A field picked here opened the game's spawn panel; without the big map it has nothing to sit on.
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        if (ui != null && !DynamicMap.mapMaximized) ui.HideSelectAirbase();
    }

    public void ResetForScene()
    {
        Close();
        input.Force();
        HoldOverride = null;
        ZoomOverride = null;
        NorthUpOverride = null;
        OverlaysOverride = null;
        PointerAt = null;
        zoom = 0f;
        returnField = null;
        ForgetNearestField();
        airfields.Destroy();
        overlay.Destroy();
        screen.Destroy();
    }

    private void OnDisable()
    {
        Close();
        input.Force();
    }

    private void OnDestroy()
    {
        UnhookSettings();
        if (Live == this) Live = null;
        ResetForScene();
    }

    internal bool HandlesKeys()
    {
        if (this == null || !isActiveAndEnabled || settings == null) return false;
        if (shown != null) return true;
        KeyCode key = cachedMapHoldKey;
        return key != KeyCode.None && Input.GetKey(key) && CanShow(SceneSingleton<DynamicMap>.i);
    }
}
