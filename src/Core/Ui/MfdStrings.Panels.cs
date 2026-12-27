namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    internal static class EncyclopediaPanel
    {
        public const string PrevPageTip = "Previous page of index entries.";
        public const string NextPageTip = "Next page of index entries.";
        public static string IndexHeader(string shelf, string count) => shelf + " · " + count;
        public static string IndexHeaderPaged(string shelf, string count, string pageInfo) => shelf + " · " + count + " · " + pageInfo;
    }

    internal static class StrPanel
    {
        public const string TabTheaterTip = "Frontline sectors, 1-click postures, and Battle Group assignments.";
        public const string TabAirOpsTip = "Standing air doctrine, 1-click formation launches, live air packages, and OPS link.";
        public const string TabHqIntelTip = "Theater doctrine, economy presets, Battle Group deployment, and FOW digest.";
        public const string FoldDrawerTip = "Fold the STR drawer to view the full map.";
        public const string SeatLockedTip = "Command seat is locked by the host.";
        public const string YouCommand = "You command";
        public const string YouCommandLocked = "You cmd (Locked)";
        public const string SeatLocked = "Seat locked";
        public const string HandBackToAiTip = "Hand theater command back to the AI General.";
        public const string AiAutoTakeTip = "AI General is active. Issuing any order automatically takes command.";
        public const string ReleaseToAiTip = "Release theater command to the AI General.";
        public const string LockedToAppointTip = "Seat is locked to host appointment.";
        public const string TakeSeatTip = "Take theater command. The AI General runs the war when the seat is released.";
        public const string PlayerFallback = "Player";
        public const string TakeCommandMapTools = "Take command to use map tools.";
        public const string HostControls = "HOST CONTROLS";
        public const string Lock = "LOCK";
        public const string Unlock = "UNLOCK";
        public const string KickToAi = "KICK TO AI";
        public const string Appoint = "APPOINT";
        public const string HostLockTip = "Lock or unlock the Commander Seat so only the host can appoint commanders.";
        public const string HostKickTip = "Remove the current player commander and return control to the AI General.";
        public const string HostAppointTip = "Choose a faction player to appoint to the Commander Seat.";
        public static string CurrentHolder(string name) => name + " (Current)";

        public const string FrontSectors = "FRONT SECTORS";
        public const string Posture = "POSTURE";
        public const string PostureHold = "HOLD";
        public const string PostureAdvance = "ADVANCE";
        public const string PostureBreakthrough = "BREAKTHROUGH";
        public const string PostureFallBack = "FALL BACK";
        public const string PostureHoldTip = "Hold the line and dig entrenchments.";
        public const string PostureAdvanceTip = "Measured combined-arms advance along the front.";
        public const string PostureBreakthroughTip = "Concentrated spearhead push on the front's objective. Takes the main effort.";
        public const string PostureFallBackTip = "Withdraw cleanly toward rear fallback positions.";
        public const string MainEffort = "MAIN EFFORT";
        public const string Priority = "PRIORITY";
        public const string Attack = "ATTACK";
        public const string Defend = "DEFEND";
        public const string MainEffortTip = "Toggle Main Effort priority for reinforcements and air support.";
        public const string AttackTip = "Drag from a front onto a hostile zone on the map to launch an offensive.";
        public const string DefendTip = "Click a friendly zone to garrison/fortify, or drag to draw a fallback line.";
        public const string DeleteDrawnLine = "DELETE DRAWN LINE";
        public const string DeleteDrawnLineTip = "Remove the selected player-drawn fallback line.";
        public const string BattleGroups = "BATTLE GROUPS";
        public const string NoBattleGroupsFielded = "No Battle Groups fielded.";
        public const string NoBattleGroupsHint = "Assign fronts or spawn ground assets as the war develops.";
        public const string NoBattleGroupsMission = "No Battle Groups in this mission.";
        public const string GroupSingular = "group";
        public const string GroupPlural = "groups";
        public const string VehicleSingular = "vehicle";
        public const string VehiclePlural = "vehicles";
        public const string AssignFront = "ASSIGN FRONT";
        public const string Garrison = "GARRISON";
        public const string Reserve = "RESERVE";
        public const string AssignFrontTip = "Assign all selected Battle Groups to the currently selected front.";
        public const string GarrisonTip = "Click a friendly zone on the map to garrison all selected Battle Groups there.";
        public const string ReserveTip = "Pull all selected Battle Groups into theater reserve to recover readiness.";
        public const string ReadOnlyUntilCommand = "Read only until you take command.";
        public const string MapToolArmedFooter = "Map tool armed · Right-click or Esc cancels.";
        public const string ToolHintAttack = "ATTACK ARMED · Drag from a front onto a hostile objective on the map.";
        public const string ToolHintDefend = "DEFEND ARMED · Click a friendly zone to garrison/fortify, or drag to draw a fallback line.";
        public const string ToolHintAirPackage = "AIR PACKAGE ARMED · Click a front or zone on the map to launch.";
        public const string ToolHintDeployGroup = "DEPLOY ARMED · Click a friendly base or factory on the map.";
        public const string ToolHintAssignGeneral = "OFFICER ASSIGN ARMED · Click a friendly front, factory, or city on the map.";
        public const string Momentum = "MOMENTUM";
        public const string TrendSteady = "steady";
        public const string TrendRising = "rising";
        public const string TrendFalling = "falling";
        public const string WarPool = "WAR POOL";
        public const string Morale = "MORALE";
        public const string NoDoctrine = "No doctrine";
        public const string NoActiveFrontlines = "No active frontlines yet.";
        public static string BattleGroupsSummary(string groups, string vehicles, int inContact) =>
            inContact > 0 ? groups + " · " + vehicles + " · " + inContact + " in contact" : groups + " · " + vehicles;
        public static string SelectedGroupsCount(int count) => count + " BATTLE GROUPS SELECTED";
        public static string SelectedGroupReady(string name, string readyPct) => name + " · RDY " + readyPct;
        public static string FocusFrontTip(string id) => "Click to focus Front #" + id + " on the map.";
        public static string Millions(string amount) => "$" + amount + "M";
        public static string MillionsPerMin(string amount) => "+" + amount + "M/m";
        public static string TrendCaption(string trend) => trend == "rising" ? TrendRising : trend == "falling" ? TrendFalling : TrendSteady;

        public const string StandingAirDoctrine = "STANDING AIR DOCTRINE";
        public const string AirPriority = "PRIORITY";
        public const string AirPriorityBalanced = "BALANCED";
        public const string AirPriorityCap = "CAP";
        public const string AirPriorityCas = "CAS";
        public const string AirPrioritySead = "SEAD";
        public const string AirPriorityHelo = "HELO";
        public const string AirPriorityBalancedTip = "Balanced mix of CAP, CAS, and helicopter support.";
        public const string AirPriorityCapTip = "Prioritize fighter sweeps to contest airspace.";
        public const string AirPriorityCasTip = "Prioritize close air support against ground columns.";
        public const string AirPrioritySeadTip = "Prioritize enemy radar and SAM suppression.";
        public const string AirPriorityHeloTip = "Prioritize helicopter gunships and rotary air assaults.";
        public const string FlightSize = "FLIGHT SIZE";
        public const string AirSizePair = "2x PAIR";
        public const string AirSizeFlight = "4x FLIGHT";
        public const string AirSizeWing = "6x WING";
        public const string AirSizePairTip = "2-ship pairs: fast turnaround, broad coverage.";
        public const string AirSizeFlightTip = "4-ship flights: standard tactical combat package.";
        public const string AirSizeWingTip = "6-ship strike wings: heavy escorted mass.";
        public const string FormationDispatch = "FORMATION DISPATCH";
        public const string LiveAirPackages = "LIVE AIR PACKAGES";
        public const string DispatchCapSweep = "CAP SWEEP";
        public const string DispatchCasStrike = "CAS STRIKE";
        public const string DispatchSead = "SEAD FLIGHT";
        public const string DispatchHeloAttack = "HELO ATTACK";
        public const string DispatchAirAssault = "AIR ASSAULT";
        public const string DispatchEscortedStrike = "ESCORTED STRIKE";
        public const string MapPick = "MAP PICK";
        public const string MapPickTip = "Click any front or zone on the map to launch the selected air package.";
        public const string NoTarget = "NO TARGET";
        public const string Launch = "LAUNCH";
        public const string NoActiveAirFormations = "No active air formations airborne.";
        public const string ClickToFocusMap = "Click to focus on map.";
        public const string AirToolFooter = "Click any front or zone on the map to launch · Right-click or Esc cancels.";
        public const string TakeCommandAirPackages = "Take command to launch air packages.";
        public const string SpecialOperationsOps = "SPECIAL OPERATIONS (OPS)";
        public const string OpenOps = "OPEN OPS";
        public static string AirReadiness(string flying, string max, int packages, string fixedCount, string rotaryCount, string extraLine) =>
            flying + " OF " + max + " AIRBORNE · " + packages + (packages == 1 ? " PACKAGE" : " PACKAGES") +
            "\nREADY: " + fixedCount + " PLANES · " + rotaryCount + " HELICOPTERS" + extraLine;
        public static string AirDoctrineReadOnlyLine(string priority, string size) => "\nPRIORITY " + priority + " · " + size;
        public static string AirMapPickPrompt(string kind) => "MAP PICK: CLICK FRONT/ZONE FOR " + kind;
        public static string AirTargetLabel(string front) => "TARGET: " + front;
        public static string MoreAirPackages(int count) => "+" + count + " more airborne packages on map";
        public static string OpsPointsSummary(string balance, string cap, string rate) =>
            "OPS POINTS " + balance + " / " + cap + "  (+" + rate + " per min)";
        public static string DispatchPickTip(string title) => "Click row to pick a target on the map for " + title + ".";
        public static string PackageCallsign(int id) => "PKG #" + id;

        public const string TheaterDoctrine = "THEATER DOCTRINE";
        public const string DoctrineTotalWar = "TOTAL WAR";
        public const string DoctrineFortress = "FORTRESS";
        public const string DoctrineShadowWar = "SHADOW WAR";
        public const string NoTheaterDoctrine = "No theater doctrine enacted.";
        public const string EconomyResources = "ECONOMY & RESOURCES";
        public const string FactoryPriority = "FACTORY PRIORITY";
        public const string PresetBalanced = "BALANCED";
        public const string PresetArmor = "ARMOR";
        public const string PresetAirBlitz = "AIR BLITZ";
        public const string PresetFortress = "FORTRESS";
        public const string PresetBalancedTip = "Balanced factory allocation across economy, air, armor, and support.";
        public const string PresetArmorTip = "Heavy armor & mechanized production surge.";
        public const string PresetAirBlitzTip = "Maximize fighter and helicopter airframe production.";
        public const string PresetFortressTip = "Prioritize air defense, artillery, and synthetic resources.";
        public const string ProductionDisabled = "Factory production is disabled for this mission.";
        public const string DeployBattleGroup = "DEPLOY BATTLE GROUP";
        public const string NoSpawnAvailable = "No friendly airbase or factory available for deployment.";
        public const string NoSpawnShort = "No friendly base or factory available.";
        public const string TheaterDigest = "THEATER DIGEST";
        public const string BalanceTerritory = "Territory";
        public const string BalanceBattleGroups = "Battle Groups";
        public const string BalanceAirPackages = "Air Packages";
        public const string BalanceSupply = "Supply";
        public const string BalanceMoraleSieges = "Morale / Sieges";
        public const string WholeTheater = "Whole theater";
        public const string OurSide = "Our side";
        public const string EnemySide = "Enemy side";
        public const string ResourceShortageFooter = "Resource shortage is slowing the factories";
        public const string ResOil = "OIL";
        public const string ResMetal = "METAL";
        public const string ResRare = "RARE";
        public const string ResUranium = "URANIUM";
        public const string Deploy = "DEPLOY";
        public const string BaseBtn = "BASE";
        public const string BasePickTip = "Click any friendly base or factory on the map to deploy this Battle Group there.";
        public const string DeployFromStockTip = "Deploy from reserve stockpile at the nearest base.";
        public static string CommandStaffSummary(int alive, int assigned, int kia) =>
            "COMMAND STAFF: " + alive + " active (" + assigned + " posted" + (kia > 0 ? ", " + kia + " KIA" : "") + ")";
        public static string EconomySummary(bool hasPool, string funds, string income, string factories, string synthetic, string effPct) =>
            (hasPool ? "War pool $" : "$") + funds + "M" +
            (hasPool ? " (+$" + income + "M per min)" : "") +
            " · " + factories + " factories" +
            (string.IsNullOrEmpty(synthetic) ? "" : " +" + synthetic + " synthetic") +
            " · " + effPct + "% efficiency";
        public static string DeployArmedPrompt(string template) =>
            "CLICK A FRIENDLY BASE OR FACTORY ON MAP TO DEPLOY " + template + ".";
        public static string DeployNearestNote(int frontId) =>
            frontId > 0 ? "DEPLOY spawns at your nearest base for Front #" + frontId + "." : "DEPLOY spawns at your nearest base.";
        public static string BuyCost(string cost) => "BUY " + cost;
        public static string EmergencyBuyTip(string cost) => "Emergency fund purchase (" + cost + " from War Pool) at the nearest base.";
        public static string VehiclesCount(string count) => count + " vehicles";
        public static string ResourceTip(string label, int supply, int demand) =>
            label + " · Supply " + supply + " / Demand " + demand + " · Click to highlight map plants.";
        public static string SiegesSuffix(string sieges) => " · " + sieges + " SG";
    }

    internal static class OpsPanel
    {
        // Preserves OpsPanelText.cs exact wording (cockpit prose font lacks >= glyph).
        private const string Ground = "Open, level ground in friendly territory at least 2.5 km from airfields.";
        public static string PlacementHint(bool optional) => optional ? "FOB optional. " + Ground : Ground;
        public const string SlotLocked = "LOCKED";
        public const string SlotOver = "OVER";
        public const string SlotFull = "FULL";
        public const string SlotUsed = "USED";
        public const string DevCommandRequired = "COMMAND REQUIRED";
        public const string DevOverLimit = "OVER LIMIT";
        public const string DevSlotsFull = "SLOTS FULL";
        public const string DevFreeSlot = "FREE SLOT";
        public const string DevFreeSlots = "FREE SLOTS";

        public const string TabFobTip = "Deploy or relocate your open FOB camp, build localized field works, deploy air defenses, and add branch upgrades.";
        public const string TabSpaceTip = "Orbital reconnaissance, GMTI tracking, ASAT and kinetic strikes.";
        public const string TabCyberTip = "Electronic warfare jamming, datalink blackout and AD suppression.";
        public const string TabSofTip = "Helicopter-inserted SOF watch posts, laser designation and sabotage.";
        public const string TabFiresTip = "Artillery barrages, smoke/EMP screens and precision guided rounds.";
        public const string ReturnToStr = "STR";
        public const string ReturnToStrTip = "Return to Theater Command (STR)";
        public const string Missions = "Missions";
        public const string BaseDevelopment = "Base development";
        public const string FobRequired = "FOB REQUIRED";
        public const string FobRequiredShort = "FOB required";
        public const string NoFobActiveFooter = "NO-FOB active";
        public const string NoFobCheatActive = "NO-FOB CHEAT ACTIVE";
        public const string NoFobCheatPill = "NO-FOB";
        public const string NoFobCheatTip = "NO-FOB CHEAT ACTIVE. Missions skip the FOB, branch tier, range, and authorization checks.";
        public const string NoFobCheatShortTip = "NO-FOB CHEAT ACTIVE.";
        public const string Free = "FREE";
        public const string Bypass = "BYPASS";
        public const string BaseSlots = "Base slots";
        public const string FundsEmptyTip = "Personal Funds ($M) grow and maintain your FOB. Join a faction to deploy.";
        public const string OpsPointsEmptyTip = "Operation Points (OP) pay for all OPS missions and satellite reposition burns.";
        public const string OpIncomeEmptyTip = "Passive OP/min from player rank and standing FOB buildings, plus 15-35 OP per completed contract or objective and up to 25 OP per kill, half as much again inside a running OPS mission.";
        public const string BaseEmptyTip = "FOB branch slot capacity and active OPS missions.";
        public const string AimAbortBody = "Esc or Cancel to abort";
        public const string AimRepositionSat = "RIGHT-CLICK MAP TO REPOSITION SATELLITE";
        public const string AimPlaceFob = "RIGHT-CLICK MAP TO PLACE FOB";
        public const string AimRelocateFob = "RIGHT-CLICK MAP TO RELOCATE FOB";
        public const string FooterRepositionSat = "Right-click map to reposition satellite · Esc cancels";
        public const string AuthMax = "AUTH MAX";
        public const string C2Up = "C2 UP";
        public const string Auth = "AUTH";
        public const string MasteryHint = "\nGrades 4-6 grant mastery perks (lower OP cost/CD, extended range/duration/slots).";
        public const string Mode = "MODE";
        public const string Orbit = "ORBIT";
        public const string Armed = "ARMED";
        public const string AimOnMap = "AIM ON MAP";
        public const string Launch = "LAUNCH";
        public const string FobTab = "FOB TAB";
        public const string Cancel = "CANCEL";
        public const string CancelTargetTip = "Cancel targeting (Esc).";
        public const string SwitchModeTip = "Switch mission mode.";
        public const string LocateEnemySatTip = "Locate hostile satellite on map.";
        public const string LocateOnMapTip = "Locate on the map.";
        public const string Ascent = "ASCENT";
        public const string ShotDown = "Shot down";
        public const string Cheat = "Cheat";
        public const string ReadyNoFob = "Ready · NO-FOB";
        public const string AwaitingLaunch = "Awaiting launch";
        public const string Offline = "Offline";
        public const string NotBuilt = "Not built";
        public const string Lost = "Lost";
        public const string Paused = "Paused";
        public const string Moving = "Moving";
        public const string Inbound = "Inbound";
        public const string Ready = "Ready";
        public const string ReadyUpper = "READY";
        public const string WaitingSatOrbit = "Waiting for satellite in orbit";
        public const string SiteLost = "Site lost";
        public const string MovingUpper = "MOVING";
        public const string InboundUpper = "INBOUND";
        public const string Falling = "FALLING";
        public const string GlobalRangeNoFob = "Global range · NO-FOB";
        public const string ImpactWeakened = "Impact · sector weakened";
        public const string AsatAscending = "ASAT · ascending";
        public const string AsatSpaceDenied = "ASAT · space denied";
        public const string PromptRepositionSat = "Right-click map to reposition satellite";
        public const string BranchSpace = "Space";
        public const string BranchCyber = "Cyber";
        public const string BranchSof = "SOF";
        public const string BranchFires = "Fires";
        public const string BranchFob = "FOB";
        public const string FamilyFires = "FIRES";
        public const string FamilySpace = "SPACE";
        public const string FamilyCyber = "CYBER";
        public const string FamilySof = "SOF";
        public const string Wait = "WAIT";
        public const string Track = "TRACK";
        public const string Optional = "OPTIONAL";
        public const string RebuildAvailable = "REBUILD AVAILABLE";
        public const string SatStandby = "Standby";

        public static string NoFobReady(int ready) => "NO-FOB · " + ready + " READY";
        public static string AimFireTitle(string label) => "RIGHT-CLICK MAP TO FIRE " + label;
        public static string AimFireFooter(string label) => "Right-click map to fire " + label + " · Esc cancels";
        public static string FundsTip(string val, string found, string relocate, string reinforce, bool bypass) =>
            $"FOB Funds: {val}\nPersonal money ($M) grows and maintains your FOB: Found ({found}), build modules, relocate ({relocate}), reinforce ({reinforce}), and rebuilds." +
            (bypass ? "\nBypass Requirements active: FOB builds cost $0." : "");
        public static string OpTip(int bal, int cap, bool atCap) =>
            $"Operation Points: {bal} / {cap} OP\nAll 13 OPS missions and satellite reposition burns cost OP. Separate from FOB Funds ($M) and Theater War Pool." +
            (atCap ? "\nAt OP cap: spend OP or upgrade the Command line (140 / 180 / 240 OP cap)." : "");
        public static string OpIncomeTip(string total, int rank, string rankRate, string fobRate) =>
            $"OP Income: {total} OP\nRank R{rank}: {rankRate} · FOB: {fobRate}\n+15-35 OP per completed contract or objective\nUp to +25 OP per kill, half as much again inside a running OPS mission";
        public static string OfCap(string cap) => "of " + cap;
        public static string LiveCount(string count) => count + " live";
        public static string NoFobBaseTip(int live) => $"NO-FOB cheat active · Active OPS missions: {live}";
        public static string NoFobDeployedTip(int live) => $"No FOB deployed\nActive OPS missions: {live}";
        public static string BaseSlotsTip(string val, string tag, int live, bool moving) =>
            $"FOB Branch Slots: {val} ({tag})\nActive OPS missions: {live}" + (moving ? "\nFOB is currently relocating." : "");
        public static string MasteryTip(string mastery, string spCost, string spRng, string cyCd, string cyDur, string sofCd, int extraSlots) =>
            $"\nMastery ({mastery}): Space OP cost {spCost}, range +{spRng} · Cyber CD {cyCd}, dur +{cyDur} · SOF CD {sofCd}, +{extraSlots} slots.";
        public static string C2Tip(string cost, string cd, string reach) =>
            $"\nC2 mast up: OP cost {cost}, CD {cd}, range +{reach} (not Space).";
        public static string ClearedTiersTip(int space, int cyber, int sof, string masteryTip, string c2Tip) =>
            $"Cleared Tiers: Space L{space} · Cyber L{cyber} · SOF L{sof} (Fires always cleared).{masteryTip}{c2Tip}";
        public static string CooldownBadge(string pct) => $"COOLDOWN -{pct}%";
        public static string CooldownTip(int branches, string pct) => $"{branches}/4 branches standing. Mission cooldown -{pct}%.";
        public static string OrbitIn(string clock) => "Orbit in " + clock;
        public static string TruckEta(string clock) => "Truck ETA " + clock;
        public static string ActionBuildOrRebuild(bool lost, string name) => (lost ? "Rebuild " : "Build ") + name;
        public const string CoolPrefix = "COOL ";
        public const string CdPrefix = "CD ";
        public const string SatBurnPrefix = "SAT BURN";
        public const string NeedPrefix = "NEED ";
        public const string Reinforce = "REINFORCE";
        public const string DroneTruck = "DLV-2";
        public const string DamagedSeatSingular = "damaged field-work seat";
        public const string DamagedSeatPlural = "damaged field-work seats";
        public const string DestroyedPosSingular = "destroyed defense position";
        public const string DestroyedPosPlural = "destroyed defense positions";
        public const string FieldWorkSeatSingular = "field-work seat";
        public const string FieldWorkSeatPlural = "field-work seats";
        public static string CooldownTag(string sec) => CdPrefix + sec;
        public static string CoolTag(string sec) => CoolPrefix + sec;
        public static string NeedTag(string cost) => NeedPrefix + cost;
        public static string HpPercent(int pct) => pct + "% HP";
        public static string TierTag(int tier) => "L" + tier;
        public static string AuthGrade(string tier) => "AUTH G" + tier;
        public static string RequiresBranch(string branch, int tier) => "Requires " + branch + " L" + tier;
        public static string SatBurnTag(string sec) => SatBurnPrefix + " " + sec;
        public static string SatManeuvering(string sec) => "Maneuvering · ready in " + sec;
        public static string SatExactImpact(string where) => "Exact impact in 30 km footprint · " + where;
        public static string SatInstantImpact(string where) => "Instant inside 30 km footprint · " + where;
        public static string MaxRange(string km) => km + " max range";
        public static string ImpactIn(string sec) => "Impact in " + sec;
        public static string BurningTo(string zone, string clock) => "Burning to " + zone + " · " + clock;
        public static string DazzledSuffix(string text) => text + " · DAZZLED";
        public static string SwitchToFobTip(string status) => status + " · Switch to FOB tab.";
        public static string InFlightCallKey(string key) => "In flight " + key + ": tap to pick, hold to send";

        // Feed / orbital optics
        public const string MoveSat = "MOVE SAT";
        public const string LinkOptics = "LINK OPTICS";
        public const string Unlink = "UNLINK";
        public const string EoDay = "EO DAY";
        public const string FlirWhot = "FLIR WHOT";
        public const string NvgSar = "NVG SAR";
        public const string Nadir = "NADIR";
        public const string Lock = "LOCK";
        public const string Expand = "EXPAND";
        public const string Compact = "COMPACT";
        public const string NoFaction = "No faction";
        public const string SpaceDenied = "Space denied";
        public const string NoSatOnStation = "No satellite on station";
        public const string BurnInProgress = "Burn in progress";
        public const string RodDescending = "Tungsten Rod descending";
        public const string FobOnTheMove = "FOB on the move";
        public const string SpaceL1Required = "Space L1 Ground Station required at your FOB";
        public const string FlirUnlockNote = "FLIR WHOT and NVG SAR unlock at Space L2 Tracking Array.";
        public const string SignalLostSpaceDenied = "Signal lost · Space denied";
        public const string SatLinkStandby = "Satellite link standing by";
        public const string PlaceFobBeforeGroundStation = "Place a FOB before building a Ground Station.";
        public const string RequiresGroundStation = "Requires Ground Station · Space L1";
        public const string WaitingSatUplink = "Waiting for satellite uplink";
        public const string FeedSlewHint = " · Left-click slew/lock · 30 km optics";
        public const string OpticsLive = "Orbital Optics · Live";
        public const string OpticsTitle = "Orbital Optics";
        public const string CancelSatRepositionTip = "Cancel satellite reposition.";
        public const string RepositionNoFobTip = "Burn satellite thrusters to a new station (0 OP · NO-FOB).";
        public const string Scale2Km = "2 KM";
        public const string Scale1Km = "1 KM";
        public const string Scale500M = "500 M";
        public const string Scale200M = "200 M";
        public const string Scale100M = "100 M";
        public const string EwDazzleBanner = "EW DAZZLE · PASSIVE SCAN 15KM";
        public const string SatCallsignSide1 = "KH-14 ORION";
        public const string SatCallsignSide2 = "KOSMOS-7";
        public const string SatCallsignOther = "ORBITAL-1";
        public const string TagEwDazzle = "EW DAZZLE";
        public const string TagLive = "LIVE";
        public const string TagFallback2d = "2D FALLBACK";
        public const string ModeTagFlir = "FLIR";
        public const string ModeTagNvg = "NVG";
        public const string ModeTagEo = "EO";
        public const string TagShip = "SHIP";
        public const string TagBldg = "BLDG";
        public const string TagSam = "SAM";
        public const string TagRdr = "RDR";
        public const string TagAaa = "AAA";
        public const string TagMov = "MOV";
        public const string TagArm = "ARM";
        public const string TagTgt = "TGT";
        public static string MoveSatCost(string cost) => "MOVE SAT " + cost;
        public static string MoveSatPreview(string cost) => "MOVE SAT · " + cost;
        public static string RepositionTip(string cost) => "Burn satellite thrusters to a new station (" + cost + " · 25s cooldown).";
        public static string ThrustersCooling(string clock) => "Thrusters cooling (" + clock + ")";
        public static string FeedFireHint(string label) => " · Right-click in feed to fire " + label;
        public static string ThrusterBurnBanner(string clock) => "THRUSTER BURN · SLEWING (" + clock + ")";
        public static string BurnTag(string clock) => "BURN " + clock;
        public static string SlewTag(string km) => "SLEW " + km + "KM";
        public static string RightClickFireTag(string label) => "RIGHT-CLICK FIRE · " + label;
        public static string FeedTopRight(string mode, string zoom, int dlPct) => $"{mode} · {zoom}X · 542KM · DL {dlPct}%";
        public static string FeedBotLeft(string mgrs, int elevM, string slew) => $"{mgrs} · EL {elevM}M · {slew}";
        public static string FeedContacts(string count, int samCount) =>
            samCount > 0 ? $"{count} TGT · {samCount} SAM" : $"{count} TGT";

        // Growth / FOB hero
        public const string DiagramLayout = "LAYOUT";
        public const string DiagramPlan = "PLAN";
        public const string DiagramCamp = "CAMP";
        public const string DiagramTip = "Live open FOB truck-laager layout. Click to center the map on the FOB.";
        public const string DroneTruckTip = "DLV-2 Sokolnik drone launcher: placed beside the FOB, one at a time. Take control of it and pick LAUNCH in the unit menu to fly its drone.";
        public const string FocusFobTip = "Center the map on your deployed FOB.";
        public const string CancelPlacementTip = "Cancel placement.";
        public const string FortL0Tip = "Fortification L0. Open truck camp, a barrage takes about three trucks. Build Perimeter Wire for localized sandbags, scrapes and 2× MG hides.";
        public const string FortL1Tip = "Fortification L1 (Perimeter Wire). Localized sandbag arcs, scrap barricades, wire and 2× MG hides. A barrage takes two or three trucks.";
        public const string FortL2Tip = "Fortification L2 (HESCO Bastions). Dispersed HESCO clusters, 2× 23mm AAA + ATGM. A barrage takes about two trucks.";
        public const string FortL3Tip = "Fortification L3 (Hardened Bastion). Localized T-wall redoubt, 2× MANPADS + 2× AAA + ATGM, auto repair. A barrage takes one or two trucks.";
        public const string SecL0Tip = "Security L0. No air defense. Build SHORAD Battery to deploy live AA units.";
        public const string SecL1Tip = "Security L1 (SHORAD Battery). Live AA truck picket around the camp.";
        public const string SecL2Tip = "Security L2 (SAM & Radar Net). Live mobile radar/SAM support + early-warning mast.";
        public const string SecL3Tip = "Security L3 (C-RAM / IADS Shield). Live SPAAG point defense covering the camp.";
        public const string NoDefendersTip = "No live emplacements or escorts deployed.";
        public const string BandDefenseHeader = "COMMAND & DEFENSE · NEED NO SLOTS";
        public const string BandBranchHeader = "OPS & WING BRANCHES";
        public const string BandBranchSlotsTip = "OPS & Wing branches share FOB slots (Command L1=3, L2=5, L3=7 + mastery). Command, Fortify and Security use 0 slots; Pack frees a slot.";
        public const string NeedsAFob = "NEEDS A FOB";
        public const string LineCommand = "Command";
        public const string LineSpace = "Space";
        public const string LineCyber = "Cyber";
        public const string LineSof = "SOF";
        public const string LineFires = "Fires";
        public const string LineFortify = "Fortify";
        public const string LineSecurity = "Security";
        public const string LineSkill = "Skill";
        public const string PackBranchTip = "Pack the highest tier to free a branch slot.";
        public const string PackDefenseTip = "Pack the highest defense tier.";
        public const string SlotsFullUpgrade = "SLOTS FULL — PACK A BRANCH OR UPGRADE COMMAND";
        public const string SlotsFullPack = "SLOTS FULL — PACK A BRANCH TO FREE A SLOT";
        public const string ArrivingWord = "arriving";
        public const string ConvoyRelocating = "Convoy relocating";
        public const string TruckSingular = "truck";
        public const string TruckPlural = "trucks";
        public const string FobModuleSingular = "FOB module";
        public const string FobModulePlural = "FOB modules";
        public const string Tier3Bonus = " (Tier 3 bonus)";
        public const string NoBranchSlotSuffix = " · no branch slot";
        public static string ModCount(string count) => count + " MOD";
        public static string FortDamagedPill(int level, int damaged) => $"F{level} · {damaged} DMG";
        public static string FortLevelPill(string level) => "FORT L" + level;
        public static string FortDamagedTip(int level, string seats) =>
            $"Fortification L{level}. Enemy fire damaged {seats}. Press REINFORCE to restore.";
        public static string SecLevelPill(string level) => "SEC L" + level;
        public static string GarrisonPill(string alive, string total) => total == "0" ? "0 DEF" : $"{alive}/{total} DEF";
        public static string GarrisonTip(int alive, int total) =>
            $"{alive} of {total} live emplacements and security escorts operational.";
        public static string ReinforceDamagedTip(string seats, string cost) =>
            $"Restore {seats}, replace lost defenders and repair surviving trucks ({cost}).";
        public static string ReinforceLostTip(string positions, string cost) =>
            $"Restore {positions} and repair surviving trucks ({cost}).";
        public static string ReinforceRepairTip(string cost) =>
            $"Repair damaged FOB trucks and field defenses to full strength ({cost}).";
        public static string BranchSlotsValue(string built, string total, bool full) =>
            built + "/" + total + (full ? " SLOTS · FULL" : " SLOTS");
        public static string InboundList(string items) => "Inbound: " + items;
        public static string ModulesOut(int count, int lost) =>
            count + (count == 1 ? " module" : " modules") + " out on a mission" + (lost > 0 ? " · " + lost + " lost" : "");
        public static string ModulesLost(int count) =>
            count + (count == 1 ? " module" : " modules") + " lost · rebuild for 50%";
        public static string DefensesDestroyed(int count) =>
            count + (count == 1 ? " defense position" : " defense positions") + " destroyed";
        public static string ModulesParked(string modules, int alive, int total) =>
            total > 0 ? $"{modules} parked · {alive}/{total} defenses up" : $"{modules} parked";
        public static string DefensesDamagedFooter(int alive, int total) =>
            $"Defenses damaged ({alive}/{total} defenders)";
        public static string FobUpLine(string title, int up) => title + " · " + up + " up";
        public static string LostCountSuffix(int lost) => " · " + lost + " lost";
        public static string CoreRoleSummary(string slots, string opRate, string cap, string detail) =>
            slots + " · " + opRate + " · " + cap + " · " + detail;
        public static string BranchSlotsLabel(int slots) => slots + " branch slots";
        public static string OpCapLabel(string cap) => cap + " OP cap";
        public static string ModuleTip(string name, string level, string build, string rebuild, string opRate, string tierTag, string role) =>
            $"{name} (L{level}) · Build {build} · Rebuild {rebuild}\nPassive income: {opRate}{tierTag}\n{role}";
        public static string CoreTierTag(string cap) => " · Command line · " + cap + " OP cap";
        public const string Tier3Capstone = " · Tier 3 capstone";
        public static string BlockedByPrefix(bool lost, string name) => (lost ? "Rebuild " : "Waiting for ") + name;
        public const string CoreL1Detail = "L1 defenses";
        public const string CoreL2Detail = "L3 branches & L2 defenses";
        public const string CoreL3Detail = "HQ bunker & L3 defenses";

        public const string ModCommand = "Command", ModLogistics = "Logistics", ModHqBunker = "HQ Bunker";
        public const string ModWire = "Wire", ModHesco = "HESCO", ModBastion = "Bastion";
        public const string ModShorad = "SHORAD", ModSamNet = "SAM Net", ModCram = "C-RAM";
        public const string ModUplink = "Uplink", ModTracking = "Tracking", ModLaunch = "Launch";
        public const string ModEwTeam = "EW Team", ModNetwork = "Network", ModDataCtr = "Data Ctr";
        public const string ModHide = "Hide", ModAirCell = "Air Cell", ModStrike = "Strike";
        public const string ModDirection = "Direction", ModPrecision = "Precision";
        public const string ModAidStn = "Aid Stn", ModSchool = "School", ModTactics = "Tactics";

        // Orders: mode names and effect summaries
        public const string ModeDeep = "DEEP", ModeWide = "WIDE", ModeArea = "AREA", ModeLock = "LOCK";
        public const string ModeHeavy = "HEAVY", ModeStarfall = "STARFALL", ModeHold = "HOLD", ModePulse = "PULSE";
        public const string ModeLocal = "LOCAL", ModeRelay = "RELAY", ModeAdNet = "AD NET", ModeBoth = "BOTH";
        public const string ModeAll = "ALL", ModeMovers = "MOVERS", ModeRadar = "RADAR", ModeMobile = "MOBILE";
        public const string ModeSite = "SITE", ModeRoutes = "ROUTES", Mode8Rds = "8 RDS", Mode4Rds = "4 RDS";
        public const string ModeDense = "DENSE", ModeAuto = "AUTO", ModePin = "PIN", ModeOrbit = "ORBIT";

        public const string EffectReconDeep = "9 km AoE · deep scan in 30 km sat footprint (60s)";
        public const string EffectReconWide = "18 km AoE · wide snapshot across sat footprint (20s)";
        public const string EffectMoverArea = "12 km AoE · GMTI tracks movers in sat footprint (60s)";
        public const string EffectMoverLock = "12 km AoE · locks & tracks convoy in 3D optics (45s)";
        public const string EffectAsat = "Destroys enemy stationary satellite · 45s space denial";
        public const string EffectRodHeavy = "Exact aimpoint · 300 m kinetic blast & crater (6s drop)";
        public const string EffectRodCluster = "3-rod kinetic cluster · severs supply links (6s drop)";
        public const string EffectJamHold = "5 km AoE · enemy radar range -45%, slow tracks (45s)";
        public const string EffectJamPulse = "10 km AoE · wide-area radar jam burst (18s)";
        public const string EffectBlackoutLocal = "5 km AoE · severs enemy C2 and datalink (35s)";
        public const string EffectBlackoutRelay = "5 km AoE · cuts target + linked enemy sector (20s)";
        public const string EffectAdNet = "5 km AoE · blocks enemy SAM/AAA launches (35s)";
        public const string EffectAdNetBoth = "5 km AoE · blocks SAMs + severs datalink (18s)";
        public const string EffectWatchAll = "5 km AoE · SOF heli drops team, spots units (240s)";
        public const string EffectWatchMovers = "7.5 km AoE · tracks moving ground patrols (300s)";
        public const string EffectLaseRadar = "5 km AoE · SOF lases the top SAM or radar (150s)";
        public const string EffectLaseMobile = "5 km AoE · SOF lases a moving vehicle first (150s)";
        public const string EffectSabotageSite = "5 km AoE · damages enemy site & cuts supply (50s)";
        public const string EffectSabotageRoutes = "5 km AoE · covert supply route raid (75s)";
        public const string EffectBarrage8 = "5 km AoE · 8 shells at the marker or best group (25s)";
        public const string EffectBarrage4 = "5 km AoE · 4 shells, short recovery (14s)";
        public const string EffectSmokeWide = "5 km AoE · blocks enemy sight, slows radar (30s)";
        public const string EffectSmokeDense = "2.5 km AoE · same screen, holds longer (50s)";
        public const string EffectPrecisionAuto = "5 km AoE · guided round on the top SAM or radar";
        public const string EffectPrecisionPin = "Exact aimpoint · guided round on the marker";
    }

    internal static class UnitRadial
    {
        public const string View = "VIEW";
        public const string Binoculars = "BINOCULARS";
        public const string NightVision = "NIGHT VISION";
        public const string Turrets = "TURRETS";
        public const string NextUnit = "NEXT UNIT";
        public const string PackUp = "PACK UP";
        public const string Deploy = "DEPLOY";
        public const string Unload = "UNLOAD";
        public const string Radar = "RADAR";
        public const string FireMap = "FIRE MAP";
        public const string Launch = "LAUNCH";
        public const string Load = "LOAD";
        public const string Leave = "LEAVE";

        public const string On = "ON";
        public const string Off = "OFF";
        public const string Engage = "ENGAGE";
        public const string HoldFire = "HOLD FIRE";
        public const string Defend = "DEFEND";
        public const string Deployed = "DEPLOYED";
        public const string Packed = "PACKED";
        public const string Unloading = "UNLOADING";
        public const string Ready = "READY";
        public const string Silent = "SILENT";
        public const string PickOnMap = "PICK ON MAP";
        public const string ToAircraft = "TO AIRCRAFT";
        public const string ToMap = "TO MAP";
    }
}
