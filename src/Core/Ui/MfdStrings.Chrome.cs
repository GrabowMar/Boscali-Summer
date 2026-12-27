using System.Globalization;

namespace BoscaliSummer.Core.Ui;

// English copy for MFD chrome, rail, map context cards, satellite bar and vanilla MFD rebuilds.
// Format methods keep values typed so translations can reorder fields.
internal static partial class MfdStrings
{
    internal static class Chrome
    {
        // Rail & catalog
        public const string Encyclopedia = "Encyclopedia";
        public const string RailExpandTip = "Expand console panel and event log.";
        public const string RailFoldTip = "Fold the panel to give the map more room.";
        public const string RailRequiresAircraftTip = "Available while flying an aircraft.";
        public static string RailKeyTip(string title, string description) =>
            string.IsNullOrEmpty(description) ? title : title + ": " + description;
        public static string RailKeyDisabledTip(string title, string reason) => title + ": " + reason;

        public const string TipWmc = "Wing orders, formations and assignments.";
        public const string TipSqd = "Pilot records, authorizations and studio.";
        public const string TipStr = "Theater command, fronts and intel.";
        public const string TipMis = "Available jobs, briefing and objectives.";
        public const string TipOps = "Operations, FOB and support assets.";
        public const string TipFac = "Faction economy, politics and theater events.";
        public const string TipCom = "Team calls, map markers and messages.";
        public const string TipMap = "Map tools, layers and airfields.";
        public const string TipTgt = "Contacts, groups and display filters.";
        public const string TipDrn = "Drone assignments and status.";
        public const string TipSet = "Pilot preferences and server settings.";
        public const string TipEnv = "Weather, winds and visibility.";
        public const string TipRad = "Radio channels and broadcasts.";
        public const string TipHud = "HUD markers and display layers.";
        public const string TipEnc = "Field encyclopedia: aircraft, vehicles, ordnance and lore.";
        public const string TipMisc = "Incident archive, spawning and sandbox tools.";

        // Event log
        public const string EmptyStamp = "--:--";
        public const string LogFocusEventTip = "Click to focus map on this event.";
        public const string LogCollapseTip = "Collapse the event log.";
        public const string LogExpandTip = "Expand the event log.";
        public const string LogFilterAllTip = "Show all tactical and theater events.";
        public const string LogFilterCombatTip = "Show air and ground combat events.";
        public const string LogFilterWireTip = "Show theater news dispatches.";

        // Map controls pill & armed prompt
        public const string TakeControl = "TAKE CONTROL";
        public const string Release = "RELEASE";
        public const string ReleaseControl = "RELEASE CONTROL";
        public const string TipClickAdds = "Toggle whether a click adds to the current selection.";
        public const string TipDragBox = "Use left drag to draw a selection box.";
        public static string TipBoxSide(string sideLabel) =>
            "Selection box side filter: " + sideLabel + ". Click to change.";
        public const string TipFrameSelection = "Fit the selected icons in the map view.";
        public const string TipSelectSameType = "Select icons of the same type.";
        public const string TipClearSelection = "Clear the current selection.";
        public const string TipTakeControl = "Take direct control of the selected unit, or release active control.";

        // Satellite bottom console
        public const string SatTipTactical = "View the terrain, units and control boundaries.";
        public const string SatTipLogistics = "Inspect resource plants, industry, supply links and transport routes.";
        public const string SatTipOps = "View all active operations on the map.";

        // Context card groups & labels
        public const string GroupCommand = "COMMAND";
        public const string GroupControl = "CONTROL";
        public const string GroupSelect = "SELECT";
        public const string GroupDrones = "DRONES";
        public const string GroupMap = "MAP";
        public const string GroupWing = "WING";

        public const string CtxKeyGround = "GROUND";
        public const string CtxKeyFix = "FIX";
        public const string CtxKeyTerrain = "TERRAIN";
        public const string CtxKeyFromYou = "FROM YOU";
        public const string CtxKeyEta = "ETA";
        public const string CtxKeyFromMark = "FROM MARK";
        public const string CtxKeyFromLz = "FROM LZ";
        public const string CtxKeyUrban = "URBAN";
        public const string CtxKeyAirDef = "AIR DEF";
        public const string CtxKeyRecon = "RECON";
        public const string CtxKeyEnemy = "ENEMY";
        public const string CtxKeyStatus = "STATUS";
        public const string CtxKeyCtrl = "CTRL";
        public const string CtxKeyGroup = "GROUP";
        public const string CtxKeyReadiness = "READINESS";
        public const string CtxKeyFlight = "FLIGHT";
        public const string CtxKeyTasking = "TASKING";
        public const string CtxKeyForces = "FORCES";
        public const string CtxKeyObjective = "OBJECTIVE";
        public const string CtxKeyPost = "POST";
        public const string CtxKeyAirPkg = "AIR PKG";
        public const string CtxKeyFront = "FRONT";

