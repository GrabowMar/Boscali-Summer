using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using BoscaliSummer.Features.Cockpit;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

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

    private readonly VisorFx fx = new VisorFx();
    private float visorG = 1f, visorGLimit = 9f;
    private bool glitchHeard, warnFlashHeard;
    private float nextEmpSound, empSoundSince;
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
    private ThreatScopeFeed threatFeed;
    private ShotScopeFeed shotFeed;
    private ScopeProvider<ThreatScope> threatProvider;
    private ScopeProvider<ShotScope> shotProvider;
    private readonly MissileView missileView = new MissileView();
    private readonly MissileFeedCamera missileFeed = new MissileFeedCamera();
    private readonly List<MissileTrack> missileTracks = new List<MissileTrack>(MissileTracks.MaxShown);

    private Aircraft bootAircraft;
    private float bootStart;
    private StatusPanel panel;
    private ThirdPersonHudCluster cluster;

    private CombatAlerts alerts;
    private ArLayer ar;
    private Aircraft alertAircraft;

    private TapeHud tape;

    private ArcsHud arcs;
    private float arcsAt = float.NegativeInfinity;
    private bool arcsExternal;

    private VisorRim rim;
    private readonly VisorBootHud boot = new VisorBootHud();
    private Aircraft bootedFor, identityFor;
    private bool everBooted, bootApplied, bootWarning;
    private string identityAirframe = "";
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
        missileTracker.Launched += OnOwnLaunch;

        ThirdPersonHudCenter.Install(RepairAircraft, () => OwnExternalView(out _));
        HudLayer.Paint += OnLayerPaint;
    }

    private Aircraft RepairAircraft()
    {
        if (!isActiveAndEnabled || ForeignMods.HudYielded) return null;
        if (OwnExternalView(out Aircraft outside)) return ExternalHudEnabler.CanShowExternalHud(true) ? outside : null;
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        return cams != null && hud != null && cams.currentState == cams.cockpitState ? hud.aircraft : null;
    }

    private void OnLayerPaint(HudView view)
    {
        if (!isActiveAndEnabled || Application.isBatchMode || ForeignMods.HudYielded) return;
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

    public bool ShowsWing => panel != null && panel.ShowsWing;

    private static readonly string[] ReadSites =
    {
        "Hud.Read.Missiles", "Hud.Read.Shots", "Hud.Read.Systems", "Hud.Read.Threats", "Hud.Read.Countermeasures", "Hud.Read.Fuel", "Hud.Read.Damage",
        "Hud.Read.SystemsFeed", "Hud.Read.Stores", "Hud.Read.CombatFeeds", "Hud.Read.Cargo",
    };

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (ForeignMods.HudYielded)
        {
            if (!hudYielded) { hudYielded = true; StandDownHud(); }
            return;
        }
        hudYielded = false;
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

        try { StepBoot(); }
        catch (Exception e) { boot.Abort(); ReleaseBoot(); PatchGuard.Report("Hud.Boot", e); }
        try { tape?.Frame(); }
        catch (Exception e) { tape?.Hide(); PatchGuard.Report("Hud.Tape.Frame", e); }
        try { rim?.Frame(); }
        catch (Exception e) { rim?.Hide(); PatchGuard.Report("Hud.Rim.Frame", e); }

        try { arcs?.Frame(ArcsWanted(out Aircraft arcsAircraft), arcsAircraft); }
        catch (Exception e) { arcs?.Fail(); PatchGuard.Report("Hud.Arcs.Frame", e); }

        panel?.TickNatives();

        try { StepVisor(); }
        catch (Exception e) { fx.Reset(); PatchGuard.Report("Hud.Visor", e); }
        float swayX = 0f, swayY = 0f;
        if (panel != null && !DynamicMap.mapMaximized)
        {
            visorSway.Tick(Time.unscaledDeltaTime, options.Sway && options.Enabled && CockpitOverlayGate.NotSuppressed());
            swayX = visorSway.X + fx.ShiftX + (ar != null ? ar.Jitter(Time.unscaledTime) : 0f);
            swayY = visorSway.Y + fx.ShiftY;
            panel.ApplySway(swayX, swayY, fx.TearBoard, fx.TearLeft);
        }

        LeftHudStack.ShiftX = swayX + fx.TearLeft;
        LeftHudStack.ShiftY = swayY;
        LeftHudStack.TearLeft = fx.TearLeft != 0;
    }

    private void StepVisor()
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        Aircraft aircraft = combat != null ? combat.aircraft : null;
        bool allowed = (settings != null ? settings.Reactive.Value : options.Reactive) && aircraft != null && !aircraft.disabled && !arcsExternal &&
            CockpitOverlayGate.Open();
        fx.Step(new VisorFxInput
        {
            Dt = Time.unscaledDeltaTime, Allowed = allowed, G = visorG, GLimit = visorGLimit,
            HitSerial = VisorEvents.HitSerial, HitWeight = VisorEvents.HitWeight,
            Emp = Time.time < VisorEvents.EmpUntil,
            WarnUp = alerts != null && alerts.WarningUp,
            OnlineBeat = boot.TakeOnlineBeat(),
            Degrade = VisorDamage.Level(frame.Damage),
            Jam = aircraft != null && combat != null ? Mathf.Clamp01(combat.jamAccumulation) : 0f,
            Fallout = NuclearAftermath.LocalFallout,
            ShaderOn = VisorGlitch.Ready,
            ReducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes(),
        });
        HearVisor();
        DriveGlitch();
        if (fx.ResyncDue && aircraft != null && !boot.Active && BootAllowed(aircraft, arcsExternal)) StartBoot(aircraft, BootMode.Resync);

        bool booting = boot.Active;
        float a = fx.Alpha;
        tape?.ApplyFx(a);
        rim?.ApplyFx(a * (booting ? 1f : fx.BreathRim), fx.Flash, fx.FlashTone);
        arcs?.ApplyFx(a, fx.ShiftX, fx.ShiftY);
        var look = BoardLook.Rest;
        look.All = a;
        if (booting)
        {
            look.Stores = boot.Alpha(BootGroup.Board);
            look.Shell = boot.Alpha(BootGroup.BoardShell);
            look.Page = boot.Alpha(BootGroup.BoardPage);
            look.Wing = boot.Alpha(BootGroup.BoardWing);
            look.Log = boot.Alpha(BootGroup.Left);
            look.Cue = boot.Alpha(BootGroup.LeftCue);
            look.Comms = boot.Alpha(BootGroup.LeftComms);
        }
        panel?.ApplyLook(look);
        LeftHudStack.BootAlpha = look.Comms * a;
    }



    private void DriveGlitch()
    {
        alerts?.SetJam(fx.JamUp);
        if (!VisorGlitch.Ready) { tape?.ApplyGlitch(0f); return; }

        VisorGlitch.Attach(panel?.Root);
        VisorGlitch.Attach(tape?.Root);
        VisorGlitch.Attach(rim?.Root);
        VisorGlitch.Attach(arcs?.Root);
        VisorGlitch.Attach(ar?.Root);
        VisorGlitch.Attach(cluster?.Root);
        VisorGlitch.Scan(Time.unscaledTime);
        VisorGlitch.SetCalm(panel?.PageRect);
        VisorGlitch.Drive(fx);
        VisorGlitch.ShowStatic(fx.Glitching && fx.BarStrength > 0.02f);
        tape?.ApplyGlitch(fx.JamJitterDeg);
    }

    private void HearVisor()
    {
        BoscaliSummer.Core.Effects.Fx.VisorSound.Banner = alerts != null && alerts.WarningUp;
        bool glitching = fx.GlitchRunning || fx.BurstRunning;
        if (glitching && !glitchHeard) BoscaliSummer.Core.Effects.Fx.VisorSound.Play(BoscaliSummer.Core.Effects.Fx.VisorClip.Glitch);
        glitchHeard = glitching;
        bool warnFlash = fx.Flash > 0f && fx.FlashTone == FlashKind.Warning;
        if (warnFlash && !warnFlashHeard) BoscaliSummer.Core.Effects.Fx.VisorSound.Play(BoscaliSummer.Core.Effects.Fx.VisorClip.Warn);
        warnFlashHeard = warnFlash;
        float now = Time.unscaledTime;
        if (!fx.EmpRunning) nextEmpSound = 0f;
        else if (now >= nextEmpSound)
        {
            if (nextEmpSound == 0f) empSoundSince = now;
            BoscaliSummer.Core.Effects.Fx.VisorSound.Play(BoscaliSummer.Core.Effects.Fx.VisorClip.Emp);
            nextEmpSound = now + (now - empSoundSince < VisorFx.EmpOnsetS ? 0.3f : 0.9f);
        }
    }

    private bool ArcsWanted(out Aircraft aircraft)
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        aircraft = combat != null ? combat.aircraft : null;
        if (aircraft == null || aircraft != bootAircraft || aircraft.disabled || aircraft.HasEjected() ||
            arcsExternal || NativeTakeover.Stale(Time.unscaledTime, arcsAt)) return false;
        if (!(settings != null ? settings.Arcs.Value : options.Arcs)) return false;

        return CockpitOverlayGate.Open();
    }

    private bool BootAllowed(Aircraft aircraft, bool external) =>
        (settings != null ? settings.Boot.Value : options.Boot) && aircraft != null && !aircraft.disabled && !external &&
        CockpitOverlayGate.Open();

    private void StepBoot()
    {
        if (!boot.Active) { if (bootApplied) ReleaseBoot(); return; }
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        Aircraft aircraft = combat != null ? combat.aircraft : null;
        bool warning = bootWarning || (alerts != null && alerts.WarningUp);
        bool allowed = BootAllowed(aircraft, arcsExternal) && aircraft == bootedFor;
        if (!boot.Step(Time.unscaledTime, allowed, warning))
        {
            ReleaseBoot();
            return;
        }
        if (tape != null) tape.Boot = boot.Progress(BootGroup.Brow);
        if (rim != null) rim.Boot = boot.Progress(BootGroup.Rim);
        if (arcs != null) arcs.Boot = boot.Progress(BootGroup.Arcs);
        bootApplied = true;
    }

    private void ReleaseBoot()
    {
        if (tape != null) tape.Boot = 1f;
        if (rim != null) rim.Boot = 1f;
        if (arcs != null) arcs.Boot = 1f;
        bootApplied = false;
    }

    private void StartBoot(Aircraft aircraft, BootMode mode)
    {
        var inputs = new BootInputs
        {
            Hmd = aircraft != null,
            HasNet = GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer,
            Online = GameManager.gameState == GameState.Multiplayer,
            HasRadar = frame.Systems.RadarEmitting.HasValue, RadarOn = frame.Systems.RadarEmitting == true,
            HasFuel = frame.Fuel.Valid, Fuel = frame.Fuel.Level, Bingo = frame.Fuel.Bingo,
            Field = frame.Fuel.Field, FieldM = frame.Fuel.FieldM, Metric = frame.Units == AvUnits.Metric,
            Cm = frame.Cm, CmCount = frame.CmCount,
        };
        if (ScopeBus.TryRead(out StoresScope stores)) { inputs.Stations = stores.StationCount; inputs.HasSafety = stores.Selected >= 0; inputs.Safe = stores.Safe; }
        RefreshIdentity(aircraft, true);
        boot.Begin(mode, Time.unscaledTime, inputs, null);
        bootedFor = aircraft;
        everBooted = true;
    }

    private void RefreshIdentity(Aircraft aircraft, bool force)
    {
        if (!force && aircraft == identityFor) return;
        identityFor = aircraft;
        identityAirframe = VisorIdentity.Airframe(aircraft);
    }

    private void TakeOptions()
    {
        settings?.Snapshot(ref options);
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
        bool thirdPerson = canShow && viewingOwnExternally;
        bool missileCam = canShow && viewingMissile;
        bool external = viewingOwnExternally || viewingMissile || inMissilePov;
        if (arcsExternal != external)
        {
            // Return the native gauge groups before the other view snapshots them.
            if (external) arcs?.Down();
            arcsExternal = external;
            nextRead = 0f;
        }
        if (!thirdPerson) flightNumberHider.Tick(missileCam, missileOwner);

        CombatHUD nativeHud = SceneSingleton<CombatHUD>.i;
        bool hudUp = nativeHud != null && nativeHud.iconLayer != null && nativeHud.iconLayer.gameObject.activeInHierarchy;
        missileFeed.Tick(missileTracker.Missiles, (settings?.PageMissileCam.Value ?? options.PageMissileCam) && hudUp && !viewingMissile && !inMissilePov, Time.unscaledTime);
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
                if (!clusterReady || !cluster.FlightShown) return;
                // Bank pointer and slip ball track every frame; the digits stay on the 10 Hz read.
                Transform t = ownAircraft.transform;
                Vector3 lv = ownAircraft.rb != null ? t.InverseTransformDirection(ownAircraft.rb.velocity) : Vector3.zero;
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
            bootStart = now;
            ShotFeed.Ledger.Clear();
            shotBook.Clear();
        }
        visorG = hudAircraft != null ? AircraftReadout.LoadFactor(hudAircraft) : 1f;
        visorGLimit = hudAircraft != null ? AircraftReadout.GLimit(hudAircraft) : 9f;
        frame.Now = now;
        frame.Units = AvUnitsOf((int)PlayerSettings.unitSystem);
        frame.BootAge = hudAircraft != null ? now - bootStart : -1f;
        frame.HasTicker = store.Ticker(out frame.Ticker);
        frame.Systems = default;
        frame.Threat = ThreatPicture.Clear;
        frame.ContactCount = 0;
        frame.CmCount = 0;
        frame.Fuel = default;
        frame.Damage = default;

        bool boardOn = options.Enabled;
        bool scopesOn = boardOn && options.ScopeMode != BoardScopeMode.Off;
        bool needBoot = hudAircraft != null && hudAircraft != bootedFor;
        bool needAlerts = !inMissilePov && options.CentreAlerts && hudAircraft != null && !hudAircraft.disabled;
        bool needAr = !inMissilePov && (options.ArMissiles || options.ArBeacons || options.HudFx) && hudAircraft != null && !hudAircraft.disabled;
        bool needBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !thirdPerson && !missileCam;
        bool needMissiles = boardOn || needAlerts || (options.ArMissiles && needAr) || needBrow || (settings?.PageMissileCam.Value ?? options.PageMissileCam) || inMissilePov || missileTracker.Missiles.Count > 0;
        bool needThreats = boardOn || needAlerts || needAr || needBrow || options.HudFx || needBoot;
        bool needFuel = boardOn || needAlerts || (options.ArBeacons && needAr) || options.HudFx || options.Arcs || (thirdPerson && ownAircraft != null) || needBoot;
        bool needDamage = boardOn || needAlerts || options.HudFx || needBoot;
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
                    case 2: if (boardOn || needBoot) frame.Systems = ReadSystems(combat); break;
                    case 3: if (needThreats) frame.Threat = threats.Read(hudAircraft, frame); break;
                    case 4: if (boardOn || needBoot) countermeasures.Read(hudAircraft, frame); break;
                    case 5: if (needFuel) fuelWatch.Read(hudAircraft, frame); break;
                    case 6: if (needDamage) damageWatch.Read(hudAircraft, frame); break;
                    case 7: if (boardOn) systemsFeed.Update(hudAircraft, frame); break;
                    case 8: if (boardOn || needBoot) storesFeed.Update(hudAircraft, frame, combat); break;
                    case 10: if (needRoute) cargoFeed.Update(hudAircraft); break;
                    default:
                        if (boardOn || needBrow) threatFeed.Update(hudAircraft, frame);
                        if (scopesOn) shotFeed.Update(hudAircraft);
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
            bool showAlerts = !inMissilePov && options.CentreAlerts && hudAircraft != null && !hudAircraft.disabled && CockpitOverlayGate.NotSuppressed();
            alerts ??= new CombatAlerts();
            alerts.Read(showAlerts && alerts.Ensure(), hudAircraft, frame, threats, now);
            alertAircraft = showAlerts ? hudAircraft : null;
        }
        catch (Exception e) { PatchGuard.Report("Hud.Alerts", e); }

        try
        {
            bool anyAr = options.ArMissiles || options.ArBeacons || options.HudFx;
            bool showAr = !inMissilePov && anyAr && hudAircraft != null && !hudAircraft.disabled && CockpitOverlayGate.NotSuppressed();
            ar ??= new ArLayer();
            ar.Read(showAr && ar.Ensure(), options, hudAircraft, frame, fuelWatch.Field, now);
        }
        catch (Exception e) { PatchGuard.Report("Hud.Ar", e); }

        try
        {
            bool showBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !thirdPerson && !missileCam && CockpitOverlayGate.NotSuppressed();
            tape ??= new TapeHud();
            tape.Read(showBrow && tape.Ensure(), hudAircraft);
            TopCentre.Lift = thirdPerson || missileCam ? TopCentre.ExternalLift : 0f;

            rim ??= new VisorRim();
            RefreshIdentity(hudAircraft, false);
            rim.Read(showBrow && rim.Ensure(), identityAirframe);
        }
        catch (Exception e) { PatchGuard.Report("Hud.Brow", e); }

        try
        {
            bootWarning = frame.Threat.Missiles > 0 || (frame.Damage.Flags & DamageFlags.Fire) != 0;
            if (hudAircraft == null) bootedFor = null;
            else if (hudAircraft != bootedFor)
            {
                if (boot.Active) { boot.Abort(); ReleaseBoot(); }
                if (BootAllowed(hudAircraft, thirdPerson || missileCam || inMissilePov))
                {
                    if (bootWarning || (alerts != null && alerts.WarningUp)) bootedFor = hudAircraft;
                    else StartBoot(hudAircraft, VisorBoot.ModeFor(everBooted));
                }
            }
        }
        catch (Exception e) { PatchGuard.Report("Hud.BootStart", e); }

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
            Vector3 velocity = rb != null ? rb.velocity : Vector3.zero;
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

    internal void EnterMissileView() => missileView.Enter(missileTracker.Missiles);
    internal void NextMissileView() => missileView.Next(missileTracker.Missiles);
    internal void PrevMissileView() => missileView.Prev(missileTracker.Missiles);
    internal void ExitMissileView() => missileView.Exit();

    public void ResetForScene()
    {
        missileView.Exit();
        missileFeed.Release();
        missileTracker.Release();
        missileTracks.Clear();
        store.Reset();
        visorSway.Reset();
        fx.Reset();
        VisorGlitch.Off();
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
        rim?.Destroy();
        rim = null;
        boot.Destroy();
        bootedFor = identityFor = null;
        everBooted = bootApplied = bootWarning = false;
        identityAirframe = "";
        TopCentre.Lift = 0f;
        nextRead = 0;
        targetReadout.Release();
        bootAircraft = null;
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
        wingview.Reset();
        flightNumberHider.Dispose();
        nativeLabels.Release();
        hudYielded = false;
        panelSuppressed = false;
        arcsAt = float.NegativeInfinity;
    }

    private void StandDownHud()
    {
        nativeLabels.Release();
        nextRead = 0f;
        missileFeed.Release();
        panel?.Hide();
        cluster?.Hide();
        alerts?.Hide();
        ar?.Hide();
        alertAircraft = null;
        tape?.Hide();
        rim?.Hide();
        boot.Abort();
        ReleaseBoot();
        fx.Reset();
        VisorGlitch.Off();
        tape?.ApplyGlitch(0f);
        panel?.ApplyLook(BoardLook.Rest);
        LeftHudStack.BootAlpha = 1f;
        tape?.ApplyFx(1f);
        rim?.ApplyFx(1f, 0f, FlashKind.None);
        arcs?.ApplyFx(1f, 0f, 0f);
        arcs?.Down();
        TopCentre.Lift = 0f;
        externalHud.Release();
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
        systemsFeed.Clear();
        storesFeed.Clear();
        cargoFeed.Clear();
        threatFeed.Clear();
        shotFeed.Clear();
        missileTracker.Launched -= OnOwnLaunch;
        missileTracker.Release();
        missileView.Exit();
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
        ResetForScene();
        VisorGlitch.Reset();
        ThirdPersonHudCenter.Uninstall();
        HudLayer.Paint -= OnLayerPaint;
        settings = null;
    }
}
