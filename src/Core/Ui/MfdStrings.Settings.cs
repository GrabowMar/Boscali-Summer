using System.Globalization;

namespace BoscaliSummer.Core.Ui;

// English copy for SettingsMfdPanel (client, server, session, modules, saves, TAC board and themes).
// Keep .cfg section/key names at call sites. Format methods keep values typed for reordering.
internal static partial class MfdStrings
{
    internal static class SettingsUi
    {
        public static string On = "ON";
        public static string Off = "Off";
        public static string Auto = "Auto";
        public static string NoDataDash = "\u2014";
        public static string PendingEllipsis = "\u2026";
        public static string EchoPair(string label, string value) => label + ": " + value;

        // Top tabs & mode switch
        public static string TabSession = "Session";
        public static string TabSystems = "Systems";
        public static string TabRules = "Rules";
        public static string TipTabSession = "Who is in the session and what the host decides for everyone.";
        public static string TipTabSystems = "Which Boscali Summer systems run for every player. Host only.";
        public static string TipTabRules = "Gameplay rules every player follows. Host only.";

        public static string TabPanels = "Panels";
        public static string TabMap = "Map";
        public static string TabHud = "HUD";
        public static string TabVisuals = "Visuals";
        public static string TabPerf = "Perf";
        public static string TabSaves = "Saves";
        public static string TabCredits = "Credits";
        public static string TipTabPanels = "Colour scheme, panel effects, hover help and sound.";
        public static string TipTabMap = "Map appearance and overlays.";
        public static string TipTabHud = "Flight display, visor, controls and key bindings.";
        public static string TipTabVisuals = "Customise individual visual effects.";
        public static string TipTabPerf = "Presets, performance and maintenance.";
        public static string TipTabSaves = "Manage single-player battle saves.";
        public static string TipTabCredits = "Creator, contributors, inspirations, third-party code and licences.";
        public static string TipThisPilot = "Personal settings are saved on this device.";

        // Panels & motion
        public static string Language = "Language";
        public static string LanguageNote = "Changes when you restart the game. Files of your own go into BepInEx/config/BoscaliSummer/lang.";
        public static string LanguageTemplate = "Save a template to translate";
        public static string TipLanguageTemplate = "Writes every English text to template.json in that folder. Translate it and save it as, for example, es.json: your language then shows up here.";
        public static string LanguagePickedText = "{0} · restart the game";
        public static string LanguagePicked(string name) => F(LanguagePickedText, name);
        public static string TemplateSavedText = "Saved {0}";
        public static string TemplateSaved(string path) => F(TemplateSavedText, path);
        public static string TemplateFailedText = "Template not saved: {0}";
        public static string TemplateFailed(string reason) => F(TemplateFailedText, reason);
        public static string TipPanelOpacity = "Opacity of MFD panels and their backdrop. Lower values make panels more transparent.";
        public static string ReducedMotion = "Reduced motion";
        public static string TipReducedMotion = "Snap panel animations and tab glides immediately. Off enables smooth transitions.";
        public static string HoverHelp = "Hover help";
        public static string TipHoverHelp = "Show a description when you pause over a panel control.";
        public static string TipUiVolume = "Volume of interface clicks and hover sounds. 0% is silent.";
        public static string TipApplyPreset = "Apply a preset to all visual settings.";

        // Maintenance
        public static string TipClearCache = "Remove cached files and unused render textures.";
        public static string TipFactoryReset = "Restore all defaults. Saves and presets are kept. Restart required.";
        public static string ConfirmClearCachePrompt = "Remove BepInEx/cache/BoscaliSummer files and unused render textures?";

