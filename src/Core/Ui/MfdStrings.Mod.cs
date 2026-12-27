using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Host-bound default copy for zero-dependency AvionicsLib widgets and pure helpers.
    internal static class Avionics
    {
        public const string CollapseSectionTip = "Click to collapse section.";
        public const string ExpandSectionTip = "Click to expand section.";

        public static string SectionToggleTip(bool collapsed) =>
            collapsed ? ExpandSectionTip : CollapseSectionTip;

        public static string AirfieldUseWhy(AirfieldUse use) => use switch
        {
            AirfieldUse.NoAircraft => "no aircraft here",
            AirfieldUse.NoHangars => "no hangars left",
            AirfieldUse.OutOfAction => "out of action",
            AirfieldUse.Enemy => "enemy",
            AirfieldUse.Neutral => "neutral",
            _ => "",
        };
    }

    // Core shell, settings maintenance, key-hints, help tab, pause-menu saves, and key-binding review.
    internal static class Shell
    {
        public const string ConfigCatGeneral = "0 General";
        public const string ConfigCatEssentialKeys = "1 Essential Keys";
        public const string ConfigCatKeys = "Keys";
        public const string ConfigDispAskAtStart = "Ask which systems run at mission start";
        public const string ConfigDispCommandEnabled = "Command map and MFD console, needs restart";
        public const string ConfigDispExpertSettings = "Show all advanced config and keys in F1, needs restart";
        public const string ConfigDispMiscMenuKey = "Open standalone MISC window key";

        public const string MiscMenuKeyLabel = "MISC MENU KEY";
        public const string MiscMenuKeyHelp = "Toggle the MISC (ARES / EXTRAS) window directly, including when AVIONICS (tactical map extension) is turned off.";
        public const string HideKeyHintsLabel = "HIDE KEY HINTS";
        public const string HideKeyHintsHelp = "Turns the key list off while it shows.";
        public const string KeyHintsChoiceLabel = "KEY HINTS";
        public const string KeyHintsChoiceHelp = "AUTO lists the mod's keys on the HUD for your first 10 minutes of flying.";
        public const string KeyHintsModeAuto = "AUTO";
        public const string KeyHintsModeOn = "ON";
        public const string KeyHintsModeOff = "OFF";
        public const string KeysHeader = "KEYS";
        public const string KeyHintsHideRow = "Hide this list";
        public const string KeyHintModMenu = "Mod menu";
        public const string KeyHintMapPanels = "Map and mod panels";
        public const string KeyHintHelp = "Help";
        public const string KeyHintQuickMap = "Quick map (hold)";
        public const string KeyHintWingOrders = "Wing orders (hold)";
        public const string KeyHintCallWingman = "Call a wingman";
        public const string KeyHintAutopilotLevel = "Autopilot: level";
        public const string KeyHintCallSupport = "Call support";
        public const string KeyHintMarkPoint = "Mark a point";
        public const string StepOpenModMenu = "In flight, open the mod menu";
        public const string StepHoldQuickMap = "Hold it for the quick map";
        public const string StepOpenBigMap = "Open the big map";
        public const string StepOpenModPanel = "Open a mod panel on the map";
        public const string StepCallWingman = "Call a wingman";
        public const string StepCallWingmanViaMap = "Call a wingman: open the map, then Wing";
        public const string StepAutopilotNav = "Let the autopilot fly: map, Wing, Route, then NAV";
        public const string StepAutopilotAutoland = "Try AUTOLAND (FLIGHT in the mod menu) near an airfield";
        public const string StepCallSupport = "Call support on a locked target (needs a forward base)";
        public const string StepMarkPoint = "Mark the point under your sight";
        public const string StepTakeControl = "Pick a friendly unit on the map, press TAKE CONTROL";

        public const string HelpTabLabel = "Help";
        public const string HelpFirstSteps = "FIRST STEPS";
        public const string HelpKeyHintsButton = "KEY HINTS";
        public const string HelpDone = "DONE";
        public const string HelpTodo = "PENDING";

        public const string SaveBattle = "SAVE BATTLE";
        public const string BattleSaved = "BATTLE SAVED";
        public const string SaveFailed = "SAVE FAILED";

        public const string KeysFilterAll = "ALL";
        public const string KeysFilterShared = "SHARED";
        public const string KeysFilterUnbound = "UNBOUND";
        public const string KeysSharedTip = "Show keys assigned to more than one action.";
        public const string KeysUnboundTip = "Show actions without a key.";
        public const string KeysAllBound = "All controls have a key.";
        public const string KeysNoShared = "No shared keys found.";
        public const string KeysGameUnavailable = "Game controls unavailable.";
        public const string KeysCtrlSuffix = " (CTRL)";
        public const string KeysCtrlPrefix = "CTRL + ";
        public const string KeysCtrlAuto = "Ctrl is added automatically. ";
        public const string KeysClearAndMouseHint = "Delete clears the key. Click this control again for the left mouse button.";
        public const string KeysClickHereAgain = "Click here again";

        public const string CacheLeavesRoot = "Cache path leaves the mod's cache root.";
        public const string CacheRootIsLink = "Cache root is a link; no files were removed.";
        public const string CacheLinkSkipped = "A cache link was skipped.";
        public const string SettingsUnavailable = "Settings are unavailable.";
        public const string FactoryResetUnavailable = "Factory reset unavailable. Config storage could not be read.";
        public const string FactoryResetOk = "Factory settings restored. Restart the game to apply all options. Saves and saved presets kept.";
        public const string FactoryResetRestartHint = " Restart the game before continuing. Live setting callbacks may have run.";

        public static string TurnOnFirst(string label) => "Turn on " + label + " first.";
        public static string HelpStepsDone(int finished, int total) => finished + " OF " + total + " DONE";
        public static string HelpKeyHintsMode(string mode) => "KEY HINTS ON HUD: " + mode;
        public static string LoseUnsavedMinutes(int minutes) => "LOSE " + minutes + " MIN?";
        public static string KeysFilterCount(string name, int count) => name + " " + count;
        public static string KeysGameOwners(string joined) => "GAME  " + joined;
        public static string KeysSharePrompt(string label) => label + "  ·  SHARE?";
        public static string KeysPressAgainToShare(string candidate) => "Press " + candidate + " again";
        public static string KeysShareConfirm(string owners, string retryAction) =>
            owners + "\n" + retryAction + " to share. Esc cancels.";
        public static string KeysSharedWith(string owners) => "SHARED  ·  " + owners;
        public static string JoyButton(int button) => "JOY BUTTON " + button;
        public static string JoyPrefix(string name) => "JOY " + name;
        public static string MousePrefix(string name) => "MOUSE " + name;
        public static string CacheCleared(int files, int stacks) =>
            "Cache cleared: " + files + (files == 1 ? " file, " : " files, ") +
            stacks + (stacks == 1 ? " unused render stack." : " unused render stacks.");
        public static string CachePartlyCleared(int files, int stacks, string firstError) =>
            "Cache partly cleared: " + files + (files == 1 ? " file, " : " files, ") +
            stacks + (stacks == 1 ? " render stack. " : " render stacks. ") + firstError;
        public static string FactoryResetBackupNote(string backup, string message) =>
            " Config backup remains at " + backup + ": " + message;
        public static string FactoryResetFailed(string error, string restoreError, bool restart) =>
            "Factory reset failed; previous setting values restored. " + error + restoreError +
            (restart ? FactoryResetRestartHint : "");
    }

    // ARES live editor, tabs, status bar, and Hellgate map overlay labels.
    internal static class Ares
    {
        public const string Title = "ARES";
        public const string TabSpawn = "Spawn";
        public const string TabPowers = "Powers";
        public const string TabCheats = "Cheats";
        public const string TabTitleSpawn = "ARES / Spawn";
        public const string TabTitlePowers = "ARES / Powers";
        public const string TabTitleCheats = "ARES / Cheats";
        public const string HelpSpawn = "Pick a unit, then right-click the map, or click the ground in the live editor. Drag to face.";
        public const string HelpPowers = "Pick a tool, then right-click the map, or click the ground in the live editor. Esc cancels.";
        public const string HelpCheats = "Pilot cheats apply to your aircraft. World changes can affect other players.";

        public const string PatternSingle = "One round directly on target from 1.5 km";
        public const string PatternStrafe = "6 rounds in a 300 m strafing line";
        public const string PatternCluster = "8 rounds over a 250 m cluster";
        public const string PatternCarpet = "12 rounds across a 3x4 carpet corridor";

        public const string All = "All";
        public const string Units = "Units";
        public const string UnitsTitle = "UNITS";
        public const string AttributesTitle = "ATTRIBUTES";
        public const string FilterUnits = "Filter units...";
        public const string Attributes = "Attributes";
        public const string Follow = "Follow";
        public const string Skill = "Skill";
        public const string RouteHeight = "Route height";
        public const string Hold = "Hold";
        public const string HoldTip = "Vehicles and ships stop and stay. Aircraft circle or hover.";
        public const string Free = "Free";
        public const string FreeTip = "Drops your orders. The units follow their own plans again.";
        public const string Repair = "Repair";
        public const string RepairTip = "Full health.";
        public const string Rearm = "Rearm";
        public const string RearmTip = "Full ammunition and fuel.";
        public const string FollowTip = "Keeps the camera with the unit until you fly on. Key: F.";
        public const string TakeControl = "Take control";
        public const string TakeControlTip = "Drive the unit yourself. Leave it to come back here.";
        public const string Destroy = "Destroy";
        public const string DestroyTip = "Blows it up. Key: End.";
        public const string Delete = "Delete";
        public const string DeleteTip = "Takes it away without a trace. Key: Delete.";

        public const string NoOrders = "No orders from you";
        public const string AtLastWaypoint = "At its last waypoint";
        public const string Holding = "Holding";
        public const string Attacking = "Attacking";
        public const string Following = "Following";
        public const string OnPatrol = "On patrol";
        public const string OnItsWay = "On its way";

        public const string OpenLiveEditor = "Open the live editor";
        public const string OpenLiveEditorTip = "Fly a free camera through the battle and place, move and command units in it.";
        public const string SideTip = "Choose a side for new units.";
        public const string KindTip = "Filter the catalog by category.";
        public const string SearchTip = "Type unit name or key to filter the catalog live.";
        public const string ClearSearchTip = "Clear search filter.";
        public const string Catalog = "Catalog";
        public const string OneKit = "1 kit";
        public const string CountTip = "Number of units per placement. Kits are placed as a group.";
        public const string AltitudeTip = "Starting altitude for aircraft.";
        public const string UndoTip = "Undo the last placement.";
        public const string ClearAllTip = "Remove all units placed by ARES.";
        public const string ConfirmClear = "Confirm clear";
        public const string NoEntries = "No entries in this category";
        public const string NoEntriesDot = "No entries in this category.";
        public const string SelectAvailableSide = "Select an available side";
        public const string Armed = "ARMED";
        public const string ArmedClickSpot = "ARMED · Click the spot";
        public const string ArmedRightClickMap = "ARMED · Right-click map";
        public const string Cancel = "Cancel";
        public const string CancelTip = "Cancel the active action (Esc).";
        public const string ClearAllUpper = "CLEAR ALL";
        public const string ConfirmClearOrCancel = "Confirm clear or cancel.";
        public const string HintConfirmClear = "CLICK CONFIRM CLEAR · ESC CANCEL";
        public const string HintClickSpot = "CLICK THE SPOT · ESC CANCEL";
        public const string HintRightClickMap = "RIGHT-CLICK MAP · ESC CANCEL";

        public const string Strike = "Strike";
        public const string MapPowers = "Map powers";
        public const string IgniteFire = "Ignite forest fire";
        public const string LevelRadius = "Level 200m radius";
        public const string CastOps = "Cast OPS";
        public const string PilotAndAircraft = "Pilot & aircraft";
        public const string RepairInvulnerable = "Repair & invulnerable";
        public const string NoFuelBurn = "No fuel burn";
        public const string RefillHalfSec = "Refill every 0.5 s";
        public const string IncludesChaff = "Includes chaff";
        public const string PreventGloc = "Prevent G-LOC";
        public const string Damage50x = "50× damage";
        public const string DoubleThrust = "Double thrust";
        public const string TheaterAndWorld = "Theater & world";
        public const string WorldAndCommand = "world & command";
        public const string OpsWithoutFob = "OPS without FOB";
        public const string OpsWithoutFobSub = "Bypass FOB gate for all OPS";
        public const string BypassReqsTip = "Testing only. Waive authorization, tier and allocation requirements. The host controls this setting.";
        public const string NoOpsCooldownTip = "Remove the wait between OPS requests. The host controls this setting.";
        public const string ShareWithSide = "Share with your side";
        public const string LowGravitySub = "30% gravity on host";
        public const string FreezeOtherUnits = "Freeze other units";
        public const string Speed35Pct = "35% speed";
        public const string UtilityActions = "Utility actions";
        public const string RepairAndRearm = "Repair & rearm";
        public const string AddCredit1000 = "+1000 credit";
        public const string TeleportMe = "Teleport me";
        public const string BecomeGigachad = "Become Gigachad";
        public const string Prev = "Prev";
        public const string Next = "Next";

        public const string Hellgate = "HELLGATE";
        public const string Hell = "HELL";

        public static string UnitsCount(int count) => "UNITS · " + count;
        public static string UnitsTitleCount(int count) => count + " UNITS";
        public static string WaypointProgress(int index, int total) => ", waypoint " + index + " of " + total;
        public static string MatchCount(int shown, int total) => shown + " / " + total + " match";
        public static string PlacedCount(int count) => count + " placed";
        public static string NoMatchingUnits(string query) => "No matching units for \"" + query + "\"";
        public static string NoUnitsMatch(string query) => "No units match \"" + query + "\".";
        public static string AidsSummary(int count, string names) =>
            count + (count == 1 ? " cheat" : " cheats") + " · " + names + (count > 2 ? " +" + (count - 2) : "");
        public static string HellZoneLabel(string label) => "HELL · " + label;
        public static string CorruptingPct(int pct) => "CORRUPTING · " + pct + "%";
        public static string HellAnchor(int number) => "ANCHOR " + number;
    }

    // Command feature non-chrome / non-Str overlays: Economy, Focus Tree, JobCard, QuickMap, ReliefMapHud.
    internal static class CommandOverlay
    {
        public const string Gdp = "GDP";
        public const string Treasury = "TREASURY";
        public const string Factories = "FACTORIES";
        public const string ManpowerPool = "MANPOWER POOL";
        public const string Offline = "OFFLINE";
        public const string WarSpineInactive = "War Spine inactive.";
        public const string NoFactionData = "No faction data.";
        public const string IndustrialBase = "INDUSTRIAL BASE";
        public const string IndIntact = "Intact factories";
        public const string IndDamaged = "Damaged factories";
        public const string IndSynthetic = "Synthetic capacity";
        public const string IndTotalCap = "Total effective capacity";
        public const string IndEfficiency = "Industrial efficiency";
        public const string IndReinvestment = "Economy reinvestment";
        public const string ManpowerLedger = "MANPOWER & FORCE LEDGER";
        public const string MpMobilized = "Mobilized total";
        public const string MpFielded = "Fielded forces";
        public const string MpReserve = "Reserve pool";
        public const string MpCasualties = "KIA casualties";
        public const string MpReplacement = "Replacement rate";
        public const string StrategicResources = "STRATEGIC RESOURCES";
        public const string ColResource = "RESOURCE";
        public const string ColSupDem = "SUP / DEM";
        public const string ColFlow = "FLOW";
        public const string ColEff = "EFF";
        public const string Donate = "DONATE";
        public const string Donate25 = "25%";
        public const string DonateAll = "ALL";
        public const string DonateAllocTip = "Your personal allocation available to donate to the faction treasury.";
        public const string Donate25Tip = "Donate 25% of your personal allocation to the faction treasury.";
        public const string DonateAllTip = "Donate 100% of your personal allocation to the faction treasury.";
        public const string DonationsLocked = "Treasury donations are locked.";
        public const string JoinFactionToDonate = "Join this faction to donate personal allocation.";
        public const string NoAllocation = "No allocation";
        public const string CheckingCooldown = "Checking cooldown\u2026";
        public const string ToFactionTreasury = "To faction treasury";
        public const string NoAllocToDonate = "You have no personal allocation to donate.";
        public const string CheckingCooldownTip = "Checking donation cooldown with host.";

        public const string LaneIndustry = "Industry";
        public const string LaneAir = "Air";
        public const string LaneGround = "Ground";
        public const string Morale = "Morale";
        public const string MoraleTip = "Morale scales readiness and contract pay.";
        public const string MoraleUnavailableTip = "Morale telemetry unavailable.";
        public const string InForce = "In force";
        public const string InForceTip = "Every modifier on this side, by source: faction trait, national focus, doctrine, commanders, theater events and morale.";
        public const string FocusTreeOffline = "Focus tree offline";
        public const string FocusStart = "START";
        public const string FocusTakeSeatTip = "The AI General picks focuses until you take command.";
        public const string Commander = "Commander";
        public const string AiGeneralDecides = "AI general decides";
        public const string FocusCompleted = "Completed.";
        public const string FocusInProgress = "In progress.";
        public const string AnotherFocusFirst = "Another focus must finish first.";
        public const string JoinAnd = " and ";
        public const string JoinOr = " or ";

        public const string LocateJobTip = "Center the map on this job.";
        public const string ReleaseJobTip = "Give up this assignment.";
        public const string StepDone = "DONE";
        public const string StepNow = "NOW";
        public const string StepNext = "NEXT";
        public const string Unassigned = "UNASSIGNED";
        public const string NotReported = "NOT REPORTED";

        public const string QuickChooseAircraft = "Choose aircraft";
        public const string QuickClearSelection = "Clear selection";
        public const string QuickCentreOnMe = "Centre on me";
        public const string QuickNorthUp = "North up";
        public const string QuickClose = "Close";

        public const string ReliefTopViewTip = "Return to the overhead view.";
        public const string ReliefHelpTip = "Show the map controls and shortcuts.";
        public const string ReliefMouseAndKeys = "MOUSE & KEYS";
        public const string ReliefKeyLmb = "LMB";
        public const string ReliefKeyWheel = "Wheel";
        public const string ReliefKeyRmbDrag = "RMB drag";
        public const string ReliefKeyRmb = "RMB";
        public const string ReliefKeyWasd = "WASD";
        public const string ReliefKeyQE = "Q/E";
        public const string ReliefKeyRF = "R/F";
        public const string ReliefKeyHome = "Home";
        public const string ReliefDescSelectPan = "select / pan";
        public const string ReliefDescZoom = "zoom";
        public const string ReliefDescOrbit = "orbit";
        public const string ReliefDescMenu = "menu";
        public const string ReliefDescPan = "pan";
        public const string ReliefDescTurn = "turn";
        public const string ReliefDescTilt = "tilt";
        public const string ReliefDescFit = "fit";

        public static string FactionTreasuryTip(string amount) => "Faction treasury: " + amount;
        public static string GdpTip(string gdp, string delta) =>
            $"Gross Domestic Product: {gdp}\nGrowth rate: {delta}\nDrives passive treasury income and war mobilization.";
        public static string TreasuryTip(string funds, string incomePerMin) =>
            $"Treasury: {funds}\nIncome: +{incomePerMin}/m";
        public static string EfficiencyBadge(string pct) => "AT " + pct;
        public static string FactoriesTip(int intact, int total, int damaged, float synthetic, string effPct) =>
            $"Intact factories: {intact} / {total}\nDamaged: {damaged}\nSynthetic capacity: +{synthetic:0.0}\nEfficiency: {effPct}";
        public static string ManpowerTip(string reserve, string fielded, string total, string casualties, string delta) =>
            $"Reserve pool: {reserve}\nFielded: {fielded}\nMobilized total: {total}\nKIA casualties: {casualties}\nReplenishment: {delta}";
        public static string FactoriesAmount(string amount) => amount + " factories";
        public static string FactoriesPerMin(string amount) => amount + " factories per min";
        public static string ResourceBoostSuffix(float pct) => $" · +{pct:0}% resources";
        public static string ResourceTip(string label, int baseSup, int synth, int totalSup, int dem, float effPct) =>
            $"{label}\nBase supply: {baseSup}\nSynthetic bonus: +{synth}\nTotal supply: {totalSup}\nDemand: {dem}\nEfficiency: {effPct:0}%";
        public static string NextDonationIn(int seconds) => "Next in " + seconds + "s";
        public static string DonationCooldownTip(int seconds) =>
            "One donation per minute. Available again in " + seconds + "s.";
        public static string DecidesLabel(string holder) => holder + " decides";
        public static string FocusWasChosen(string titles) => titles + " was chosen.";
        public static string FocusOpensAfter(string titles) => "Opens after " + titles + ".";
        public static string FocusMustFinishFirst(string title) => title + " must finish first.";
        public static string FocusCloses(string rivals) => "Closes " + rivals + ".";
        public static string QuickCloseWithKey(string key) => "Close · " + key;
        public static string JobHoldLine(string blocker) => "\nHOLD · " + blocker;
        public static string JobPaysOffLine(string effect) => "\n\nPAYS OFF · " + effect;
        public static string JobLeadLine(string lead) => "\nLEAD · " + lead;

        public static string JobKindCaption(string kind) => kind switch
        {
            "ESCORT" => "ESCORT",
            "SEAD" => "SEAD",
            "STRIKE" => "STRIKE",
            "INTERDICT" => "INTERDICT",
            "CAP" => "CAP",
            "RECON" => "RECON",
            "SUPPLY" => "SUPPLY",
            "CAS" => "CAS",
            "SORTIE" => "SORTIE",
            "CONTRACT" => Mission.Contract,
            _ => kind,
        };
    }

    // Remaining non-MFD overlay, preview, weather, mission-stage, and wing-command tips/labels.
    internal static class Overlays
    {
        public const string VideoSkip = "SPACE  SKIP";
        public const string ResetDefeatRecordTip = "Clear the defeat record for all five encounters.";
        public const string No3dPlate = "NO 3D PLATE AVAILABLE";
        public const string DragToOrbit = "DRAG TO ORBIT";
        public const string TakeControl = "TAKE CONTROL";
        public const string WingSpacingTip = "Adjust spacing for the whole wing.";
        public const string WingShapeTip = "Choose a shape for the selected element.";
        public const string WingStackTip = "Offset the whole wing above or below you, in metres.";
        public const string WingDrawTip = "Start drawing, then right-click the map to add waypoints.";
        public const string WingRouteOnceTip = "Fly the route once.";
        public const string WingRouteLoopTip = "Repeat from the first point.";
        public const string WingRoutePingPongTip = "Fly the route back and forth.";
        public const string WingApNavTip = "Follow the plotted or active wing route with your own aircraft.";
        public const string WingApOffTip = "Disengage your autopilot.";
        public const string WingSkywellResupply = "SKYWELL  /  RESUPPLY";
        public const string WingCallTip = "Request this aircraft at the quoted price.";
        public const string WingSupplyTip = "Choose an aircraft, pilot and departure base.";
        public const string WingScopeBarTip = "Select the whole wing, an element or a pilot. Shift adds a pilot to the selection.";
        public const string WingRosterToggleTip = "Expand or collapse the wing roster table.";
        public const string WingPilotFiles = "PILOT FILES";
        public const string WingBioPlaceholder = "A few lines about the pilot, 280 characters at most.";
        public static string WingOrdersToElement(string letter) => "Orders go to Element " + letter + ".";
        public const string WeatherCategoryTip = "Flight category uses visibility and cloud ceiling. Active weather hazards appear here.";
        public const string WeatherVisTip = "Horizontal visibility in kilometers.";
        public const string WeatherWindTip = "Wind speed in knots and the direction it comes from.";
        public const string WeatherRainTip = "Current precipitation intensity. The outlook shows the chance of precipitation later.";
        public const string WeatherStormTip = "Estimated risk from precipitation, turbulence and upcoming storms.";
        public const string WeatherDensityTip = "Air density as a percentage of standard sea-level density.";
    }
}