        public const string HoldFriendly = "FRIENDLY HELD";
        public const string HoldHostile = "HOSTILE HELD";
        public const string HoldContested = "CONTESTED  \u00b7  FRONT LINE";
        public const string HoldUnclaimed = "UNCLAIMED";
        public const string NoDataDash = "\u2014";
        public static string FixCoordsKm(string xKm, string zKm) => "X " + xKm + "  Z " + zKm + " KM";
        public static string ElevationMeters(string meters) => "~" + meters + " M";
        public static string EtaAtSpeed(string mm, string ss) => mm + ":" + ss + "  AT PRESENT SPEED";

        public const string UrbanMetro = "METRO";
        public const string UrbanCity = "CITY";
        public const string UrbanTown = "TOWN";
        public const string UrbanZone = "ZONE";
        public static string UrbanSummary(string tier, int intact, int initial, int floorPct) =>
            tier + " \u00b7 " + intact.ToString(CultureInfo.InvariantCulture) + "/" +
            initial.ToString(CultureInfo.InvariantCulture) + " SP \u00b7 FLOOR " +
            floorPct.ToString(CultureInfo.InvariantCulture) + "%";

        public static string AglSuffix(string meters) => "  \u00b7  " + meters + " M AGL";
        public static string AirDefRings(int rings, string aglSuffix) =>
            rings.ToString(CultureInfo.InvariantCulture) + (rings == 1 ? " RING" : " RINGS") + aglSuffix;
        public static string AirDefNoneKnown(string aglSuffix) => "NONE KNOWN" + aglSuffix;
        public static string ReconEyesOn(string age) => "EYES ON  \u00b7  " + age + " AGO";
        public const string ReconNeverObserved = "NEVER OBSERVED";
        public static string ReconLastSeen(string age) => "LAST SEEN " + age + " AGO";
        public const string EnemyGroundForce = "GROUND FORCE";
        public const string EnemyTagAt = " \u00b7 AT";
        public const string EnemyTagAd = " \u00b7 AD";
        public const string EnemyTagArty = " \u00b7 ARTY";

        public static string TracksSelected(int count) =>
            count == 1 ? "1 TRACK SELECTED" : count.ToString(CultureInfo.InvariantCulture) + " TRACKS SELECTED";
        public static string MapMarkersSelected(int count) =>
            count.ToString(CultureInfo.InvariantCulture) + " MAP MARKERS SELECTED";

        public const string KindOwnDrone = "OWN DRONE";
        public const string KindTeamDrone = "TEAM DRONE";
        public const string KindHostileTrack = "HOSTILE TRACK";
        public const string KindOwnTrack = "OWN TRACK";
        public const string KindTrack = "TRACK";
        public const string KindAirbase = "AIRBASE";
        public static string KindBattleGroup(string template) => "BATTLE GROUP \u00b7 " + template;
        public static string KindAirPackage(string kind) => "AIR PACKAGE \u00b7 " + kind;
        public static string KindFrontSector(string posture) => "FRONT SECTOR \u00b7 " + posture;
        public const string KindCommandOfficer = "COMMAND OFFICER";
        public const string TheaterWord = "THEATER";
        public static string FrontNumber(int id) => "FRONT #" + id.ToString(CultureInfo.InvariantCulture);
        public static string GroupReadout(int alive, int max, string sector) =>
            alive.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture) + " \u00b7 " + sector;
        public static string ReadinessReadout(int pct, string stance) =>
            pct.ToString(CultureInfo.InvariantCulture) + "% \u00b7 " + stance;
        public static string FlightReadout(int alive, int planned, string phase) =>
            alive.ToString(CultureInfo.InvariantCulture) + "/" + planned.ToString(CultureInfo.InvariantCulture) + " \u00b7 " + phase;
        public static string CompactGroup(string name, int alive, int max) =>
            name + " \u00b7 " + alive.ToString(CultureInfo.InvariantCulture) + "/" + max.ToString(CultureInfo.InvariantCulture);
        public static string CompactAirPkg(string callsign, string kind, string phase) =>
            callsign + " \u00b7 " + kind + " \u00b7 " + phase;
        public static string CompactFront(string label, string posture) => label + " \u00b7 " + posture;

