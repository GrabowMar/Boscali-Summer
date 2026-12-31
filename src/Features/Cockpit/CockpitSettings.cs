using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Effects.Dlss;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;

namespace BoscaliSummer.Features.Cockpit;

/// <summary>Creates and bundles the config groups of the cockpit extension: autopilot, cockpit controls, HUD, performance, quality of life and mouse aim.</summary>
internal sealed class CockpitSettings
{
    public AutopilotSettings Autopilot { get; }
    public CockpitControlsSettings Controls { get; }
    public HudSettings Hud { get; }
    public PerformanceSettings Performance { get; }
    public QoLSettings QoL { get; }
    public readonly MouseAimSettings MouseAim;

    public CockpitSettings(ModuleContext ctx)
    {
        Autopilot = new AutopilotSettings(ctx);
        Controls = new CockpitControlsSettings(ctx);
        Hud = new HudSettings(ctx);
        Performance = new PerformanceSettings(ctx);
        QoL = new QoLSettings(ctx);
        MouseAim = new MouseAimSettings(ctx);
    }
}

internal sealed class AutopilotSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> IlsHud { get; }
    public ConfigEntry<float> GlideslopeDegrees { get; }
    public ConfigEntry<KeyboardShortcut>[] HoldKeys { get; }

    public AutopilotSettings(ModuleContext ctx)
    {
        SettingsSection autopilot = ctx.Settings("Autopilot");
        Enabled = autopilot.Toggle("Enabled", true,
            "Your own aircraft's autopilot, with the holds (LVL / HDG / ALT / VS / SPD / NAV, keys under [Keys] Autopilot*) and " +
            "AUTOLAND in the interaction menu. Client-local. It flies only your aircraft " +
            "and yields to manual stick input.");
        IlsHud = autopilot.ClientToggle("IlsHud", true,
            "When landing gear is down near a field, show the APPROACH page (runway funnel, " +
            "localizer / glideslope, speed) on the HUD's TAC BOARD while you fly the approach by hand.",
            MfdStrings.Settings.IlsApproach,
            MfdStrings.Options.CockpitIlsHudTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        GlideslopeDegrees = autopilot.Entry("GlideslopeDegrees", IlsGuidance.DefaultSlope,
            "ILS glideslope angle in degrees for the hand-flown APPROACH page. The landing autopilot flies its own slope.",
            new AcceptableValueRange<float>(IlsGuidance.MinSlope, IlsGuidance.MaxSlope));

        SettingsSection keys = ctx.Settings("Keys");
        HoldKeys = new[]
        {
            keys.Shortcut("AutopilotLevel", KeyboardShortcut.Empty, "Engages the autopilot wings level hold. Unbound by default."),
            keys.Shortcut("AutopilotHeading", KeyboardShortcut.Empty, "Engages the autopilot heading hold. Unbound by default."),
            keys.Shortcut("AutopilotAltitude", KeyboardShortcut.Empty, "Engages the autopilot altitude hold. Unbound by default."),
            keys.Shortcut("AutopilotVerticalSpeed", KeyboardShortcut.Empty, "Engages the autopilot vertical speed hold. Unbound by default."),
            keys.Shortcut("AutopilotSpeed", KeyboardShortcut.Empty, "Engages the autopilot speed hold. Unbound by default."),
            keys.Shortcut("AutopilotOff", KeyboardShortcut.Empty, "Disengages the autopilot holds. Unbound by default."),
        };
    }

    public float Slope => IlsGuidance.ClampSlope(GlideslopeDegrees.Value);
}

internal sealed class CockpitControlsSettings
{
    public ConfigEntry<KeyCode> AceRadialKey { get; }
    public ConfigEntry<bool> OnRadialBinding { get; }
    public ConfigEntry<KeyCode> ChaffKey { get; }
    public ConfigEntry<bool> CinematicCamera { get; }

    public CockpitControlsSettings(ModuleContext ctx)
    {
        SettingsSection autopilot = ctx.Settings("Autopilot");
        OnRadialBinding = autopilot.ClientToggle("InteractionMenuOnRadialBinding", true,
            "When on (default), the interaction menu takes the game's Radial Menu binding (HOTAS or gamepad button) and the native wheel stays closed, " +
            "so entries other mods add to the native wheel are unavailable. When off, the game's Radial Menu binding opens the game's own wheel, " +
            "and the interaction menu opens only on AceRadialKey.",
            MfdStrings.Settings.PadOpensCMenu,
            MfdStrings.Options.CockpitInteractionMenuOnRadialBindingTip,
            SettingsTab.Hud, "CONTROLLER");
        AceRadialKey = autopilot.Key("AceRadialKey", KeyCode.C,
            "Keyboard key that opens the interaction menu at once (default C; None disables the key). " +
            "Also set from SET > THIS PILOT > HUD > KEYS or the mission prompt's CONTROLS card. " +
            "Tap it to keep the menu open for clicks, or hold it, point at a row and release.",
            MfdStrings.Settings.MenuKey,
            MfdStrings.Options.CockpitAceRadialKeyTip,
            onPrompt: true);
        ChaffKey = autopilot.Key("ChaffKey", KeyCode.None,
            "Keyboard key that pops one chaff salvo (default None; use the countermeasure button or the interaction menu instead).",
            MfdStrings.Settings.ChaffKey,
            MfdStrings.Options.CockpitChaffKeyTip,
            onPrompt: true);
        CinematicCamera = autopilot.Toggle("CinematicCamera", true,
            "When on (default), Switch View cycles cockpit, external, cinematic. When off, the cinematic camera is skipped and external returns to the cockpit. " +
            "Also toggled in the interaction menu (VIEW > CINEMATIC CAMERA).");
    }
}

