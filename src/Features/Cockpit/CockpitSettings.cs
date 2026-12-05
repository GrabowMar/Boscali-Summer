using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Features.Cockpit.Hud.Domain;
using BoscaliSummer.Features.Cockpit.Performance;

namespace BoscaliSummer.Features.Cockpit;

internal sealed class CockpitSettings
{
    public AutopilotSettings Autopilot { get; }
    public CockpitControlsSettings Controls { get; }
    public HudSettings Hud { get; }
    public PerformanceSettings Performance { get; }
    public QoLSettings QoL { get; }

    public CockpitSettings(ModuleContext ctx)
    {
        Autopilot = new AutopilotSettings(ctx);
        Controls = new CockpitControlsSettings(ctx);
        Hud = new HudSettings(ctx);
        Performance = new PerformanceSettings(ctx);
        QoL = new QoLSettings(ctx);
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
            "Your own aircraft's autopilot: the holds (LVL / HDG / ALT / VS / SPD / NAV, keys under [Keys] Autopilot*) and " +
            "AUTOLAND in the interaction menu. Client-local: flies only your aircraft, " +
            "never commands other aircraft, and yields to manual stick input.");
        IlsHud = autopilot.ClientToggle("IlsHud", true,
            "When landing gear is down near a field, show the APPROACH page (runway funnel, " +
            "localizer / glideslope, speed) on the HUD's TAC BOARD while you fly the approach by hand.",
            "ILS APPROACH",
            "Localizer, glideslope, crosswind and target speed on the approach page when gear is down.",
            SettingsTab.Hud, "FLIGHT AIDS");
        GlideslopeDegrees = autopilot.Entry("GlideslopeDegrees", IlsGuidance.DefaultSlope,
            "ILS glideslope angle in degrees for the hand-flown APPROACH page (the landing autopilot flies its own slope).",
            new AcceptableValueRange<float>(IlsGuidance.MinSlope, IlsGuidance.MaxSlope));

        SettingsSection keys = ctx.Settings("Keys");
        HoldKeys = new[]
        {
            keys.Shortcut("AutopilotLevel", KeyboardShortcut.Empty, "Autopilot: wings level. Unbound by default."),
            keys.Shortcut("AutopilotHeading", KeyboardShortcut.Empty, "Autopilot: hold heading. Unbound by default."),
            keys.Shortcut("AutopilotAltitude", KeyboardShortcut.Empty, "Autopilot: hold altitude. Unbound by default."),
            keys.Shortcut("AutopilotVerticalSpeed", KeyboardShortcut.Empty, "Autopilot: hold vertical speed. Unbound by default."),
            keys.Shortcut("AutopilotSpeed", KeyboardShortcut.Empty, "Autopilot: hold speed. Unbound by default."),
            keys.Shortcut("AutopilotOff", KeyboardShortcut.Empty, "Autopilot: disengage holds. Unbound by default."),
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
        OnRadialBinding = autopilot.ClientToggle("InteractionMenuOnRadialBinding", false,
            "Off (default): the game's Radial Menu binding opens the game's own wheel, and the interaction menu opens only on AceRadialKey. " +
            "On: the interaction menu takes that binding (HOTAS or gamepad button) and the native wheel stays closed; other mods that add " +
            "entries to the native wheel are then out of reach.",
            "PAD OPENS C MENU",
            "Hold the game's radial-menu button to open the Boscali interaction menu instead of the native wheel.",
            SettingsTab.Hud, "CONTROLLER");
        AceRadialKey = autopilot.Key("AceRadialKey", KeyCode.C,
            "Keyboard key that opens the interaction menu at once (default C; None closes this way in). " +
            "Also set from SET > THIS PILOT > HUD > KEYS or the mission prompt's CONTROLS card. " +
            "Tap it to keep the menu open for clicks, or hold it, point at a row and release.",
            "MENU KEY",
            "Opens the Boscali interaction menu. Rebindable in F1 (Autopilot > AceRadialKey).",
            onPrompt: true);
        ChaffKey = autopilot.Key("ChaffKey", KeyCode.None,
            "Keyboard key that pops one chaff salvo (default None: use the countermeasure button or the interaction menu).",
            "CHAFF KEY",
            "Pops chaff directly, whatever countermeasure is selected (leave unbound to share the flare key).",
            onPrompt: true);
        CinematicCamera = autopilot.Toggle("CinematicCamera", true,
            "On (default): Switch View goes cockpit, external, cinematic. Off: the cinematic camera is skipped and external goes straight back to the cockpit. " +
            "Also switched from the interaction menu (VIEW > CINEMATIC CAMERA).");
    }
}

