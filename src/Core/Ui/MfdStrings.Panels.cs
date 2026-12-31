namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    internal static class EncyclopediaPanel
    {
        public static string PrevPageTip = "Previous page of index entries.";
        public static string NextPageTip = "Next page of index entries.";
        public static string IndexHeader(string shelf, string count) => shelf + " · " + count;
        public static string IndexHeaderPaged(string shelf, string count, string pageInfo) => shelf + " · " + count + " · " + pageInfo;
    }

    internal static class StrPanel
    {
        public static string TabSectors = "SECTORS";
        public static string TabArmies = "ARMIES";
        public static string TabContracts = "CONTRACTS";
        public static string TabSectorsTip = "Strategic sectors, ownership, supply, bonuses, and plant status.";
        public static string TabArmiesTip = "Army groups, deployment, stances, orders, and assigned generals.";
        public static string TabContractsTip = "Active and offered pilot sortie contracts tied to sectors.";
        public static string FoldDrawerTip = "Fold the STR drawer to view the full map.";

        public static string SeatLockedTip = "Command seat is locked by the host.";
        public static string YouCommand = "You command";
        public static string YouCommandLocked = "You cmd (Locked)";
        public static string SeatLocked = "Seat locked";
        public static string HandBackToAiTip = "Hand theater command back to the AI General.";
        public static string AiAutoTakeTip = "AI General is active. Issuing any order automatically takes command.";
        public static string ReleaseToAiTip = "Release theater command to the AI General.";
        public static string LockedToAppointTip = "Seat is locked to host appointment.";
        public static string TakeSeatTip = "Take theater command. The AI General runs the war when the seat is released.";
        public static string PlayerFallback = "Player";
        public static string HostControls = "Host controls";
        public static string Lock = "Lock";
        public static string Unlock = "Unlock";
        public static string KickToAi = "Kick to AI";
        public static string Appoint = "Appoint";
        public static string HostLockTip = "Lock or unlock the Commander Seat so only the host can appoint commanders.";
        public static string HostKickTip = "Remove the current player commander and return control to the AI General.";
        public static string HostAppointTip = "Choose a faction player to appoint to the Commander Seat.";
        public static string CurrentHolderText = "{0} (Current)";
        public static string CurrentHolder(string name) => F(CurrentHolderText, name);

        public static string Sectors = "Sectors";
        public static string NoSectors = "No strategic sectors available.";
        public static string NoOwnedSectors = "No owned sectors.";
        public static string SelectedSector = "SELECTED SECTOR";
        public static string Assign = "ASSIGN";
        public static string Generals = "GENERALS";
        public static string BluZero = "BLU 0";
        public static string RedZero = "RED 0";
        public static string ZeroContested = "0 CONTESTED";
        public static string SectorOrderGarrison = "GARRISON";
        public static string SectorOrderAttack = "ATTACK";
        public static string SectorOrderReserve = "RESERVE";
        public static string FortifySector = "Fortify";
        public static string FortifySectorTip = "Fortify the most threatened owned hub in this sector.";
        public static string FocusSectorTip = "Click to focus this sector on the map.";
        public static string Contested = "CONTESTED";
        public static string SupplyCut = "CUT";
        public static string AnchorAirfield = "AIRFIELD";
        public static string AnchorFortressIntact = "FORTRESS";
        public static string AnchorFortressBreached = "FORT BREACHED";
        public static string FortShort = "FORT";
        public static string AirShort = "AIR";
        public static string AttackNearest = "ATTACK (NEAREST)";
        public static string GarrisonNearest = "GARRISON (NEAREST)";
        public static string CtrlQuickAttack = "CTRL+RMB ATTACK";
        public static string CtrlQuickGarrison = "CTRL+RMB GARRISON";
        public static string AcceptSortieShort = "ACCEPT SORTIE";
        public static string TakeCommandShort = "TAKE CMD";
        public static string FortTag = "FORT";
        public static string AirTag = "AIR";
        public static string StanceBal = "BAL";
        public static string StanceAgg = "AGG";
        public static string StanceDef = "DEF";
        public static string NoGroupsReady = "NO GROUPS READY";
        public static string HoverSelectHint = "CLICK SELECT | RMB ACTIONS | CTRL+RMB DISPATCH";

        public static string ArmyGroups = "Army groups";
        public static string NoArmyGroupsFielded = "No army groups fielded.";
        public static string DeployArmyGroup = "Deploy group";
        public static string NoSpawnAvailable = "No friendly spawn zone in this sector.";
        public static string GroupSingular = "group";
        public static string GroupPlural = "groups";
        public static string VehicleSingular = "vehicle";
        public static string VehiclePlural = "vehicles";
        public static string Deploy = "Deploy";
        public static string DeployFromStockTip = "Deploy from reserve stockpile inside the selected sector.";
        public static string BuyCostText = "Buy {0}";
        public static string BuyCost(string cost) => F(BuyCostText, cost);
        public static string EmergencyBuyTipText = "Emergency purchase ({0} from War Pool) inside the selected sector.";
        public static string EmergencyBuyTip(string cost) => F(EmergencyBuyTipText, cost);
        public static string SelectedGroupsCountText = "{0} groups selected";
        public static string SelectedGroupsCount(int count) => F(SelectedGroupsCountText, count);
        public static string ReadOnlyUntilCommand = "Read only until you take command.";
        public static string AssignGeneral = "Assign general";
        public static string Unassign = "Unassign";
        public static string GeneralKia = "KIA";
        public static string CommandStaffSummaryText = ", {0} KIA";
        public static string CommandStaffSummaryText2 = "Command staff: {0} active ({1} posted{2})";
        public static string CommandStaffSummary(int alive, int assigned, int kia) =>
            F(CommandStaffSummaryText2, alive, assigned, kia > 0 ? F(CommandStaffSummaryText, kia) : "");

        public static string Contracts = "Contracts";
        public static string NoContracts = "No active or offered contracts.";
        public static string AcceptContract = "Accept";
        public static string CancelContract = "Cancel";
        public static string ActiveContracts = "Active";
        public static string OfferedContracts = "Offered";
        public static string WarPool = "War pool";
        public static string EconomyResources = "Economy & resources";
        public static string FactoryPriority = "Factory priority";
        public static string PresetBalanced = "Balanced";
        public static string PresetArmor = "Armor";
        public static string PresetAirBlitz = "Air blitz";
        public static string PresetDefense = "Defense";
        public static string PresetBalancedTip = "Balanced factory allocation across economy, air, armor, and support.";
        public static string PresetArmorTip = "Heavy armor and mechanized production surge.";
        public static string PresetAirBlitzTip = "Maximize fighter and helicopter airframe production.";
        public static string PresetDefenseTip = "Prioritize air defense, artillery, and synthetic resources.";
        public static string ProductionDisabled = "Factory production is disabled for this mission.";
        public static string ResourceShortageFooter = "Resource shortage is slowing production";
        public static string ResFuel = "Fuel";
        public static string ResMunitions = "Munitions";
        public static string ResComponents = "Components";
        public static string ResNuclear = "Nuclear";
        public static string ResourceTipText = "{0} / Supply {1} / Demand {2} / Click to highlight map plants.";
        public static string ResourceTip(string label, int supply, int demand) =>
            F(ResourceTipText, label, supply, demand);
        public static string MillionsText = "${0}M";
        public static string Millions(string amount) => F(MillionsText, amount);
        public static string MillionsPerMinText = "+{0}M/m";
        public static string MillionsPerMin(string amount) => F(MillionsPerMinText, amount);
        public static string VehiclesCountText = "{0} vehicles";
        public static string VehiclesCount(string count) => F(VehiclesCountText, count);
        public static string ClickToFocusMap = "Click to focus on map.";
    }

    internal static class OpsPanel
    {
        // Preserves OpsPanelText.cs exact wording (cockpit prose font lacks >= glyph).
        private static string Ground = "Open, level ground in friendly territory at least 2.5 km from airfields.";
        public static string PlacementHintText = "FOB optional. {0}";
        public static string PlacementHint(bool optional) => optional ? F(PlacementHintText, Ground) : Ground;
        public static string SlotLocked = "Locked";
        public static string SlotOver = "Over";
        public static string SlotFull = "Full";
        public static string SlotUsed = "Used";
        public static string DevCommandRequired = "Command required";
        public static string DevOverLimit = "Over limit";
        public static string DevSlotsFull = "Slots full";
        public static string DevFreeSlot = "Free slot";
        public static string DevFreeSlots = "Free slots";

        public static string TabFobTip = "Deploy or relocate your open FOB camp, build localized field works, deploy air defenses, and add branch upgrades.";
        public static string TabSpaceTip = "Orbital reconnaissance, GMTI tracking, ASAT and kinetic strikes.";
        public static string TabCyberTip = "Radar jamming, comms blackout and launch net hacks. Every hack out of the data center raises the trace; a full one shows the enemy your FOB.";
        public static string TabSofTip = "A helicopter lands the team for watch posts, lasing and sabotage. Its job done, the team stays out 4 min and takes the next call near it at once.";
        public static string TabFiresTip = "Artillery barrages, smoke/EMP screens and guided rounds. The guns hit what your side has found and shell the area when it has found nothing.";
        public static string ReturnToStr = "STR";
        public static string ReturnToStrTip = "Return to Theater Command (STR)";
        public static string Missions = "Missions";
        public static string BaseDevelopment = "Base development";
        public static string FobRequiredShort = "FOB required";
        public static string FobRequiredHint = "These missions start from a forward base.";
        public static string NoFobActiveFooter = "NO-FOB active";
        public static string NoFobCheatActive = "No-FOB cheat active";
        public static string NoFobCheatPill = "No-FOB";
        public static string NoFobCheatTip = "No-FOB cheat active. Missions skip the FOB, branch tier, range, and authorization checks.";
        public static string NoFobCheatShortTip = "No-FOB cheat active.";
        public static string Free = "Free";
        public static string Bypass = "Bypass";
        public static string BaseSlots = "Base slots";
        public static string FundsEmptyTip = "Personal Funds ($M) grow and maintain your FOB. Join a faction to deploy.";
        public static string OpsPointsEmptyTip = "Operation Points (OP) pay for all OPS missions and satellite reposition burns.";
        public static string OpIncomeEmptyTip = "Passive OP/min from player rank and standing FOB buildings, plus 15-35 OP per completed contract or objective and up to 25 OP per kill, half as much again inside a running OPS mission.";
        public static string BaseEmptyTip = "FOB branch slot capacity and active OPS missions.";
        public static string AimAbortBody = "Esc or Cancel to abort";
        public static string AimRepositionSat = "Right-click map to reposition satellite";
        public static string AimPlaceFob = "Right-click map to place FOB";
        public static string AimRelocateFob = "Right-click map to relocate FOB";
        public static string FooterRepositionSat = "Right-click map to reposition satellite · Esc cancels";
        public static string AuthMax = "Auth max";
        public static string C2Up = "C2 UP";
        public static string Auth = "Auth";
        public static string MasteryHint = "\nGrades 4-6 grant mastery perks (lower OP cost/CD, extended range/duration/slots).";
        public static string Mode = "Mode";
        public static string Orbit = "Orbit";
        public static string Armed = "Armed";
        public static string AimOnMap = "Aim on map";
        public static string Launch = "Launch";
        public static string FobTab = "FOB tab";
        public static string Cancel = "Cancel";
        public static string CancelTargetTip = "Cancel targeting (Esc).";
        public static string SwitchModeTip = "Switch mission mode.";
        public static string LocateEnemySatTip = "Locate hostile satellite on map.";
        public static string LocateOnMapTip = "Locate on the map.";
        public static string Ascent = "Ascent";
        public static string ShotDown = "Shot down";
        public static string Cheat = "Cheat";
        public static string ReadyNoFob = "Ready · NO-FOB";
        public static string AwaitingLaunch = "Awaiting launch";
        public static string Offline = "Offline";
        public static string NotBuilt = "Not built";
        public static string Lost = "Lost";
        public static string Paused = "Paused";
        public static string Moving = "Moving";
        public static string Inbound = "Inbound";
        public static string Ready = "Ready";
        public static string ReadyUpper = "Ready";
        public static string WaitingSatOrbit = "Waiting for satellite in orbit";
        public static string SiteLost = "Site lost";
        public static string MovingUpper = "Moving";
        public static string InboundUpper = "Inbound";
        public static string Falling = "Falling";
        public static string GlobalRangeNoFob = "Global range · NO-FOB";
        public static string ImpactWeakened = "Impact · sector weakened";
        public static string AsatAscending = "ASAT · ascending";
        public static string AsatSpaceDenied = "ASAT · space denied";
        public static string PromptRepositionSat = "Right-click map to reposition satellite";
        public static string BranchSpace = "Space";
        public static string BranchCyber = "Cyber";
        public static string BranchSof = "SOF";
        public static string BranchFires = "Fires";
        public static string BranchFob = "FOB";
        public static string FamilyFires = "Fires";
        public static string FamilySpace = "Space";
        public static string FamilyCyber = "Cyber";
        public static string FamilySof = "SOF";
        public static string Wait = "Wait";
        public static string Track = "Track";
        public static string Optional = "Optional";
        public static string RebuildAvailable = "Rebuild available";
        public static string SatStandby = "Standby";

        public static string NoFobReadyText = "No-FOB · {0} ready";
        public static string NoFobReady(int ready) => F(NoFobReadyText, ready);
        public static string AimFireTitleText = "Right-click map to fire {0}";
        public static string AimFireTitle(string label) => F(AimFireTitleText, label);
        public static string AimFireFooterText = "Right-click map to fire {0} · Esc cancels";
        public static string AimFireFooter(string label) => F(AimFireFooterText, label);
        public static string FundsTipText = "\nBypass Requirements active: FOB builds cost $0.";
        public static string FundsTipText2 = "FOB Funds: {0}\nPersonal money ($M) grows and maintains your FOB: Found ({1}), build modules, relocate ({2}), reinforce ({3}), and rebuilds.{4}";
        public static string FundsTip(string val, string found, string relocate, string reinforce, bool bypass) =>
            F(FundsTipText2, val, found, relocate, reinforce, bypass ? FundsTipText : "");
        public static string OpTipText = "\nAt OP cap: spend OP or upgrade the Command line (140 / 180 / 240 OP cap).";
        public static string OpTipText2 = "Operation Points: {0} / {1} OP\nAll 13 OPS missions and satellite reposition burns cost OP. Separate from FOB Funds ($M) and Theater War Pool.{2}";
        public static string OpTip(int bal, int cap, bool atCap) =>
            F(OpTipText2, bal, cap, atCap ? OpTipText : "");
        public static string OpIncomeTipText = "OP Income: {0} OP\nRank R{1}: {2} · FOB: {3}\n+15-35 OP per completed contract or objective\nUp to +25 OP per kill, half as much again inside a running OPS mission";
        public static string OpIncomeTip(string total, int rank, string rankRate, string fobRate) =>
            F(OpIncomeTipText, total, rank, rankRate, fobRate);
        public static string OfCapText = "of {0}";
        public static string OfCap(string cap) => F(OfCapText, cap);
        public static string LiveCountText = "{0} live";
        public static string LiveCount(string count) => F(LiveCountText, count);
        public static string NoFobBaseTipText = "NO-FOB cheat active · Active OPS missions: {0}";
        public static string NoFobBaseTip(int live) => F(NoFobBaseTipText, live);
        public static string NoFobDeployedTipText = "No FOB deployed\nActive OPS missions: {0}";
        public static string NoFobDeployedTip(int live) => F(NoFobDeployedTipText, live);
        public static string BaseSlotsTipText = "\nFOB is currently relocating.";
        public static string BaseSlotsTipText2 = "FOB Branch Slots: {0} ({1})\nActive OPS missions: {2}{3}";
        public static string BaseSlotsTip(string val, string tag, int live, bool moving) =>
            F(BaseSlotsTipText2, val, tag, live, moving ? BaseSlotsTipText : "");
        public static string MasteryTipText = "\nMastery ({0}): Space OP cost {1}, range +{2} · Cyber CD {3}, dur +{4} · SOF CD {5}, +{6} slots.";
        public static string MasteryTip(string mastery, string spCost, string spRng, string cyCd, string cyDur, string sofCd, int extraSlots) =>
            F(MasteryTipText, mastery, spCost, spRng, cyCd, cyDur, sofCd, extraSlots);
        public static string C2TipText = "\nC2 mast up: OP cost {0}, CD {1}, range +{2} (not Space).";
        public static string C2Tip(string cost, string cd, string reach) =>
            F(C2TipText, cost, cd, reach);
        public static string ClearedTiersTipText = "Cleared Tiers: Space L{0} · Cyber L{1} · SOF L{2} (Fires always cleared).{3}{4}";
        public static string ClearedTiersTip(int space, int cyber, int sof, string masteryTip, string c2Tip) =>
            F(ClearedTiersTipText, space, cyber, sof, masteryTip, c2Tip);
        public static string CooldownBadgeText = "Cooldown -{0}%";
        public static string CooldownBadge(string pct) => F(CooldownBadgeText, pct);
        public static string CooldownTipText = "{0}/4 branches standing. Mission cooldown -{1}%.";
        public static string CooldownTip(int branches, string pct) => F(CooldownTipText, branches, pct);
        public static string OrbitInText = "Orbit in {0}";
        public static string OrbitIn(string clock) => F(OrbitInText, clock);
        public static string TruckEtaText = "Truck ETA {0}";
        public static string TruckEta(string clock) => F(TruckEtaText, clock);
        public static string ActionBuildOrRebuildText = "Rebuild ";
        public static string ActionBuildOrRebuildText2 = "Build ";
        public static string ActionBuildOrRebuild(bool lost, string name) => (lost ? ActionBuildOrRebuildText : ActionBuildOrRebuildText2) + name;
        public static string CoolPrefix = "Cool ";
        public static string CdPrefix = "CD ";
        public static string SatBurnPrefix = "Sat burn";
        public static string NeedPrefix = "Need ";
        public static string Reinforce = "Reinforce";
        public static string DroneTruck = "DLV-2";
        public static string DamagedSeatSingular = "damaged field-work seat";
        public static string DamagedSeatPlural = "damaged field-work seats";
        public static string DestroyedPosSingular = "destroyed defense position";
        public static string DestroyedPosPlural = "destroyed defense positions";
        public static string FieldWorkSeatSingular = "field-work seat";
        public static string FieldWorkSeatPlural = "field-work seats";
        public static string CooldownTag(string sec) => CdPrefix + sec;
        public static string CoolTag(string sec) => CoolPrefix + sec;
        public static string NeedTag(string cost) => NeedPrefix + cost;
        public static string HpPercentText = "{0}% HP";
        public static string HpPercent(int pct) => F(HpPercentText, pct);
        public static string TierTagText = "L{0}";
        public static string TierTag(int tier) => F(TierTagText, tier);
        public static string AuthGradeText = "Auth G{0}";
        public static string AuthGrade(string tier) => F(AuthGradeText, tier);
        public static string RequiresBranchText = "Requires {0} L{1}";
        public static string RequiresBranch(string branch, int tier) => F(RequiresBranchText, branch, tier);
        public static string SatBurnTag(string sec) => SatBurnPrefix + " " + sec;
        public static string SatManeuveringText = "Maneuvering · ready in {0}";
        public static string SatManeuvering(string sec) => F(SatManeuveringText, sec);
        public static string SatExactImpactText = "Exact impact in 30 km footprint · {0}";
        public static string SatExactImpact(string where) => F(SatExactImpactText, where);
        public static string SatPodLandingText = "Lands on open ground in 30 km footprint · {0}";
        public static string SatPodLanding(string where) => F(SatPodLandingText, where);
        public static string SatInstantImpactText = "Instant inside 30 km footprint · {0}";
        public static string SatInstantImpact(string where) => F(SatInstantImpactText, where);
        public static string MaxRangeText = "{0} max range";
        public static string MaxRange(string km) => F(MaxRangeText, km);
        public static string TracedText = "Traced {0}%";
        public static string Traced(int pct) => F(TracedText, pct);
        public static string TraceRiseText = "Trace {0}% to {1}%";
        public static string TraceRise(int from, int to) => F(TraceRiseText, from, to);
        public static string TraceFills = "Fills the trace · the enemy will find your FOB";
        public static string TeamOut = "Team out";
        public static string TeamWaitsText = "Near {0} · {1}";
        public static string TeamWaits(string zone, string clock) => F(TeamWaitsText, zone, clock);
        public static string TeamTakesText = "At once within {0} of the team";
        public static string TeamTakes(string km) => F(TeamTakesText, km);
        public static string ImpactInText = "Impact in {0}";
        public static string ImpactIn(string sec) => F(ImpactInText, sec);
        public static string TouchdownInText = "Touchdown in {0}";
        public static string TouchdownIn(string sec) => F(TouchdownInText, sec);
        public static string PodLanded = "Pod down · troops moving out";
        public static string BurningToText = "Burning to {0} · {1}";
        public static string BurningTo(string zone, string clock) => F(BurningToText, zone, clock);
        public static string DazzledSuffixText = "{0} · dazzled";
        public static string DazzledSuffix(string text) => F(DazzledSuffixText, text);
        public static string SwitchToFobTipText = "{0} · Switch to FOB tab.";
        public static string SwitchToFobTip(string status) => F(SwitchToFobTipText, status);
        public static string InFlightCallKeyText = "In flight {0}: tap to pick, hold to send";
        public static string InFlightCallKey(string key) => F(InFlightCallKeyText, key);

        // Feed / orbital optics
        public static string MoveSat = "Move sat";
        public static string LinkOptics = "Link optics";
        public static string Unlink = "Unlink";
        public static string EoDay = "EO day";
        public static string FlirWhot = "FLIR WHOT";
        public static string NvgSar = "NVG SAR";
        public static string Nadir = "Nadir";
        public static string Lock = "Lock";
        public static string Expand = "Expand";
        public static string Compact = "Compact";
        public static string NoFaction = "No faction";
        public static string SpaceDenied = "Space denied";
        public static string NoSatOnStation = "No satellite on station";
        public static string BurnInProgress = "Burn in progress";
        public static string RodDescending = "Tungsten Rod descending";
        public static string FobOnTheMove = "FOB on the move";
        public static string SpaceL1Required = "Space L1 Ground Station required at your FOB";
        public static string FlirUnlockNote = "FLIR WHOT and NVG SAR unlock at Space L2 Tracking Array.";
        public static string SignalLostSpaceDenied = "Signal lost · Space denied";
        public static string SatLinkStandby = "Satellite link standing by";
        public static string PlaceFobBeforeGroundStation = "Place a FOB before building a Ground Station.";
        public static string RequiresGroundStation = "Requires Ground Station · Space L1";
        public static string WaitingSatUplink = "Waiting for satellite uplink";
        public static string FeedSlewHint = " · Left-click slew/lock · 30 km optics";
        public static string OpticsLive = "Orbital Optics · Live";
        public static string OpticsTitle = "Orbital Optics";
        public static string CancelSatRepositionTip = "Cancel satellite reposition.";
        public static string RepositionNoFobTip = "Burn satellite thrusters to a new station (0 OP · NO-FOB).";
        public static string Scale2Km = "2 KM";
        public static string Scale1Km = "1 KM";
        public static string Scale500M = "500 M";
        public static string Scale200M = "200 M";
        public static string Scale100M = "100 M";
        public static string EwDazzleBanner = "EW dazzle · passive scan 15km";
        public static string SatCallsignSide1 = "KH-14 Orion";
        public static string SatCallsignSide2 = "Kosmos-7";
        public static string SatCallsignOther = "Orbital-1";
        public static string TagEwDazzle = "EW dazzle";
        public static string TagLive = "Live";
        public static string TagFallback2d = "2D fallback";
        public static string ModeTagFlir = "FLIR";
        public static string ModeTagNvg = "NVG";
        public static string ModeTagEo = "EO";
        public static string TagShip = "Ship";
        public static string TagBldg = "Bldg";
        public static string TagSam = "SAM";
        public static string TagRdr = "Rdr";
        public static string TagAaa = "AAA";
        public static string TagMov = "Mov";
        public static string TagArm = "Arm";
        public static string TagTgt = "TGT";
        public static string MoveSatCostText = "Move sat {0}";
        public static string MoveSatCost(string cost) => F(MoveSatCostText, cost);
        public static string MoveSatPreviewText = "Move sat · {0}";
        public static string MoveSatPreview(string cost) => F(MoveSatPreviewText, cost);
        public static string RepositionTipText = "Burn satellite thrusters to a new station ({0} · 25s cooldown).";
        public static string RepositionTip(string cost) => F(RepositionTipText, cost);
        public static string ThrustersCoolingText = "Thrusters cooling ({0})";
        public static string ThrustersCooling(string clock) => F(ThrustersCoolingText, clock);
        public static string FeedFireHintText = " · Right-click in feed to fire {0}";
        public static string FeedFireHint(string label) => F(FeedFireHintText, label);
        public static string ThrusterBurnBannerText = "Thruster burn · slewing ({0})";
        public static string ThrusterBurnBanner(string clock) => F(ThrusterBurnBannerText, clock);
        public static string BurnTagText = "Burn {0}";
        public static string BurnTag(string clock) => F(BurnTagText, clock);
        public static string SlewTagText = "Slew {0}km";
        public static string SlewTag(string km) => F(SlewTagText, km);
        public static string RightClickFireTagText = "Right-click fire · {0}";
        public static string RightClickFireTag(string label) => F(RightClickFireTagText, label);
        public static string FeedTopRightText = "{0} · {1}X · 542KM · DL {2}%";
        public static string FeedTopRight(string mode, string zoom, int dlPct) => F(FeedTopRightText, mode, zoom, dlPct);
        public static string FeedBotLeftText = "{0} · EL {1}M · {2}";
        public static string FeedBotLeft(string mgrs, int elevM, string slew) => F(FeedBotLeftText, mgrs, elevM, slew);
        public static string FeedContactsText = "{0} TGT · {1} SAM";
        public static string FeedContactsText2 = "{0} TGT";
        public static string FeedContacts(string count, int samCount) =>
            samCount > 0 ? F(FeedContactsText, count, samCount) : F(FeedContactsText2, count);

        // Growth / FOB hero
        public static string DiagramLayout = "Layout";
        public static string DiagramPlan = "Plan";
        public static string DiagramCamp = "Camp";
        public static string DiagramTip = "Live open FOB truck-laager layout. Click to center the map on the FOB.";
        public static string DroneTruckTip = "DLV-2 Sokolnik drone launcher: placed beside the FOB, one at a time. Take control of it and pick Launch in the unit menu to fly its drone.";
        public static string FocusFobTip = "Center the map on your deployed FOB.";
        public static string CancelPlacementTip = "Cancel placement.";
        public static string FortL0Tip = "Fortification L0. Open truck camp, a barrage takes about three trucks. Build Perimeter Wire for localized sandbags, scrapes and 2× MG hides.";
        public static string FortL1Tip = "Fortification L1 (Perimeter Wire). Localized sandbag arcs, scrap barricades, wire and 2× MG hides. A barrage takes two or three trucks.";
        public static string FortL2Tip = "Fortification L2 (HESCO Bastions). Dispersed HESCO clusters, 2× 23mm AAA + ATGM. A barrage takes about two trucks.";
        public static string FortL3Tip = "Fortification L3 (Hardened Bastion). Localized T-wall redoubt, 2× MANPADS + 2× AAA + ATGM, auto repair. A barrage takes one or two trucks.";
        public static string SecL0Tip = "Security L0. No air defense. Build SHORAD Battery to deploy live AA units.";
        public static string SecL1Tip = "Security L1 (SHORAD Battery). Live AA truck picket around the camp.";
        public static string SecL2Tip = "Security L2 (SAM & Radar Net). Live mobile radar/SAM support + early-warning mast.";
        public static string SecL3Tip = "Security L3 (C-RAM / IADS Shield). Live SPAAG point defense covering the camp.";
        public static string NoDefendersTip = "No live emplacements or escorts deployed.";
        public static string BandDefenseHeader = "Command & defense · need no slots";
        public static string BandBranchHeader = "Ops & wing branches";
        public static string BandBranchSlotsTip = "OPS & Wing branches share FOB slots (Command L1=3, L2=5, L3=7 + mastery). Command, Fortify and Security use 0 slots; Pack frees a slot.";
        public static string NeedsAFob = "Needs a FOB";
        public static string LineCommand = "Command";
        public static string LineSpace = "Space";
        public static string LineCyber = "Cyber";
        public static string LineSof = "SOF";
        public static string LineFires = "Fires";
        public static string LineFortify = "Fortify";
        public static string LineSecurity = "Security";
        public static string LineSkill = "Skill";
        public static string PackBranchTip = "Pack the highest tier to free a branch slot.";
        public static string PackDefenseTip = "Pack the highest defense tier.";
        public static string SlotsFullUpgrade = "Slots full — pack a branch or upgrade command";
        public static string SlotsFullPack = "Slots full — pack a branch to free a slot";
        public static string ArrivingWord = "arriving";
        public static string ConvoyRelocating = "Convoy relocating";
        public static string TruckSingular = "truck";
        public static string TruckPlural = "trucks";
        public static string FobModuleSingular = "FOB module";
        public static string FobModulePlural = "FOB modules";
        public static string Tier3Bonus = " (Tier 3 bonus)";
        public static string NoBranchSlotSuffix = " · no branch slot";
        public static string ModCountText = "{0} mod";
        public static string ModCount(string count) => F(ModCountText, count);
        public static string FortDamagedPillText = "F{0} · {1} dmg";
        public static string FortDamagedPill(int level, int damaged) => F(FortDamagedPillText, level, damaged);
        public static string FortLevelPillText = "Fort L{0}";
        public static string FortLevelPill(string level) => F(FortLevelPillText, level);
        public static string FortDamagedTipText = "Fortification L{0}. Enemy fire damaged {1}. Press Reinforce to restore.";
        public static string FortDamagedTip(int level, string seats) =>
            F(FortDamagedTipText, level, seats);
        public static string SecLevelPillText = "Sec L{0}";
        public static string SecLevelPill(string level) => F(SecLevelPillText, level);
        public static string GarrisonPillText = "0 def";
        public static string GarrisonPillText2 = "{0}/{1} def";
        public static string GarrisonPill(string alive, string total) => total == "0" ? GarrisonPillText : F(GarrisonPillText2, alive, total);
        public static string GarrisonTipText = "{0} of {1} live emplacements and security escorts operational.";
        public static string GarrisonTip(int alive, int total) =>
            F(GarrisonTipText, alive, total);
        public static string ReinforceDamagedTipText = "Restore {0}, replace lost defenders and repair surviving trucks ({1}).";
        public static string ReinforceDamagedTip(string seats, string cost) =>
            F(ReinforceDamagedTipText, seats, cost);
        public static string ReinforceLostTipText = "Restore {0} and repair surviving trucks ({1}).";
        public static string ReinforceLostTip(string positions, string cost) =>
            F(ReinforceLostTipText, positions, cost);
        public static string ReinforceRepairTipText = "Repair damaged FOB trucks and field defenses to full strength ({0}).";
        public static string ReinforceRepairTip(string cost) =>
            F(ReinforceRepairTipText, cost);
        public static string BranchSlotsValueText = " Slots · full";
        public static string BranchSlotsValueText2 = " Slots";
        public static string BranchSlotsValue(string built, string total, bool full) =>
            built + "/" + total + (full ? BranchSlotsValueText : BranchSlotsValueText2);
        public static string InboundListText = "Inbound: {0}";
        public static string InboundList(string items) => F(InboundListText, items);
        public static string ModulesOutText = " · {0} lost";
        public static string ModulesOutText2 = "{0} {0:module|modules} out on a mission{1}";
        public static string ModulesOut(int count, int lost) =>
            F(ModulesOutText2, count, lost > 0 ? F(ModulesOutText, lost) : "");
        public static string ModulesLostText = "{0} {0:module|modules} lost · rebuild for 50%";
        public static string ModulesLost(int count) =>
            F(ModulesLostText, count);
        public static string DefensesDestroyedText = "{0} {0:defense position|defense positions} destroyed";
        public static string DefensesDestroyed(int count) =>
            F(DefensesDestroyedText, count);
        public static string ModulesParkedText = "{0} parked · {1}/{2} defenses up";
        public static string ModulesParkedText2 = "{0} parked";
        public static string ModulesParked(string modules, int alive, int total) =>
            total > 0 ? F(ModulesParkedText, modules, alive, total) : F(ModulesParkedText2, modules);
        public static string DefensesDamagedFooterText = "Defenses damaged ({0}/{1} defenders)";
        public static string DefensesDamagedFooter(int alive, int total) =>
            F(DefensesDamagedFooterText, alive, total);
        public static string FobUpLineText = "{0} · {1} up";
        public static string FobUpLine(string title, int up) => F(FobUpLineText, title, up);
        public static string LostCountSuffixText = " · {0} lost";
        public static string LostCountSuffix(int lost) => F(LostCountSuffixText, lost);
        public static string CoreRoleSummary(string slots, string opRate, string cap, string detail) =>
            slots + " · " + opRate + " · " + cap + " · " + detail;
        public static string BranchSlotsLabelText = "{0} branch slots";
        public static string BranchSlotsLabel(int slots) => F(BranchSlotsLabelText, slots);
        public static string OpCapLabelText = "{0} OP cap";
        public static string OpCapLabel(string cap) => F(OpCapLabelText, cap);
        public static string ModuleTipText = "{0} (L{1}) · Build {2} · Rebuild {3}\nPassive income: {4}{5}\n{6}";
        public static string ModuleTip(string name, string level, string build, string rebuild, string opRate, string tierTag, string role) =>
            F(ModuleTipText, name, level, build, rebuild, opRate, tierTag, role);
        public static string CoreTierTagText = " · Command line · {0} OP cap";
        public static string CoreTierTag(string cap) => F(CoreTierTagText, cap);
        public static string Tier3Capstone = " · Tier 3 capstone";
        public static string BlockedByPrefixText = "Rebuild ";
        public static string BlockedByPrefixText2 = "Waiting for ";
        public static string BlockedByPrefix(bool lost, string name) => (lost ? BlockedByPrefixText : BlockedByPrefixText2) + name;
        public static string CoreL1Detail = "L1 defenses";
        public static string CoreL2Detail = "L3 branches & L2 defenses";
        public static string CoreL3Detail = "HQ bunker & L3 defenses";

        public static string ModCommand = "Command", ModLogistics = "Logistics", ModHqBunker = "HQ Bunker";
        public static string ModWire = "Wire", ModHesco = "HESCO", ModBastion = "Bastion";
        public static string ModShorad = "SHORAD", ModSamNet = "SAM Net", ModCram = "C-RAM";
        public static string ModUplink = "Uplink", ModTracking = "Tracking", ModLaunch = "Launch";
        public static string ModEwTeam = "EW Team", ModNetwork = "Network", ModDataCtr = "Data Ctr";
        public static string ModHide = "Hide", ModAirCell = "Air Cell", ModStrike = "Strike";
        public static string ModDirection = "Direction", ModPrecision = "Precision";
        public static string ModAidStn = "Aid Stn", ModSchool = "School", ModTactics = "Tactics";

        // Orders: mode names and effect summaries
        public static string ModeDeep = "Deep", ModeWide = "Wide", ModeArea = "Area", ModeLock = "Lock";
        public static string ModeHeavy = "Heavy", ModeStarfall = "Starfall", ModeHold = "Hold", ModePulse = "Pulse";
        public static string ModeLocal = "Local", ModeRelay = "Relay", ModeAdNet = "AD net", ModeBoth = "Both";
        public static string ModeAll = "All", ModeMovers = "Movers", ModeRadar = "Radar", ModeMobile = "Mobile";
        public static string ModeSite = "Site", ModeRoutes = "Routes", Mode8Rds = "8 rds", Mode4Rds = "4 rds";
        public static string ModeDense = "Dense", ModeAuto = "Auto", ModePin = "Pin", ModeOrbit = "Orbit";

        public static string EffectReconDeep = "9 km AoE · deep scan in 30 km sat footprint (60s)";
        public static string EffectReconWide = "18 km AoE · wide snapshot across sat footprint (20s)";
        public static string EffectMoverArea = "12 km AoE · GMTI tracks movers in sat footprint (60s)";
        public static string EffectMoverLock = "12 km AoE · follows one convoy, optics ride along (45s)";
        public static string EffectAsat = "Destroys enemy stationary satellite · 45s space denial";
        public static string EffectRodHeavy = "Exact aimpoint · 300 m kinetic blast & crater (6s drop)";
        public static string EffectRodCluster = "3-rod kinetic cluster · severs supply links (6s drop)";
        public static string EffectDropPod = "OD-14 pod · 2 combat UGVs, 4 scouts, 3 infantry nests (11s drop)";
        public static string EffectJamHold = "5 km AoE · enemy radar range -45%, slow tracks (45s)";
        public static string EffectJamPulse = "10 km AoE · wide-area radar jam burst (18s)";
        public static string EffectBlackoutLocal = "5 km AoE · no shared tracks, regiments at 25% (35s)";
        public static string EffectBlackoutRelay = "5 km AoE · cuts target + linked enemy sector (20s)";
        public static string EffectAdNet = "5 km AoE · blocks enemy SAM/AAA launches (35s)";
        public static string EffectAdNetBoth = "5 km AoE · blocks launches + shared tracks (18s)";
        public static string EffectWatchAll = "5 km AoE · SOF heli drops team, spots units (240s)";
        public static string EffectWatchMovers = "7.5 km AoE · tracks moving ground patrols (300s)";
        public static string EffectLaseRadar = "5 km AoE · SOF lases the top SAM or radar (150s)";
        public static string EffectLaseMobile = "5 km AoE · SOF lases a moving vehicle first (150s)";
        public static string EffectSabotageSite = "5 km AoE · 12s charge on a site, cuts supply (50s)";
        public static string EffectSabotageRoutes = "5 km AoE · covert supply route raid (75s)";
        public static string EffectBarrage8 = "5 km AoE · 8 shells at the marker or best group (25s)";
        public static string EffectBarrage4 = "5 km AoE · 4 shells, short recovery (14s)";
        public static string EffectSmokeWide = "5 km AoE · blocks enemy sight, slows radar (30s)";
        public static string EffectSmokeDense = "2.5 km AoE · same screen, holds longer (50s)";
        public static string EffectPrecisionAuto = "5 km AoE · guided round on the best known target";
        public static string EffectPrecisionPin = "Exact aimpoint · guided round on the marker";
    }

    internal static class UnitRadial
    {
        public static string View = "VIEW";
        public static string Binoculars = "BINOCULARS";
        public static string NightVision = "NIGHT VISION";
        public static string Turrets = "TURRETS";
        public static string NextUnit = "NEXT UNIT";
        public static string PackUp = "PACK UP";
        public static string Deploy = "DEPLOY";
        public static string Unload = "UNLOAD";
        public static string Radar = "RADAR";
        public static string FireMap = "FIRE MAP";
        public static string Launch = "LAUNCH";
        public static string Load = "LOAD";
        public static string Leave = "LEAVE";
        public static string Surface = "SURFACE";
        public static string Submerge = "SUBMERGE";

        public static string On = "ON";
        public static string Off = "OFF";
        public static string Engage = "ENGAGE";
        public static string HoldFire = "HOLD FIRE";
        public static string Defend = "DEFEND";
        public static string Deployed = "DEPLOYED";
        public static string Packed = "PACKED";
        public static string Unloading = "UNLOADING";
        public static string Ready = "READY";
        public static string Silent = "SILENT";
        public static string PickOnMap = "PICK ON MAP";
        public static string Dived = "DIVED";
        public static string Surfaced = "SURFACED";
        public static string ToAircraft = "TO AIRCRAFT";
        public static string ToMap = "TO MAP";
        public static string Release = "RELEASE";
        public static string Cancel = "CANCEL";
    }

    // What a submarine tells the player at her helm. Answers to an order go over the network: 32 characters at most.
    internal static class Submarine
    {
        public static string Depth = "DEPTH";
        public static string Surfacing = "SURFACING";
        public static string Diving = "DIVING";
        public static string TooShallow = "TOO SHALLOW TO DIVE";
        public static string Flooded = "HULL FLOODED, CANNOT DIVE";
        public static string ShallowAhead = "SHALLOW WATER, COMING UP";
        public static string FloodedComingUp = "HULL FLOODED, COMING UP";
        public static string HatchOpening = "OPENING HATCH";
        public static string NoTarget = "NO TARGET: LOCK ONE OR USE THE FIRE MAP";
    }

    // Hover help for controls whose name alone does not say what they do.
    internal static class Tips
    {
        // Encyclopedia
        public static string OpenEntry = "Show this entry.";
        // Faction
        public static string FactionOwn = "Show your side's figures.";
        public static string FactionOther = "Show the other side's figures.";
        public static string FactionClass = "Show this class by type, with how many are in the field.";
        public static string FactionAirbases = "List the airbases this side holds.";
        public static string FactionPlayers = "List the players on this side.";

        // Display
        public static string HudAll = "Show every type on the HUD.";
        public static string HudClear = "Hide every type on the HUD.";
        public static string HudType = "Show or hide this type on the HUD.";

        // Map
        public static string MapAllOn = "Turn every map layer on.";
        public static string MapHideAll = "Turn every map layer off.";
        public static string MapControl = "Whose ground it is, and where the enemy is known to be strong.";
        public static string MapOperations = "The main effort: its target, its axis and the groups on it.";
        public static string MapSorties = "The flights tied to the operation.";
        public static string MapSam = "Known enemy SAM cover. Solid outline for radar SAMs, dashed for heat seekers.";
        public static string MapIndustry = "Known factories, depots and ammo dumps.";
        public static string MapSupply = "Supply lines to the front, and known supply trucks.";
        public static string MapObjectives = "Markers for the mission's objectives.";
        public static string MapTargets = "Details beside the targets you hold.";
        public static string MapJamming = "Lines that show who is being jammed.";
        public static string MapGrid = "Letters and numbers on the map grid.";
        public static string MapPilots = "Player names beside their aircraft.";
        public static string MapAirbases = "Airbase markers.";

        // Airfields
        public static string FieldAll = "List every friendly airfield.";
        public static string FieldReady = "Only airfields you can start from now.";
        public static string FieldRunway = "Only airfields with a runway.";
        public static string FieldPad = "Only airfields with a helicopter pad.";
        public static string FieldDeck = "Only ships with a flight deck.";
        public static string FieldRow = "Select this airfield and center the map on it.";
        public static string FieldLocate = "Center the map on the selected airfield and zoom in.";
        public static string FieldHangar = "Choose an aircraft at the selected airfield. Only while you are not flying.";

        // Targets
        public static string ScopeHelp = "Your aircraft's nose points up. Click a contact to hold or drop it.";
        public static string ContactRow = "Click to hold or drop this target.";
        public static string RangeAll = "Show contacts at any distance.";
        public static string RangeWithin = "Show only contacts within this distance.";
        public static string FilterSets = "Open or close the saved filter sets.";
        public static string FilterKey = "Load the filter set saved on this key.";

        // Misc
        public static string HelpTab = "First steps, and the key hints on the HUD.";
        public static string KeyHints = "Key hints while you fly: automatic, always on or off.";
        public static string PrevPage = "Previous page.";
        public static string NextPage = "Next page.";
        public static string OpsRod = "One heavy tungsten rod from orbit.";
        public static string OpsBarrage = "Eight shells around the spot.";
        public static string OpsPrecision = "One guided round on the exact point.";
        public static string OpsEmp = "Smoke and an EMP burst over the spot.";
        public static string Hour = "Time of day for everyone. One hour a step.";
        public static string GameSpeed = "How fast the game runs. Single player only.";
        public static string FixMe = "Repair your aircraft and fill its fuel and ammunition.";
        public static string Credit = "Add 1000 to your own allocation.";
        public static string Gigachad = "Swap your aircraft for the GIGACHAD boss aircraft.";
        public static string WingLower = "Lower the wing's level.";
        public static string WingRaise = "Raise the wing's level.";
        public static string WingSpawn = "Send a hunting wing of this level after you.";
        public static string WingClear = "Remove the test wings.";
        public static string Sa74Arc = "The whole flight, from launch to impact.";
        public static string Sa74Terminal = "Only the last dive, from high above the target.";
        public static string Sa74Instant = "Explodes at once, without a missile.";
        public static string Sa74High = "Explodes high above the target.";
        public static string Sa74Low = "Explodes low above the target.";
        public static string Sa74Ground = "Explodes on the ground.";
        public static string Sa74Yield = "Size of the blast.";
        public static string Sa74Abort = "Destroy every SA-74N in flight.";
        public static string Sa74Clear = "Remove the fallout and every SA-74N in flight.";

        // Operations
        public static string PlaceFob = "Open the FOB page, where you place your base.";
        public static string LinkOptics = "Look through your satellite's camera.";
        public static string UnlinkOptics = "Close the satellite picture.";
        public static string LaunchFlight = "Send this flight to the selected town now.";
        public static string OpenOps = "Open the Operations panel.";

        // Pilot
        public static string SavePilot = "Keep this pilot for later wars, or fly them next.";
        public static string FliesNext = "Who you fly in the next war: a saved pilot or a new one.";
        public static string Roster = "Your wingmen: their state, files and rescue.";
        public static string Studio = "Create and edit pilots of your own.";
        public static string Insignia = "Design your squadron's badge and tail paint.";

        // Settings
        public static string Language = "Language of the panels and menus. The HUD and the radio stay English.";
        public static string SetBoard = "Map and panel options.";
        public static string SetVisor = "Terrain lines on the visor.";
        public static string SetAids = "Help while you fly and aim.";
        public static string SetControls = "Controller, cockpit menu and keys.";
        public static string Revert = "Undo the switches you have not applied yet.";

        // Wing
        public static string AllShapes = "Open every formation shape, sorted by family.";
        public static string RouteAltitude = "Altitude of the selected waypoint. With none selected, of the next ones.";
        public static string RouteSpeed = "Speed at the selected waypoint. With none selected, at the next ones.";
        public static string ProfileSave = "Keep the current settings as a new profile.";
        public static string ProfileUpdate = "Write the current settings into this profile.";
        public static string ProfileDelete = "Delete this profile. Press twice.";
        public static string ProfileSlot = "Give the wing this profile.";
        public static string ProfileKey = "Put the active profile on this wing key.";
        public static string SupplyAirframes = "Choose the aircraft to request.";
        public static string SupplyCrew = "Choose its pilot and the base it starts from.";
        public static string SupplyEquipment = "Choose its weapons and fuel.";
        public static string Stores = "Which weapons the wingman carries.";
        public static string Fuel = "How much fuel the wingman starts with.";
        public static string EditLoadout = "Choose the weapons station by station.";
        public static string LaunchFrom = "Start from the nearest base, or from any base that is on.";
    }
}
