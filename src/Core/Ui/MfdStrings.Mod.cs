using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    // Host-bound default copy for zero-dependency AvionicsLib widgets and pure helpers.
    internal static class Avionics
    {
        public static string CollapseSectionTip = "Click to collapse section.";
        public static string ExpandSectionTip = "Click to expand section.";

        public static string SectionToggleTip(bool collapsed) =>
            collapsed ? ExpandSectionTip : CollapseSectionTip;

        public static string AirfieldUseWhyNoAircraft = "no aircraft here";
        public static string AirfieldUseWhyNoHangars = "no hangars left";
        public static string AirfieldUseWhyOutOfAction = "out of action";
        public static string AirfieldUseWhyEnemy = "enemy";
        public static string AirfieldUseWhyNeutral = "neutral";
        public static string AirfieldUseWhy(AirfieldUse use) => use switch
        {
            AirfieldUse.NoAircraft => AirfieldUseWhyNoAircraft,
            AirfieldUse.NoHangars => AirfieldUseWhyNoHangars,
            AirfieldUse.OutOfAction => AirfieldUseWhyOutOfAction,
            AirfieldUse.Enemy => AirfieldUseWhyEnemy,
            AirfieldUse.Neutral => AirfieldUseWhyNeutral,
            _ => "",
        };
    }

    // Core shell, settings maintenance, key-hints, help tab, pause-menu saves, and key-binding review.
    internal static class Shell
    {
        public static string ConfigCatGeneral = "0 General";
        public static string ConfigCatEssentialKeys = "1 Essential Keys";
        public static string ConfigCatKeys = "Keys";
        public static string ConfigDispAskAtStart = "Ask which systems run at mission start";
        public static string ConfigDispCommandEnabled = "Command map and MFD console, needs restart";
        public static string ConfigDispExpertSettings = "Show all advanced config and keys in F1, needs restart";
        public static string ConfigDispMiscMenuKey = "Open standalone Misc window key";

        public static string MiscMenuKeyLabel = "Misc menu key";
        public static string MiscMenuKeyHelp = "Toggle the Misc (Ares / Extras) window directly, including when Avionics (tactical map extension) is turned off.";
        public static string HideKeyHintsLabel = "Hide key hints";
        public static string HideKeyHintsHelp = "Turns the key list off while it shows.";
        public static string KeyHintsChoiceLabel = "Key hints";
        public static string KeyHintsChoiceHelp = "Auto lists the mod's keys on the HUD for your first 10 minutes of flying.";
        public static string KeyHintsModeAuto = "Auto";
        public static string KeyHintsModeOn = "ON";
        public static string KeyHintsModeOff = "Off";
        public static string KeysHeader = "Keys";
        public static string KeyHintsHideRow = "Hide this list";
        public static string KeyHintModMenu = "Mod menu";
        public static string KeyHintMapPanels = "Map and mod panels";
        public static string KeyHintHelp = "Help";
        public static string KeyHintQuickMap = "Quick map (hold)";
        public static string KeyHintWingOrders = "Wing orders (hold)";
        public static string KeyHintCallWingman = "Call a wingman";
        public static string KeyHintAutopilotLevel = "Autopilot: level";
        public static string KeyHintCallSupport = "Call support";
        public static string KeyHintMarkPoint = "Mark a point";
        public static string KeyHintFocus = "Focus";
        public static string StepOpenModMenu = "In flight, open the mod menu";
        public static string StepHoldQuickMap = "Hold it for the quick map";
        public static string StepOpenBigMap = "Open the big map";
        public static string StepOpenModPanel = "Open a mod panel on the map";
        public static string StepCallWingman = "Call a wingman";
        public static string StepCallWingmanViaMap = "Call a wingman: open the map, then Wing";
        public static string StepAutopilotNav = "Let the autopilot fly: map, Wing, Route, then NAV";
        public static string StepAutopilotAutoland = "Try Autoland (Flight in the mod menu) near an airfield";
        public static string StepCallSupport = "Call support on a locked target (needs a forward base)";
        public static string StepMarkPoint = "Mark the point under your sight";
        public static string StepTakeControl = "Pick a friendly unit on the map, press Take control";

        public static string HelpTabLabel = "Help";
        public static string HelpFirstSteps = "First steps";
        public static string HelpKeyHintsButton = "Key hints";
        public static string HelpDone = "Done";
        public static string HelpTodo = "Pending";

        public static string SaveBattle = "Save battle";
        public static string BattleSaved = "Battle saved";
        public static string SaveFailed = "Save failed";

        public static string KeysFilterAll = "All";
        public static string KeysFilterShared = "Shared";
        public static string KeysFilterUnbound = "Unbound";
        public static string KeysSharedTip = "Show keys assigned to more than one action.";
        public static string KeysUnboundTip = "Show actions without a key.";
        public static string KeysAllBound = "All controls have a key.";
        public static string KeysNoShared = "No shared keys found.";
        public static string KeysGameUnavailable = "Game controls unavailable.";
        public static string KeysCtrlSuffix = " (CTRL)";
        public static string KeysCtrlPrefix = "CTRL + ";
        public static string KeysCtrlAuto = "Ctrl is added automatically. ";
        public static string KeysClearAndMouseHint = "Delete clears the key. Click this control again for the left mouse button.";
        public static string KeysClickHereAgain = "Click here again";

        public static string CacheLeavesRoot = "Cache path leaves the mod's cache root.";
        public static string CacheRootIsLink = "Cache root is a link; no files were removed.";
        public static string CacheLinkSkipped = "A cache link was skipped.";
        public static string SettingsUnavailable = "Settings are unavailable.";
        public static string FactoryResetUnavailable = "Factory reset unavailable. Config storage could not be read.";
        public static string FactoryResetOk = "Factory settings restored. Restart the game to apply all options. Saves and saved presets kept.";
        public static string FactoryResetRestartHint = " Restart the game before continuing. Live setting callbacks may have run.";

        public static string TurnOnFirstText = "Turn on {0} first.";
        public static string TurnOnFirst(string label) => F(TurnOnFirstText, label);
        public static string HelpStepsDoneText = "{0} of {1} done";
        public static string HelpStepsDone(int finished, int total) => F(HelpStepsDoneText, finished, total);
        public static string HelpKeyHintsModeText = "Key hints on HUD: {0}";
        public static string HelpKeyHintsMode(string mode) => F(HelpKeyHintsModeText, mode);
        public static string LoseUnsavedMinutesText = "Lose {0} min?";
        public static string LoseUnsavedMinutes(int minutes) => F(LoseUnsavedMinutesText, minutes);
        public static string KeysFilterCount(string name, int count) => name + " " + count;
        public static string KeysGameOwnersText = "Game  {0}";
        public static string KeysGameOwners(string joined) => F(KeysGameOwnersText, joined);
        public static string KeysSharePromptText = "{0}  ·  share?";
        public static string KeysSharePrompt(string label) => F(KeysSharePromptText, label);
        public static string KeysPressAgainToShareText = "Press {0} again";
        public static string KeysPressAgainToShare(string candidate) => F(KeysPressAgainToShareText, candidate);
        public static string KeysShareConfirmText = "{0}\n{1} to share. Esc cancels.";
        public static string KeysShareConfirm(string owners, string retryAction) =>
            F(KeysShareConfirmText, owners, retryAction);
        public static string KeysSharedWithText = "Shared  ·  {0}";
        public static string KeysSharedWith(string owners) => F(KeysSharedWithText, owners);
        public static string JoyButtonText = "Joy button {0}";
        public static string JoyButton(int button) => F(JoyButtonText, button);
        public static string JoyPrefixText = "Joy {0}";
        public static string JoyPrefix(string name) => F(JoyPrefixText, name);
        public static string MousePrefixText = "Mouse {0}";
        public static string MousePrefix(string name) => F(MousePrefixText, name);
        public static string CacheClearedText = "Cache cleared: {0} {0:file|files}, {1} {1:unused render stack|unused render stacks}.";
        public static string CacheCleared(int files, int stacks) =>
            F(CacheClearedText, files, stacks);
        public static string CachePartlyClearedText = "Cache partly cleared: {0} {0:file|files}, {1} {1:render stack|render stacks}. {2}";
        public static string CachePartlyCleared(int files, int stacks, string firstError) =>
            F(CachePartlyClearedText, files, stacks, firstError);
        public static string FactoryResetBackupNoteText = " Config backup remains at {0}: {1}";
        public static string FactoryResetBackupNote(string backup, string message) =>
            F(FactoryResetBackupNoteText, backup, message);
        public static string FactoryResetFailedText = "Factory reset failed; previous setting values restored. {0}{1}{2}";
        public static string FactoryResetFailed(string error, string restoreError, bool restart) =>
            F(FactoryResetFailedText, error, restoreError, restart ? FactoryResetRestartHint : "");
    }

    // ARES live editor, tabs, status bar, and Hellgate map overlay labels.
    internal static class Ares
    {
        public static string Title = "Ares";
        public static string TabSpawn = "Spawn";
        public static string TabPowers = "Powers";
        public static string TabCheats = "Cheats";
        public static string TabTitleSpawn = "Ares / Spawn";
        public static string TabTitlePowers = "Ares / Powers";
        public static string TabTitleCheats = "Ares / Cheats";
        public static string HelpSpawn = "Pick a unit, then right-click the map, or click the ground in the live editor. Drag to face.";
        public static string HelpPowers = "Pick a tool, then right-click the map, or click the ground in the live editor. Esc cancels.";
        public static string HelpCheats = "Pilot cheats apply to your aircraft. World changes can affect other players.";

        public static string PatternSingle = "One round directly on target from 1.5 km";
        public static string PatternStrafe = "6 rounds in a 300 m strafing line";
        public static string PatternCluster = "8 rounds over a 250 m cluster";
        public static string PatternCarpet = "12 rounds across a 3x4 carpet corridor";

        public static string All = "All";
        public static string Units = "Units";
        public static string UnitsTitle = "Units";
        public static string AttributesTitle = "Attributes";
        public static string FilterUnits = "Filter units...";
        public static string Attributes = "Attributes";
        public static string Follow = "Follow";
        public static string Skill = "Skill";
        public static string RouteHeight = "Route height";
        public static string Hold = "Hold";
        public static string HoldTip = "Vehicles and ships stop and stay. Aircraft circle or hover.";
        public static string Free = "Free";
        public static string FreeTip = "Drops your orders. The units follow their own plans again.";
        public static string Repair = "Repair";
        public static string RepairTip = "Full health.";
        public static string Rearm = "Rearm";
        public static string RearmTip = "Full ammunition and fuel.";
        public static string FollowTip = "Keeps the camera with the unit until you fly on. Key: F.";
        public static string TakeControl = "Take control";
        public static string TakeControlTip = "Drive the unit yourself. Leave it to come back here.";
        public static string Destroy = "Destroy";
        public static string DestroyTip = "Blows it up. Key: End.";
        public static string Delete = "Delete";
        public static string DeleteTip = "Takes it away without a trace. Key: Delete.";

        public static string NoOrders = "No orders from you";
        public static string AtLastWaypoint = "At its last waypoint";
        public static string Holding = "Holding";
        public static string Attacking = "Attacking";
        public static string Following = "Following";
        public static string OnPatrol = "On patrol";
        public static string OnItsWay = "On its way";

        public static string OpenLiveEditor = "Open the live editor";
        public static string OpenLiveEditorTip = "Fly a free camera through the battle and place, move and command units in it.";
        public static string SideTip = "Choose a side for new units.";
        public static string KindTip = "Filter the catalog by category.";
        public static string SearchTip = "Type unit name or key to filter the catalog live.";
        public static string ClearSearchTip = "Clear search filter.";
        public static string Catalog = "Catalog";
        public static string OneKit = "1 kit";
        public static string CountTip = "Number of units per placement. Kits are placed as a group.";
        public static string AltitudeTip = "Starting altitude for aircraft.";
        public static string UndoTip = "Undo the last placement, move or delete.";
        public static string ClearAllTip = "Remove all units placed by Ares.";
        public static string ConfirmClear = "Confirm clear";
        public static string NoEntries = "No entries in this category";
        public static string NoEntriesDot = "No entries in this category.";
        public static string SelectAvailableSide = "Select an available side";
        public static string Armed = "Armed";
        public static string ArmedClickSpot = "Armed · Click the spot";
        public static string ArmedRightClickMap = "Armed · Right-click map";
        public static string Cancel = "Cancel";
        public static string CancelTip = "Cancel the active action (Esc).";
        public static string ClearAllUpper = "Clear all";
        public static string ConfirmClearOrCancel = "Confirm clear or cancel.";
        public static string HintConfirmClear = "Click confirm clear · ESC cancel";
        public static string HintClickSpot = "Click the spot · ESC cancel";
        public static string HintRightClickMap = "Right-click map · ESC cancel";

        public static string Strike = "Strike";
        public static string MapPowers = "Map powers";
        public static string IgniteFire = "Ignite forest fire";
        public static string LevelRadius = "Level 200m radius";
        public static string CastOps = "Cast OPS";
        public static string PilotAndAircraft = "Pilot & aircraft";
        public static string RepairInvulnerable = "Repair & invulnerable";
        public static string NoFuelBurn = "No fuel burn";
        public static string RefillHalfSec = "Refill every 0.5 s";
        public static string IncludesChaff = "Includes chaff";
        public static string PreventGloc = "Prevent G-LOC";
        public static string Damage50x = "50× damage";
        public static string DoubleThrust = "Double thrust";
        public static string TheaterAndWorld = "Theater & world";
        public static string WorldAndCommand = "world & command";
        public static string OpsWithoutFob = "OPS without FOB";
        public static string OpsWithoutFobSub = "Bypass FOB gate for all OPS";
        public static string BypassReqsTip = "Testing only. Waive authorization, tier and allocation requirements. The host controls this setting.";
        public static string NoOpsCooldownTip = "Remove the wait between OPS requests. The host controls this setting.";
        public static string ShareWithSide = "Share with your side";
        public static string LowGravitySub = "30% gravity on host";
        public static string FreezeOtherUnits = "Freeze other units";
        public static string Speed35Pct = "35% speed";
        public static string UtilityActions = "Utility actions";
        public static string RepairAndRearm = "Repair & rearm";
        public static string AddCredit1000 = "+1000 credit";
        public static string TeleportMe = "Teleport me";
        public static string BecomeGigachad = "Become Gigachad";
        public static string Prev = "Prev";
        public static string Next = "Next";

        public static string Formation = "Formation";
        public static string Spacing = "Spacing";
        public static string AirMode = "Air mode";
        public static string Airborne = "Airborne";
        public static string Parked = "Parked";
        public static string SpawnSkill = "AI skill";
        public static string SpawnInvuln = "Spawn invuln";
        public static string Recent = "Recent";
        public static string RecentTip = "Re-arm one of your last spawned units or kits.";

        public static string Modules = "Modules";
        public static string RepairArea = "Repair 250m";
        public static string RearmArea = "Rearm 250m";
        public static string DestroyArea = "Destroy 250m";
        public static string DeleteArea = "Delete 250m";

        public static string Environment = "Environment";
        public static string Weather = "Weather";
        public static string WeatherClear = "Clear";
        public static string WeatherScattered = "Scattered";
        public static string WeatherOvercast = "Overcast";
        public static string WeatherStorm = "Storm";
        public static string Wind = "Wind";
        public static string CloudCeiling = "Clouds";
        public static string TimeDawn = "Dawn";
        public static string TimeNoon = "Noon";
        public static string TimeDusk = "Dusk";
        public static string TimeNight = "Night";

        public static string Presets = "Presets";
        public static string PilotPack = "Pilot pack";
        public static string ClearCheats = "Clear cheats";
        public static string FriendlyGod = "Friendly god";
        public static string FriendlyGodSub = "All friendly units invulnerable";
        public static string AddCredit10k = "+10k credit";
        public static string ClearMissiles = "Clear missiles";
        public static string HealFriendly = "Heal friendly";

        public static string Possess = "Possess";
        public static string CaptureAndFly = "Capture & fly";
        public static string PossessUnavailable = "Unavailable";
        public static string FullRestore = "Full restore";
        public static string Invulnerable = "Invulnerable";
        public static string InvulnOn = "Invuln: ON";
        public static string InvulnOff = "Invuln: Off";
        public static string SwitchSide = "Switch side";
        public static string CopyUnit = "Copy";
        public static string SelectNearby = "Select nearby";
        public static string SelectSameType = "Same type";

        public static string SpawnHere = "Spawn here";
        public static string PasteHere = "Paste here";
        public static string TeleportHere = "Teleport here";
        public static string JumpHere = "Jump camera here";
        public static string StrikeHere = "Strike here";
        public static string FireHere = "Ignite fire";
        public static string RepairHere = "Repair 250m";
        public static string LevelHere = "Level 200m";
        public static string GroundPoint = "Ground point";

        public static string SortSide = "Side";
        public static string SortDist = "Dist";
        public static string SortName = "Name";
        public static string CamSpeed = "Speed";
        public static string IconsAll = "Icons: All";
        public static string IconsTactical = "Icons: Tac";
        public static string IconsMinimal = "Icons: Min";
        public static string Nvg = "NVG";
        public static string Map = "Map";
        public static string HideUi = "Hide UI";
        public static string ExitZeus = "Exit";

        public static string Hellgate = "Aperture";
        public static string Hell = "The Fold";

        public static string AttackTargetText = "Attack {0} ({1})";
        public static string AttackTarget(string name, int count) => F(AttackTargetText, name, count);
        public static string FollowTargetText = "Follow {0} ({1})";
        public static string FollowTarget(string name, int count) => F(FollowTargetText, name, count);

        public static string UnitsCountText = "Units · {0}";
        public static string UnitsCount(int count) => F(UnitsCountText, count);
        public static string UnitsTitleCountText = "{0} units";
        public static string UnitsTitleCount(int count) => F(UnitsTitleCountText, count);
        public static string WaypointProgressText = ", waypoint {0} of {1}";
        public static string WaypointProgress(int index, int total) => F(WaypointProgressText, index, total);
        public static string MatchCountText = "{0} / {1} match";
        public static string MatchCount(int shown, int total) => F(MatchCountText, shown, total);
        public static string PlacedCountText = "{0} placed";
        public static string PlacedCount(int count) => F(PlacedCountText, count);
        public static string NoMatchingUnitsText = "No matching units for \"{0}\"";
        public static string NoMatchingUnits(string query) => F(NoMatchingUnitsText, query);
        public static string NoUnitsMatchText = "No units match \"{0}\".";
        public static string NoUnitsMatch(string query) => F(NoUnitsMatchText, query);
        public static string AidsSummaryText = "{0} {0:cheat|cheats} · {1}{2}";
        public static string AidsSummary(int count, string names) =>
            F(AidsSummaryText, count, names, count > 2 ? " +" + (count - 2) : "");
        public static string HellZoneLabelText = "Bleed · {0}";
        public static string HellZoneLabel(string label) => F(HellZoneLabelText, label);
        public static string CorruptingPctText = "Phase bleed · {0}%";
        public static string CorruptingPct(int pct) => F(CorruptingPctText, pct);
        public static string HellAnchorText = "Anchor {0}";
        public static string HellAnchor(int number) => F(HellAnchorText, number);
    }

    // Command feature non-chrome / non-Str overlays: Economy, Focus Tree, JobCard, QuickMap, ReliefMapHud.
    internal static class CommandOverlay
    {
        public static string Gdp = "GDP";
        public static string Treasury = "Treasury";
        public static string Factories = "Factories";
        public static string ManpowerPool = "Manpower pool";
        public static string Offline = "Offline";
        public static string WarSpineInactive = "War Spine inactive.";
        public static string NoFactionData = "No faction data.";
        public static string IndustrialBase = "Industrial base";
        public static string IndIntact = "Intact factories";
        public static string IndDamaged = "Damaged factories";
        public static string IndSynthetic = "Synthetic capacity";
        public static string IndTotalCap = "Total effective capacity";
        public static string IndEfficiency = "Industrial efficiency";
        public static string IndReinvestment = "Economy reinvestment";
        public static string ManpowerLedger = "Manpower & force ledger";
        public static string MpMobilized = "Mobilized total";
        public static string MpFielded = "Fielded forces";
        public static string MpReserve = "Reserve pool";
        public static string MpCasualties = "KIA casualties";
        public static string MpReplacement = "Replacement rate";
        public static string StrategicResources = "Strategic resources";
        public static string ColResource = "Resource";
        public static string ColSupDem = "Sup / dem";
        public static string ColFlow = "Flow";
        public static string ColEff = "Eff";
        public static string Donate = "Donate";
        public static string Donate25 = "25%";
        public static string DonateAll = "All";
        public static string DonateAllocTip = "Your personal allocation available to donate to the faction treasury.";
        public static string Donate25Tip = "Donate 25% of your personal allocation to the faction treasury.";
        public static string DonateAllTip = "Donate 100% of your personal allocation to the faction treasury.";
        public static string DonationsLocked = "Treasury donations are locked.";
        public static string JoinFactionToDonate = "Join this faction to donate personal allocation.";
        public static string NoAllocation = "No allocation";
        public static string CheckingCooldown = "Checking cooldown\u2026";
        public static string ToFactionTreasury = "To faction treasury";
        public static string NoAllocToDonate = "You have no personal allocation to donate.";
        public static string CheckingCooldownTip = "Checking donation cooldown with host.";

        public static string InForce = "In force";
        public static string InForceTip = "Active modifiers on this side from sector archetypes, plants, generals, and interdiction.";
        public static string Commander = "Commander";
        public static string AiGeneralDecides = "AI general decides";
        public static string JoinAnd = " and ";
        public static string JoinOr = " or ";

        public static string LocateJobTip = "Center the map on this job.";
        public static string ReleaseJobTip = "Give up this assignment.";
        public static string StepDone = "Done";
        public static string StepNow = "Now";
        public static string StepNext = "Next";
        public static string Unassigned = "Unassigned";
        public static string NotReported = "Not reported";

        public static string QuickChooseAircraft = "Choose aircraft";
        public static string QuickClearSelection = "Clear selection";
        public static string QuickCentreOnMe = "Centre on me";
        public static string QuickNorthUp = "North up";
        public static string QuickClose = "Close";

        public static string ReliefTopViewTip = "Return to the overhead view.";
        public static string ReliefHelpTip = "Show the map controls and shortcuts.";
        public static string ReliefMouseAndKeys = "Mouse & keys";
        public static string ReliefKeyLmb = "LMB";
        public static string ReliefKeyWheel = "Wheel";
        public static string ReliefKeyRmbDrag = "RMB drag";
        public static string ReliefKeyRmb = "RMB";
        public static string ReliefKeyWasd = "WASD";
        public static string ReliefKeyQE = "Q/E";
        public static string ReliefKeyRF = "R/F";
        public static string ReliefKeyHome = "Home";
        public static string ReliefDescSelectPan = "select / pan";
        public static string ReliefDescZoom = "zoom";
        public static string ReliefDescOrbit = "orbit";
        public static string ReliefDescMenu = "menu";
        public static string ReliefDescPan = "pan";
        public static string ReliefDescTurn = "turn";
        public static string ReliefDescTilt = "tilt";
        public static string ReliefDescFit = "fit";

        public static string FactionTreasuryTipText = "Faction treasury: {0}";
        public static string FactionTreasuryTip(string amount) => F(FactionTreasuryTipText, amount);
        public static string GdpTipText = "Gross Domestic Product: {0}\nGrowth rate: {1}\nDrives passive treasury income and war mobilization.";
        public static string GdpTip(string gdp, string delta) =>
            F(GdpTipText, gdp, delta);
        public static string TreasuryTipText = "Treasury: {0}\nIncome: +{1}/m";
        public static string TreasuryTip(string funds, string incomePerMin) =>
            F(TreasuryTipText, funds, incomePerMin);
        public static string EfficiencyBadgeText = "AT {0}";
        public static string EfficiencyBadge(string pct) => F(EfficiencyBadgeText, pct);
        public static string FactoriesTipText = "Intact factories: {0} / {1}\nDamaged: {2}\nSynthetic capacity: +{3}\nEfficiency: {4}";
        public static string FactoriesTip(int intact, int total, int damaged, float synthetic, string effPct) =>
            F(FactoriesTipText, intact, total, damaged, (synthetic).ToString("0.0"), effPct);
        public static string ManpowerTipText = "Reserve pool: {0}\nFielded: {1}\nMobilized total: {2}\nKIA casualties: {3}\nReplenishment: {4}";
        public static string ManpowerTip(string reserve, string fielded, string total, string casualties, string delta) =>
            F(ManpowerTipText, reserve, fielded, total, casualties, delta);
        public static string FactoriesAmountText = "{0} factories";
        public static string FactoriesAmount(string amount) => F(FactoriesAmountText, amount);
        public static string FactoriesPerMinText = "{0} factories per min";
        public static string FactoriesPerMin(string amount) => F(FactoriesPerMinText, amount);
        public static string ResourceBoostSuffixText = " · +{0}% resources";
        public static string ResourceBoostSuffix(float pct) => F(ResourceBoostSuffixText, (pct).ToString("0"));
        public static string ResourceTipText = "{0}\nBase supply: {1}\nSynthetic bonus: +{2}\nTotal supply: {3}\nDemand: {4}\nEfficiency: {5}%";
        public static string ResourceTip(string label, int baseSup, int synth, int totalSup, int dem, float effPct) =>
            F(ResourceTipText, label, baseSup, synth, totalSup, dem, (effPct).ToString("0"));
        public static string NextDonationInText = "Next in {0}s";
        public static string NextDonationIn(int seconds) => F(NextDonationInText, seconds);
        public static string DonationCooldownTipText = "One donation per minute. Available again in {0}s.";
        public static string DonationCooldownTip(int seconds) =>
            F(DonationCooldownTipText, seconds);
        public static string DecidesLabelText = "{0} decides";
        public static string DecidesLabel(string holder) => F(DecidesLabelText, holder);
        public static string FocusWasChosenText = "{0} was chosen.";
        public static string FocusWasChosen(string titles) => F(FocusWasChosenText, titles);
        public static string FocusOpensAfterText = "Opens after {0}.";
        public static string FocusOpensAfter(string titles) => F(FocusOpensAfterText, titles);
        public static string FocusMustFinishFirstText = "{0} must finish first.";
        public static string FocusMustFinishFirst(string title) => F(FocusMustFinishFirstText, title);
        public static string FocusClosesText = "Closes {0}.";
        public static string FocusCloses(string rivals) => F(FocusClosesText, rivals);
        public static string QuickCloseWithKeyText = "Close · {0}";
        public static string QuickCloseWithKey(string key) => F(QuickCloseWithKeyText, key);
        public static string JobHoldLineText = "\nHold · {0}";
        public static string JobHoldLine(string blocker) => F(JobHoldLineText, blocker);
        public static string JobPaysOffLineText = "\n\nPays off · {0}";
        public static string JobPaysOffLine(string effect) => F(JobPaysOffLineText, effect);
        public static string JobLeadLineText = "\nLead · {0}";
        public static string JobLeadLine(string lead) => F(JobLeadLineText, lead);

        public static string JobKindCaptionEscort = "Escort";
        public static string JobKindCaptionSead = "SEAD";
        public static string JobKindCaptionStrike = "Strike";
        public static string JobKindCaptionInterdict = "Interdict";
        public static string JobKindCaptionCap = "CAP";
        public static string JobKindCaptionRecon = "Recon";
        public static string JobKindCaptionSupply = "Supply";
        public static string JobKindCaptionCas = "CAS";
        public static string JobKindCaptionSortie = "Sortie";
        public static string JobKindCaption(string kind) => kind switch
        {
            "ESCORT" => JobKindCaptionEscort,
            "SEAD" => JobKindCaptionSead,
            "STRIKE" => JobKindCaptionStrike,
            "INTERDICT" => JobKindCaptionInterdict,
            "CAP" => JobKindCaptionCap,
            "RECON" => JobKindCaptionRecon,
            "SUPPLY" => JobKindCaptionSupply,
            "CAS" => JobKindCaptionCas,
            "SORTIE" => JobKindCaptionSortie,
            "CONTRACT" => Mission.Contract,
            _ => kind,
        };
    }

    // Remaining non-MFD overlay, preview, weather, mission-stage, and wing-command tips/labels.
    internal static class Overlays
    {
        public static string VideoSkip = "SPACE  SKIP";
        public static string ResetDefeatRecordTip = "Clear the defeat record for all five encounters.";
        public static string No3dPlate = "NO 3D PLATE AVAILABLE";
        public static string DragToOrbit = "DRAG TO ORBIT";
        public static string TakeControl = "TAKE CONTROL";
        public static string WingSpacingTip = "Adjust spacing for the whole wing.";
        public static string WingShapeTip = "Choose a shape for the selected element.";
        public static string WingStackTip = "Offset the whole wing above or below you, in metres.";
        public static string WingDrawTip = "Start drawing, then right-click the map to add waypoints.";
        public static string WingRouteOnceTip = "Fly the route once.";
        public static string WingRouteLoopTip = "Repeat from the first point.";
        public static string WingRoutePingPongTip = "Fly the route back and forth.";
        public static string WingApNavTip = "Follow the plotted or active wing route with your own aircraft.";
        public static string WingApOffTip = "Disengage your autopilot.";
        public static string WingSkywellResupply = "SKYWELL  /  RESUPPLY";
        public static string WingCallTip = "Request this aircraft at the quoted price.";
        public static string WingSupplyTip = "Choose an aircraft, pilot and departure base.";
        public static string WingScopeBarTip = "Select the whole wing, an element or a pilot. Shift adds a pilot to the selection.";
        public static string WingRosterToggleTip = "Expand or collapse the wing roster table.";
        public static string WingPilotFiles = "PILOT FILES";
        public static string WingBioPlaceholder = "A few lines about the pilot, 280 characters at most.";
        public static string WingOrdersToElementText = "Orders go to Element {0}.";
        public static string WingOrdersToElement(string letter) => F(WingOrdersToElementText, letter);
        public static string WeatherCategoryTip = "Flight category uses visibility and cloud ceiling. Active weather hazards appear here.";
        public static string WeatherVisTip = "Horizontal visibility in kilometers.";
        public static string WeatherWindTip = "Wind speed in knots and the direction it comes from.";
        public static string WeatherRainTip = "Current precipitation intensity. The outlook shows the chance of precipitation later.";
        public static string WeatherStormTip = "Estimated risk from precipitation, turbulence and upcoming storms.";
        public static string WeatherDensityTip = "Air density as a percentage of standard sea-level density.";
    }
}