internal sealed class HudSettings
{
    private const string Section = "TacBoard";

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<BoardLayout> Layout { get; }
    public ConfigEntry<float> Scale { get; }
    public ConfigEntry<float> Shade { get; }
    public ConfigEntry<BoardDeclutter> Declutter { get; }
    public ConfigEntry<BoardScopeMode> ScopeMode { get; }
    public ConfigEntry<bool> ShowStores { get; }
    public ConfigEntry<bool> PageMissileCam { get; }
    public ConfigEntry<bool> TargetCam { get; }
    public ConfigEntry<bool> ShowLamps { get; }
    public ConfigEntry<bool> ShowGauges { get; }
    public ConfigEntry<bool> ShowTicker { get; }
    public ConfigEntry<bool> ShowSystems { get; }
    public ConfigEntry<bool> Sway { get; }
    public ConfigEntry<bool> Corners { get; }
    public ConfigEntry<bool> CentreAlerts { get; }
    public ConfigEntry<bool> ArPath { get; }
    public ConfigEntry<bool> ArDomes { get; }
    public ConfigEntry<bool> ArMissiles { get; }
    public ConfigEntry<bool> ArBeacons { get; }
    public ConfigEntry<bool> HudFx { get; }
    public ConfigEntry<bool> Brow { get; }
    public ConfigEntry<bool> Arcs { get; }
    public ConfigEntry<bool> Boot { get; }
    public ConfigEntry<bool> Reactive { get; }
    public ConfigEntry<float> VisorSound { get; }
    public ConfigEntry<float> TextEdge { get; }

    private readonly ConfigEntryBase[] allEntries;

