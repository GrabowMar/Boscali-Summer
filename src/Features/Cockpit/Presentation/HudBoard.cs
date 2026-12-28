using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using BoscaliSummer.Features.Cockpit;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Runs the player's whole mod HUD: reads aircraft, threats, fuel and stores ten times a second, then drives board, alerts,
/// tape, arcs and external view in LateUpdate.
/// </summary>
[DefaultExecutionOrder(1000)]
internal sealed class HudBoard : MonoBehaviour, ISceneService
{
    private readonly HudFeedStore store = new HudFeedStore(() => Time.unscaledTime);
    private readonly BoardFrame frame = new BoardFrame();
    private readonly ExternalHudEnabler externalHud = new ExternalHudEnabler();
    private readonly WingviewCameraState wingview = new WingviewCameraState();
    private readonly NativeFlightNumberHider flightNumberHider = new NativeFlightNumberHider();
    private readonly NativeHudLabels nativeLabels = new NativeHudLabels();
    private readonly VisorSwayDriver visorSway = new VisorSwayDriver();

    private float visorG = 1f, visorGLimit = 9f;
    private readonly ThreatWatch threats = new ThreatWatch();
    private readonly CountermeasureWatch countermeasures = new CountermeasureWatch();
    private readonly FuelWatch fuelWatch = new FuelWatch();
    private readonly DamageWatch damageWatch = new DamageWatch();
    private readonly SystemsFeed systemsFeed = new SystemsFeed();
    private ScopeProvider<SystemsScope> systemsProvider;
    private readonly StoresFeed storesFeed = new StoresFeed();
    private ScopeProvider<StoresScope> storesProvider;
    private readonly CargoFeed cargoFeed = new CargoFeed();
    private ScopeProvider<CargoScope> cargoProvider;
    private readonly MissileTracker missileTracker = new MissileTracker();
    private readonly ShotBook shotBook = new ShotBook(ShotFeed.Ledger);
    private readonly SortieLog sortie = new SortieLog();
    private ThreatScopeFeed threatFeed;
    private ShotScopeFeed shotFeed;
    private readonly ObjectiveScopeFeed objectiveFeed = new ObjectiveScopeFeed();
    private readonly StrikeScopeFeed strikeFeed = new StrikeScopeFeed();
    private ScopeProvider<ThreatScope> threatProvider;
    private ScopeProvider<ShotScope> shotProvider;
    private ScopeProvider<ObjectiveScope> objectiveProvider;
    private ScopeProvider<StrikeScope> strikeProvider;
    private readonly MissileView missileView = new MissileView();
    private readonly CameraViews cameraViews = new CameraViews();
    private readonly MissileFeedCamera missileFeed = new MissileFeedCamera();
    private readonly List<MissileTrack> missileTracks = new List<MissileTrack>(MissileTracks.MaxShown);

    private Aircraft bootAircraft;
    private readonly HudBoot boot = new HudBoot();
    private StatusPanel panel;
    private ThirdPersonHudCluster cluster;

    private CombatAlerts alerts;
    private ArLayer ar;
    private Aircraft alertAircraft;

    private TapeHud tape;

    private ArcsHud arcs;
    private float arcsAt = float.NegativeInfinity;
    private bool arcsExternal;

    private AoaHud aoa;
    private Aircraft aoaAircraft;

    private float nextRead;
    private int threatsSeen;
    private bool hudYielded, panelSuppressed;
    private System.Func<int, bool> missileFlying;
    private HudSettings settings;

    private BoardOptions options = BoardOptions.Default;

    private readonly TargetReadout targetReadout = new TargetReadout();

    private void Awake()
    {
        threatFeed = new ThreatScopeFeed(threats);
        shotFeed = new ShotScopeFeed(shotBook, ShotFeed.Ledger);
    }

    public void Configure(HudSettings hudSettings) => settings = hudSettings;

    private void OnEnable()
    {
        ScopeBus.OnError = PatchGuard.Report;
        ScopeBus.Register(systemsProvider ??= systemsFeed.Read);
        ScopeBus.Register(storesProvider ??= storesFeed.Read);
        ScopeBus.Register(cargoProvider ??= cargoFeed.Read);
        ScopeBus.Register(threatProvider ??= threatFeed.Read);
        ScopeBus.Register(shotProvider ??= shotFeed.Read);
        ScopeBus.Register(objectiveProvider ??= objectiveFeed.Read);
        ScopeBus.Register(strikeProvider ??= strikeFeed.Read);
        missileTracker.Launched += OnOwnLaunch;

        ThirdPersonHudCenter.Install(RepairAircraft, () => OwnExternalView(out _));
        HudLayer.Paint += OnLayerPaint;
    }