        public const string PromptRangeMark = "RANGE MARK \u00b7 RIGHT-CLICK THE MAP";
        public const string PromptLandingZone = "LANDING ZONE \u00b7 RIGHT-CLICK THE MAP";
        public const string PromptCopyFix = "COPY FIX \u00b7 RIGHT-CLICK THE MAP";
        public static string LegKm(string bearingPadded, string km) => bearingPadded + "\u00b0 / " + km + " KM";

        // Vanilla rebuild: Fields (Flight Line)
        public const string FlightLine = "FLIGHT LINE";
        public const string FriendlyAirfields = "FRIENDLY AIRFIELDS";
        public const string FilterAll = "ALL";
        public const string FilterReady = "READY";
        public const string FilterRunway = "RUNWAY";
        public const string FilterPad = "PAD";
        public const string FilterDeck = "DECK";
        public const string ColGrid = "GRID";
        public const string ColAirfield = "AIRFIELD";
        public const string ColSurface = "SURFACE";
        public const string ColHangar = "HANGAR";
        public const string BtnLocate = "LOCATE";
        public const string BtnSetReturnField = "SET RETURN FIELD";
        public const string BtnClearReturnField = "CLEAR RETURN FIELD";
        public const string BtnOpenHangar = "OPEN HANGAR";
        public const string FacilityDeck = "DECK";
        public const string FacilityRwyPad = "RWY+PAD";
        public const string FacilityRunway = "RUNWAY";
        public const string FacilityPads = "PADS";
        public const string FacilityStrip = "STRIP";
        public static string FieldsSummary(int ready, int total) =>
            ready.ToString(CultureInfo.InvariantCulture) + " READY  \u00b7  " +
            total.ToString(CultureInfo.InvariantCulture) + " AIRFIELDS";
        public const string WaitingFriendlyAirfields = "Waiting for friendly airfields";
        public const string NoAirfieldMatches = "No airfield matches";
        public const string NotWhileFlying = "Not while flying.";
        public const string TipUseNearestField = "Use the nearest field again.";
        public const string TipEnableQuickMapOverlays = "Enable Quick Map overlays to pin a return field.";
        public const string TipPinReturnField = "Keep this return field on Quick Map instead of the nearest one.";
        public static string QuickMapRtb(string name) => "QUICK MAP  \u00b7  RTB " + name;
        public static string FieldSummaryDetail(string name, string fix) => name + "  \u00b7  " + fix;
        public static string FieldFacilitiesDetail(int runways, int pads, int vacant, int open) =>
            "\n" + runways.ToString(CultureInfo.InvariantCulture) + (runways == 1 ? " RUNWAY  \u00b7  " : " RUNWAYS  \u00b7  ") +
            pads.ToString(CultureInfo.InvariantCulture) + (pads == 1 ? " PAD  \u00b7  " : " PADS  \u00b7  ") +
            vacant.ToString(CultureInfo.InvariantCulture) + " OF " + open.ToString(CultureInfo.InvariantCulture) + " HANGARS FREE";
        public const string PinnedOnQuickMap = "Pinned on Quick Map";

        // Vanilla rebuild: HUD
        public const string HudTipMode = "Choose which HUD layout to display.";
        public const string HudTipAirDef = "Show only air defense vehicles.";
        public const string HudTipArmor = "Show only armored vehicles.";
        public const string HudTipStrike = "Apply the strike structure filter.";
        public const string HudTipMilitary = "Hide civilian structures.";
        public const string HudTipGateToggle = "Switch between a marker with details and the icon alone.";
        public const string HudTypeFallback = "Type";