    public HudSettings(ModuleContext ctx)
    {
        SettingsSection tac = ctx.Settings(Section);
        BoardOptions d = BoardOptions.Default;

        Enabled = tac.Toggle("Enabled", d.Enabled,
            "The Tac Board, our replacement for the cockpit HUD's top-right panel and left-side log and alerts. " +
            "Off returns those corners to the game's own HUD. Switched in flight from SET > THIS PILOT > HUD > BOARD or C > HUD.");
        Layout = tac.Entry("Layout", d.Layout, "Panel layout: Wide (bar across the top) or Stack (column down the right).");
        Scale = tac.Entry("Scale", d.Scale,
            "Panel scale relative to the 1080p baseline (0.60 to 1.40; default 0.85). " +
            "Changeable in flight from SET > THIS PILOT > HUD > BOARD.",
            new AcceptableValueRange<float>(BoardOptions.ScaleMin, BoardOptions.ScaleMax));
        ConfigEntry<int> smallerBoard = tac.Entry("SmallerDefaultScale", 0, "Migration marker for the 0.85 Tac Board default scale.");
        if (smallerBoard.Value < 1)
        {
            if (Scale.Value == 1f) Scale.Value = d.Scale;
            smallerBoard.Value = 1;
        }
        Shade = tac.Entry("Shade", d.Shade,
            "Opacity of the soft dark backing behind the Tac Board and left-side cards (0 off to 1; default 0). " +
            "Turn it up if text gets lost over bright clouds. Changeable in flight from SET > THIS PILOT > HUD > BOARD.",
            new AcceptableValueRange<float>(0f, 1f));
        ConfigEntry<int> noBackdrop = tac.Entry("GlowDefaultShade", 0, "Migration marker for the glow-backed Tac Board default shade.");
        if (noBackdrop.Value < 1)
        {
            if (Math.Abs(Shade.Value - 0.45f) < 0.001f) Shade.Value = d.Shade;
            noBackdrop.Value = 1;
        }
        ConfigEntry<int> frost = tac.Entry("ShadowOffShade", 0, "Migration marker for the clear-backed Tac Board default shade.");
        if (frost.Value < 1)
        {
            if (Math.Abs(Shade.Value - 0.4f) < 0.001f) Shade.Value = d.Shade;
            frost.Value = 1;
        }
        Declutter = tac.Entry("Declutter", d.Declutter, "Unused: kept so older configs load without warnings.");
        ScopeMode = tac.Entry("ScopeMode", d.ScopeMode,
            "Contextual scope panel on the Tac Board: Auto (default) brings up threats, shots, approach, wing and strike pages; Off hides it.");
        if (ScopeMode.Value != BoardScopeMode.Off) ScopeMode.Value = BoardScopeMode.Auto;
        ShowStores = tac.Toggle("ShowStores", d.ShowStores, "Show the active weapon, expendables and capacitor bar across the top of the panel.");
        PageMissileCam = tac.ClientToggle("PageMissileCam", d.PageMissileCam,
            "Show the seeker view card of your last missile in flight in the bottom-right corner.",
            "MISSILE CAM",
            "Live seeker view of your last missile in flight, bottom right.",
            SettingsTab.Hud, "FLIGHT AIDS");
        TargetCam = tac.ClientToggle("TargetCam", true,
            "Show the native target camera feed in a bottom-right visor card when locked onto a target (or in third-person).",
            "TARGET CAM",
            "Target camera feed in a bottom-right visor card when locked on (or in third-person).",
            SettingsTab.Hud, "FLIGHT AIDS");
        ShowLamps = tac.Toggle("ShowLamps", d.ShowLamps, "Show the status lamps (RWR, fuel, gear, radar, NVG, hover, FA) on the Tac Board.");
        ShowGauges = tac.Toggle("ShowGauges", d.ShowGauges, "Show the flight gauges (G-load, autopilot mode, radio) on the Tac Board.");
        ShowTicker = tac.Toggle("ShowTicker", d.ShowTicker, "Show the single-line notice ticker for incoming warnings and mod status.");
        ShowSystems = tac.Toggle("ShowSystems", d.ShowSystems, "Show the airframe schematic and fuel / wind / weather block.");
        Sway = tac.Toggle("Sway", d.Sway, "Gentle G- and turn-lag sway on the board so it feels mounted on your helmet.");
        Corners = tac.Toggle("Corners", d.Corners, "Draw the styled event log, action cues and corner map border.");
        CentreAlerts = tac.Toggle("CentreAlerts", d.CentreAlerts,
            "Draw the visor warning strip above the pitch ladder (PULL UP, MISSILE, FIRE, ENG OUT, LOCKED, BINGO) and hit / splash callouts below it.");
        ArPath = tac.Toggle("ArPath", d.ArPath, "Unused: kept so older configs load without warnings.");
        ArDomes = tac.Toggle("ArDomes", d.ArDomes, "Unused: kept so older configs load without warnings.");
        ArMissiles = tac.Toggle("ArMissiles", d.ArMissiles,
            "In cockpit view, project bearing and time-to-impact markers onto inbound missiles and radar locks.");
        ArBeacons = tac.Toggle("ArBeacons", d.ArBeacons,
            "In cockpit view, project a 3D home-field marker when damaged or low on fuel and a range ring on the active objective.");
        HudFx = tac.Toggle("HudFx", d.HudFx, "World-space hit and lock-break brackets around cues in cockpit view.");
        Brow = tac.Toggle("Brow", d.Brow, "Extended compass-tape bearing ticks and visor callsign / airframe rim line.");
        Arcs = tac.Toggle("Arcs", d.Arcs, "Replace the game's fuel and throttle arcs with matching crisp vector arcs.");
        Boot = tac.Toggle("Boot", d.Boot, "Short helmet-visor power-up sweep when entering a fresh aircraft or recovering from an EMP.");
        Reactive = tac.Toggle("Reactive", d.Reactive, "Visor G-breath dimming, hit flashes, damage flicker and EMP glitch shaders.");
        VisorSound = tac.Entry("VisorSound", d.VisorSound,
            "Volume for subtle visor audio cues (boot chimes, glitch static, warning ticks; 0 mutes).",
            new AcceptableValueRange<float>(0f, 1f));
        TextEdge = tac.Entry("TextEdge", d.TextEdge,
            "Dark outline width around HUD text for contrast over bright skies (0 to 0.25).",
            new AcceptableValueRange<float>(0f, BoardOptions.TextEdgeMax));

        VanillaHudStyle.SetEdge(TextEdge.Value);

        allEntries = new ConfigEntryBase[]
        {
            Enabled, Layout, Scale, Shade, Declutter, ScopeMode, ShowStores,
            PageMissileCam, TargetCam,
            ShowLamps, ShowGauges, ShowTicker, ShowSystems, Sway, Corners, CentreAlerts,
            ArPath, ArDomes, ArMissiles, ArBeacons, HudFx,
            Brow, Arcs, Boot, Reactive, VisorSound, TextEdge,
        };
    }

