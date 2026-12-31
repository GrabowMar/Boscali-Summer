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

[DefaultExecutionOrder(1000)]
internal sealed class HudBoard : MonoBehaviour, ISceneService
{
    internal static HudBoard Active { get; private set; }

    private readonly HudFeedStore store = new HudFeedStore(() => Time.unscaledTime);
    private readonly BoardFrame frame = new BoardFrame();
    private readonly ExternalHudEnabler externalHud = new ExternalHudEnabler();
    private readonly WingviewCameraState wingview = new WingviewCameraState();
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
    private BoardLook look = BoardLook.Rest;

    // The blocks of the visor. Each draws itself and says how much room it took; this class says when and in which order.
    private readonly TopBar bar = new TopBar();
    private readonly ThreatDial dial = new ThreatDial();
    private readonly StrikeRows strikes = new StrikeRows();
    private readonly WingBlock wing = new WingBlock();
    private readonly GaugeLines gauges = new GaugeLines();
    private readonly EventRows events = new EventRows();
    private readonly ActionRows actions = new ActionRows();
    private readonly NoticeLine notice = new NoticeLine();
    private readonly RouteCard route = new RouteCard();
    private readonly CameraCards cards = new CameraCards();
    private readonly AirframePlan airframe = new AirframePlan();
    private readonly AlertLine alertLine = new AlertLine();
    private readonly WorldMarks world = new WorldMarks();
    private readonly CompassMarks compass = new CompassMarks();
    private readonly FuelMarks fuelMarks = new FuelMarks();
    private readonly PanelWords panel = new PanelWords();
    private readonly AoaGauge aoa = new AoaGauge();
    private readonly NativeCorner corner = new NativeCorner();
    private BlockGlide shotGlide, wingGlide, gaugeGlide;
    private readonly EdgeVeil veil = new EdgeVeil();
    private MapCorner mapCorner;
    private BoardCalls calls;

    private BoardEffective allow;
    private Aircraft alertAircraft, cornerFor;
    private bool external, blocksUp, cornersUp, wingUp;
    private float paintedAt = float.NegativeInfinity, columnBottom, wingHeight, gaugeHeight;
    private int openBlocks = -1;

    private float nextRead;
    private int threatsSeen;
    private bool hudYielded, suppressed;
    private System.Func<int, bool> missileFlying;
    private HudSettings settings;
    private bool chaseCamSetting = true;
    private bool pageMissileCamSetting;
    private bool targetCamSetting = true;

    private BoardOptions options = BoardOptions.Default;

    private readonly TargetReadout targetReadout = new TargetReadout();

    private void Awake()
    {
        threatFeed = new ThreatScopeFeed(threats);
        shotFeed = new ShotScopeFeed(shotBook, ShotFeed.Ledger);
        calls = new BoardCalls(Say);
        mapCorner = new MapCorner(transform);
        alertLine.Parent = transform;
    }

    public void Configure(HudSettings hudSettings)
    {
        UnsubscribeSettings();
        settings = hudSettings;
        if (settings != null)
        {
            settings.ChaseCam.SettingChanged += OnHotSettingsChanged;
            settings.PageMissileCam.SettingChanged += OnHotSettingsChanged;
            settings.TargetCam.SettingChanged += OnHotSettingsChanged;
        }
        RefreshHotSettings();
    }

    private void OnHotSettingsChanged(object sender, EventArgs e) => RefreshHotSettings();

    private void RefreshHotSettings()
    {
        chaseCamSetting = settings?.ChaseCam.Value ?? true;
        pageMissileCamSetting = settings?.PageMissileCam.Value ?? options.PageMissileCam;
        targetCamSetting = settings?.TargetCam.Value ?? true;
    }

    private void UnsubscribeSettings()
    {
        if (settings == null) return;
        settings.ChaseCam.SettingChanged -= OnHotSettingsChanged;
        settings.PageMissileCam.SettingChanged -= OnHotSettingsChanged;
        settings.TargetCam.SettingChanged -= OnHotSettingsChanged;
    }

