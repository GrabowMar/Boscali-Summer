using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Configuration;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Patches;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Core.Util;
namespace BoscaliSummer.Features.Hud.Presentation
{
    [DefaultExecutionOrder(1000)]
    internal sealed class HudBoard : MonoBehaviour, ISceneService, IHudBoard, IMissileView
    {
        public static HudBoard Instance { get; private set; }

        private readonly HudFeedStore store = new HudFeedStore(() => Time.unscaledTime);
        private readonly BoardFrame frame = new BoardFrame();
        internal bool MissionNoticeShown => frame.HasTicker && frame.Ticker.Channel == "mission";
        private readonly ExternalHudEnabler externalHud = new ExternalHudEnabler();
        private readonly WingviewCameraState wingview = new WingviewCameraState();
        private readonly NativeFlightNumberHider flightNumberHider = new NativeFlightNumberHider();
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
        private MissileCamScopeFeed camFeed;
        private ScopeProvider<ThreatScope> threatProvider;
        private ScopeProvider<ShotScope> shotProvider;
        private ScopeProvider<MissileCamScope> camProvider;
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
        private string identityCallsign = "", identityAirframe = "";
        private float nextIdentity;
        private float nextRead;
        private bool hudYielded;
        private System.Func<int, bool> missileFlying;
        private HudSettings settings;

        private BoardOptions options = BoardOptions.Default;

        private readonly TargetReadout targetReadout = new TargetReadout();

        private void Awake()
        {
            Instance = this;
            threatFeed = new ThreatScopeFeed(threats);
            shotFeed = new ShotScopeFeed(shotBook, ShotFeed.Ledger);
            camFeed = new MissileCamScopeFeed(missileTracker, shotBook, ShotFeed.Ledger);
        }

        public void Configure(HudSettings hudSettings) => settings = hudSettings;

        internal int CueDrawn => panel != null ? panel.CueDrawn : -1;
        internal int CueInCharge => panel != null ? panel.CueInCharge : -1;

        internal MissileTracker Tracker => missileTracker;

        internal CombatAlerts Alerts => alerts;
        internal ArLayer Ar => ar;

        internal TapeHud Tape => tape;

        internal ArcsHud Arcs => arcs;

        internal VisorRim Rim => rim;
        internal VisorBootHud BootHud => boot;

        internal string BootEnd { get; private set; } = "";

        internal VisorFx Fx => fx;

        internal bool RestartBoot(BootMode mode)
        {
            CombatHUD combat = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = combat != null ? combat.aircraft : null;
            if (aircraft == null || aircraft.disabled || arcsExternal) return false;
            StartBoot(aircraft, mode);
            return true;
        }

        private void OnEnable()
        {
            ScopeFeeds.OnError = BoscaliSummer.Core.Diagnostics.PatchGuard.Report;
            ScopeFeeds.Register(systemsProvider ??= systemsFeed.Read);
            ScopeFeeds.Register(storesProvider ??= storesFeed.Read);
            ScopeFeeds.Register(cargoProvider ??= cargoFeed.Read);
            ScopeFeeds.Register(threatProvider ??= threatFeed.Read);
            ScopeFeeds.Register(shotProvider ??= shotFeed.Read);
            ScopeFeeds.Register(camProvider ??= camFeed.Read);
            missileTracker.Launched += OnOwnLaunch;

            ThirdPersonHudCenter.Install(RepairAircraft, () => OwnExternalView(out _));
            HudLayer.Paint += OnLayerPaint;
        }

        private Aircraft RepairAircraft()
        {
            if (!isActiveAndEnabled || BoscaliSummer.Core.Game.ForeignMods.HudYielded) return null;
            if (OwnExternalView(out Aircraft outside)) return ExternalHudEnabler.CanShowExternalHud(true) ? outside : null;
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return cams != null && hud != null && cams.currentState == cams.cockpitState ? hud.aircraft : null;
        }

        private void OnLayerPaint(HudView view)
        {
            if (!isActiveAndEnabled || Application.isBatchMode || BoscaliSummer.Core.Game.ForeignMods.HudYielded) return;
            PaintWorld(view);
        }

