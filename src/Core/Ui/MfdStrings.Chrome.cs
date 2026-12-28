using System.Globalization;

namespace BoscaliSummer.Core.Ui;

// English copy for MFD chrome, rail, map context cards, satellite bar and vanilla MFD rebuilds.
// Format methods keep values typed so translations can reorder fields.
internal static partial class MfdStrings
{
    internal static class Chrome
    {
        // Rail & catalog
        public static string Encyclopedia = "Encyclopedia";
        public static string RailExpandTip = "Expand console panel and event log.";
        public static string RailFoldTip = "Fold the panel to give the map more room.";
        public static string RailRequiresAircraftTip = "Available while flying an aircraft.";
        public static string RailKeyTip(string title, string description) =>
            string.IsNullOrEmpty(description) ? title : title + ": " + description;
        public static string RailKeyDisabledTip(string title, string reason) => title + ": " + reason;

        public static string TipWmc = "Wing orders, formations and assignments.";
        public static string TipSqd = "Pilot records, authorizations and studio.";
        public static string TipStr = "Theater command, fronts and intel.";
        public static string TipMis = "Available jobs, briefing and objectives.";
        public static string TipOps = "Operations, FOB and support assets.";
        public static string TipFac = "Faction economy, politics and theater events.";
        public static string TipCom = "Team calls, map markers and messages.";
        public static string TipMap = "Map tools, layers and airfields.";
        public static string TipTgt = "Contacts, groups and display filters.";
        public static string TipDrn = "Drone assignments and status.";
        public static string TipSet = "Pilot preferences and server settings.";
        public static string TipEnv = "Weather, winds and visibility.";
        public static string TipRad = "Radio channels and broadcasts.";
        public static string TipHud = "HUD markers and display layers.";
        public static string TipEnc = "Field encyclopedia: aircraft, vehicles, ordnance and lore.";
        public static string TipMisc = "Incident archive, spawning and sandbox tools.";

        // Event log
        public static string EmptyStamp = "--:--";
        public static string LogFocusEventTip = "Click to focus map on this event.";
        public static string LogCollapseTip = "Collapse the event log.";
        public static string LogExpandTip = "Expand the event log.";
        public static string LogFilterAllTip = "Show all tactical and theater events.";
        public static string LogFilterCombatTip = "Show air and ground combat events.";
        public static string LogFilterWireTip = "Show theater news dispatches.";

        // Map controls pill & armed prompt
        public static string TakeControl = "Take control";
        public static string Release = "Release";
        public static string ReleaseControl = "Release control";
        public static string TipClickAdds = "Toggle whether a click adds to the current selection.";
        public static string TipDragBox = "Use left drag to draw a selection box.";
        public static string TipBoxSideText = "Selection box side filter: {0}. Click to change.";
        public static string TipBoxSide(string sideLabel) =>
            F(TipBoxSideText, sideLabel);
        public static string TipFrameSelection = "Fit the selected icons in the map view.";
        public static string TipSelectSameType = "Select icons of the same type.";
        public static string TipClearSelection = "Clear the current selection.";
        public static string TipTakeControl = "Take direct control of the selected unit, or release active control.";

        // Satellite bottom console
        public static string SatTipTactical = "View the terrain, units and control boundaries.";
        public static string SatTipLogistics = "Inspect resource plants, industry, supply links and transport routes.";
        public static string SatTipOps = "View all active operations on the map.";

        // Context card groups & labels
        public static string GroupCommand = "Command";
        public static string GroupControl = "Control";
        public static string GroupSelect = "Select";
        public static string GroupDrones = "Drones";
        public static string GroupMap = "Map";
        public static string GroupWing = "Wing";

        public static string CtxKeyGround = "Ground";
        public static string CtxKeyFix = "Fix";
        public static string CtxKeyTerrain = "Terrain";
        public static string CtxKeyFromYou = "From you";
        public static string CtxKeyEta = "ETA";
        public static string CtxKeyFromMark = "From mark";
        public static string CtxKeyFromLz = "From LZ";
        public static string CtxKeyUrban = "Urban";
        public static string CtxKeyAirDef = "Air def";
        public static string CtxKeyRecon = "Recon";
        public static string CtxKeyEnemy = "Enemy";
        public static string CtxKeyStatus = "Status";
        public static string CtxKeyCtrl = "CTRL";
        public static string CtxKeyGroup = "Group";
        public static string CtxKeyReadiness = "Readiness";
        public static string CtxKeyFlight = "Flight";
        public static string CtxKeyTasking = "Tasking";
        public static string CtxKeyForces = "Forces";
        public static string CtxKeyObjective = "Objective";
        public static string CtxKeyPost = "Post";
        public static string CtxKeyAirPkg = "Air pkg";
        public static string CtxKeyFront = "Front";