    private void OnEnable()
    {
        Active = this;
        ScopeBus.OnError = PatchGuard.Report;
        ScopeBus.Register(systemsProvider ??= systemsFeed.Read);
        ScopeBus.Register(storesProvider ??= storesFeed.Read);
        ScopeBus.Register(cargoProvider ??= cargoFeed.Read);
        ScopeBus.Register(threatProvider ??= threatFeed.Read);
        ScopeBus.Register(shotProvider ??= shotFeed.Read);
        ScopeBus.Register(objectiveProvider ??= objectiveFeed.Read);
        ScopeBus.Register(strikeProvider ??= strikeFeed.Read);
        missileTracker.Launched += OnOwnLaunch;

        HudLayer.Paint += OnLayerPaint;
    }

    // What the blocks have to tell goes to the notice line, as far as the clutter setting lets their page speak.
    private void Say(ScopePage page, string channel, HudTone tone, string text, string detail)
    {
        if (CuePriority.Has(allow.Voiced, page) && allow.Posts(page, tone, channel)) Notice(channel, tone, text, detail);
    }

    private void OnLayerPaint(HudView view)
    {
        if (!isActiveAndEnabled || Application.isBatchMode || ForeignMods.HudYielded || UnitControlState.ShouldSuppressWingviewAndRadial) return;
        float now = Time.unscaledTime;
        try { alertLine.Paint(view, alertAircraft, now); }
        catch (Exception e) { alertLine.Hide(); PatchGuard.Report("Hud.Alerts.Paint", e); }
        try { world.Paint(view, alertLine.Lane, missileTracker, threats, now); }
        catch (Exception e) { world.Hide(); PatchGuard.Report("Hud.World.Paint", e); }
        try { aoa.PaintTether(view, alertAircraft, now); }
        catch (Exception e) { aoa.Hide(); PatchGuard.Report("Hud.Aoa.Paint", e); }
    }

    public void TickWingview(CameraStateManager cam, ref float panView, ref float tiltView,
        float viewDistAdjust, float lookAtTargetLerp)
    {
        if (!chaseCamSetting || UnitControlState.ShouldSuppressWingviewAndRadial)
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
        if (!options.ShowTicker || (string.IsNullOrEmpty(detail) && (text?.Length ?? 0) <= CueFit.MaxChars))
        {
            if (channel == "sys" && CueFeed.TakeNotice(text, tone)) return;
            if (channel == "task" && CueFeed.TakeTask(text)) return;
        }

        if (alertLine.Shown && tone == HudTone.Warning && (channel == "missile" || channel == "rwr")) return;
        store.Notice(channel, tone, text, detail);
    }

    /// <summary>The top bar and the column under it, in screen pixels from the top left corner.</summary>
    public bool TryGetScreenBox(out float left, out float top, out float right, out float bottom)
    {
        left = top = right = bottom = 0f;
        if (!blocksUp) return false;
        HudPlan plan = HudGlass.Plan;
        float px = Screen.height / HudGlass.Height;
        left = plan.Bar.X * px;
        top = plan.Bar.Y * px;
        right = plan.Bar.Right * px;
        bottom = Mathf.Max(plan.Bar.Bottom, columnBottom) * px;
        return true;
    }