        private void PaintWorld(in HudView view)
        {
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

        public IHudLine Acquire(string owner, string channel, string key) => store.Acquire(owner, channel, key);
        public void Notice(string channel, HudTone tone, string text, string detail = null)
        {
            if (channel == "sys" && CueFeed.TakeNotice(text, tone)) return;

            if (channel == "task" && CueFeed.TakeTask(text)) return;

            if (alerts != null && alerts.Shown && tone == HudTone.Warning && (channel == "missile" || channel == "rwr")) return;
            store.Notice(channel, tone, text, detail);
        }

        public bool TryGetScreenBox(out float left, out float top, out float right, out float bottom)
        {
            left = top = right = bottom = 0f;
            return panel != null && panel.TryGetScreenBox(out left, out top, out right, out bottom);
        }

        public bool ShowsWing => panel != null && panel.ShowsWing;
        internal bool RwrOpen => panel != null && panel.RwrOpen;
        internal bool FiresOpen => panel != null && panel.FiresOpen;
        internal bool WingSide => panel != null && panel.WingSide;

        private static readonly string[] ReadSites =
        {
            "Hud.Read.Missiles", "Hud.Read.Shots", "Hud.Read.Systems", "Hud.Read.Threats", "Hud.Read.Countermeasures", "Hud.Read.Fuel", "Hud.Read.Damage",
            "Hud.Read.SystemsFeed", "Hud.Read.Stores", "Hud.Read.CombatFeeds", "Hud.Read.Cargo",
        };

        private void LateUpdate()
        {
            if (Application.isBatchMode) return;
            if (BoscaliSummer.Core.Game.ForeignMods.HudYielded)
            {
                if (!hudYielded) { hudYielded = true; StandDownHud(); }
                return;
            }
            hudYielded = false;
            try { Tick(); }
            catch (Exception e) { PatchGuard.Report("Hud.Tick", e); }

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
            if (panel != null)
            {
                visorSway.Tick(Time.unscaledDeltaTime, options.Sway && options.Enabled && BoscaliSummer.Core.Game.CockpitOverlayGate.NotSuppressed());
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
                BoscaliSummer.Core.Game.CockpitOverlayGate.Open();
            fx.Step(new VisorFxInput
            {
                Dt = Time.unscaledDeltaTime, Allowed = allowed, G = visorG, GLimit = visorGLimit,
                HitSerial = BoscaliSummer.Core.Game.VisorEvents.HitSerial, HitWeight = BoscaliSummer.Core.Game.VisorEvents.HitWeight,
                Emp = Time.time < BoscaliSummer.Core.Game.VisorEvents.EmpUntil,
                WarnUp = alerts != null && alerts.WarningUp,
                OnlineBeat = boot.TakeOnlineBeat(),
                Degrade = VisorDamage.Level(frame.Damage),
                Jam = aircraft != null && combat != null ? Mathf.Clamp01(NativeRefs.Get(JamRef, combat)) : 0f,
                ShaderOn = VisorGlitch.Ready,
                ReducedFlashes = ReducedFlashes != null && ReducedFlashes(),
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

        private static readonly HarmonyLib.AccessTools.FieldRef<CombatHUD, float> JamRef = FieldRefs.OrNull<CombatHUD, float>("jamAccumulation");

        internal Func<bool> ReducedFlashes;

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
            BoscaliSummer.Core.Fx.VisorSound.Banner = alerts != null && alerts.WarningUp;
            bool glitching = fx.GlitchRunning || fx.BurstRunning;
            if (glitching && !glitchHeard) BoscaliSummer.Core.Fx.VisorSound.Play(BoscaliSummer.Core.Fx.VisorClip.Glitch);
            glitchHeard = glitching;
            bool warnFlash = fx.Flash > 0f && fx.FlashTone == FlashKind.Warning;
            if (warnFlash && !warnFlashHeard) BoscaliSummer.Core.Fx.VisorSound.Play(BoscaliSummer.Core.Fx.VisorClip.Warn);
            warnFlashHeard = warnFlash;
            float now = Time.unscaledTime;
            if (!fx.EmpRunning) nextEmpSound = 0f;
            else if (now >= nextEmpSound)
            {
                if (nextEmpSound == 0f) empSoundSince = now;
                BoscaliSummer.Core.Fx.VisorSound.Play(BoscaliSummer.Core.Fx.VisorClip.Emp);
                nextEmpSound = now + (now - empSoundSince < VisorFx.EmpOnsetS ? 0.3f : 0.9f);
            }
        }

        private bool ArcsWanted(out Aircraft aircraft)
        {
            CombatHUD combat = SceneSingleton<CombatHUD>.i;
            aircraft = combat != null ? combat.aircraft : null;
            if (aircraft == null || aircraft.disabled || arcsExternal || NativeTakeover.Stale(Time.unscaledTime, arcsAt)) return false;
            if (!(settings != null ? settings.Arcs.Value : options.Arcs)) return false;

            if (boot.Active && boot.Progress(BootGroup.Arcs) <= 0f) return false;
            return BoscaliSummer.Core.Game.CockpitOverlayGate.Open();
        }

        private bool BootAllowed(Aircraft aircraft, bool external) =>
            (settings != null ? settings.Boot.Value : options.Boot) && aircraft != null && !aircraft.disabled && !external &&
            BoscaliSummer.Core.Game.CockpitOverlayGate.Open();

        private void StepBoot()
        {
            if (!boot.Active) { if (bootApplied) ReleaseBoot(); return; }
            CombatHUD combat = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = combat != null ? combat.aircraft : null;
            bool warning = bootWarning || (alerts != null && alerts.WarningUp);
            bool allowed = BootAllowed(aircraft, arcsExternal) && aircraft == bootedFor;
            if (!boot.Step(Time.unscaledTime, allowed, warning))
            {
                BootEnd = warning ? "warning" : !allowed ? "not allowed" : "finished";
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
                Field = frame.Fuel.Field, FieldM = frame.Fuel.FieldM, Metric = frame.Units == BoscaliSummer.Ui.Pure.AvUnits.Metric,
                Cm = frame.Cm, CmCount = frame.CmCount,
            };
            if (ScopeFeeds.TryRead(out StoresScope stores)) { inputs.Stations = stores.StationCount; inputs.HasSafety = stores.Selected >= 0; inputs.Safe = stores.Safe; }
            RefreshIdentity(aircraft, true);
            boot.Begin(mode, Time.unscaledTime, inputs, null);
            bootedFor = aircraft;
            everBooted = true;
        }

        private void RefreshIdentity(Aircraft aircraft, bool force)
        {
            float now = Time.unscaledTime;
            if (!force && aircraft == identityFor && (identityCallsign != "PILOT" || now < nextIdentity)) return;
            identityFor = aircraft;
            identityCallsign = VisorIdentity.Callsign();
            identityAirframe = VisorIdentity.Airframe(aircraft);
            nextIdentity = now + 2f;
        }

        private void TakeOptions()
        {
            settings?.Snapshot(ref options);
            if (panel != null) panel.Options = options;
            BoscaliSummer.Core.Fx.VisorSound.Level = options.VisorSound;
            HudSprites.Backdrop = ScopeLayout.CloudAlpha * options.Shade;
            BoscaliSummer.Core.Game.VanillaHudStyle.SetEdge(options.TextEdge);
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
            flightNumberHider.Tick(thirdPerson || missileCam, thirdPerson ? ownAircraft : missileOwner);
            arcsExternal = viewingOwnExternally || viewingMissile || inMissilePov;
            arcsAt = Time.unscaledTime;

            CombatHUD nativeHud = SceneSingleton<CombatHUD>.i;
            bool hudUp = nativeHud != null && nativeHud.iconLayer != null && nativeHud.iconLayer.gameObject.activeInHierarchy;
            missileFeed.Tick(missileTracker.Missiles, (settings?.PageMissileCam.Value ?? options.PageMissileCam) && hudUp && !viewingMissile && !inMissilePov, Time.unscaledTime);
            if (!thirdPerson)
            {
                if (missileFeed.Texture == null && !(cluster != null && cluster.TargetCardShown)) cluster?.Hide();
                else if (cluster != null && cluster.FlightShown) nextRead = 0f;
            }

            if (panel == null) panel = new StatusPanel { Notice = Notice };
            if (!panel.Ensure()) return;
            if (cluster == null) cluster = new ThirdPersonHudCluster();
            cluster.Ensure();

            float clock = Time.unscaledTime;
            if (clock < nextRead)
            {
                panel.Animate(clock);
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
            visorG = hudAircraft != null ? BoscaliSummer.Core.Game.AircraftReadout.LoadFactor(hudAircraft) : 1f;
            visorGLimit = hudAircraft != null ? BoscaliSummer.Core.Game.AircraftReadout.GLimit(hudAircraft) : 9f;
            frame.Now = now;
            frame.Units = AvUnitsOf((int)PlayerSettings.unitSystem);
            frame.BootAge = hudAircraft != null ? now - bootStart : -1f;
            frame.HasTicker = store.Ticker(out frame.Ticker);
            frame.Systems = default;
            frame.Threat = ThreatPicture.Clear;

            for (int step = 0; step < ReadSites.Length; step++)
            {
                try
                {
                    switch (step)
                    {
                        case 0: missileTracker.Read(hudAircraft, missileTracks); break;
                        case 1:
                            shotBook.Track(now);
                            ShotFeed.Ledger.Expire(now, missileFlying ??= missileTracker.IsLive);
                            missileView.Tick(missileTracker.Missiles);
                            break;
                        case 2: frame.Systems = ReadSystems(combat); break;
                        case 3: frame.Threat = threats.Read(hudAircraft, frame); break;
                        case 4: countermeasures.Read(hudAircraft, frame); break;
                        case 5: fuelWatch.Read(hudAircraft, frame); break;
                        case 6: damageWatch.Read(hudAircraft, frame); break;
                        case 7: systemsFeed.Update(hudAircraft, frame); break;
                        case 8: storesFeed.Update(hudAircraft, frame, combat); break;
                        case 10: cargoFeed.Update(hudAircraft); break;
                        default:
                            threatFeed.Update(hudAircraft, frame);
                            shotFeed.Update(hudAircraft);
                            break;
                    }
                }
                catch (Exception e) { PatchGuard.Report(ReadSites[step], e); }
            }

            try { panel.Present(frame); }
            catch (Exception e) { PatchGuard.Report("Hud.Present", e); }
            cluster.Board = panel.KeepClearBox;

            try
            {
                bool showAlerts = !inMissilePov && options.CentreAlerts && hudAircraft != null && !hudAircraft.disabled && BoscaliSummer.Core.Game.CockpitOverlayGate.NotSuppressed();
                alerts ??= new CombatAlerts();
                alerts.Read(showAlerts && alerts.Ensure(), hudAircraft, frame, threats, now);
                alertAircraft = showAlerts ? hudAircraft : null;
            }
            catch (Exception e) { PatchGuard.Report("Hud.Alerts", e); }

            try
            {
                bool anyAr = options.ArPath || options.ArDomes || options.ArMissiles || options.ArBeacons || options.HudFx;
                bool showAr = !inMissilePov && anyAr && hudAircraft != null && !hudAircraft.disabled && BoscaliSummer.Core.Game.CockpitOverlayGate.NotSuppressed();
                ar ??= new ArLayer();
                ar.Read(showAr && ar.Ensure(), options, hudAircraft, frame, fuelWatch.Field, now);
            }
            catch (Exception e) { PatchGuard.Report("Hud.Ar", e); }

            try
            {
                bool showBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !thirdPerson && !missileCam && BoscaliSummer.Core.Game.CockpitOverlayGate.NotSuppressed();
                tape ??= new TapeHud();
                tape.Read(showBrow && tape.Ensure(), hudAircraft);
                TopCentre.Lift = thirdPerson || missileCam ? TopCentre.ExternalLift : 0f;

                rim ??= new VisorRim();
                RefreshIdentity(hudAircraft, false);
                rim.Read(showBrow && rim.Ensure(), identityCallsign, identityAirframe, hudAircraft != null ? now - bootStart : -1f, this);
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
            }
            catch (Exception e) { PatchGuard.Report("Hud.Arcs", e); }

            if (hudAircraft != null) TargetCamLook.Apply(hudAircraft.targetCam);
            Texture cameraTexture = null;
            string cameraCode = null;
            float range = float.NaN, closure = float.NaN, aspect = float.NaN;
            Aircraft camOwner = viewingOwnExternally ? ownAircraft : hudAircraft;
            if ((settings?.TargetCam.Value ?? true) && camOwner != null && camOwner.targetCam != null &&
                BoscaliSummer.Core.Game.NativeCamera.ReadMode(camOwner.targetCam) != TargetCam.CamMode.landingMode &&
                BoscaliSummer.Core.Game.NativeCamera.TryGet(camOwner, out Camera camera, out string mode) &&
                camera.targetTexture != null && camera.targetTexture.IsCreated())
            {
                bool seenOne = targetReadout.Read(camOwner, out Unit seen, out range, out closure) && seen != null;

                if (!inMissilePov && (viewingOwnExternally || (seenOne && !viewingMissile && BoscaliSummer.Core.Game.CockpitOverlayGate.Open())))
                {
                    cameraTexture = camera.targetTexture;
                    cameraCode = seenOne ? targetReadout.NameOf(seen) : mode;
                    if (seenOne) aspect = TargetReadout.Aspect(camOwner, seen);
                }
            }

            if (hudAircraft != null) TargetCamLook.SetOverlay(hudAircraft.targetCam, cameraTexture == null || !viewingOwnExternally);

            missileFeed.Guidance(out float feedRange, out float feedClosure, out float feedTti);
            cluster.SetMissileFeed(missileFeed.Texture, missileFeed.Name, feedRange, missileFeed.Lost, feedClosure, feedTti);
            cluster.CardNativeText = !viewingOwnExternally;
            cluster.CardAspectDeg = aspect;
            cluster.CardIr = camOwner != null && TargetCamLook.IsIr(camOwner.targetCam);
            if (thirdPerson && ownAircraft != null)
            {
                Rigidbody rb = ownAircraft.rb;
                float speed = ownAircraft.speed;

                float altitude = ownAircraft.transform.position.GlobalY();
                float climb = rb != null ? rb.velocity.y : 0f;
                float heading = ownAircraft.transform.eulerAngles.y;
                float soundSpeed = LevelInfo.GetSpeedOfSound(altitude);
                float mach = soundSpeed > 0.01f ? speed / soundSpeed : 0f;
                float fuel = BoscaliSummer.Core.Game.AircraftReadout.Fuel(ownAircraft);
                float throttle = Mathf.Clamp01(ownAircraft.GetInputs()?.throttle ?? 0f);
                Transform t = ownAircraft.transform;
                Vector3 localVelocity = rb != null ? t.InverseTransformDirection(rb.velocity) : Vector3.zero;

                cluster.Present(true, AvUnitsOf((int)PlayerSettings.unitSystem),
                    new ThirdPersonHudCluster.Flight
                    {
                        SpeedMps = speed, AltitudeM = altitude, RadarAltM = ownAircraft.radarAlt, ClimbMps = climb,
                        HeadingDeg = heading, Mach = mach, G = BoscaliSummer.Core.Game.AircraftReadout.LoadFactor(ownAircraft),
                        GLimit = BoscaliSummer.Core.Game.AircraftReadout.GLimit(ownAircraft), Fuel = fuel, Throttle = throttle,
                        BankDeg = Attitude.Bank(t.right.y, t.up.y), SlipDeg = Attitude.Slip(localVelocity.x, localVelocity.z),
                        AoaDeg = BoscaliSummer.Core.Game.AircraftReadout.AngleOfAttack(ownAircraft),
                        FuelBingo = frame.Fuel.Bingo, FuelJoker = frame.Fuel.Joker,
                    },
                    cameraTexture, cameraCode, range, closure, ThirdPersonHudLayout.TextScale(PlayerSettings.hudTextSize));
            }
            else
            {
                cluster.Present(false, AvUnitsOf((int)PlayerSettings.unitSystem), default, cameraTexture, cameraCode, range, closure, ThirdPersonHudLayout.TextScale(PlayerSettings.hudTextSize));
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
            if (BoscaliSummer.Core.Game.GameAccess.TryGetNightVisionState(out bool nvg, out _)) { s.NightVision = nvg; s.NvgLegend = BoscaliSummer.Core.Game.NightVisionLink.Legend; }
            return s;
        }

        private static BoscaliSummer.Ui.Pure.AvUnits AvUnitsOf(int unitSystem) =>
            unitSystem == (int)BoscaliSummer.Ui.Pure.AvUnits.Imperial ? BoscaliSummer.Ui.Pure.AvUnits.Imperial : BoscaliSummer.Ui.Pure.AvUnits.Metric;

        private void OnOwnLaunch(Missile missile)
        {
            WeaponInfo info = missile != null ? missile.GetWeaponInfo() : null;
            if (info == null || !ShotRules.IsDelivery(Mathf.Max(info.blastDamage, missile.GetYield()), info.jammer)) return;
            float now = Time.unscaledTime;
            ShotFeed.Ledger.Launch(missile.GetInstanceID(), info.bomb, ShotBook.Short(info), now);
            shotBook.Launched(missile, info, now);
        }
        bool IMissileView.Active => missileView.Active;
        int IMissileView.Count => missileTracker.Missiles.Count;
        bool IMissileView.CanEnter => missileTracker.Missiles.Count > 0 && !missileView.Active;

        string IMissileView.Status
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

        string IMissileView.CurrentLabel
        {
            get
            {
                if (!missileView.Active || missileView.Current == null) return string.Empty;
                var missiles = missileTracker.Missiles;
                int at = missileView.Index + 1;
                return "MSL " + at + "/" + missiles.Count;
            }
        }

        void IMissileView.Enter() => missileView.Enter(missileTracker.Missiles);
        void IMissileView.Next() => missileView.Next(missileTracker.Missiles);
        void IMissileView.Prev() => missileView.Prev(missileTracker.Missiles);
        void IMissileView.Exit() => missileView.Exit();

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
            identityCallsign = identityAirframe = "";
            TopCentre.Lift = 0f;
            nextRead = 0;
            targetReadout.Release();
            bootAircraft = null;
            threats.Release();
            fuelWatch.Release();
            damageWatch.Release();
            ShotFeed.Ledger.Clear();
            shotBook.Clear();
            threatFeed?.Clear();
            shotFeed?.Clear();
            camFeed?.Clear();
            storesFeed.Clear();
            cargoFeed.Clear();
            externalHud.Release();
            wingview.Reset();
            flightNumberHider.Dispose();
            hudYielded = false;
        }

        private void StandDownHud()
        {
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
            ScopeFeeds.Unregister(systemsProvider);
            ScopeFeeds.Unregister(storesProvider);
            ScopeFeeds.Unregister(cargoProvider);
            ScopeFeeds.Unregister(threatProvider);
            ScopeFeeds.Unregister(shotProvider);
            ScopeFeeds.Unregister(camProvider);
            systemsFeed.Clear();
            storesFeed.Clear();
            cargoFeed.Clear();
            threatFeed.Clear();
            shotFeed.Clear();
            camFeed.Clear();
            missileTracker.Launched -= OnOwnLaunch;
            missileTracker.Release();
            missileView.Exit();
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
            wingview.Reset();
            flightNumberHider.Tick(false, null);
            ThirdPersonHudCenter.Uninstall();
            HudLayer.Paint -= OnLayerPaint;
            LeftHudStack.ShiftX = LeftHudStack.ShiftY = 0f;
            LeftHudStack.TearLeft = false;
            threats.Release();
            fuelWatch.Release();
            damageWatch.Release();
        }
        private void OnDestroy()
        {
            ResetForScene();
            ThirdPersonHudCenter.Uninstall();
            HudLayer.Paint -= OnLayerPaint;
            if (Instance == this) Instance = null;
        }
    }
}