        public static string HoldFriendly = "Friendly held";
        public static string HoldHostile = "Hostile held";
        public static string HoldContested = "Contested  \u00b7  front line";
        public static string HoldUnclaimed = "Unclaimed";
        public static string NoDataDash = "\u2014";
        public static string FixCoordsKmText = "X {0}  Z {1} KM";
        public static string FixCoordsKm(string xKm, string zKm) => F(FixCoordsKmText, xKm, zKm);
        public static string ElevationMetersText = "~{0} M";
        public static string ElevationMeters(string meters) => F(ElevationMetersText, meters);
        public static string EtaAtSpeedText = "{0}:{1}  at present speed";
        public static string EtaAtSpeed(string mm, string ss) => F(EtaAtSpeedText, mm, ss);

        public static string UrbanMetro = "Metro";
        public static string UrbanCity = "City";
        public static string UrbanTown = "Town";
        public static string UrbanZone = "Zone";
        public static string UrbanSummaryText = "{0} · {1}/{2} SP · floor {3}%";
        public static string UrbanSummary(string tier, int intact, int initial, int floorPct) =>
            F(UrbanSummaryText, tier, intact, initial, floorPct);

        public static string AglSuffixText = "  ·  {0} m AGL";
        public static string AglSuffix(string meters) => F(AglSuffixText, meters);
        public static string AirDefRingsText = "{0} {0:Ring|Rings}{1}";
        public static string AirDefRings(int rings, string aglSuffix) =>
            F(AirDefRingsText, rings, aglSuffix);
        public static string AirDefNoneKnownText = "None known{0}";
        public static string AirDefNoneKnown(string aglSuffix) => F(AirDefNoneKnownText, aglSuffix);
        public static string ReconEyesOnText = "Eyes on  ·  {0} ago";
        public static string ReconEyesOn(string age) => F(ReconEyesOnText, age);
        public static string ReconNeverObserved = "Never observed";
        public static string ReconLastSeenText = "Last seen {0} ago";
        public static string ReconLastSeen(string age) => F(ReconLastSeenText, age);
        public static string EnemyGroundForce = "Ground force";
        public static string EnemyTagAt = " \u00b7 AT";
        public static string EnemyTagAd = " \u00b7 AD";
        public static string EnemyTagArty = " \u00b7 Arty";

        public static string TracksSelectedText = "{0} {0:Track|Tracks} selected";
        public static string TracksSelected(int count) =>
            F(TracksSelectedText, count);
        public static string MapMarkersSelectedText = "{0} map markers selected";
        public static string MapMarkersSelected(int count) =>
            F(MapMarkersSelectedText, count);

        public static string KindOwnDrone = "Own drone";
        public static string KindTeamDrone = "Team drone";
        public static string KindHostileTrack = "Hostile track";
        public static string KindOwnTrack = "Own track";
        public static string KindTrack = "Track";
        public static string KindAirbase = "Airbase";
        public static string KindBattleGroupText = "Battle group · {0}";
        public static string KindBattleGroup(string template) => F(KindBattleGroupText, template);
        public static string KindAirPackageText = "Air package · {0}";
        public static string KindAirPackage(string kind) => F(KindAirPackageText, kind);
        public static string KindFrontSectorText = "Front sector · {0}";
        public static string KindFrontSector(string posture) => F(KindFrontSectorText, posture);
        public static string KindCommandOfficer = "Command officer";
        public static string TheaterWord = "Theater";
        public static string FrontNumberText = "Front #{0}";
        public static string FrontNumber(int id) => F(FrontNumberText, id);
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

        public static string PromptRangeMark = "Range mark \u00b7 right-click the map";
        public static string PromptLandingZone = "Landing zone \u00b7 right-click the map";
        public static string PromptCopyFix = "Copy fix \u00b7 right-click the map";
        public static string LegKmText = "{0}° / {1} KM";
        public static string LegKm(string bearingPadded, string km) => F(LegKmText, bearingPadded, km);