    private Aircraft RepairAircraft()
    {
        if (!isActiveAndEnabled || ForeignMods.HudYielded || UnitControlState.ShouldSuppressWingviewAndRadial) return null;
        if (OwnExternalView(out Aircraft outside)) return ExternalHudEnabler.CanShowExternalHud(true) ? outside : null;
        return null;
    }

    private void OnLayerPaint(HudView view)
    {
        if (!isActiveAndEnabled || Application.isBatchMode || ForeignMods.HudYielded || UnitControlState.ShouldSuppressWingviewAndRadial) return;
        PaintWorld(view);
    }

    private void PaintWorld(in HudView view)
    {
        nativeLabels.FitObjectives(view);
        float now = Time.unscaledTime;
        try { alerts?.PaintRing(alertAircraft, threats, now, view); }
        catch (Exception e) { alerts?.Hide(); PatchGuard.Report("Hud.Alerts.Ring", e); }
        try { ar?.Frame(missileTracker, threats, now, view); }
        catch (Exception e) { ar?.Hide(); PatchGuard.Report("Hud.Ar.Frame", e); }
        try { aoa?.PaintTether(aoaAircraft, now, view); }
        catch (Exception e) { aoa?.HideTether(); PatchGuard.Report("Hud.Aoa.Tether", e); }
    }

    private static bool LateView(out HudView view)
    {
        view = default;
        CameraStateManager state = SceneSingleton<CameraStateManager>.i;
        Camera cam = state != null ? state.mainCamera : null;
        if (cam == null || !HudLayer.Ensure()) return false;
        view = new HudView(cam, ((RectTransform)HudLayer.HudCanvas.transform).rect.size, HudLayer.HudCanvas.scaleFactor);
        return view.Valid;
    }

    private static bool OwnExternalView(out Aircraft aircraft) =>
        ExternalHudEnabler.IsOwnAircraftExternalView(out aircraft) || MissileCam.IsOwnMissileView(out aircraft, out _);

    public void TickWingview(CameraStateManager cam, ref float panView, ref float tiltView,
        float viewDistAdjust, float lookAtTargetLerp)
    {
        if (!(settings?.ChaseCam.Value ?? true) || UnitControlState.ShouldSuppressWingviewAndRadial)
        {
            wingview.Reset();
            return;
        }
        wingview.Tick(cam, ref panView, ref tiltView, viewDistAdjust, lookAtTargetLerp);
    }

    public HudLineHandle Acquire(string owner, string channel, string key) => store.Acquire(owner, channel, key);
    public void Notice(string channel, HudTone tone, string text, string detail = null)
    {
        // The short cue strip cannot page long messages or show their second line.
        if (!options.ShowTicker || (string.IsNullOrEmpty(detail) && (text?.Length ?? 0) <= CueFit.SmallChars))
        {
            if (channel == "sys" && CueFeed.TakeNotice(text, tone)) return;
            if (channel == "task" && CueFeed.TakeTask(text)) return;
        }

        if (alerts != null && alerts.Shown && tone == HudTone.Warning && (channel == "missile" || channel == "rwr")) return;
        store.Notice(channel, tone, text, detail);
    }

    public bool TryGetScreenBox(out float left, out float top, out float right, out float bottom)
    {
        left = top = right = bottom = 0f;
        return panel != null && panel.TryGetScreenBox(out left, out top, out right, out bottom);
    }

    public bool TryGetLaneBox(float laneTop, out float left, out float top, out float right, out float bottom)
    {
        left = top = right = bottom = 0f;
        return panel != null && panel.TryGetLaneBox(laneTop, out left, out top, out right, out bottom);
    }

    public bool ShowsWing => panel != null && panel.ShowsWing;
    public bool ShowsNotices => panel != null && panel.ShowsNotices;