/// <summary>
/// Config entries of the mod HUD (section TacBoard): board layout, scale, declutter, alerts, AR markers and event feed
/// filters, plus the GAME / LIGHT / FULL look presets.
/// </summary>
internal sealed class HudSettings
{
    private const string Section = "TacBoard";

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<BoardLayout> Layout { get; }
    public ConfigEntry<HudSpan> Span { get; }
    public ConfigEntry<float> Scale { get; }
    public ConfigEntry<BoardDeclutter> Declutter { get; }
    public ConfigEntry<float> Shade { get; }
    public ConfigEntry<BoardScopeMode> ScopeMode { get; }
    public ConfigEntry<bool> ShowStores { get; }
    public ConfigEntry<bool> PageMissileCam { get; }
    public ConfigEntry<bool> TargetCam { get; }
    public ConfigEntry<bool> ChaseCam { get; }
    public ConfigEntry<bool> ShowLamps { get; }
    public ConfigEntry<bool> ShowGauges { get; }
    public ConfigEntry<bool> ShowTicker { get; }
    public ConfigEntry<bool> ShowSystems { get; }
    public ConfigEntry<bool> Sway { get; }
    public ConfigEntry<bool> Corners { get; }
    public ConfigEntry<bool> CentreAlerts { get; }
    public ConfigEntry<bool> ArMissiles { get; }
    public ConfigEntry<bool> ArBeacons { get; }
    public ConfigEntry<bool> HudFx { get; }
    public ConfigEntry<bool> Brow { get; }
    public ConfigEntry<bool> Arcs { get; }
    public ConfigEntry<bool> Boot { get; }
    public ConfigEntry<bool> Reactive { get; }
    public ConfigEntry<float> VisorSound { get; }
    public ConfigEntry<float> TextEdge { get; }
    public ConfigEntry<KeyCode> FocusKey { get; }

    // Event log filter: one toggle per message class; INFO always shows.
    private static readonly (EventClass Class, string Key, string Label, string Help)[] FeedKinds =
    {
        (EventClass.Kill, "FeedKills", "KILLS", "Destroyed and shot-down messages."),
        (EventClass.Intcp, "FeedIntercepts", "INTERCEPTS", "Missile and shell intercept messages."),
        (EventClass.Demo, "FeedDemolitions", "DEMOLITIONS", "Demolished and collapsed buildings."),
        (EventClass.Crash, "FeedCrashes", "CRASHES", "Aircraft crash messages."),
        (EventClass.Capt, "FeedCaptures", "CAPTURES", "Captured airbases and objectives."),
        (EventClass.Net, "FeedPlayers", "JOINS / LEAVES", "Players joining or leaving the server."),
        (EventClass.Comm, "FeedChat", "CHAT", "Chat and radio lines."),
    };
    private readonly ConfigEntry<bool>[] feedShow = new ConfigEntry<bool>[FeedKinds.Length];

    private readonly ConfigEntryBase[] allEntries;