        // Vanilla rebuild: Fields (Flight Line)
        public static string FlightLine = "Flight line";
        public static string FriendlyAirfields = "Friendly airfields";
        public static string FilterAll = "All";
        public static string FilterReady = "Ready";
        public static string FilterRunway = "Runway";
        public static string FilterPad = "Pad";
        public static string FilterDeck = "Deck";
        public static string ColGrid = "Grid";
        public static string ColAirfield = "Airfield";
        public static string ColSurface = "Surface";
        public static string ColHangar = "Hangar";
        public static string BtnLocate = "Locate";
        public static string BtnSetReturnField = "Set return field";
        public static string BtnClearReturnField = "Clear return field";
        public static string BtnOpenHangar = "Open hangar";
        public static string FacilityDeck = "Deck";
        public static string FacilityRwyPad = "Rwy + pad";
        public static string FacilityRunway = "Runway";
        public static string FacilityPads = "Pads";
        public static string FacilityStrip = "Strip";
        public static string FieldsSummaryText = "{0} ready  ·  {1} airfields";
        public static string FieldsSummary(int ready, int total) =>
            F(FieldsSummaryText, ready, total);
        public static string WaitingFriendlyAirfields = "Waiting for friendly airfields";
        public static string NoAirfieldMatches = "No airfield matches";
        public static string NotWhileFlying = "Not while flying.";
        public static string TipUseNearestField = "Use the nearest field again.";
        public static string TipEnableQuickMapOverlays = "Enable Quick Map overlays to pin a return field.";
        public static string TipPinReturnField = "Keep this return field on Quick Map instead of the nearest one.";
        public static string QuickMapRtbText = "Quick map  ·  RTB {0}";
        public static string QuickMapRtb(string name) => F(QuickMapRtbText, name);
        public static string FieldSummaryDetail(string name, string fix) => name + "  \u00b7  " + fix;
        public static string FieldFacilitiesDetailText = "\n{0} {0:Runway|Runways}  ·  {1} {1:Pad|Pads}  ·  {2} of {3} hangars free";
        public static string FieldFacilitiesDetail(int runways, int pads, int vacant, int open) =>
            F(FieldFacilitiesDetailText, runways, pads, vacant, open);
        public static string PinnedOnQuickMap = "Pinned on Quick Map";

        // Vanilla rebuild: HUD
        public static string HudTipMode = "Choose which HUD layout to display.";
        public static string HudTipAirDef = "Show only air defense vehicles.";
        public static string HudTipArmor = "Show only armored vehicles.";
        public static string HudTipStrike = "Apply the strike structure filter.";
        public static string HudTipMilitary = "Hide civilian structures.";
        public static string HudTipGateToggle = "Switch between a marker with details and the icon alone.";
        public static string HudTypeFallback = "Type";

        // Vanilla rebuild: Map
        public static string MapRuleOrderGroups = "Order groups";
        public static string MapTabAirfields = "Airfields";
        public static string MapTabTip = "Set the camera, chart layers, opacity, fixes and selection.";
        public static string AirfieldsTabTip = "Find a friendly airfield and check its hangars.";
        public static string MapTipNorthUp = "Rotate the 3D relief map so north is at the top.";
        public static string MapTipTilt = "Switch between the overhead and tilted 3D views.";
        public static string MapTipFit = "Zoom out to show the full theater map.";
        public static string MapTipFollow = "Center the map on your aircraft.";
        public static string MapTipFly = "Use WASD to fly the 3D relief camera.";
        public static string MapTipRelief = "Switch between the 3D relief chart and flat 2D map.";
        public static string MapTipTerrainImg = "Show or hide satellite terrain imagery.";
        public static string MapTipDefaults = "Restore the default layer and display settings.";
        public static string MapTipPlotInk = "Show or hide team drawings without erasing them.";
        public static string MapTerrainOpacity = "Terrain opacity";
        public static string MapOverlayOpacity = "Ink / overlay opacity";
        public static string MapTrayOpacity = "Backdrop dimming";
        public static string MapTipTerrainOpacity = "Adjust terrain imagery opacity on the map.";
        public static string MapTipOverlayOpacity = "Adjust tactical grid and drawing overlay opacity.";
        public static string MapTipTrayOpacity = "Adjust backdrop dimming behind map overlays.";
        public static string MapTipHover = "Choose what appears when you hover over a map icon.";
        public static string MapTipSizes = "Adjust the size of map symbols.";
        public static string MapTipMarkRange = "Right-click the map to set a reference for distance and bearing.";
        public static string MapTipMarkZone = "Right-click the map to place a landing zone.";
        public static string MapTipMarkFix = "Right-click the map to copy its coordinates.";
        public static string MapTipMarkClear = "Remove the current fix and landing zone.";
        public static string MapSelectSectionTipText = "Shift adds to a box selection. Ctrl removes from it.\n{0}";
        public static string MapSelectSectionTip(string ruleName) =>
            F(MapSelectSectionTipText, MfdStrings.Map.RightMouseNow(ruleName));

