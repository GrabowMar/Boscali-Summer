using System.Globalization;

namespace BoscaliSummer.Core.Ui;

// English copy for SettingsMfdPanel (client, server, session, modules, saves, TAC board and themes).
// Keep .cfg section/key names at call sites. Format methods keep values typed for reordering.
internal static partial class MfdStrings
{
    internal static class SettingsUi
    {
        public const string On = "ON";
        public const string Off = "OFF";
        public const string Auto = "Auto";
        public const string NoDataDash = "\u2014";
        public const string PendingEllipsis = "\u2026";
        public static string EchoPair(string label, string value) => label + ": " + value;

        // Top tabs & mode switch
        public const string TabSession = "Session";
        public const string TabSystems = "Systems";
        public const string TabRules = "Rules";
        public const string TipTabSession = "Who is in the session and what the host decides for everyone.";
        public const string TipTabSystems = "Which Boscali Summer systems run for every player. Host only.";
        public const string TipTabRules = "Gameplay rules every player follows. Host only.";

        public const string TabPanels = "Panels";
        public const string TabMap = "Map";
        public const string TabHud = "HUD";
        public const string TabVisuals = "Visuals";
        public const string TabPerf = "Perf";
        public const string TabSaves = "Saves";
        public const string TabCredits = "Credits";
        public const string TipTabPanels = "Colour scheme, panel effects, hover help and sound.";
        public const string TipTabMap = "Map appearance and overlays.";
        public const string TipTabHud = "Flight display, visor, controls and key bindings.";
        public const string TipTabVisuals = "Customise individual visual effects.";
        public const string TipTabPerf = "Presets, performance and maintenance.";
        public const string TipTabSaves = "Manage single-player battle saves.";
        public const string TipTabCredits = "Creator, contributors, inspirations, third-party code and licences.";
        public const string TipThisPilot = "Personal settings are saved on this device.";

        // Panels & motion
        public const string TipPanelOpacity = "Opacity of MFD panels and their backdrop. Lower values make panels more transparent.";
        public const string ReducedMotion = "Reduced motion";
        public const string TipReducedMotion = "Snap panel animations and tab glides immediately. OFF enables smooth transitions.";
        public const string HoverHelp = "Hover help";
        public const string TipHoverHelp = "Show a description when you pause over a panel control.";
        public const string TipUiVolume = "Volume of interface clicks and hover sounds. 0% is silent.";
        public const string TipApplyPreset = "Apply a preset to all visual settings.";

        // Maintenance
        public const string TipClearCache = "Remove cached files and unused render textures.";
        public const string TipFactoryReset = "Restore all defaults. Saves and presets are kept. Restart required.";
        public const string ConfirmClearCachePrompt = "Remove BepInEx/cache/BoscaliSummer files and unused render textures?";

        // DLSS & Upscaling (UnityRHI / UnityDLSSNR by KuanMi, MIT)
        public const string DlssAttribution = "Powered by UnityRHI / UnityDLSSNR by KuanMi (MIT) & NVIDIA NGX.";
        public const string ManagedByDlss = "Managed by DLSS while DLSS is active.";
        public const string TipDlssMode = "NVIDIA DLSS Super Resolution & DLAA on the world camera; cockpit, MFDs and HUD stay native unjittered resolution. " + DlssAttribution;
        public const string TipDlssModel = "Transformer K (DLSS 4 default) gives sharpest detail and least ghosting. Transformer J is an alternate DLSS 4 preset. " + DlssAttribution;
        public const string TipDlssSharpness = "HDR-safe RCAS sharpening applied to the upscaled 3D world only (cockpit, MFDs and HUD stay untouched). 0% disables sharpening.";
        public const string TipDlssMipBias = "Applies NVIDIA-recommended negative mipmap LOD bias on world textures so upscaled terrain and aircraft stay crisp.";
        public const string TipDlssNr = "Optional DLSS 5 Neural Rendering pass before upscaling. Requires user-supplied NVIDIA-signed nvngx_dlssnr.dll. " + DlssAttribution;
        public const string TipDlssNrStyle = "Neural Rendering style profile.";
        public const string TipDlssNrIntensity = "Overall strength of Neural Rendering enhancement.";
        public const string TipDlssNrTone = "Local tone mapping contrast strength inside Neural Rendering.";
        public const string TipDlssNrStructure = "Fine surface structure preservation inside Neural Rendering.";
        public const string TipDlssFg = "Optional DLSS-G Frame Generation (RTX 40+). Requires early DXGI swapchain proxy preload. " + DlssAttribution;

        // Saves
        public static string AutosaveEveryMinutes(int minutes) =>
            minutes > 0 ? "Autosave: every " + minutes.ToString(CultureInfo.InvariantCulture) + " min" : "Autosave: off";
        public const string TipSaveBattle = "Save this battle to BepInEx/config/BoscaliSummer/saves.";
        public const string NoBattleSavesYet = "No battle saves yet.";
        public const string TipRefreshSaves = "Check the saves folder for changes.";
        public const string TipAutosave = "Saves the battle by itself, keeping the newest 6 of each mission. It waits until you land, open the map or pause, at most half that time. Click: 5, 10, 20 minutes or off.";
        public const string TipLoadSave = "Restore this battle. Confirm to replace the current session.";
        public const string TipDeleteSaveConfirm = "Click again to permanently delete this save.";
        public const string TipDeleteSave = "Permanently delete this save. Click again to confirm.";