    private static readonly string[] ReadSites =
    {
        "Hud.Read.Missiles", "Hud.Read.Shots", "Hud.Read.Systems", "Hud.Read.Threats", "Hud.Read.Countermeasures", "Hud.Read.Fuel", "Hud.Read.Damage",
        "Hud.Read.SystemsFeed", "Hud.Read.Stores", "Hud.Read.CombatFeeds", "Hud.Read.Cargo",
    };

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (ForeignMods.HudYielded || UnitControlState.ShouldSuppressWingviewAndRadial)
        {
            if (!hudYielded)
            {
                hudYielded = true;
                StandDownHud();
                wingview.Reset();
            }
            return;
        }
        hudYielded = false;
        try { boot.Frame(options); }
        catch (Exception e)
        {
            // A broken start-up must never leave the HUD dark.
            boot.Reset();
            PatchGuard.Report("Hud.Boot", e);
        }
        try { Tick(); }
        catch (Exception e)
        {
            flightNumberHider.Tick(false, null);
            cluster?.Hide();
            PatchGuard.Report("Hud.Tick", e);
        }
        bool showLabels = !arcsExternal || (cluster != null && cluster.FlightVisible);
        nativeLabels.Tick(options.Enabled && showLabels && CockpitOverlayGate.Open(), cockpit: !arcsExternal);

        try { alerts?.Frame(alertAircraft, this, Time.unscaledTime); }
        catch (Exception e) { alerts?.Hide(); PatchGuard.Report("Hud.Alerts.Frame", e); }
        if (!HudLayer.Enabled && LateView(out HudView late)) PaintWorld(late);

        try { tape?.Frame(); }
        catch (Exception e) { tape?.Hide(); PatchGuard.Report("Hud.Tape.Frame", e); }

        try { arcs?.Frame(ArcsWanted(out Aircraft arcsAircraft), arcsAircraft); }
        catch (Exception e) { arcs?.Fail(); PatchGuard.Report("Hud.Arcs.Frame", e); }

        bool aoaWant = AoaWanted(out Aircraft aoaTarget);
        aoaAircraft = aoaWant ? aoaTarget : null;
        try
        {
            if (aoaWant) aoa ??= new AoaHud();
            aoa?.Frame(aoaWant, aoaTarget, options.Declutter, Time.unscaledTime);
        }
        catch (Exception e) { aoa?.Fail(); PatchGuard.Report("Hud.Aoa.Frame", e); }

        panel?.TickNatives();
        PhysicalHudEdges.Tick(options.Enabled && options.Corners, options.ArBeacons, options.ArMissiles, booting: !boot.SymbologyUp);

        float swayX = 0f, swayY = 0f;
        if (panel != null && !DynamicMap.mapMaximized)
        {
            visorSway.Tick(Time.unscaledDeltaTime, options.Sway && options.Enabled && CockpitOverlayGate.NotSuppressed());
            swayX = visorSway.X;
            swayY = visorSway.Y;
            // Default sways the whole board; elsewhere the strip, card and left stack hang under static vanilla plates, so only the AoA readout sways.
            panel.ApplySway(HudLooks.Default ? swayX : 0f, HudLooks.Default ? swayY : 0f);
            panel.ApplyLook(boot.Look());
        }

        aoa?.ApplyFx(1f, swayX, swayY);