        // DLSS & Upscaling (UnityRHI / UnityDLSSNR by KuanMi, MIT)
        public static string DlssAttribution = "Powered by UnityRHI / UnityDLSSNR by KuanMi (MIT) & NVIDIA NGX.";
        public static string ManagedByDlss = "Managed by DLSS while DLSS is active.";
        public static string TipDlssMode = "NVIDIA DLSS Super Resolution & DLAA on the world camera; cockpit, MFDs and HUD stay native unjittered resolution. " + DlssAttribution;
        public static string TipDlssModel = "Transformer K (DLSS 4 default) gives sharpest detail and least ghosting. Transformer J is an alternate DLSS 4 preset. " + DlssAttribution;
        public static string TipDlssSharpness = "HDR-safe RCAS sharpening applied to the upscaled 3D world only (cockpit, MFDs and HUD stay untouched). 0% disables sharpening.";
        public static string TipDlssMipBias = "Applies NVIDIA-recommended negative mipmap LOD bias on world textures so upscaled terrain and aircraft stay crisp.";
        public static string TipDlssNr = "Optional DLSS 5 Neural Rendering pass before upscaling. Requires user-supplied NVIDIA-signed nvngx_dlssnr.dll. " + DlssAttribution;
        public static string TipDlssNrStyle = "Neural Rendering style profile.";
        public static string TipDlssNrIntensity = "Overall strength of Neural Rendering enhancement.";
        public static string TipDlssNrTone = "Local tone mapping contrast strength inside Neural Rendering.";
        public static string TipDlssNrStructure = "Fine surface structure preservation inside Neural Rendering.";
        public static string TipDlssFg = "Optional DLSS-G Frame Generation (RTX 40+). Requires early DXGI swapchain proxy preload. " + DlssAttribution;

        public static string AutosaveEveryMinutesText = "Autosave: every {0} min";
        public static string AutosaveEveryMinutesText2 = "Autosave: off";
        // Saves
        public static string AutosaveEveryMinutes(int minutes) =>
            minutes > 0 ? F(AutosaveEveryMinutesText, minutes) : AutosaveEveryMinutesText2;
        public static string TipSaveBattle = "Save this battle to BepInEx/config/BoscaliSummer/saves.";
        public static string NoBattleSavesYet = "No battle saves yet.";
        public static string TipRefreshSaves = "Check the saves folder for changes.";
        public static string TipAutosave = "Saves the battle by itself, keeping the newest 6 of each mission. It waits until you land, open the map or pause, at most half that time. Click: 5, 10, 20 minutes or off.";
        public static string TipLoadSave = "Restore this battle. Confirm to replace the current session.";
        public static string TipDeleteSaveConfirm = "Click again to permanently delete this save.";
        public static string TipDeleteSave = "Permanently delete this save. Click again to confirm.";

        // TAC Board
        public static string BoardScopeBriefAuto = "Show extra panels when they have information to display.";
        public static string BoardScopeBriefOff = "Show stores and systems only.";
        public static string TurnOnTacBoardFirst = "Turn on Tac board first.";
        public static string TurnOnFeedAndMapFirst = "Turn on Feed and map first.";
        public static string ModHud = "Mod HUD";
        public static string LookGame = "Game";
        public static string LookLight = "Light";
        public static string LookFull = "Full";
        public static string TipLookGame = "The game's own HUD: no mod board, markers, alerts or visor extras.";
        public static string TipLookLight = "The board in its combat form, with markers and alerts, without visor extras.";
        public static string TipLookFull = "Everything the mod draws in the cockpit.";
        public static string TipTacBoardEnabled = "Off hides the board and restores the game's own weapon, countermeasure and power panels.";
        public static string BoardLayoutLabel = "Board layout";
        public static string LayoutWide = "Wide";
        public static string LayoutStack = "Stack";
        public static string TipLayoutWide = "Arrange the board horizontally.";
        public static string TipLayoutStack = "Stack board panels vertically.";
        public static string InstrumentSpanLabel = "Instrument span";
        public static string SpanFull = "Full";
        public static string Span21x9 = "21:9";
        public static string Span16x9 = "16:9";
        public static string TipSpanFull = "Use the full screen width.";
        public static string TipSpan21x9 = "Keep instruments within 21:9.";
        public static string TipSpan16x9 = "Keep instruments within 16:9.";
        public static string TipBoardSize = "How big the whole board is.";
        public static string TipBoardBackdrops = "The soft backdrop behind every block of the HUD. 0% draws none.";
        public static string TipBoardTextEdge = "Thin dark edge around every HUD letter. Keeps small text readable on bright sky.";
        public static string TipStoresAndPower = "The weapon, countermeasure and power readouts.";
        public static string TipLampsAndGauges = "The lamp line and the gauge row.";
        public static string TipNotices = "The Notice line in the left column. Needs Feed and map on.";
        public static string TipSystemsBlock = "The fire, engine and fuel strip under the lamps.";
        public static string TipFeedAndMap = "Draw the kill feed and map frame in the board's look.";
        public static string TipCentreAlerts = "MISSILE / PULL UP / LOCKED banner at the top centre.";
        public static string TipVisorFrame = "The curved brow rail at top centre and visor rim ticks.";
        public static string TipVisorBoot = "The visor boots when you take the seat.";
        public static string TipFuelThrottleArcs = "Segmented arcs around the reticle.";
        public static string TipMissileLines = "Your missiles joined to targets with seconds to impact.";
        public static string TipBeacons = "Active NAV waypoint, time to reach it, objective and low-fuel or damage home marker.";
        public static string TipVisorReactions = "Symbols shake under heavy G and glitch on hit.";
        public static string TipVisorSway = "Symbols lag behind head movement.";
        public static string TipHudReactions = "Brackets spin in on a new target.";
        public static string TipVisorSound = "Set the volume of visor, warning and menu cues. Set to Off to mute them.";
        public static string TipResetTacBoard = "Restore the default Tac Board settings.";