    public bool ShowsWing => blocksUp && wingUp;
    public bool ShowsNotices => cornersUp && options.ShowTicker;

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
                HudFocus.Reset();
                wingview.Reset();
            }
            if (!ForeignMods.HudYielded) PaintUnitLog();
            return;
        }
        if (hudYielded) events.Release();
        hudYielded = false;
        try { boot.Frame(options); }
        catch (Exception e)
        {
            // A broken start-up must never leave the HUD dark.
            boot.Reset();
            PatchGuard.Report("Hud.Boot", e);
        }
        look = boot.Look();
        try { Tick(); }
        catch (Exception e) { PatchGuard.Report("Hud.Tick", e); }
        float now = Time.unscaledTime;
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        Aircraft aircraft = combat != null ? combat.aircraft : null;
        bool nose = aircraft != null && aircraft == bootAircraft && !aircraft.disabled && !aircraft.HasEjected() && !external && boot.SymbologyUp && CockpitOverlayGate.Open();
        try { compass.Paint(look.CueFly); }
        catch (Exception e) { compass.Hide(); PatchGuard.Report("Hud.Compass", e); }
        try { fuelMarks.Frame(nose && (settings != null ? settings.Arcs.Value : options.Arcs), frame.Fuel, now); }
        catch (Exception e) { fuelMarks.Hide(); PatchGuard.Report("Hud.FuelMarks", e); }
        try { aoa.Frame(nose && AircraftCapabilityState.Aoa.Fitted, options.Declutter, now); }
        catch (Exception e) { aoa.Hide(); PatchGuard.Report("Hud.Aoa", e); }

        try { airframe.Repaint(); }
        catch (Exception e) { airframe.Hide(); PatchGuard.Report("Hud.Airframe", e); }

        // The game's own weapon block comes back as soon as the bar does not stand in for it.
        bool alive = blocksUp && !NativeTakeover.Stale(now, paintedAt);
        corner.Apply(alive && bar.WeaponDrawn, alive && bar.CmDrawn, alive && bar.CapDrawn);

        visorSway.Tick(Time.unscaledDeltaTime, options.Sway && options.Enabled && !DynamicMap.mapMaximized && CockpitOverlayGate.NotSuppressed());
        Sway(HudLayer.Static);
        Sway(HudLayer.Data);
    }

    // A controlled vehicle or ship has a HUD of its own, but the log in the corner stays this one.
    private void PaintUnitLog()
    {
        float now = Time.unscaledTime;
        if (now < nextRead && !(events.Moving && now >= paintedAt + 0.05f)) return;
        if (now >= nextRead) nextRead = now + 0.1f;
        paintedAt = now;
        try
        {
            TakeOptions();
            events.Frame(options.Corners && CockpitOverlayGate.NotSuppressed(), options.Declutter, options.FeedHidden, transform);
        }
        catch (Exception e) { PatchGuard.Report("Hud.Paint.Events", e); }
    }

    // Only the blocks sway. What stands on something in the world must not leave it.
    private void Sway(RectTransform layer)
    {
        var at = new Vector2(visorSway.X, visorSway.Y);
        if (layer != null && layer.anchoredPosition != at) layer.anchoredPosition = at;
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
        allow = options.Effective();
        BoscaliSummer.Core.Effects.Fx.VisorSound.Level = options.VisorSound;
        HudSprites.Backdrop = 0.6f * options.Shade;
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
        bool outside = canShow && (viewingOwnExternally || viewingMissile);
        bool nowExternal = viewingOwnExternally || viewingMissile || inMissilePov;
        if (external != nowExternal)
        {
            external = nowExternal;
            nextRead = 0f;
        }

        CombatHUD nativeHud = SceneSingleton<CombatHUD>.i;
        bool hudUp = nativeHud != null && nativeHud.iconLayer != null && nativeHud.iconLayer.gameObject.activeInHierarchy;
        missileFeed.Tick(missileTracker.Missiles, (settings != null ? pageMissileCamSetting : options.PageMissileCam) && options.Declutter != BoardDeclutter.Minimal && hudUp && !viewingMissile && !inMissilePov, Time.unscaledTime);
        // A camera that went away must not leave its last picture on the card.
        if ((missileFeed.Texture != null) != cards.MissileShown) nextRead = Mathf.Min(nextRead, paintedAt + 0.05f);

        bool suppressedNow = !CockpitOverlayGate.NotSuppressed() || !hudUp || !HudLayer.Ensure() || !HudLayer.Up;
        if (suppressed != suppressedNow)
        {
            suppressed = suppressedNow;
            if (suppressed) HideBlocks();
            nextRead = 0f;
        }
        if (nativeHud != null && nativeHud.aircraft != bootAircraft) nextRead = 0f;
        // A launch, a defeated missile or a new lock reads at once instead of waiting up to 100 ms for the next beat.
        if (threats.Version != threatsSeen) { threatsSeen = threats.Version; nextRead = 0f; }

        float clock = Time.unscaledTime;
        if (clock < nextRead)
        {
            // Moving things get twice the calm rate, the start-up every frame.
            bool starting = look.Drawing || look.Cue < 1f || look.Stores < 1f || look.Shell < 1f || look.Page < 1f || look.Airframe < 1f || look.All < 1f;
            bool moving = dial.Moving || wing.Moving || events.Moving || actions.Moving || cards.Any || HudFocus.Quiet > HudFocus.Low && HudFocus.Quiet < 1f;
            bool gliding = shotGlide.Moving || wingGlide.Moving || gaugeGlide.Moving || notice.Moving || veil.Moving || airframe.Moving;
            if (!suppressed && (starting || gliding || moving && clock >= paintedAt + 0.05f)) PaintBlocks(clock);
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
        bool needBrow = !inMissilePov && options.Brow && hudAircraft != null && !hudAircraft.disabled && !outside;
        bool needMissiles = boardOn || needAlerts || (options.ArMissiles && needAr) || needBrow || (settings != null ? pageMissileCamSetting : options.PageMissileCam) || inMissilePov || missileTracker.Missiles.Count > 0;
        bool needThreats = boardOn || needAlerts || needAr || needBrow || options.HudFx;
        bool needFuel = boardOn || needAlerts || (options.ArBeacons && needAr) || options.HudFx || options.Arcs;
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

        try { panel.Read(boardOn && hudAircraft != null && !hudAircraft.disabled ? hudAircraft : null, !external && cam != null && cam.currentState == cam.cockpitState, frame.Fuel, now); }
        catch (Exception e) { PatchGuard.Report("Hud.Panel", e); }
        frame.FuelOnPanel = panel.Fuel;
        frame.StoresOnPanel = panel.Stores;
        frame.FuelSaid = panel.Fuel || boardOn && allow.ShowLamps;

        bool live = !inMissilePov && hudAircraft != null && !hudAircraft.disabled && boot.SymbologyUp && !suppressed;
        alertAircraft = live ? hudAircraft : null;
        for (int step = 0; step < MarkSites.Length; step++)
        {
            try
            {
                switch (step)
                {
                    case 0: calls.Read(now, frame.Units, scopesOn); break;
                    case 1: alertLine.Read(live && options.CentreAlerts, hudAircraft, frame, threats, now); break;
                    case 2: world.Read(live && (options.ArMissiles || options.ArBeacons || options.HudFx), options, hudAircraft, frame, fuelWatch.Field, now); break;
                    case 3: compass.Read(needBrow && boot.SymbologyUp && !suppressed, hudAircraft, look.CueFly < 1f); break;
                    case 4: ReadCards(viewingOwnExternally ? ownAircraft : hudAircraft, viewingOwnExternally, viewingMissile, inMissilePov); break;
                }
            }
            catch (Exception e) { PatchGuard.Report(MarkSites[step], e); }
        }
        if (!suppressed) PaintBlocks(now);
    }

    private static readonly string[] MarkSites = { "Hud.Calls", "Hud.Alerts.Read", "Hud.World.Read", "Hud.Compass.Read", "Hud.Cards.Read" };
    private static readonly string[] PaintSites =
    {
        "Hud.Paint.Threats", "Hud.Paint.Shots", "Hud.Paint.Wing", "Hud.Paint.Gauges", "Hud.Paint.Bar", "Hud.Paint.Events", "Hud.Paint.Actions",
        "Hud.Paint.Notice", "Hud.Paint.Route", "Hud.Paint.Map", "Hud.Paint.Cards", "Hud.Paint.Airframe", "Hud.Paint.Veil",
    };

    private Texture targetPicture;
    private string targetName;
    private float targetRange, targetClosure, targetAspect;

    private void ReadCards(Aircraft owner, bool outside, bool viewingMissile, bool inMissilePov)
    {
        targetPicture = null;
        targetRange = targetClosure = targetAspect = float.NaN;
        if (targetCamSetting && !inMissilePov && owner != null && owner.targetCam != null &&
            NativeCamera.ReadMode(owner.targetCam) != TargetCam.CamMode.landingMode &&
            NativeCamera.TryGet(owner, out Camera camera, out string mode) &&
            camera.targetTexture != null && camera.targetTexture.IsCreated())
        {
            bool seenOne = targetReadout.Read(owner, out Unit seen, out targetRange, out targetClosure) && seen != null;
            if (outside || seenOne && !viewingMissile && CockpitOverlayGate.Open())
            {
                targetPicture = camera.targetTexture;
                targetName = seenOne ? targetReadout.NameOf(seen) : mode;
                if (seenOne) targetAspect = TargetReadout.Aspect(owner, seen);
            }
        }
        if (bootAircraft != null) TargetCamLook.SetOverlay(bootAircraft.targetCam, targetPicture == null || !outside);
        TargetCamLook.SetScreen(targetPicture == null);
    }

    private void PaintBlocks(float now)
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null && cornerFor != combat.aircraft)
        {
            cornerFor = combat.aircraft;
            corner.Find(combat, combat.topRightPanel != null ? combat.topRightPanel.transform : null);
        }
        LeftColumn.BootAlpha = look.Cue * look.All;
        HudFocus.Step(frame.Threat.Missiles > 0, now, now - paintedAt);
        blocksUp = options.Enabled;
        cornersUp = options.Corners;
        HudPlan plan = HudGlass.Plan;
        columnBottom = plan.Column.Y;
        for (int step = 0; step < PaintSites.Length; step++)
        {
            // The veil only shades; everything else draws itself in with its group.
            GlassPen.Reveal = step <= 3 ? look.PageDraw : step == 11 ? look.AirframeDraw : step >= 5 && step <= 9 ? look.CueDraw : 1f;
            try { PaintBlock(step, plan, now); }
            catch (Exception e) { PatchGuard.Report(PaintSites[step], e); }
        }
        GlassPen.Reveal = 1f;
        paintedAt = now;

        int open = (dial.Shown ? 1 : 0) | (wingHeight > 0f ? 2 : 0) | (shotHeight > 0f ? 4 : 0);
        if (openBlocks >= 0 && open != openBlocks) VisorSound.Play(VisorClip.Block);
        openBlocks = open;
    }

    private float shotHeight;

    private void PaintBlock(int step, in HudPlan plan, float now)
    {
        bool pages = blocksUp && options.ScopeMode != BoardScopeMode.Off;
        float page = look.Page * look.All, since = Mathf.Clamp(now - paintedAt, 0f, 0.05f);
        bool still = AvMotion.ReducedMotion;
        switch (step)
        {
            case 0: Reach(plan, plan.Column.Y, dial.Frame(pages, plan.Column.Y, frame.Units, page, now)); break;
            case 1:
                float shotTop = shotGlide.Step(plan.Column.Y + HudZones.ShotTop * plan.ColumnK, since, still);
                Reach(plan, shotTop, shotHeight = strikes.Frame(pages, shotTop, plan.ShotRows(targetPicture != null || missileFeed.Texture != null, airframe.Hurt), frame.Units, page * shotGlide.Alpha));
                shotGlide.Land(shotHeight > 0f);
                break;
            case 2:
                float wingTop = wingGlide.Step(plan.Column.Y + HudZones.WingTop * plan.ColumnK, since, still);
                Reach(plan, wingTop, wingHeight = wing.Frame(pages, wingTop, frame.Units, calls, look.Wing * look.All * wingGlide.Alpha, now));
                wingGlide.Land(wingHeight > 0f);
                wingUp = wingHeight > 0f;
                break;
            case 3:
                float gaugeTop = gaugeGlide.Step(plan.Column.Y + HudZones.GaugeTop * plan.ColumnK, since, still);
                Reach(plan, gaugeTop, gaugeHeight = gauges.Frame(blocksUp && allow.ShowGauges, gaugeTop, wing, visorG, visorGLimit, page * gaugeGlide.Alpha, now));
                gaugeGlide.Land(gaugeHeight > 0f);
                break;
            case 4: bar.Frame(allow, frame, dial.Shown, calls.CallMask, look, blocksUp, now); break;
            case 5: events.Frame(cornersUp, options.Declutter, options.FeedHidden); break;
            case 6: actions.Frame(cornersUp, options.Declutter); break;
            case 7: PaintNotice(); break;
            case 8: route.Frame(cornersUp, frame.Units, now); break;
            case 9: mapCorner.Frame(cornersUp, events.Native, options.Declutter == BoardDeclutter.Full); break;
            case 10:
                cards.Target(targetPicture, targetName, targetRange, targetClosure, targetAspect, frame.Units, look.All);
                missileFeed.Guidance(out float range, out float closure, out float tti);
                cards.Missile(missileFeed.Texture, missileFeed.Name, range, missileFeed.Lost, closure, tti, frame.Units, look.All);
                MissileFeedCamera.CardOnScreen = true;
                break;
            case 12: veil.Frame(blocksUp || cornersUp, plan, LeftColumn.Lowest, columnBottom, LeftColumn.BootAlpha); break;
            case 11: airframe.Frame(blocksUp && allow.ShowSystems, frame.Damage, cards.Any, look.Airframe * look.All); break;
        }
    }

    private void Reach(in HudPlan plan, float top, float height)
    {
        if (height > 0f) columnBottom = Mathf.Max(columnBottom, top + height * plan.ColumnK);
    }

    private void PaintNotice()
    {
        TickerLine line = frame.Ticker;
        bool has = frame.HasTicker || cornersUp && options.ShowTicker && store.Status(gauges.Shown, out line);
        // With the dial open a radar or missile notice would only say it twice.
        bool wanted = has && cornersUp && options.ShowTicker && (options.Declutter != BoardDeclutter.Minimal || line.Channel == HudBus.Prompt) && !(dial.Shown && line.Channel is "rwr" or "missile");
        notice.Frame(wanted, options.Declutter == BoardDeclutter.Full, line);
    }

    private void HideBlocks()
    {
        blocksUp = cornersUp = wingUp = false;
        shotGlide = wingGlide = gaugeGlide = default;
        veil.Hide();
        bar.Hide();
        dial.Hide();
        strikes.Hide();
        wing.Hide();
        gauges.Hide();
        events.Release();
        actions.Release();
        notice.Hide();
        route.Hide();
        mapCorner.Release();
        cards.Hide();
        airframe.Hide();
        alertLine.Hide();
        world.Hide();
        compass.Hide();
        fuelMarks.Hide();
        aoa.Hide();
        corner.Release();
        // A camera nobody sees need not film.
        MissileFeedCamera.CardOnScreen = false;
        openBlocks = -1;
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
        HideBlocks();
        bar.Reset();
        gauges.Reset();
        events.Destroy();
        actions.Destroy();
        mapCorner?.Destroy();
        airframe.Dispose();
        world.Reset();
        compass.Destroy();
        fuelMarks.Destroy();
        panel.Release();
        corner.Dispose();
        cornerFor = null;
        GameOverlays.Reset();
        LeftColumn.Reset();
        HudFocus.Reset();
        targetPicture = null;
        alertAircraft = null;
        nextRead = 0;
        targetReadout.Release();
        bootAircraft = null;
        boot.Reset();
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
        hudYielded = suppressed = false;
        paintedAt = float.NegativeInfinity;
    }

    private void StandDownHud()
    {
        boot.Release();
        nextRead = 0f;
        missileFeed.Release();
        HideBlocks();
        alertAircraft = null;
        LeftColumn.BootAlpha = 1f;
        panel.Release();
        externalHud.Release();
        visorSway.Reset();
        Sway(HudLayer.Static);
        Sway(HudLayer.Data);
    }

    private void OnDisable()
    {
        if (ReferenceEquals(Active, this)) Active = null;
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
        HudLayer.Paint -= OnLayerPaint;
        threats.Release();
        countermeasures.Release();
        fuelWatch.Release();
        damageWatch.Release();
    }
    private void OnDestroy()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        ResetForScene();
        HudLayer.Paint -= OnLayerPaint;
        UnsubscribeSettings();
        settings = null;
    }
}