        LeftHudStack.ShiftX = HudLooks.Default ? swayX : 0f;
        LeftHudStack.ShiftY = HudLooks.Default ? swayY : 0f;
        LeftHudStack.TearLeft = false;
        LeftHudStack.BootAlpha = 1f;
    }

    private bool ArcsWanted(out Aircraft aircraft)
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        aircraft = combat != null ? combat.aircraft : null;
        if (aircraft == null || aircraft != bootAircraft || aircraft.disabled || aircraft.HasEjected() ||
            arcsExternal || NativeTakeover.Stale(Time.unscaledTime, arcsAt) || !boot.SymbologyUp) return false;
        if (!(settings != null ? settings.Arcs.Value : options.Arcs)) return false;

        return CockpitOverlayGate.Open();
    }

    private bool AoaWanted(out Aircraft aircraft)
    {
        aircraft = null;
        if (!AircraftCapabilityState.Aoa.Fitted) return false;
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        aircraft = combat != null ? combat.aircraft : null;
        if (aircraft == null || aircraft != bootAircraft || aircraft.disabled || aircraft.HasEjected() || arcsExternal || !boot.SymbologyUp) return false;
        return CockpitOverlayGate.Open();
    }

    // After a landing: one line with the touchdown speed and what the flight earned.
    private void TickSortie(Aircraft aircraft, float now)
    {
        try
        {
            if (aircraft == null || aircraft.disabled || aircraft.HasEjected() ||
                !GameManager.GetLocalPlayer(out Player player) || aircraft.Player != player) return;
            if (!sortie.Landed(now, aircraft.radarAlt, aircraft.speed, CueScorePatch.Kills, player.PlayerScore, player.Allocation, out Sortie flown)) return;
            string funds = (flown.Funds < 0f ? "-" : "+") + UnitConverter.ValueReading(Mathf.Abs(flown.Funds));
            Notice("sortie", HudTone.Ready, SortieLog.Title(flown, frame.Units), SortieLog.Detail(flown, funds));
        }
        catch (Exception e) { PatchGuard.Report("Hud.Sortie", e); }
    }

    private void TakeOptions()
    {
        settings?.Snapshot(ref options);
        options.Declutter = TacBoardState.Declutter;
        options.Sanitize();
        HudLooks.Apply();
        if (panel != null) panel.Options = options;
        BoscaliSummer.Core.Effects.Fx.VisorSound.Level = options.VisorSound;
        HudSprites.Backdrop = ScopeLayout.CloudAlpha * options.Shade;
        VanillaHudStyle.SetEdge(options.TextEdge);
    }

    private void Tick()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;

        if (cam == null || cam.currentState != cam.orbitState) wingview.Reset();

        bool viewingOwnExternally = ExternalHudEnabler.IsOwnAircraftExternalView(out Aircraft ownAircraft);
        Aircraft missileOwner = null;
        bool viewingMissile = !viewingOwnExternally && MissileCam.IsOwnMissileView(out missileOwner, out _);
        bool inMissilePov = missileView.Active;
        externalHud.Tick(!inMissilePov && (viewingOwnExternally || viewingMissile));

        bool canShow = !inMissilePov && ExternalHudEnabler.CanShowExternalHud(viewingOwnExternally || viewingMissile);
        if (!canShow) ThirdPersonHudCenter.RestoreExternalLegacy();
        bool thirdPerson = canShow && viewingOwnExternally;
        bool missileCam = canShow && viewingMissile;
        bool external = viewingOwnExternally || viewingMissile || inMissilePov;
        if (arcsExternal != external)
        {
            // Return the native gauge groups before the other view snapshots them.
            if (external)
            {
                arcs?.Down();
                aoa?.Down();
                aoaAircraft = null;
            }
            arcsExternal = external;
            nextRead = 0f;
        }
        if (!thirdPerson) flightNumberHider.Tick(missileCam, missileOwner);

        CombatHUD nativeHud = SceneSingleton<CombatHUD>.i;
        bool hudUp = nativeHud != null && nativeHud.iconLayer != null && nativeHud.iconLayer.gameObject.activeInHierarchy;
        missileFeed.Tick(missileTracker.Missiles, (settings?.PageMissileCam.Value ?? options.PageMissileCam) && options.Declutter != BoardDeclutter.Minimal && hudUp && !viewingMissile && !inMissilePov, Time.unscaledTime);
        if (!thirdPerson)
        {
            if (missileFeed.Texture == null && !(cluster != null && cluster.TargetCardShown)) cluster?.Hide();
            else if (cluster != null && cluster.FlightShown) nextRead = 0f;
        }

        if (panel == null) panel = new StatusPanel { Notice = Notice, Feed = store };
        bool panelReady = panel.Ensure();
        if (cluster == null) cluster = new ThirdPersonHudCluster();
        bool clusterReady = cluster.Ensure();

        bool suppressedNow = !CockpitOverlayGate.NotSuppressed() || !hudUp || !panelReady;
        if (panelSuppressed != suppressedNow)
        {
            if (suppressedNow) panel.Hide();
            panelSuppressed = suppressedNow;
            nextRead = 0f;
        }
        if (nativeHud != null && nativeHud.aircraft != bootAircraft) nextRead = 0f;
        // A missing canvas should not force the entire data read to run at render frequency.
        if (thirdPerson && clusterReady && !cluster.FlightShown) nextRead = 0f;

        // A launch, a defeated missile or a new lock reads at once instead of waiting up to 100 ms for the next beat.
        if (threats.Version != threatsSeen) { threatsSeen = threats.Version; nextRead = 0f; }

        float clock = Time.unscaledTime;
        if (clock < nextRead)
        {
            if (!suppressedNow) panel.Animate(clock);
            if (thirdPerson && ownAircraft != null)
            {
                flightNumberHider.Tick(clusterReady && cluster.FlightVisible, ownAircraft);
                if (!HudLooks.Default || !clusterReady || !cluster.FlightShown) return;
                // Default's bank pointer and slip ball track every frame; the digits stay on the 10 Hz read.
                Transform t = ownAircraft.transform;
                Vector3 lv = ownAircraft.rb != null ? t.InverseTransformDirection(ownAircraft.rb.linearVelocity) : Vector3.zero;
                cluster.Steer(Attitude.Bank(t.right.y, t.up.y), Attitude.Slip(lv.x, lv.z));
            }
            return;
        }
        nextRead = clock + .1f;
        TakeOptions();

        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        Aircraft hudAircraft = combat != null ? combat.aircraft : null;
        float now = Time.unscaledTime;
        if (hudAircraft != bootAircraft)
        {
            bootAircraft = hudAircraft;
            ShotFeed.Ledger.Clear();
            shotBook.Clear();
            sortie.Reset();
        }
        if (options.Enabled) TickSortie(hudAircraft, now);
        visorG = hudAircraft != null ? AircraftReadout.LoadFactor(hudAircraft) : 1f;
        visorGLimit = hudAircraft != null ? AircraftReadout.GLimit(hudAircraft) : 9f;
        frame.Now = now;
        frame.Units = AvUnitsOf((int)PlayerSettings.unitSystem);
        frame.BootAge = hudAircraft != null ? boot.LampAge() : -1f;
        frame.HasTicker = store.Ticker(out frame.Ticker);
        frame.Systems = default;
        frame.Threat = ThreatPicture.Clear;
        frame.ContactCount = 0;
        frame.CmCount = 0;
        frame.Fuel = default;
        frame.Arms = ArmsState.None;
        frame.Damage = default;

        bool boardOn = options.Enabled;
        bool scopesOn = boardOn && options.ScopeMode != BoardScopeMode.Off;
        bool needAlerts = !inMissilePov && options.CentreAlerts && hudAircraft != null && !hudAircraft.disabled;
        bool needAr = !inMissilePov && (options.ArMissiles || options.ArBeacons || options.HudFx) && hudAircraft != null && !hudAircraft.disabled;
        bool needBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !thirdPerson && !missileCam;
        bool needMissiles = boardOn || needAlerts || (options.ArMissiles && needAr) || needBrow || (settings?.PageMissileCam.Value ?? options.PageMissileCam) || inMissilePov || missileTracker.Missiles.Count > 0;
        bool needThreats = boardOn || needAlerts || needAr || needBrow || options.HudFx;
        bool needFuel = boardOn || needAlerts || (options.ArBeacons && needAr) || options.HudFx || options.Arcs || (thirdPerson && ownAircraft != null);
        bool needDamage = boardOn || needAlerts || options.HudFx;
        bool needRoute = boardOn || options.Corners;

        for (int step = 0; step < ReadSites.Length; step++)
        {
            try
            {
                switch (step)
                {
                    case 0:
                        if (needMissiles) missileTracker.Read(hudAircraft, missileTracks);
                        break;
                    case 1:
                        if (scopesOn)
                        {
                            shotBook.Track(now);
                            ShotFeed.Ledger.Expire(now, missileFlying ??= missileTracker.IsLive);
                        }
                        if (inMissilePov || missileTracker.Missiles.Count > 0) missileView.Tick(missileTracker.Missiles);
                        break;
                    case 2: if (boardOn) frame.Systems = ReadSystems(combat); break;
                    case 3: if (needThreats) frame.Threat = threats.Read(hudAircraft, frame); break;
                    case 4: if (boardOn) countermeasures.Read(hudAircraft, frame); break;
                    case 5: if (needFuel) fuelWatch.Read(hudAircraft, frame); break;
                    case 6: if (needDamage) damageWatch.Read(hudAircraft, frame); break;
                    case 7: if (boardOn) systemsFeed.Update(hudAircraft, frame); break;
                    case 8: if (boardOn) storesFeed.Update(hudAircraft, frame, combat); break;
                    case 10: if (needRoute) cargoFeed.Update(hudAircraft); break;
                    default:
                        if (boardOn || needBrow) threatFeed.Update(hudAircraft, frame);
                        if (scopesOn)
                        {
                            shotFeed.Update(hudAircraft);
                            objectiveFeed.Update(hudAircraft);
                            strikeFeed.Update(hudAircraft);
                        }
                        break;
                }
            }
            catch (Exception e) { PatchGuard.Report(ReadSites[step], e); }
        }

        panel.FeedTop = cluster.FeedTop;
        try
        {
            if (!suppressedNow) panel.Present(frame);
        }
        catch (Exception e) { PatchGuard.Report("Hud.Present", e); }
        cluster.Board = panel.KeepClearBox;

        try
        {
            bool showAlerts = !inMissilePov && options.CentreAlerts && hudAircraft != null && !hudAircraft.disabled && boot.SymbologyUp && CockpitOverlayGate.NotSuppressed();
            alerts ??= new CombatAlerts();
            alerts.Read(showAlerts && alerts.Ensure(), hudAircraft, frame, threats, now);
            alertAircraft = showAlerts ? hudAircraft : null;
        }
        catch (Exception e) { PatchGuard.Report("Hud.Alerts", e); }

        try
        {
            bool anyAr = options.ArMissiles || options.ArBeacons || options.HudFx;
            bool showAr = !inMissilePov && anyAr && hudAircraft != null && !hudAircraft.disabled && boot.SymbologyUp && CockpitOverlayGate.NotSuppressed();
            ar ??= new ArLayer();
            ar.Read(showAr && ar.Ensure(), options, hudAircraft, frame, fuelWatch.Field, now);
        }
        catch (Exception e) { PatchGuard.Report("Hud.Ar", e); }

        try
        {
            bool showBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !thirdPerson && !missileCam && boot.SymbologyUp && CockpitOverlayGate.NotSuppressed();
            tape ??= new TapeHud();
            tape.Read(showBrow && tape.Ensure(), hudAircraft);
            TopCentre.Lift = thirdPerson || missileCam ? TopCentre.ExternalLift : 0f;
        }
        catch (Exception e) { PatchGuard.Report("Hud.Brow", e); }

        try
        {
            arcs ??= new ArcsHud();
            arcs.Read(hudAircraft, frame);
            arcsAt = now;
        }
        catch (Exception e) { PatchGuard.Report("Hud.Arcs", e); }

        if (!clusterReady)
        {
            if (thirdPerson) flightNumberHider.Tick(false, null);
            return;
        }
        Texture cameraTexture = null;
        string cameraCode = null;
        float range = float.NaN, closure = float.NaN, aspect = float.NaN;
        Aircraft camOwner = viewingOwnExternally ? ownAircraft : hudAircraft;
        if ((settings?.TargetCam.Value ?? true) && camOwner != null && camOwner.targetCam != null &&
            NativeCamera.ReadMode(camOwner.targetCam) != TargetCam.CamMode.landingMode &&
            NativeCamera.TryGet(camOwner, out Camera camera, out string mode) &&
            camera.targetTexture != null && camera.targetTexture.IsCreated())
        {
            bool seenOne = targetReadout.Read(camOwner, out Unit seen, out range, out closure) && seen != null;

            if (!inMissilePov && (viewingOwnExternally || (seenOne && !viewingMissile && CockpitOverlayGate.Open())))
            {
                cameraTexture = camera.targetTexture;
                cameraCode = seenOne ? targetReadout.NameOf(seen) : mode;
                if (seenOne) aspect = TargetReadout.Aspect(camOwner, seen);
            }
        }

        if (hudAircraft != null) TargetCamLook.SetOverlay(hudAircraft.targetCam, cameraTexture == null || !viewingOwnExternally);

        missileFeed.Guidance(out float feedRange, out float feedClosure, out float feedTti);
        cluster.SetMissileFeed(missileFeed.Texture, missileFeed.Name, feedRange, missileFeed.Lost, feedClosure, feedTti);
        cluster.CardAspectDeg = aspect;
        if (thirdPerson && ownAircraft != null)
        {
            Rigidbody rb = ownAircraft.rb;
            float speed = ownAircraft.speed;
            Transform t = ownAircraft.transform;
            Vector3 velocity = rb != null ? rb.linearVelocity : Vector3.zero;
            float altitude = t.position.GlobalY();
            float heading = t.eulerAngles.y;
            float soundSpeed = LevelInfo.GetSpeedOfSound(altitude);
            float mach = soundSpeed > 0.01f ? speed / soundSpeed : 0f;
            bool sameAircraft = ownAircraft == hudAircraft;
            float fuel = sameAircraft && frame.Fuel.Valid ? frame.Fuel.Level : AircraftReadout.Fuel(ownAircraft);
            ControlInputs inputs = ownAircraft.GetInputs();
            float throttle = inputs != null ? Mathf.Clamp01(inputs.throttle) : 0f;
            Vector3 localVelocity = t.InverseTransformDirection(velocity);

            cluster.Present(true, frame.Units,
                new ThirdPersonHudCluster.Flight
                {
                    SpeedMps = speed, AltitudeM = altitude, RadarAltM = ownAircraft.radarAlt, ClimbMps = velocity.y,
                    HeadingDeg = heading, Mach = mach, G = sameAircraft ? visorG : AircraftReadout.LoadFactor(ownAircraft),
                    GLimit = sameAircraft ? visorGLimit : AircraftReadout.GLimit(ownAircraft), Fuel = fuel, Throttle = throttle,
                    BankDeg = Attitude.Bank(t.right.y, t.up.y), SlipDeg = Attitude.Slip(localVelocity.x, localVelocity.z),
                    AoaDeg = AircraftReadout.AngleOfAttack(ownAircraft),
                    FuelBingo = frame.Fuel.Bingo, FuelJoker = frame.Fuel.Joker,
                    GearDown = ownAircraft.gearState == LandingGear.GearState.LockedExtended,
                },
                cameraTexture, cameraCode, range, closure, ThirdPersonHudLayout.TextScale(PlayerSettings.hudTextSize));
            flightNumberHider.Tick(cluster.FlightVisible, ownAircraft);
        }
        else if (!suppressedNow || cameraTexture != null || cluster.TargetCardShown || cluster.FlightShown)
        {
            cluster.Present(false, frame.Units, default, cameraTexture, cameraCode, range, closure, ThirdPersonHudLayout.TextScale(PlayerSettings.hudTextSize));
        }
    }

    private static SystemStates ReadSystems(CombatHUD hud)
    {
        var s = new SystemStates();
        Aircraft a = hud != null ? hud.aircraft : null;
        if (a == null) return s;
        switch (a.gearState)
        {
            case LandingGear.GearState.LockedExtended: s.Gear = GearLamp.Down; break;
            case LandingGear.GearState.LockedRetracted: s.Gear = GearLamp.Up; break;
            case LandingGear.GearState.Extending:
            case LandingGear.GearState.Retracting: s.Gear = GearLamp.Moving; break;
        }
        var filter = a.GetControlsFilter();
        if (filter != null && filter.HasFlightAssist()) s.FlightAssist = a.flightAssist;
        if (filter != null && filter.HasAutoHover()) s.AutoHover = a.IsAutoHoverEnabled();
        if (a.radar != null) s.RadarEmitting = a.radar.activated;
        LaserDesignator laser = a.GetLaserDesignator();
        if (laser != null) s.Laser = laser.LasedTargetCount() > 0;
        if (GameAccess.TryGetNightVisionState(out bool nvg, out _)) { s.NightVision = nvg; s.NvgLegend = NightVisionLink.Legend; }
        return s;
    }

    private static AvUnits AvUnitsOf(int unitSystem) =>
        unitSystem == (int)AvUnits.Imperial ? AvUnits.Imperial : AvUnits.Metric;

    private void OnOwnLaunch(Missile missile)
    {
        WeaponInfo info = missile != null ? missile.GetWeaponInfo() : null;
        if (info == null || !ShotRules.IsDelivery(Mathf.Max(info.blastDamage, missile.GetYield()), info.jammer)) return;
        float now = Time.unscaledTime;
        ShotFeed.Ledger.Launch(missile.GetInstanceID(), info.bomb, ShotBook.Short(info), now);
        shotBook.Launched(missile, info, now);
    }
    internal bool MissileViewActive => missileView.Active;
    internal int MissileViewCount => missileTracker.Missiles.Count;
    internal bool MissileViewCanEnter => missileTracker.Missiles.Count > 0 && !missileView.Active;

    internal string MissileViewStatus
    {
        get
        {
            var missiles = missileTracker.Missiles;
            if (missiles.Count == 0 || bootAircraft == null) return string.Empty;
            float closest = float.MaxValue;
            Vector3 own = bootAircraft.transform.position;
            for (int i = 0; i < missiles.Count; i++)
            {
                if (missiles[i] == null) continue;
                float d = Vector3.Distance(own, missiles[i].transform.position);
                if (d < closest) closest = d;
            }
            if (closest == float.MaxValue) return string.Empty;
            return MissileTracks.Status(missiles.Count, closest, AvUnitsOf((int)PlayerSettings.unitSystem));
        }
    }

    internal string MissileViewCurrentLabel
    {
        get
        {
            if (!missileView.Active || missileView.Current == null) return string.Empty;
            var missiles = missileTracker.Missiles;
            int at = missileView.Index + 1;
            return "MSL " + at + "/" + missiles.Count;
        }
    }

    internal void JoinGameBoot(NuclearOption.PhysicalHUD.PhysicalLoadingScreen screen) => boot.Join(screen, options);

    internal void NextMissileView() => missileView.Next(missileTracker.Missiles);
    internal void PrevMissileView() => missileView.Prev(missileTracker.Missiles);
    internal void ExitMissileView() => missileView.Exit();

    internal CameraViewKind CameraView => cameraViews.Active;

    internal void ToggleCameraView(CameraViewKind kind)
    {
        missileView.Exit();
        cameraViews.Toggle(kind);
    }

    public void ResetForScene()
    {
        missileView.Exit();
        cameraViews.Reset();
        missileFeed.Release();
        missileTracker.Release();
        missileTracks.Clear();
        store.Reset();
        visorSway.Reset();
        panel?.Destroy();
        panel = null;
        cluster?.Destroy();
        cluster = null;
        alerts?.Destroy();
        alerts = null;
        ar?.Destroy();
        ar = null;
        alertAircraft = null;
        tape?.Destroy();
        tape = null;
        arcs?.Destroy();
        arcs = null;
        aoa?.Destroy();
        aoa = null;
        aoaAircraft = null;
        TopCentre.Lift = 0f;
        nextRead = 0;
        targetReadout.Release();
        bootAircraft = null;
        boot.Reset();
        MarkerInk.Watch(null);
        threats.Release();
        countermeasures.Release();
        fuelWatch.Release();
        damageWatch.Release();
        ShotFeed.Ledger.Clear();
        shotBook.Clear();
        threatFeed?.Clear();
        shotFeed?.Clear();
        storesFeed.Clear();
        cargoFeed.Clear();
        externalHud.Release();
        ThirdPersonHudCenter.RestoreExternalLegacy();
        wingview.Reset();
        flightNumberHider.Dispose();
        nativeLabels.Release();
        hudYielded = false;
        panelSuppressed = false;
        arcsAt = float.NegativeInfinity;
    }

    private void StandDownHud()
    {
        boot.Release();
        PhysicalHudEdges.Restore();
        nativeLabels.Release();
        nextRead = 0f;
        missileFeed.Release();
        panel?.Hide();
        cluster?.Hide();
        alerts?.Hide();
        ar?.Hide();
        alertAircraft = null;
        tape?.Hide();
        tape?.ApplyGlitch(0f);
        panel?.ApplyLook(BoardLook.Rest);
        LeftHudStack.BootAlpha = 1f;
        tape?.ApplyFx(1f);
        arcs?.ApplyFx(1f, 0f, 0f);
        arcs?.Down();
        aoa?.ApplyFx(1f, 0f, 0f);
        aoa?.Down();
        aoaAircraft = null;
        TopCentre.Lift = 0f;
        externalHud.Release();
        ThirdPersonHudCenter.RestoreExternalLegacy();
        flightNumberHider.Tick(false, null);
        LeftHudStack.ShiftX = LeftHudStack.ShiftY = 0f;
        LeftHudStack.TearLeft = false;
    }
    private void OnDisable()
    {
        hudYielded = false;
        ScopeBus.Unregister(systemsProvider);
        ScopeBus.Unregister(storesProvider);
        ScopeBus.Unregister(cargoProvider);
        ScopeBus.Unregister(threatProvider);
        ScopeBus.Unregister(shotProvider);
        ScopeBus.Unregister(objectiveProvider);
        ScopeBus.Unregister(strikeProvider);
        systemsFeed.Clear();
        storesFeed.Clear();
        cargoFeed.Clear();
        threatFeed.Clear();
        shotFeed.Clear();
        objectiveFeed.Clear();
        strikeFeed.Clear();
        missileTracker.Launched -= OnOwnLaunch;
        missileTracker.Release();
        missileView.Exit();
        cameraViews.Reset();
        StandDownHud();
        wingview.Reset();
        ThirdPersonHudCenter.Uninstall();
        HudLayer.Paint -= OnLayerPaint;
        MarkerInk.Watch(null);
        threats.Release();
        countermeasures.Release();
        fuelWatch.Release();
        damageWatch.Release();
    }
    private void OnDestroy()
    {
        PhysicalHudEdges.Restore();
        ResetForScene();
        ThirdPersonHudCenter.Uninstall();
        HudLayer.Paint -= OnLayerPaint;
        settings = null;
    }
}