        // Vanilla rebuild: Map
        public const string MapRuleOrderGroups = "Order groups";
        public const string MapTabAirfields = "Airfields";
        public const string MapTabTip = "Set the camera, chart layers, opacity, fixes and selection.";
        public const string AirfieldsTabTip = "Find a friendly airfield and check its hangars.";
        public const string MapTipNorthUp = "Rotate the 3D relief map so north is at the top.";
        public const string MapTipTilt = "Switch between the overhead and tilted 3D views.";
        public const string MapTipFit = "Zoom out to show the full theater map.";
        public const string MapTipFollow = "Center the map on your aircraft.";
        public const string MapTipFly = "Use WASD to fly the 3D relief camera.";
        public const string MapTipRelief = "Switch between the 3D relief chart and flat 2D map.";
        public const string MapTipTerrainImg = "Show or hide satellite terrain imagery.";
        public const string MapTipDefaults = "Restore the default layer and display settings.";
        public const string MapTipPlotInk = "Show or hide team drawings without erasing them.";
        public const string MapTerrainOpacity = "TERRAIN OPACITY";
        public const string MapOverlayOpacity = "INK / OVERLAY OPACITY";
        public const string MapTrayOpacity = "BACKDROP DIMMING";
        public const string MapTipTerrainOpacity = "Adjust terrain imagery opacity on the map.";
        public const string MapTipOverlayOpacity = "Adjust tactical grid and drawing overlay opacity.";
        public const string MapTipTrayOpacity = "Adjust backdrop dimming behind map overlays.";
        public const string MapTipHover = "Choose what appears when you hover over a map icon.";
        public const string MapTipSizes = "Adjust the size of map symbols.";
        public const string MapTipMarkRange = "Right-click the map to set a reference for distance and bearing.";
        public const string MapTipMarkZone = "Right-click the map to place a landing zone.";
        public const string MapTipMarkFix = "Right-click the map to copy its coordinates.";
        public const string MapTipMarkClear = "Remove the current fix and landing zone.";
        public static string MapSelectSectionTip(string ruleName) =>
            "Shift adds to a box selection. Ctrl removes from it.\n" + MfdStrings.Map.RightMouseNow(ruleName);

        // Vanilla rebuild: Mission
        public const string MisTabJobs = "Jobs";
        public const string MisTabBrief = "Brief";
        public const string MisTabGamemode = "Gamemode";
        public const string MisTabTasks = "Tasks";
        public const string MisTipJobs = "Review assignments and available jobs.";
        public const string MisTipBrief = "Read the mission briefing and check faction progress.";
        public const string MisTipGamemode = "Check the rules and current match status.";
        public const string MisTipTasks = "Track the progress of each mission objective.";
        public static string MissionTimePrefix(string clock) => "T+" + clock;
        public static string ScorePair(string score0, string score1) => score0 + " : " + score1;

        // Vanilla rebuild: Faction
        public const string FacTabEconomy = "Economy";
        public const string FacTabPolitics = "Politics";
        public const string FacTabWarEffort = "War effort";
        public const string FacTipEconomy = "Inspect GDP, treasury cashflow, industrial base, manpower and donations.";
        public const string FacTipPolitics = "Review morale, active modifiers, the live theater event and the national focus tree.";
        public const string FacTipWarEffort = "Compare active units and losses by type.";
        public static string DonateCooldownWait(int seconds) =>
            "Not donated: the next one is possible in " + seconds.ToString(CultureInfo.InvariantCulture) + " s.";
        public static string DonateSuccess(string amount) =>
            "Donated " + amount + " to faction treasury.";
        public static string FactionScoreLine(string extendedUpper, string score) =>
            (string.IsNullOrEmpty(extendedUpper) ? "" : extendedUpper + "  \u00b7  ") + "SCORE " + score;
        public const string KpiAlive = "ALIVE";
        public const string KpiUnits = "UNITS";
        public const string KpiCrew = "CREW";
        public static string ClassLiveCount(string label, string count) => label + "\n" + count + " LIVE";
        public const string StatsUnavailableUpper = "STATISTICS UNAVAILABLE";
        public static string AirbaseCount(int count) => count.ToString(CultureInfo.InvariantCulture) + " AIRBASES";
        public static string PlayerCount(int count) => count.ToString(CultureInfo.InvariantCulture) + " PLAYERS";
        public const string NoActiveAirbases = "NO ACTIVE AIRBASES";
        public const string NoActivePlayers = "NO ACTIVE PLAYERS";
        public static string PlayerSubline(string craftUpper, string score) => craftUpper + "  \u00b7  SCORE " + score;