    public void Snapshot(ref BoardOptions into)
    {
        into.Enabled = Enabled.Value;
        into.Layout = Layout.Value;
        into.Scale = Scale.Value;
        into.Shade = Shade.Value;
        into.Declutter = Declutter.Value;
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
        into.ArPath = ArPath.Value;
        into.ArDomes = ArDomes.Value;
        into.ArMissiles = ArMissiles.Value;
        into.ArBeacons = ArBeacons.Value;
        into.HudFx = HudFx.Value;
        into.Brow = Brow.Value;
        into.Arcs = Arcs.Value;
        into.Boot = Boot.Value;
        into.Reactive = Reactive.Value;
        into.VisorSound = VisorSound.Value;
        into.TextEdge = TextEdge.Value;
        into.Sanitize();
    }

    public TacBoardProfile CreateProfile() => new TacBoardProfile
    {
        GetEnabled = () => Enabled.Value,
        SetEnabled = v => Enabled.Value = v,
        GetLayout = () => Layout.Value,
        SetLayout = v => Layout.Value = v,
        GetScale = () => Scale.Value,
        SetScale = v => Scale.Value = v,
        GetShade = () => Shade.Value,
        SetShade = v => Shade.Value = v,
        GetDeclutter = () => BoardDeclutter.Full,
        SetDeclutter = _ => Declutter.Value = BoardDeclutter.Full,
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
        GetArPath = () => false,
        SetArPath = _ => ArPath.Value = false,
        GetArDomes = () => false,
        SetArDomes = _ => ArDomes.Value = false,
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
        OnResetToDefaults = ResetToDefaults,
    };

    public void ResetToDefaults()
    {
        ConfigFile file = Enabled.ConfigFile;
        bool save = file != null && file.SaveOnConfigSet;
        if (file != null) file.SaveOnConfigSet = false;
        try
        {
            foreach (ConfigEntryBase entry in allEntries) entry.BoxedValue = entry.DefaultValue;
        }
        finally
        {
            if (file != null) file.SaveOnConfigSet = save;
        }
        if (save) file.Save();
        VanillaHudStyle.SetEdge(TextEdge.Value);
    }
}

internal enum MsaaCap { Game = 0, X4 = 4, X2 = 2, Off = 1 }