        // Vanilla rebuild: Mission
        public static string MisTabJobs = "Jobs";
        public static string MisTabBrief = "Brief";
        public static string MisTabGamemode = "Gamemode";
        public static string MisTabTasks = "Tasks";
        public static string MisTipJobs = "Review assignments and available jobs.";
        public static string MisTipBrief = "Read the mission briefing and check faction progress.";
        public static string MisTipGamemode = "Check the rules and current match status.";
        public static string MisTipTasks = "Track the progress of each mission objective.";
        public static string MissionTimePrefixText = "T+{0}";
        public static string MissionTimePrefix(string clock) => F(MissionTimePrefixText, clock);
        public static string ScorePair(string score0, string score1) => score0 + " : " + score1;

        // Vanilla rebuild: Faction
        public static string FacTabEconomy = "Economy";
        public static string FacTabPolitics = "Politics";
        public static string FacTabWarEffort = "War effort";
        public static string FacTipEconomy = "Inspect GDP, treasury cashflow, industrial base, manpower and donations.";
        public static string FacTipPolitics = "Review morale, active modifiers, the live theater event and the national focus tree.";
        public static string FacTipWarEffort = "Compare active units and losses by type.";
        public static string DonateCooldownWaitText = "Not donated: the next one is possible in {0} s.";
        public static string DonateCooldownWait(int seconds) =>
            F(DonateCooldownWaitText, seconds);
        public static string DonateSuccessText = "Donated {0} to faction treasury.";
        public static string DonateSuccess(string amount) =>
            F(DonateSuccessText, amount);
        public static string FactionScoreLineText = "{0}score {1}";
        public static string FactionScoreLine(string extendedUpper, string score) =>
            F(FactionScoreLineText, string.IsNullOrEmpty(extendedUpper) ? "" : extendedUpper + "  \u00b7  ", score);
        public static string KpiAlive = "Alive";
        public static string KpiUnits = "Units";
        public static string KpiCrew = "Crew";
        public static string ClassLiveCountText = "{0}\n{1} live";
        public static string ClassLiveCount(string label, string count) => F(ClassLiveCountText, label, count);
        public static string StatsUnavailableUpper = "Statistics unavailable";
        public static string AirbaseCountText = "{0} airbases";
        public static string AirbaseCount(int count) => F(AirbaseCountText, count);
        public static string PlayerCountText = "{0} players";
        public static string PlayerCount(int count) => F(PlayerCountText, count);
        public static string NoActiveAirbases = "No active airbases";
        public static string NoActivePlayers = "No active players";
        public static string PlayerSublineText = "{0}  ·  score {1}";
        public static string PlayerSubline(string craftUpper, string score) => F(PlayerSublineText, craftUpper, score);