        // Options & schemes
        public static string CompatCount(string compat, int count) =>
            compat + " \u00b7 " + count.ToString(CultureInfo.InvariantCulture);
        public static string OptionCountText = "{0} {0:option|options}";
        public static string OptionCount(int count) =>
            F(OptionCountText, count);
        public static string ResetDefaultsTipText = "Restore the default {0} settings.";
        public static string ResetDefaultsTip(string lowerName) =>
            F(ResetDefaultsTipText, lowerName);
        public static string ResetGroupVisuals = "Visuals";
        public static string ResetGroupPerformance = "Performance";
        public static string TipCustomKeyHue = "Hue of keys and selection for Custom.";
        public static string TipCustomGlassHue = "Hue of the panel glass for Custom.";
        public static string TipCustomGlassTint = "How strongly the hue tints the Custom panel glass.";
        public static string ApplySchemeTipText = "Apply the {0} colour scheme.";
        public static string ApplySchemeTip(string schemeName) =>
            F(ApplySchemeTipText, schemeName);

        public static string ModVersionCaptionText = "Boscali Summer {0}";
        // Server / session / modules
        public static string ModVersionCaption(string version) => F(ModVersionCaptionText, version);
        public static string StatRole = "Role";
        public static string StatPeers = "Peers";
        public static string StatVersion = "Version";
        public static string StatShared = "Shared";
        public static string StatMismatch = "Mismatch";
        public static string StatHost = "Host";
        public static string StatMatch = "Match";
        public static string RoleSolo = "Solo";
        public static string RoleOffline = "Offline";
        public static string RoleHost = "Host";
        public static string RoleClient = "Client";
        public static string UnitRules = "rules";
        public static string HostNoMod = "No mod";
        public static string MatchYes = "Yes";
        public static string MatchNo = "NO";
        public static string PeersMismatchNoteText = "{0} {0:player runs|players run} another Boscali Summer version. {1}";
        public static string PeersMismatchNote(int count, string offText) =>
            F(PeersMismatchNoteText, count, offText);
        public static string HostSilentNote = "The host runs no Boscali Summer, or one too old to answer.";
        public static string SystemsOffSummaryText = "Off: {0}.";
        public static string SystemsOffSummary(string joinedNames) => F(SystemsOffSummaryText, joinedNames);
        public static string ModulesHeading = "Modules";
        public static string ModulesCaption = "every player";
        public static string BtnApply = "Apply";
        public static string BtnRevert = "Revert";
        public static string TipApplyModulesOwnRules =
            "Switch the modules now for every player. This mission has its own rules, so your default for other missions stays. The panel reloads.";
        public static string TipApplyModulesDefault =
            "Switch the modules now for every player and keep this as the default for the next missions. The panel reloads.";
        public static string ModuleRequiredOffTip =
            "Off for this mission. It needs content or rules the mission does not have.";
        public static string ModuleHostOnlyTip = "Set by the host for every player.";
        public static string ModuleRunningTip = "Running now for every player.";
        public static string ModuleOffTip = "Off now for every player.";
        public static string ModulesNoteHostOnly = "Set by the host";
        public static string ModulesNoteStaged = "Changes are staged";
    }
}