        // Vanilla rebuild: Target
        public const string TgtSortDist = "DIST";
        public const string TgtSortType = "TYPE";
        public const string TgtSortSide = "SIDE";
        public const string TgtSortName = "NAME";
        public const string TgtLaser = "LASER";
        public const string TgtAll = "ALL";
        public const string TgtTipLaser = "Show only laser-designated targets.";
        public const string TgtTipReset = "Reset all filters to show every contact.";
        public const string TgtTipInReach = "Show only targets in the active weapon's engagement envelope.";
        public const string TgtTipSort = "Cycle contact sort order: Distance, Type, Side, Name.";
        public const string TgtFilterTruck = "Supply trucks";
        public const string TgtFilterUgv = "Unmanned ground vehicles";
        public const string TgtFilterLcv = "Light cars and scouts";
        public const string TgtFilterAfv = "Armoured fighting vehicles";
        public const string TgtFilterMbt = "Main battle tanks";
        public const string TgtFilterArt = "Artillery";
        public const string TgtFilterAaa = "Anti-aircraft guns";
        public const string TgtFilterIrSam = "Heat-seeking air defence missiles";
        public const string TgtFilterRSam = "Radar-guided air defence missiles";
        public const string TgtFilterRadar = "Radar vehicles";
        public static string TgtChipTip(string label) => label + " \u00b7 Click to toggle, right-click to isolate.";
        public const string TgtShortFrd = "FRD";
        public const string TgtShortHost = "HOST";
        public const string TgtShortNeut = "NEUT";
        public const string TgtShortAir = "AIR";
        public const string TgtShortMsl = "MSL";
        public const string TgtShortGnd = "GND";
        public const string TgtShortBld = "BLD";
        public const string TgtShortShp = "SHP";
        public const string TgtHeld = "HELD";
        public static string TgtHeldCount(int count) => "HELD (" + count.ToString(CultureInfo.InvariantCulture) + ")";
        public const string TgtHeldEmptyHint = "Pick a contact below to hold it.";
        public const string MapCursorNoFix = "NO FIX";
        public const string MisEmptyHint = "Check Brief or Tasks while waiting for new jobs.";
        public const string TgtContacts = "CONTACTS";
        public static string TgtContactsCount(int count) => "CONTACTS (" + count.ToString(CultureInfo.InvariantCulture) + ")";
        public const string TgtDrop = "DROP";
        public const string TgtSave = "SAVE";
        public const string TgtTipDropAll = "Deselect all held targets.";
        public const string TgtTipStoreToggle = "Save the current target list to a quick group.";
        public static string TgtTipRecallGroup(int slot, int count) =>
            count > 0
                ? "Recall " + count.ToString(CultureInfo.InvariantCulture) + " target(s) from group G" + slot.ToString(CultureInfo.InvariantCulture) + "."
                : "Group G" + slot.ToString(CultureInfo.InvariantCulture) + " is empty.";
        public static string TgtTipStoreGroup(int slot) =>
            "Store held targets into group G" + slot.ToString(CultureInfo.InvariantCulture) + ".";
        public const string TgtPresets = "PRESETS";
        public const string TgtOverwrite = "OVERWRITE";
        public const string TgtRename = "RENAME";
        public const string TgtDel = "DEL";
        public const string TgtHud = "HUD";
        public const string TgtTipSavePreset = "Save current filters as a new preset.";
        public const string TgtTipOverwritePreset = "Overwrite selected custom preset.";
        public const string TgtTipRenamePreset = "Rename selected custom preset.";
        public const string TgtTipDeletePreset = "Delete selected custom preset.";
        public const string TgtTipFollowHud = "Follow the active HUD target filter.";
        public static string TgtTipApplyPreset(string name) => "Apply filter preset: " + name;
        public static string TgtTipBindSlot(string key) => "Bind selected preset to " + key;
        public static string TgtTipBoundSlot(string key, string name) => key + ": " + name + ". Click to bind or unbind.";
        public const string TgtFilterFallback = "FILTER";
        public const string TgtUnitFallback = "UNIT";
        public const string TgtGroupPrefix = "G";
        public const string TgtStorePrefix = "S";

        // Controller / HOTAS prompt bar & keycap labels
        public const string NavPromptMove = "NAV";
        public const string NavPromptSelect = "SELECT";
        public const string NavPromptBack = "BACK";
        public const string NavPromptPage = "PAGE";
        public const string NavPromptTab = "TAB";
        public const string NavPromptAdjust = "ADJUST";
        public const string NavPromptScroll = "SCROLL";
        public const string NavPromptFly = "FLY";
        public const string NavPromptStation = "STATION";
        public const string NavPromptFold = "FOLD";

        public const string DeviceGamepad = "GAMEPAD";
        public const string DeviceHotas = "HOTAS";
        public const string DeviceKbm = "KB/M";

        public const string KeyLmb = "LMB";
        public const string KeyRmb = "RMB";
        public const string KeyMmb = "MMB";
        public static string KeyMouseN(int number) => "M" + number.ToString(CultureInfo.InvariantCulture);
        public static string KeyJoyButton(int stick, int button) =>
            stick <= 0
                ? "JOY " + button.ToString(CultureInfo.InvariantCulture)
                : "J" + stick.ToString(CultureInfo.InvariantCulture) + " B" + button.ToString(CultureInfo.InvariantCulture);
    }
}