        // TAC Board
        public const string BoardScopeBriefAuto = "Show extra panels when they have information to display.";
        public const string BoardScopeBriefOff = "Show stores and systems only.";
        public const string TurnOnTacBoardFirst = "Turn on TAC BOARD first.";
        public const string TurnOnFeedAndMapFirst = "Turn on FEED AND MAP first.";
        public const string ModHud = "MOD HUD";
        public const string LookGame = "GAME";
        public const string LookLight = "LIGHT";
        public const string LookFull = "FULL";
        public const string TipLookGame = "The game's own HUD: no mod board, markers, alerts or visor extras.";
        public const string TipLookLight = "The board in its combat form, with markers and alerts, without visor extras.";
        public const string TipLookFull = "Everything the mod draws in the cockpit.";
        public const string TipTacBoardEnabled = "Off hides the board and restores the game's own weapon, countermeasure and power panels.";
        public const string BoardLayoutLabel = "BOARD LAYOUT";
        public const string LayoutWide = "WIDE";
        public const string LayoutStack = "STACK";
        public const string TipLayoutWide = "Arrange the board horizontally.";
        public const string TipLayoutStack = "Stack board panels vertically.";
        public const string InstrumentSpanLabel = "INSTRUMENT SPAN";
        public const string SpanFull = "FULL";
        public const string Span21x9 = "21:9";
        public const string Span16x9 = "16:9";
        public const string TipSpanFull = "Use the full screen width.";
        public const string TipSpan21x9 = "Keep instruments within 21:9.";
        public const string TipSpan16x9 = "Keep instruments within 16:9.";
        public const string TipBoardSize = "How big the whole board is.";
        public const string TipBoardBackdrops = "The soft backdrop behind every block of the HUD. 0% draws none.";
        public const string TipBoardTextEdge = "Thin dark edge around every HUD letter. Keeps small text readable on bright sky.";
        public const string TipStoresAndPower = "The weapon, countermeasure and power readouts.";
        public const string TipLampsAndGauges = "The lamp line and the gauge row.";
        public const string TipNotices = "The NOTICE line in the left column. Needs FEED AND MAP on.";
        public const string TipSystemsBlock = "The fire, engine and fuel strip under the lamps.";
        public const string TipFeedAndMap = "Draw the kill feed and map frame in the board's look.";
        public const string TipCentreAlerts = "MISSILE / PULL UP / LOCKED banner at the top centre.";
        public const string TipVisorFrame = "The curved brow rail at top centre and visor rim ticks.";
        public const string TipVisorBoot = "The visor boots when you take the seat.";
        public const string TipFuelThrottleArcs = "Segmented arcs around the reticle.";
        public const string TipMissileLines = "Your missiles joined to targets with seconds to impact.";
        public const string TipBeacons = "Active NAV waypoint, time to reach it, objective and low-fuel or damage home marker.";
        public const string TipVisorReactions = "Symbols shake under heavy G and glitch on hit.";
        public const string TipVisorSway = "Symbols lag behind head movement.";
        public const string TipHudReactions = "Brackets spin in on a new target.";
        public const string TipVisorSound = "Set the volume of visor, warning and menu cues. Set to OFF to mute them.";
        public const string TipResetTacBoard = "Restore the default TAC Board settings.";

        // Options & schemes
        public static string CompatCount(string compat, int count) =>
            compat + " \u00b7 " + count.ToString(CultureInfo.InvariantCulture);
        public static string OptionCount(int count) =>
            count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " option" : " options");
        public static string ResetDefaultsTip(string lowerName) =>
            "Restore the default " + lowerName + " settings.";
        public const string ResetGroupVisuals = "VISUALS";
        public const string ResetGroupPerformance = "PERFORMANCE";
        public const string TipCustomKeyHue = "Hue of keys and selection for CUSTOM.";
        public const string TipCustomGlassHue = "Hue of the panel glass for CUSTOM.";
        public const string TipCustomGlassTint = "How strongly the hue tints the CUSTOM panel glass.";
        public static string ApplySchemeTip(string schemeName) =>
            "Apply the " + schemeName + " colour scheme.";

        // Server / session / modules
        public static string ModVersionCaption(string version) => "Boscali Summer " + version;
        public const string StatRole = "ROLE";
        public const string StatPeers = "PEERS";
        public const string StatVersion = "VERSION";
        public const string StatShared = "SHARED";
        public const string StatMismatch = "MISMATCH";
        public const string StatHost = "HOST";
        public const string StatMatch = "MATCH";
        public const string RoleSolo = "SOLO";
        public const string RoleOffline = "OFFLINE";
        public const string RoleHost = "HOST";
        public const string RoleClient = "CLIENT";
        public const string UnitRules = "rules";
        public const string HostNoMod = "NO MOD";
        public const string MatchYes = "YES";
        public const string MatchNo = "NO";
        public static string PeersMismatchNote(int count, string offText) =>
            count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " player runs" : " players run") +
            " another Boscali Summer version. " + offText;
        public const string HostSilentNote = "The host runs no Boscali Summer, or one too old to answer.";
        public static string SystemsOffSummary(string joinedNames) => "Off: " + joinedNames + ".";
        public const string ModulesHeading = "Modules";
        public const string ModulesCaption = "every player";
        public const string BtnApply = "APPLY";
        public const string BtnRevert = "REVERT";
        public const string TipApplyModulesOwnRules =
            "Switch the modules now for every player. This mission has its own rules, so your default for other missions stays. The panel reloads.";
        public const string TipApplyModulesDefault =
            "Switch the modules now for every player and keep this as the default for the next missions. The panel reloads.";
        public const string ModuleRequiredOffTip =
            "Off for this mission. It needs content or rules the mission does not have.";
        public const string ModuleHostOnlyTip = "Set by the host for every player.";
        public const string ModuleRunningTip = "Running now for every player.";
        public const string ModuleOffTip = "Off now for every player.";
        public const string ModulesNoteHostOnly = "Set by the host";
        public const string ModulesNoteStaged = "Changes are staged";
    }
}