internal sealed class PerformanceSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> LodBiasFloor { get; }
    public ConfigEntry<bool> ShadowDistanceCap { get; }
    public ConfigEntry<bool> NoShadows { get; }
    public ConfigEntry<bool> DetailCap { get; }
    public ConfigEntry<bool> RenderScaleCap { get; }
    public ConfigEntry<MsaaCap> AntiAliasingCap { get; }
    public ConfigEntry<float> RenderScale { get; }
    public ConfigEntry<bool> CleanupOnSceneChange { get; }
    public ConfigEntry<bool> QuietUnityLogs { get; }
    public ConfigEntry<bool> TextureStreaming { get; }
    public ConfigEntry<float> TextureStreamingBudgetMb { get; }
    public ConfigEntry<bool> PreallocateUploadBuffer { get; }
    public ConfigEntry<float> UploadBufferMb { get; }
    public ConfigEntry<bool> SkipRemoteTurretSearch { get; }
    public ConfigEntry<bool> ThinDistantTracers { get; }
    public ConfigEntry<bool> SleepDistantUnits { get; }
    public ConfigEntry<bool> SkipReliefAmbientOcclusion { get; }
    public ConfigEntry<bool> OptimizeCinematicStreaks { get; }
    public ConfigEntry<bool> IndependentSharpening { get; }
    public ConfigEntry<float> IndependentSharpenStrength { get; }

    public PerformanceSettings(ModuleContext ctx)
    {
        SettingsSection perf = ctx.Settings("Performance");
        Func<string> foreignSavings = () => ClientSavings.IsForeignOwned ? "Managed by NO_Optimisation (installed)." : null;

        Enabled = perf.ClientToggle("Enabled", true,
            "Adapt only Boscali-owned cosmetic effects after sustained slow flight frames. " +
            "Never changes game physics, camera distance, or graphics quality. " +
            "Applies during the current mission; no restart required.",
            "ADAPTIVE FX",
            "Automatically turns down Boscali weather particles and post-processing after sustained slow frames.",
            SettingsTab.Performance, "FRAME BUDGET", ClientPreset.Saver);

        LodBiasFloor = perf.ClientToggle("LodBiasFloor", false,
            "Client-local Unity tuning: lower the LOD bias to at most 1.0 (game default 4) so distant " +
            "models drop to cheaper levels sooner. Restored exactly when switched off. " +
            "Applies immediately; no restart required.",
            "LOD CAP",
            "Caps Unity LOD bias at 1.0 so distant meshes drop detail sooner. Restores when switched off.",
            SettingsTab.Performance, "BASE GAME", ClientPreset.LastResort);

        ShadowDistanceCap = perf.ClientToggle("ShadowDistanceCap", false,
            "Client-local Unity tuning: cap shadow distance at 1000 m (game default 2000 m), dropping far " +
            "shadow-cascade work. Restored exactly when switched off. " +
            "Applies immediately; no restart required.",
            "SHADOW CAP",
            "Caps sun shadow distance at 1000 m (half the game default). Restores when switched off.",
            SettingsTab.Performance, "BASE GAME", ClientPreset.OffOnQualityBalanced);

        NoShadows = perf.ClientToggle("NoShadows", false,
            "Client-local Unity tuning: no sun shadows at all (shadow distance 0). The biggest single saving on CPU " +
            "and GPU in busy missions, at an obvious cost to the look. Restored exactly when switched off. Applies immediately.",
            "NO SHADOWS",
            "Turns off sun shadows (shadow distance 0). The biggest single saving on CPU and GPU in busy missions.",
            SettingsTab.Performance, "BASE GAME", ClientPreset.LastResort);

        DetailCap = perf.ClientToggle("DetailCap", false,
            "Client-local Unity tuning: no grass and trees drawn to half range (the game's own GRASS and TREE RANGE), " +
            "without touching your saved game settings. Restored exactly when switched off. Applies immediately.",
            "DETAIL CAP",
            "Grass off and tree range halved, without altering your saved game settings.",
            SettingsTab.Performance, "BASE GAME", ClientPreset.LastResort);

        AntiAliasingCap = perf.ClientChoice("AntiAliasingCap", MsaaCap.Game,
            "Client-local Unity tuning: at most this many MSAA samples, whatever the game's anti-aliasing menu says " +
            "(Game leaves it alone). Measured in Escalation at 1080p: 8x -> 4x saves about 1.2 ms a frame, 8x -> 2x about 2.1 ms. " +
            "Never raises the game's setting; restored exactly when set back to Game. Applies immediately.",
            "MSAA CAP",
            "Caps URP MSAA sample count without touching your game settings (8x -> 4x saves ~1.2 ms, -> 2x ~2.1 ms at 1080p).",
            new[] { "GAME", "4X", "2X", "OFF" },
            SettingsTab.Performance, "BASE GAME",
            presets: new MsaaCap?[] { MsaaCap.Game, MsaaCap.Game, MsaaCap.Off },
            values: new[] { MsaaCap.Game, MsaaCap.X4, MsaaCap.X2, MsaaCap.Off });

        RenderScaleCap = perf.ClientToggle("RenderScaleCap", false,
            "Client-local Unity tuning: render the 3D scene at most at RenderScale resolution and upscale it " +
            "(screen-overlay HUD stays sharp). Restored exactly when switched off. " +
            "Applies immediately; no restart required.",
            "RENDER SCALE",
            "Render the 3D world at the RESOLUTION below and upscale it. Helps a GPU-limited machine only.",
            out ClientSettingToggle scaleToggle,
            SettingsTab.Performance, "BASE GAME", ClientPreset.OffOnQualityBalanced);

        RenderScale = perf.ClientLevel("RenderScale", 0.8f,
            "Share of the screen resolution the 3D scene renders at while RenderScaleCap " +
            "is on (0.8 = 80%). Lower is faster and softer. Applies immediately.",
            0.5f, 1f, 0.05f,
            "RESOLUTION",
            "3D render scale cap while RENDER SCALE is on (HUD stays full resolution).",
            SettingsTab.Performance, "BASE GAME", requires: scaleToggle);

        SkipReliefAmbientOcclusion = perf.ClientToggle("SkipReliefAmbientOcclusion", false,
            "Skip unused native ambient occlusion on Boscali's unlit relief-map camera fallback. " +
            "The normal direct-draw map already avoids it. World and sensor cameras keep their AO.",
            "MAP AO SKIP",
            "Skips unused SSAO on the unlit relief-map camera fallback.",
            SettingsTab.Performance, "BASE GAME");

        IndependentSharpening = perf.ClientToggle("IndependentSharpening", false,
            "Use native FidelityFX RCAS sharpening without enabling COLOUR GRADE. " +
            "Uses IndependentSharpenStrength while on, including when grade sharpening is also on. " +
            "A quality option with a GPU cost, not a promised FPS improvement. Restores on disable.",
            "INDEPENDENT SHARPEN",
            "Sharpen the picture with native FidelityFX RCAS without enabling COLOUR GRADE.",
            out ClientSettingToggle sharpenToggle,
            SettingsTab.Performance, "BASE GAME", ClientPreset.OffOnFast);

        IndependentSharpenStrength = perf.ClientLevel("IndependentSharpenStrength", 0.4f,
            "Sharpening strength while IndependentSharpening is on. " +
            "Higher values can emphasize noise and halos; 0.4 is a restrained starting point.",
            0f, 1f, 0.1f,
            "SHARPEN STRENGTH",
            "FidelityFX RCAS sharpening strength while INDEPENDENT SHARPEN is on.",
            SettingsTab.Performance, "BASE GAME", requires: sharpenToggle);

        CleanupOnSceneChange = perf.ClientToggle("CleanupOnSceneChange", false,
            "Client-local Unity tuning: unload unused assets and collect garbage on " +
            "scene transitions (menu/mission loads), never during flight. " +
            "Applies on the next scene change; no restart required.",
            "SCENE CLEANUP",
            "Unloads unused assets and runs GC on scene transitions (never during flight).",
            SettingsTab.Performance, "BASE GAME");

        QuietUnityLogs = perf.ClientToggle("QuietUnityLogs", false,
            "Skip stack trace generation for ordinary Unity logs and warnings. Messages still appear; " +
            "error, exception and assertion diagnostics are unchanged. Restored when switched off.",
            "LIGHTER LOGS",
            "Skips stack-trace capture on ordinary Unity logs and warnings (errors unchanged).",
            SettingsTab.Performance, "BASE GAME");

        TextureStreaming = perf.ClientToggle("TextureStreaming", false,
            "Enable Unity mipmap streaming for textures built with streaming support, using all cameras. " +
            "Can reduce texture memory pressure at the cost of texture pop-in and CPU work; " +
            "has no benefit when the scene has no streamable textures. Restored when switched off.",
            "TEXTURE STREAMING",
            "Stream textures that support it to reduce memory pressure.",
            out ClientSettingToggle streamingToggle,
            SettingsTab.Performance, "BASE GAME",
            gate: () => SystemInfo.supportsMipStreaming ? null : "Texture mipmap streaming is not supported on this GPU.");

        TextureStreamingBudgetMb = perf.ClientLevel("TextureStreamingBudgetMb", 1024f,
            "Texture memory budget in MB while TextureStreaming is on. " +
            "Non-streaming textures can exceed this budget. Lower budgets can blur textures.",
            128f, 8192f, 128f,
            "TEXTURE BUDGET",
            "Unity mipmap streaming memory budget in MB while TEXTURE STREAMING is on.",
            SettingsTab.Performance, "BASE GAME",
            value => value.ToString("F0") + " MB",
            requires: streamingToggle);

        PreallocateUploadBuffer = perf.ClientToggle("PreallocateUploadBuffer", false,
            "Reserve a larger Unity async texture/mesh upload buffer to avoid resize work while loading. " +
            "Uses additional system memory; does not change upload time per frame. Restored when switched off.",
            "UPLOAD BUFFER",
            "Raises Unity's async upload ring buffer to at least 64 MB to reduce loading hitches.",
            SettingsTab.Performance, "BASE GAME");

        UploadBufferMb = perf.Entry("UploadBufferMb", 64f,
            "Minimum async upload buffer size in MB while PreallocateUploadBuffer is on. " +
            "An already larger game buffer is preserved. This targets loading hitches, not steady FPS.",
            new AcceptableValueRange<float>(16f, 256f));

        OptimizeCinematicStreaks = perf.Toggle("OptimizeCinematicStreaks", false,
            "Unused: the cinematic light-streak pass was removed.");

        SkipRemoteTurretSearch = perf.ClientToggle("SkipRemoteTurretSearch", true,
            "When joined to someone else's game, skip the turret datalink target search the client " +
            "runs for every unit and never uses. No effect while hosting or in single player.",
            "SKIP IDLE SEARCH",
            "Multiplayer client only: skips unused local turret datalink target searches.",
            SettingsTab.Performance, "FAR UNITS", ClientPreset.Saver, gate: foreignSavings);

        ThinDistantTracers = perf.ClientToggle("ThinDistantTracers", true,
            "When joined to someone else's game, draw fewer of other units' bullets past 2.5 km " +
            "and none past 15 km. Visual only; hits are unchanged.",
            "THIN FAR TRACERS",
            "Multiplayer client only: thins distant third-party bullets beyond 2.5 km (visual only).",
            SettingsTab.Performance, "FAR UNITS", ClientPreset.Saver, gate: foreignSavings);

        SleepDistantUnits = perf.ClientToggle("SleepDistantUnits", false,
            "Stop drawing aircraft, vehicles and ships more than 8 km away (models, particles, lights). " +
            "The unit you fly, follow or have targeted always draws. A zoomed camera can show the gap.",
            "SLEEP FAR UNITS",
            "Hides models, particles and lights on distant units past 8 km (targeted/followed units stay drawn).",
            SettingsTab.Performance, "FAR UNITS", ClientPreset.LastResort, gate: foreignSavings);
    }
}