        // Vanilla rebuild: Target
        public static string TgtSortDist = "Dist";
        public static string TgtSortType = "Type";
        public static string TgtSortSide = "Side";
        public static string TgtSortName = "Name";
        public static string TgtLaser = "Laser";
        public static string TgtAll = "All";
        public static string TgtTipLaser = "Show only laser-designated targets.";
        public static string TgtTipReset = "Reset all filters to show every contact.";
        public static string TgtTipInReach = "Show only targets in the active weapon's engagement envelope.";
        public static string TgtTipSort = "Cycle contact sort order: Distance, Type, Side, Name.";
        public static string TgtFilterTruck = "Supply trucks";
        public static string TgtFilterUgv = "Unmanned ground vehicles";
        public static string TgtFilterLcv = "Light cars and scouts";
        public static string TgtFilterAfv = "Armoured fighting vehicles";
        public static string TgtFilterMbt = "Main battle tanks";
        public static string TgtFilterArt = "Artillery";
        public static string TgtFilterAaa = "Anti-aircraft guns";
        public static string TgtFilterIrSam = "Heat-seeking air defence missiles";
        public static string TgtFilterRSam = "Radar-guided air defence missiles";
        public static string TgtFilterRadar = "Radar vehicles";
        public static string TgtChipTipText = "{0} · Click to toggle, right-click to isolate.";
        public static string TgtChipTip(string label) => F(TgtChipTipText, label);
        public static string TgtShortFrd = "Frd";
        public static string TgtShortHost = "Host";
        public static string TgtShortNeut = "Neut";
        public static string TgtShortAir = "Air";
        public static string TgtShortMsl = "Msl";
        public static string TgtShortGnd = "Gnd";
        public static string TgtShortBld = "Bld";
        public static string TgtShortShp = "Shp";
        public static string TgtHeld = "Held";
        public static string TgtHeldCountText = "Held ({0})";
        public static string TgtHeldCount(int count) => F(TgtHeldCountText, count);
        public static string TgtHeldEmptyHint = "Pick a contact below to hold it.";
        public static string MapCursorNoFix = "No fix";
        public static string MisEmptyHint = "Check Brief or Tasks while waiting for new jobs.";
        public static string TgtContacts = "Contacts";
        public static string TgtContactsCountText = "Contacts ({0})";
        public static string TgtContactsCount(int count) => F(TgtContactsCountText, count);
        public static string TgtDrop = "Drop";
        public static string TgtSave = "Save";
        public static string TgtTipDropAll = "Deselect all held targets.";
        public static string TgtTipStoreToggle = "Save the current target list to a quick group.";
        public static string TgtTipRecallGroupText = "Recall {0} target(s) from group G{1}.";
        public static string TgtTipRecallGroupText2 = "Group G{0} is empty.";
        public static string TgtTipRecallGroup(int slot, int count) =>
            count > 0 ? F(TgtTipRecallGroupText, count, slot) : F(TgtTipRecallGroupText2, slot);
        public static string TgtTipStoreGroupText = "Store held targets into group G{0}.";
        public static string TgtTipStoreGroup(int slot) =>
            F(TgtTipStoreGroupText, slot);
        public static string TgtPresets = "Presets";
        public static string TgtOverwrite = "Overwrite";
        public static string TgtRename = "Rename";
        public static string TgtDel = "Del";
        public static string TgtHud = "HUD";
        public static string TgtTipSavePreset = "Save current filters as a new preset.";
        public static string TgtTipOverwritePreset = "Overwrite selected custom preset.";
        public static string TgtTipRenamePreset = "Rename selected custom preset.";
        public static string TgtTipDeletePreset = "Delete selected custom preset.";
        public static string TgtTipFollowHud = "Follow the active HUD target filter.";
        public static string TgtTipApplyPresetText = "Apply filter preset: {0}";
        public static string TgtTipApplyPreset(string name) => F(TgtTipApplyPresetText, name);
        public static string TgtTipBindSlotText = "Bind selected preset to {0}";
        public static string TgtTipBindSlot(string key) => F(TgtTipBindSlotText, key);
        public static string TgtTipBoundSlotText = "{0}: {1}. Click to bind or unbind.";
        public static string TgtTipBoundSlot(string key, string name) => F(TgtTipBoundSlotText, key, name);
        public static string TgtFilterFallback = "Filter";
        public static string TgtUnitFallback = "Unit";
        public static string TgtGroupPrefix = "G";
        public static string TgtStorePrefix = "S";

        // Controller / HOTAS prompt bar & keycap labels
        public static string NavPromptMove = "NAV";
        public static string NavPromptSelect = "Select";
        public static string NavPromptBack = "Back";
        public static string NavPromptPage = "Page";
        public static string NavPromptTab = "Tab";
        public static string NavPromptAdjust = "Adjust";
        public static string NavPromptScroll = "Scroll";
        public static string NavPromptFly = "Fly";
        public static string NavPromptStation = "Station";
        public static string NavPromptFold = "Fold";

        public static string DeviceGamepad = "Gamepad";
        public static string DeviceHotas = "HOTAS";
        public static string DeviceKbm = "KB/M";

        public static string KeyLmb = "LMB";
        public static string KeyRmb = "RMB";
        public static string KeyMmb = "MMB";
        public static string KeyMouseNText = "M{0}";
        public static string KeyMouseN(int number) => F(KeyMouseNText, number);
        public static string KeyJoyButtonText = "Joy {0}";
        public static string KeyJoyButtonText2 = "J{0} B{1}";
        public static string KeyJoyButton(int stick, int button) =>
            stick <= 0 ? F(KeyJoyButtonText, button) : F(KeyJoyButtonText2, stick, button);
    }
}