    public HudSettings(ModuleContext ctx)
    {
        SettingsSection tac = ctx.Settings(Section);
        BoardOptions d = BoardOptions.Default;

        Enabled = tac.Toggle("Enabled", d.Enabled,
            "Show the Tac Board: a stores strip and a threat card under the game's weapon panel, plus the left-side comms plate and advisory line.");
        Layout = tac.Entry("Layout", d.Layout, "Default style: Wide (bar across the top) or Stack (column down the right). The other styles keep one column under the game's weapon panel.");
        Scale = tac.Entry("Scale", d.Scale,
            "Panel scale relative to the 1080p baseline (0.60 to 1.40; default 0.85). " +
            "Changeable in flight from SET > THIS PILOT > HUD > BOARD.",
            new AcceptableValueRange<float>(BoardOptions.ScaleMin, BoardOptions.ScaleMax));
        Declutter = tac.Entry("Declutter", BoardDeclutter.Full,
            "HUD and HMD declutter level: Full, Lean (Combat), or Minimal (Clean).");
        Shade = tac.Entry("Shade", d.Shade,
            "Soft extra shade behind the left column (0 off to 1; default 0). Vanilla+ text plates are always on; the Default style has none.",
            new AcceptableValueRange<float>(0f, 1f));
        ScopeMode = tac.Entry("ScopeMode", d.ScopeMode,
            "Auto (default) opens the threat card on a radar lock or an inbound missile (6 s hold), otherwise the strike card. Off hides it.");
        if (ScopeMode.Value != BoardScopeMode.Off) ScopeMode.Value = BoardScopeMode.Auto;
        ShowStores = tac.Toggle("ShowStores", d.ShowStores, "Show the stores strip (every station and countermeasure) under the game's weapon panel.");
        PageMissileCam = tac.ClientToggle("PageMissileCam", d.PageMissileCam,
            "Show the seeker view card of your last missile in flight in the bottom-right corner.",
            MfdStrings.Settings.MissileCam,
            MfdStrings.Options.CockpitPageMissileCamTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        TargetCam = tac.ClientToggle("TargetCam", true,
            "Show the native target camera feed in a bottom-right visor card when locked onto a target or in third person.",
            MfdStrings.Settings.TargetCam,
            MfdStrings.Options.CockpitTargetCamTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        ChaseCam = tac.ClientToggle("ChaseCam", true,
            "Third-person view of your own aircraft uses the mod's smoothed chase camera (on) or the game's vanilla orbit camera (off).",
            MfdStrings.Settings.ChaseCam,
            MfdStrings.Options.CockpitChaseCamTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        ShowLamps = tac.Toggle("ShowLamps", d.ShowLamps, "Show the status lamps (RWR, fuel, gear, radar, NVG, hover, FA) on the Default Tac Board.");
        ShowGauges = tac.Toggle("ShowGauges", d.ShowGauges, "Show the flight gauges (G-load, autopilot mode, radio) on the Default Tac Board.");
        ShowTicker = tac.Toggle("ShowTicker", d.ShowTicker, "Show the single-line notice ticker for incoming warnings and mod status.");
        ShowSystems = tac.Toggle("ShowSystems", d.ShowSystems, "In the Default style, show the airframe schematic and fuel / wind / weather block on the Tac Board.");
        Sway = tac.Toggle("Sway", d.Sway,
            "Sway the HUD with G-load and turn lag, as if mounted on your helmet. The Default style sways the board and left column; the other styles sway only the AoA readout.");
        Corners = tac.Toggle("Corners", d.Corners, "Draw the advisory line, the route card plate and the map north tick.");
        CentreAlerts = tac.Toggle("CentreAlerts", d.CentreAlerts,
            "Draw the warning banner at the top centre (PULL UP, MISSILE, FIRE, ENGINE OUT; LOCKED and BINGO FUEL shrink to a chip after 4 s), " +
            "the threat ring and hit / miss callouts.");
        ArMissiles = tac.Toggle("ArMissiles", d.ArMissiles,
            "In cockpit view, project bearing and time-to-impact markers onto inbound missiles and radar locks.");
        ArBeacons = tac.Toggle("ArBeacons", d.ArBeacons,
            "Show the active NAV waypoint with range and time, the active objective and a home marker when damaged or low on fuel.");
        HudFx = tac.Toggle("HudFx", d.HudFx, "World-space hit and lock-break brackets around cues in cockpit view.");
        Brow = tac.Toggle("Brow", d.Brow, "Extended compass-tape bearing ticks and visor callsign / airframe rim line.");
        Arcs = tac.Toggle("Arcs", d.Arcs, "Add joker and bingo ticks to the game's fuel gauge.");
        Boot = tac.Toggle("Boot", d.Boot, "Mod HUD start-up: on a cold start the blocks stay dark until the game's helmet HUD starts, then unfold with it; air starts and EMP recovery play the same unfold.");
        Reactive = tac.Toggle("Reactive", d.Reactive, "Visor G-breath dimming, hit flashes, damage flicker and EMP glitch shaders.");
        VisorSound = tac.Entry("VisorSound", d.VisorSound,
            "Volume for subtle visor audio cues (boot chimes, glitch static, warning ticks; 0 mutes).",
            new AcceptableValueRange<float>(0f, 1f));
        TextEdge = tac.Entry("TextEdge", d.TextEdge,
            "Dark outline width around HUD text for contrast over bright skies (0 to 0.25).",
            new AcceptableValueRange<float>(0f, BoardOptions.TextEdgeMax));
        FocusKey = tac.Key("FocusKey", KeyCode.Z,
            "Focus mode: switches the whole HUD off and on again; only a faint dot stays where the nose points. None disables the key.",
            MfdStrings.Settings.FocusKey, "Switches the whole HUD off, only a faint aiming dot stays. Warnings are then only heard.", onPrompt: true);

        for (int i = 0; i < FeedKinds.Length; i++)
            feedShow[i] = tac.ClientToggle(FeedKinds[i].Key, true,
                "Show " + FeedKinds[i].Label.ToLowerInvariant() + " in the event log (Default HUD style). Messages naming you always show.",
                FeedKinds[i].Label, FeedKinds[i].Help + " Messages naming you always show.",
                SettingsTab.Hud, "EVENT FEED");

        Span = tac.Entry("InstrumentSpan", HudSpan.Full,
            "Keep the instrument columns at the screen edges (Full), or bring them inside a centered 21:9 (Cinema) or 16:9 (Standard) area on wide displays.");

        VanillaHudStyle.SetEdge(TextEdge.Value);

        var baseEntries = new ConfigEntryBase[]
        {
            Enabled, Layout, Scale, Declutter, Shade, ScopeMode, ShowStores,
            PageMissileCam, TargetCam, ChaseCam,
            ShowLamps, ShowGauges, ShowTicker, ShowSystems, Sway, Corners, CentreAlerts,
            ArMissiles, ArBeacons, HudFx,
            Brow, Arcs, Boot, Reactive, VisorSound, TextEdge, Span,
        };
        allEntries = new ConfigEntryBase[baseEntries.Length + feedShow.Length];
        Array.Copy(baseEntries, 0, allEntries, 0, baseEntries.Length);
        Array.Copy(feedShow, 0, allEntries, baseEntries.Length, feedShow.Length);
    }

    public void Snapshot(ref BoardOptions into)
    {
        into.Enabled = Enabled.Value;
        into.Layout = Layout.Value;
        into.Scale = Scale.Value;
        into.Declutter = Declutter.Value;
        into.Shade = Shade.Value;
        into.ScopeMode = ScopeMode.Value;
        into.ShowStores = ShowStores.Value;
        into.PageMissileCam = PageMissileCam.Value;
        into.ShowLamps = ShowLamps.Value;
        into.ShowGauges = ShowGauges.Value;
        into.ShowTicker = ShowTicker.Value;
        into.ShowSystems = ShowSystems.Value;
        into.Sway = Sway.Value;
        into.Corners = Corners.Value;
        into.CentreAlerts = CentreAlerts.Value;
        into.ArMissiles = ArMissiles.Value;
        into.ArBeacons = ArBeacons.Value;
        into.HudFx = HudFx.Value;
        into.Brow = Brow.Value;
        into.Arcs = Arcs.Value;
        into.Boot = Boot.Value;
        into.Reactive = Reactive.Value;
        into.VisorSound = VisorSound.Value;
        into.TextEdge = TextEdge.Value;
        into.FeedHidden = 0;
        for (int i = 0; i < FeedKinds.Length; i++) if (!feedShow[i].Value) into.FeedHidden |= 1 << (int)FeedKinds[i].Class;
        into.Sanitize();
    }

    public TacBoardProfile CreateProfile() => new TacBoardProfile
    {
        GetEnabled = () => Enabled.Value,
        SetEnabled = v => Enabled.Value = v,
        GetLayout = () => Layout.Value,
        SetLayout = v => Layout.Value = v,
        GetSpan = () => Span.Value,
        SetSpan = v => Span.Value = v,
        GetScale = () => Scale.Value,
        SetScale = v => Scale.Value = v,
        GetDeclutter = () => Declutter.Value,
        SetDeclutter = v => Declutter.Value = v,
        GetShade = () => Shade.Value,
        SetShade = v => Shade.Value = v,
        GetScopeMode = () => ScopeMode.Value,
        SetScopeMode = v => ScopeMode.Value = v == BoardScopeMode.Off ? BoardScopeMode.Off : BoardScopeMode.Auto,
        GetShowStores = () => ShowStores.Value,
        SetShowStores = v => ShowStores.Value = v,
        GetPageMissileCam = () => PageMissileCam.Value,
        SetPageMissileCam = v => PageMissileCam.Value = v,
        GetShowLamps = () => ShowLamps.Value,
        SetShowLamps = v => ShowLamps.Value = v,
        GetShowGauges = () => ShowGauges.Value,
        SetShowGauges = v => ShowGauges.Value = v,
        GetShowTicker = () => ShowTicker.Value,
        SetShowTicker = v => ShowTicker.Value = v,
        GetShowSystems = () => ShowSystems.Value,
        SetShowSystems = v => ShowSystems.Value = v,
        GetSway = () => Sway.Value,
        SetSway = v => Sway.Value = v,
        GetCorners = () => Corners.Value,
        SetCorners = v => Corners.Value = v,
        GetCentreAlerts = () => CentreAlerts.Value,
        SetCentreAlerts = v => CentreAlerts.Value = v,
        GetArMissiles = () => ArMissiles.Value,
        SetArMissiles = v => ArMissiles.Value = v,
        GetArBeacons = () => ArBeacons.Value,
        SetArBeacons = v => ArBeacons.Value = v,
        GetHudFx = () => HudFx.Value,
        SetHudFx = v => HudFx.Value = v,
        GetBrow = () => Brow.Value,
        SetBrow = v => Brow.Value = v,
        GetArcs = () => Arcs.Value,
        SetArcs = v => Arcs.Value = v,
        GetBoot = () => Boot.Value,
        SetBoot = v => Boot.Value = v,
        GetReactive = () => Reactive.Value,
        SetReactive = v => Reactive.Value = v,
        GetVisorSound = () => VisorSound.Value,
        SetVisorSound = v => VisorSound.Value = v,
        GetTextEdge = () => TextEdge.Value,
        SetTextEdge = v => { TextEdge.Value = v; VanillaHudStyle.SetEdge(TextEdge.Value); },
        GetLook = () => Look,
        SetLook = v => Look = v,
        OnResetToDefaults = ResetToDefaults,
    };

    public void ResetToDefaults()
    {
        Batch(() => { foreach (ConfigEntryBase entry in allEntries) entry.BoxedValue = entry.DefaultValue; });
        VanillaHudStyle.SetEdge(TextEdge.Value);
    }

    /// <summary>SET > HUD "MOD HUD": 0 GAME draws none of the mod's cockpit HUD, 1 LIGHT the parts marked true below,
    /// 2 FULL all of them; -1 when the pilot picked parts one by one.</summary>
    public int Look
    {
        get
        {
            for (int look = 0; look < 3; look++) if (Matches(look)) return look;
            return -1;
        }
        set => Batch(() =>
        {
            foreach ((ConfigEntry<bool> part, bool light) in Drawn) part.Value = Draws(value, light);
            if (value == 0) return; // the board is off; what it would show stays as the pilot left it
            foreach (ConfigEntry<bool> part in BoardParts) part.Value = true;
            Declutter.Value = value == 1 ? BoardDeclutter.Lean : BoardDeclutter.Full;
        });
    }

    private (ConfigEntry<bool> Part, bool Light)[] Drawn => drawn ??= new[]
    {
        (Enabled, true), (Corners, true), (CentreAlerts, true), (ArMissiles, true), (ArBeacons, true), (TargetCam, true),
        (PageMissileCam, false), (HudFx, false), (Brow, false), (Arcs, false), (Boot, false), (Reactive, false), (Sway, false),
    };
    private ConfigEntry<bool>[] BoardParts => boardParts ??= new[] { ShowStores, ShowLamps, ShowGauges, ShowTicker, ShowSystems };
    private (ConfigEntry<bool> Part, bool Light)[] drawn;
    private ConfigEntry<bool>[] boardParts;

    private static bool Draws(int look, bool light) => look == 2 || (look == 1 && light);

    private bool Matches(int look)
    {
        foreach ((ConfigEntry<bool> part, bool light) in Drawn) if (part.Value != Draws(look, light)) return false;
        if (look == 0) return true;
        foreach (ConfigEntry<bool> part in BoardParts) if (!part.Value) return false;
        return Declutter.Value == (look == 1 ? BoardDeclutter.Lean : BoardDeclutter.Full);
    }

    private void Batch(Action write)
    {
        ConfigFile file = Enabled.ConfigFile;
        bool save = file != null && file.SaveOnConfigSet;
        if (file != null) file.SaveOnConfigSet = false;
        try { write(); }
        finally
        {
            if (file != null) file.SaveOnConfigSet = save;
        }
        if (save) file.Save();
    }
}

internal enum MsaaCap { Game = 0, X4 = 4, X2 = 2, Off = 1 }

/// <summary>
/// Config entries for client frame rate savings: the unified Game/CPU Optimization slider ([Performance] OptimizationLevel),
/// adaptive frame-budget relief, display hardware caps (MSAA, Render Scale, Lighter Logs), and legacy tuning compatibility keys.
/// </summary>
internal sealed class PerformanceSettings
{
    public ConfigEntry<OptimizationTier> OptimizationLevel { get; }
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> BackgroundFpsCap { get; }
    public ConfigEntry<FxQualityOverride> FxQuality { get; }
    public ConfigEntry<bool> LodBiasFloor { get; }
    public ConfigEntry<bool> ShadowDistanceCap { get; }
    public ConfigEntry<ShadowCascadeCap> ShadowCascades { get; }
    public ConfigEntry<bool> NoShadows { get; }
    public ConfigEntry<bool> DetailCap { get; }
    public ConfigEntry<bool> RenderScaleCap { get; }
    public ConfigEntry<MsaaCap> AntiAliasingCap { get; }
    public ConfigEntry<float> RenderScale { get; }
    public ConfigEntry<UpscalerFilterCap> UpscalerFilter { get; }
    public ConfigEntry<bool> QuietUnityLogs { get; }
    public ConfigEntry<bool> SkipRemoteTurretSearch { get; }
    public ConfigEntry<bool> ThinDistantTracers { get; }
    public ConfigEntry<bool> SleepDistantUnits { get; }

    public PerformanceSettings(ModuleContext ctx)
    {
        SettingsSection perf = ctx.Settings("Performance");
        Func<string> dlssManaged = () => DlssService.IsSrActive ? MfdStrings.SettingsUi.ManagedByDlss : null;

        OptimizationLevel = perf.Entry("OptimizationLevel", VisualProfile.DefaultOptimization,
            "Progressive game & CPU optimization tier (Off, Light, Balanced, Aggressive, MaxFps). " +
            "Scales distant unit sleep, particle/light culling, HUD/minimap cadence, unit detail, and base-game caps. " +
            "Zero-tradeoff leak & bug fixes stay active even at Off.");

        Enabled = perf.ClientToggle("Enabled", true,
            "Adapt only Boscali-owned cosmetic effects after sustained slow flight frames. " +
            "Never changes game physics, camera distance, or graphics quality. " +
            "Applies during the current mission; no restart required.",
            MfdStrings.Settings.AdaptiveFx,
            MfdStrings.Options.CockpitEnabledTip,
            SettingsTab.Performance, "FRAME BUDGET", ClientPreset.Saver);

        BackgroundFpsCap = perf.ClientToggle("BackgroundFpsCap", true,
            "Throttle rendering to 1/6 frame rate while the game window is unfocused using OnDemandRendering. " +
            "Simulation and multiplayer networking keep running at full rate. Restored on focus.",
            MfdStrings.Settings.BackgroundFpsCap,
            MfdStrings.Options.CockpitBackgroundFpsCapTip,
            SettingsTab.Performance, "FRAME BUDGET", new bool?[] { true, true, true });

        FxQuality = perf.Entry("FxQuality", FxQualityOverride.Game,
            "Legacy effect budget override (driven by [Effects] VisualQuality; kept for config compatibility).");

        // Legacy performance-cap keys collapsed into [Performance] OptimizationLevel; kept bound for ConfigKeyTripwireTests.
        LodBiasFloor = perf.Entry("LodBiasFloor", false,
            "Legacy LOD bias cap override (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        ShadowDistanceCap = perf.Entry("ShadowDistanceCap", false,
            "Legacy shadow distance cap override (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        ShadowCascades = perf.ClientChoice("ShadowCascades", ShadowCascadeCap.Game,
            "Client-local Unity tuning that caps the number of sun shadow cascades (Game leaves it alone, 2 or 1). " +
            "Cuts shadow rendering submission work on large battles. Restored when set back to Game.",
            MfdStrings.Settings.ShadowCascades,
            MfdStrings.Options.CockpitShadowCascadesTip,
            new[] { MfdStrings.Settings.Game, "2", "1" },
            SettingsTab.Performance, "BASE GAME",
            presets: new ShadowCascadeCap?[] { ShadowCascadeCap.Game, ShadowCascadeCap.Game, ShadowCascadeCap.One },
            values: new[] { ShadowCascadeCap.Game, ShadowCascadeCap.Two, ShadowCascadeCap.One });

        NoShadows = perf.Entry("NoShadows", false,
            "Legacy disable-shadows override (kept for config compatibility; set via .cfg / F1 Expert mode if desired).");

        DetailCap = perf.Entry("DetailCap", false,
            "Legacy grass/tree detail cap override (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        AntiAliasingCap = perf.ClientChoice("AntiAliasingCap", MsaaCap.Game,
            "Client-local Unity tuning that sets at most this many MSAA samples, whatever the game's anti-aliasing menu says " +
            "(Game leaves it alone). Measured in Escalation at 1080p: 8x to 4x saves about 1.2 ms a frame, 8x to 2x about 2.1 ms. " +
            "Never raises the game's setting. Restored when set back to Game. Applies immediately.",
            MfdStrings.Settings.MsaaCap,
            MfdStrings.Options.CockpitAntiAliasingCapTip,
            new[] { MfdStrings.Settings.Game, MfdStrings.Settings.Value4x, MfdStrings.Settings.Value2x, MfdStrings.Settings.Off },
            SettingsTab.Performance, "BASE GAME",
            presets: new MsaaCap?[] { MsaaCap.Game, MsaaCap.Game, MsaaCap.Off },
            values: new[] { MsaaCap.Game, MsaaCap.X4, MsaaCap.X2, MsaaCap.Off },
            gate: dlssManaged);

        RenderScaleCap = perf.ClientToggle("RenderScaleCap", false,
            "Client-local Unity tuning that renders the 3D scene at most at RenderScale resolution and upscales it. " +
            "The screen-overlay HUD stays sharp. Restored when switched off. " +
            "Applies immediately; no restart required.",
            MfdStrings.Settings.RenderScale,
            MfdStrings.Options.CockpitRenderScaleCapTip,
            out ClientSettingToggle scaleToggle,
            SettingsTab.Performance, "BASE GAME", ClientPreset.LastResort, gate: dlssManaged);

        RenderScale = perf.ClientLevel("RenderScale", 0.8f,
            "Share of the screen resolution the 3D scene renders at while RenderScaleCap " +
            "is on (0.8 = 80%). Lower is faster and softer. Applies immediately.",
            0.5f, 1f, 0.05f,
            MfdStrings.Settings.Resolution,
            MfdStrings.Options.CockpitRenderScaleTip,
            SettingsTab.Performance, "BASE GAME", requires: scaleToggle, gate: dlssManaged,
            presets: new float?[] { null, null, 0.75f });

        UpscalerFilter = perf.ClientChoice("UpscalerFilter", UpscalerFilterCap.Auto,
            "URP 17 upscaling filter used when RenderScaleCap is on and DLSS is inactive. " +
            "STP falls back to FSR when unsupported. Restored when off or when DLSS is active.",
            MfdStrings.Settings.UpscalerFilter,
            MfdStrings.Options.CockpitUpscalerFilterTip,
            new[]
            {
                MfdStrings.Settings.UpscalerAuto,
                MfdStrings.Settings.UpscalerLinear,
                MfdStrings.Settings.UpscalerFsr,
                MfdStrings.Settings.UpscalerStp,
            },
            SettingsTab.Performance, "BASE GAME",
            requires: scaleToggle,
            presets: new UpscalerFilterCap?[] { UpscalerFilterCap.Auto, UpscalerFilterCap.Auto, UpscalerFilterCap.Stp },
            values: new[] { UpscalerFilterCap.Auto, UpscalerFilterCap.Linear, UpscalerFilterCap.Fsr, UpscalerFilterCap.Stp },
            gate: dlssManaged,
            visible: () => !DlssService.IsSrActive);

        QuietUnityLogs = perf.ClientToggle("QuietUnityLogs", false,
            "Skip stack trace generation for ordinary Unity logs and warnings. Messages still appear; " +
            "error, exception and assertion diagnostics are unchanged. Restored when switched off.",
            MfdStrings.Settings.LighterLogs,
            MfdStrings.Options.CockpitQuietUnityLogsTip,
            SettingsTab.Performance, "BASE GAME", ClientPreset.LastResort);

        SkipRemoteTurretSearch = perf.Entry("SkipRemoteTurretSearch", true,
            "Legacy remote turret datalink skip switch (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        ThinDistantTracers = perf.Entry("ThinDistantTracers", true,
            "Legacy distant tracer thinning switch (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        SleepDistantUnits = perf.Entry("SleepDistantUnits", false,
            "Legacy distant unit presentation sleep switch (driven by [Performance] OptimizationLevel; kept for config compatibility).");

        FxBus.SetOptimizationTier(OptimizationLevel.Value);
        EventHandler onOptChanged = (_, __) => FxBus.SetOptimizationTier(OptimizationLevel.Value);
        OptimizationLevel.SettingChanged += onOptChanged;
        ctx.OnTeardown(() => OptimizationLevel.SettingChanged -= onOptChanged);
    }
}

internal sealed class QoLSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> ObservationEnabled { get; }
    public ConfigEntry<KeyCode> MarkCameraKey { get; }
    public ConfigEntry<bool> GunAimAssist { get; }
    public ConfigEntry<bool> AllowGunAimAssist { get; }
    public ConfigEntry<bool> SkipEmptyWeapons { get; }
    public ConfigEntry<bool> SeparateSpeedbrake { get; }
    public ConfigEntry<KeyCode> SpeedbrakeKey { get; }
    public ConfigEntry<string> SpeedbrakeHotas { get; }

    public QoLSettings(ModuleContext ctx)
    {
        SettingsSection qol = ctx.Settings("QoL");
        Enabled = qol.Toggle("Enabled", true,
            "Enable local quality-of-life features at startup, independently of Support and Progression.");
        ObservationEnabled = qol.Toggle("CameraMarks", true,
            "Enable F8 HMD markpoint (MK1) boresight capture.");
        MarkCameraKey = qol.Key("MarkCameraKey", KeyCode.F8,
            "Drop an HMD markpoint (MK1) along boresight or active target camera; ignores text entry and pause.",
            MfdStrings.Settings.MarkKey,
            MfdStrings.Options.CockpitMarkCameraKeyTip,
            onPrompt: false);
        GunAimAssist = qol.ClientToggle("GunAimAssist", false,
            "Steers fixed guns toward the lead pipper when you are already close. Strong stick input overrides the assist. Applies immediately.",
            MfdStrings.Settings.GunAimAssist,
            MfdStrings.Options.CockpitGunAimAssistTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        AllowGunAimAssist = qol.HostToggle(1, "AllowGunAimAssist", true,
            "Let pilots use the gun aim assist. When off, nobody in the session gets it, whatever their own setting. Host-authoritative.",
            MfdStrings.Settings.GunAimAssist,
            MfdStrings.Options.CockpitAllowGunAimAssistTip,
            tableSection: "COMBAT");
        SkipEmptyWeapons = qol.ClientToggle("SkipEmptyWeapons", true,
            "Next and previous weapon pass over stations that have nothing left. When all are empty the switch works as in the stock game.",
            MfdStrings.Settings.SkipEmptyWeapons,
            "Next and previous weapon pass over stations that have nothing left.",
            SettingsTab.Hud, "FLIGHT AIDS");
        SeparateSpeedbrake = qol.ClientToggle("OwnSpeedbrakeControl", true,
            "Client-local quality-of-life speedbrake. When on, hold the speedbrake key, the F1 HOTAS button or both controller triggers " +
            "to deploy your own aircraft's speedbrake regardless of throttle position, and it no longer opens with the stock throttle-linked airbrake. " +
            "When off, or while no key, button or pair of controller triggers is there to hold it, the stock airbrake behavior is unchanged.",
            MfdStrings.Settings.SeparateSpeedbrake,
            MfdStrings.Options.CockpitSeparateSpeedbrakeTip,
            SettingsTab.Hud, "FLIGHT AIDS");
        SpeedbrakeKey = qol.Key("SpeedbrakeKey", KeyCode.None,
            "Keyboard key that holds the separate speedbrake open (default None; use the F1 HOTAS button or both controller triggers instead).",
            MfdStrings.Settings.SpeedbrakeKey,
            MfdStrings.Options.CockpitSpeedbrakeKeyTip,
            onPrompt: false);
        SpeedbrakeHotas = ctx.Registry.File.Bind("QoL", "SpeedbrakeHotas", "", new ConfigDescription(
            "F1-only HOTAS button that holds the separate speedbrake open while held, as device:button (for example Joystick:3, or any:3). " +
            "Leave empty for none. Holding both controller triggers on one stick also holds it.",
            null,
            new ConfigurationManagerAttributes { Category = "QoL", DispName = "Speedbrake HOTAS button", Order = 26 }));
    }
}

/// <summary>
/// Config entries for the arcade mouse-aim flight director: enable toggle, feel preset, sensitivity, vertical inversion,
/// auto-level, override sync, envelope limiter, reticle display, and free-look/toggle hotkeys.
/// </summary>
internal sealed class MouseAimSettings
{
    public readonly ConfigEntry<bool> Enabled;
    public readonly ConfigEntry<MouseAimPreset> Preset;
    public readonly ConfigEntry<float> Sensitivity;
    public readonly ConfigEntry<bool> InvertY;
    public readonly ConfigEntry<MouseAimAutoLevel> AutoLevel;
    public readonly ConfigEntry<MouseAimOverrideSync> OverrideSync;
    public readonly ConfigEntry<bool> EnvelopeLimit;
    public readonly ConfigEntry<MouseAimReticleStyle> ReticleStyle;
    public readonly ConfigEntry<float> ReticleOpacity;
    public readonly ConfigEntry<KeyCode> FreeLookKey;
    public readonly ConfigEntry<KeyCode> ToggleKey;

    public MouseAimSettings(ModuleContext ctx)
    {
        SettingsSection mouse = ctx.Settings("MouseAim");
        MouseAimConfig d = MouseAimConfig.Default;

        Enabled = mouse.ClientToggle("Enabled", d.Enabled,
            "Enable arcade mouse-aim flight control: point the cursor where you want to fly and the instructor coordinates roll, pitch and yaw. Manual keyboard or HOTAS input always overrides. Applies immediately.",
            MfdStrings.Settings.MouseAim,
            MfdStrings.Options.MouseAimEnabledTip,
            out ClientSettingToggle enabledRow,
            SettingsTab.Hud, "MOUSE AIM");

        Preset = mouse.ClientChoice("Preset", d.Preset,
            "Overall instructor feel preset: Fighter (crisp and aggressive), Balanced (default), or Smooth (softer turns and fine aim).",
            MfdStrings.Settings.MouseAimPreset,
            MfdStrings.Options.MouseAimPresetTip,
            new[] { MfdStrings.Settings.MouseAimPresetFighter, MfdStrings.Settings.MouseAimPresetBalanced, MfdStrings.Settings.MouseAimPresetSmooth },
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        Sensitivity = mouse.ClientLevel("Sensitivity", d.Sensitivity,
            "Mouse aim turn sensitivity multiplier (0.25 to 2.50; default 1.00). Scales automatically with camera zoom FOV.",
            0.25f, 2.50f, 0.05f,
            MfdStrings.Settings.MouseAimSensitivity,
            MfdStrings.Options.MouseAimSensitivityTip,
            SettingsTab.Hud, "MOUSE AIM",
            format: v => AvNum.Fixed(v, 2) + "x",
            requires: enabledRow, ringGroup: "mouse-aim-sens");

        AutoLevel = mouse.ClientChoice("AutoLevel", d.AutoLevel,
            "How wings level after a turn: Off holds any bank angle, Gentle levels shallow banks while preserving steep turns and inverted flight, Horizon always levels back upright.",
            MfdStrings.Settings.MouseAimAutoLevel,
            MfdStrings.Options.MouseAimAutoLevelTip,
            new[] { MfdStrings.Settings.Off, MfdStrings.Settings.MouseAimAutoLevelGentle, MfdStrings.Settings.MouseAimAutoLevelHorizon },
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        OverrideSync = mouse.ClientChoice("OverrideSync", d.OverrideSync,
            "How the world aim target behaves during manual keyboard flight input: Smart follows your nose on pitch or yaw and holds aim on roll, FollowNose always tracks your nose, HoldAim keeps the world aim point fixed.",
            MfdStrings.Settings.MouseAimOverrideSync,
            MfdStrings.Options.MouseAimOverrideSyncTip,
            new[] { MfdStrings.Settings.MouseAimOverrideSmart, MfdStrings.Settings.MouseAimOverrideFollowNose, MfdStrings.Settings.MouseAimOverrideHoldAim },
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        InvertY = mouse.ClientToggle("InvertY", d.InvertY,
            "Reverse vertical mouse aim so pulling the mouse down aims the nose up. Applies immediately.",
            MfdStrings.Settings.MouseAimInvertY,
            MfdStrings.Options.MouseAimInvertYTip,
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        EnvelopeLimit = mouse.ClientToggle("EnvelopeLimit", d.EnvelopeLimit,
            "Progressively cap instructor pitch demand near critical AoA and G limits, with automatic stall recovery. Manual keyboard pitch always bypasses the limiter.",
            MfdStrings.Settings.MouseAimEnvelopeLimit,
            MfdStrings.Options.MouseAimEnvelopeLimitTip,
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        ReticleStyle = mouse.ClientChoice("ReticleStyle", d.ReticleStyle,
            "HUD aim reticle style while mouse aim is active: Tactical (corner arcs, tether and envelope cues), Minimal (clean brackets only), or Off.",
            MfdStrings.Settings.MouseAimReticleStyle,
            MfdStrings.Options.MouseAimReticleStyleTip,
            new[] { MfdStrings.Settings.MouseAimReticleTactical, MfdStrings.Settings.MouseAimReticleMinimal, MfdStrings.Settings.Off },
            SettingsTab.Hud, "MOUSE AIM", requires: enabledRow);

        ConfigEntry<MouseAimReticleStyle> reticleEntry = ReticleStyle;
        ReticleOpacity = mouse.ClientLevel("ReticleOpacity", d.ReticleOpacity,
            "Opacity of the mouse aim reticle and cues on the HUD (0.20 to 1.00; default 0.85).",
            0.20f, 1.00f, 0.05f,
            MfdStrings.Settings.MouseAimReticleOpacity,
            MfdStrings.Options.MouseAimReticleOpacityTip,
            SettingsTab.Hud, "MOUSE AIM",
            format: v => AvNum.Percent(v),
            requires: enabledRow, ringGroup: "mouse-aim-hud",
            visible: () => reticleEntry.Value != MouseAimReticleStyle.Off);

        FreeLookKey = mouse.Key("FreeLookKey", KeyCode.Mouse2,
            "Hold to look around freely while keeping your aircraft flying toward the locked aim point (default Mouse2 / middle mouse button; the game's Free Look binding also works).",
            MfdStrings.Settings.MouseAimFreeLookKey,
            MfdStrings.Options.MouseAimFreeLookKeyTip,
            onPrompt: false);

        ToggleKey = mouse.Key("ToggleKey", KeyCode.None,
            "Hotkey to toggle mouse aim mode on or off in flight (default None).",
            MfdStrings.Settings.MouseAimToggleKey,
            MfdStrings.Options.MouseAimToggleKeyTip,
            onPrompt: false);
    }

    public MouseAimConfig ToDomainConfig() => new MouseAimConfig
    {
        Enabled = Enabled.Value,
        Preset = Preset.Value,
        Sensitivity = Sensitivity.Value,
        InvertY = InvertY.Value,
        AutoLevel = AutoLevel.Value,
        OverrideSync = OverrideSync.Value,
        EnvelopeLimit = EnvelopeLimit.Value,
        ReticleStyle = ReticleStyle.Value,
        ReticleOpacity = ReticleOpacity.Value,
    };
}