internal sealed class QoLSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> ObservationEnabled { get; }
    public ConfigEntry<KeyCode> MarkCameraKey { get; }
    public ConfigEntry<bool> GunAimAssist { get; }

    public QoLSettings(ModuleContext ctx)
    {
        SettingsSection qol = ctx.Settings("QoL");
        Enabled = qol.Toggle("Enabled", true,
            "Enable local quality-of-life features at startup, independently of Support and Progression.");
        ObservationEnabled = qol.ClientToggle("CameraMarks", true,
            "Mark the surface at the centre of the live native camera. One local point, expires after 120 seconds. No laser or tracking changes.",
            "CAMERA MARKS",
            "Mark the point under your live camera with MARK KEY to call support onto it.",
            SettingsTab.Hud, "FLIGHT AIDS");
        MarkCameraKey = qol.Key("MarkCameraKey", KeyCode.F8,
            "Capture a camera observation; ignores text entry and pause. None disables the shortcut. Also available on TGT CAMERA.",
            "MARK KEY",
            "Marks the surface at the centre of your live native camera (for support CALL AT MARK).",
            onPrompt: false);
        GunAimAssist = qol.ClientToggle("GunAimAssist", false,
            "Gently steers fixed guns toward the lead pipper when you are already close. Strong steering overrides the assist. Applies immediately.",
            "GUN AIM ASSIST",
            "Gently steers fixed guns onto the lead pipper when you are within 2 degrees; strong stick movement overrides it.",
            SettingsTab.Hud, "FLIGHT AIDS");
    }
}
