using System;
using System.Globalization;

namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    internal static class Hangar
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // ---- Navigation pages & settings UI copy ----

        public const string PageAircraft = "Aircraft";
        public const string PageAircraftHelp = "Pick and compare aircraft";
        public const string PageWeapons = "Weapons";
        public const string PageWeaponsHelp = "Arm one station at a time";
        public const string PageLivery = "Livery";
        public const string PageLiveryHelp = "Pick a livery from pictures";
        public const string PageTuning = "Tuning";
        public const string PageTuningHelp = "Fit tuning parts";
        public const string PageSetups = "Setups";
        public const string PageSetupsHelp = "Save and load complete setups";
        public const string PageAirfield = "Airfield";
        public const string PageAirfieldHelp = "Start from another airfield";

        public const string SettingLoadoutToolsTitle = "New aircraft screen";
        public const string SettingLoadoutToolsHelp = "Pick aircraft, weapons, liveries, setups, tuning and airfields in one screen. Off brings back the game's own menu and keeps your setups.";
        public const string SettingAoaOverrideTitle = "AOA PADDLE OVERRIDE";
        public const string SettingAoaOverrideHelp = "Hold in flight to engage FCS Paddle Override when the AOA Limiter & Paddle tuning part is fitted (also toggleable in the C flight menu).";

        // ---- Rail, header & global controls ----

        public const string Back = "Back";
        public const string BackTip = "Back to the map. Your setup is kept.";
        public const string PageFailedTip = "This page stopped working. The rest of the screen is fine.";
        public const string ReturnToNewMenu = "New menu";
        public const string PrevAirfieldTip = "Previous airfield with aircraft";
        public const string NextAirfieldTip = "Next airfield with aircraft";
        public const string PickAirfieldTip = "Pick an airfield on the map";
        public const string Donate = "Donate";
        public const string DonateTip = "Give funds, aircraft or vehicles to your faction";
        public const string Classic = "Classic";
        public const string ClassicTip = "Show the game's own menu this time";
        public const string ThemeActiveTag = "ACTIVE";

        public static string ThemeTip(string themeName) =>
            "MFD theme: " + themeName + " (click to switch)";

        public static string WarheadsTip(int here, int stockpile) =>
            "Warheads: " + here.ToString(Invariant) + " here, " + stockpile.ToString(Invariant) + " in the faction's stockpile";

        public static string FactionTip(string factionName, string funds, string score) =>
            factionName + "\nFunds " + funds + "\nScore " + score;

        // ---- Status messages & errors ----

        public const string LastSetupRestored = "Your last setup is back on";
        public const string ChangeApplyFailed = "Could not apply this change. Check the current setup.";
        public const string StatusOverweight = "Above maximum takeoff weight. You can still try.";
        public const string StatusReady = "Ready to fly";
        public const string StatusAcquireToFly = "Purchase or requisition it to fly";
        public const string StatusStoresUnaffordable = "The stores cost more than you have";
        public const string StatusLowWarheads = "Not enough warheads at this airfield";
        public const string StatusPreparing = "Getting the aircraft ready";
        public const string NoOtherAirfieldWithAircraft = "No other airfield has aircraft for you";
        public const string OppositeSideIncompatible = "The other side cannot carry this store";
        public const string SetupSaveFailed = "This setup could not be saved";
        public const string SetupApplied = "Setup applied";
        public const string SetupAppliedTuningLocked = "Setup applied  /  Tuning locked by session";
        public const string SetupUnavailableHere = "Setup unavailable here";

        public const string ProblemLiveryUnavailable = "Saved livery unavailable here";
        public const string ProblemFuelOutOfLimits = "Saved fuel level outside this aircraft's limits";
        public const string ProblemRoleUnavailable = "Saved aircraft role unavailable";
        public const string ProblemTuningUnavailable = "Saved tuning no longer available";
        public const string ProblemPartIncompatible = "Saved part incompatible with this aircraft";
        public const string ProblemLayoutChanged = "Aircraft station layout changed";

        public static string NoAircraftAtAirfield(string code) => "No " + code + " at this airfield";
        public static string SetupSavedAs(string name) => "Saved as " + name;
        public static string SetupDeleted(string name) => name + " deleted";
        public static string ProblemAmbiguousStation(int number) => "Ambiguous selection at station " + number.ToString(Invariant);
        public static string ProblemStationUnavailable(int number) => "Station " + number.ToString(Invariant) + " selection unavailable here";
        public static string ProblemStationConflict(int number) => "Station " + number.ToString(Invariant) + " conflicts with another selection";

        // ---- Shared numeric & unit formatting ----

        public static string Percent(int value) => value.ToString(Invariant) + "%";
        public static string CountMultiplier(int count) => "x" + count.ToString(Invariant);
        public static string AgilityValue(float g) => g.ToString("0.#", Invariant) + " g";
        public static string AgilityFixed(float g) => g.ToString("0.0", Invariant) + " g";
        public static string RcsValue(float squareMeters) => squareMeters.ToString("0.####", Invariant) + " m2";
        public static string RcsCompact(float squareMeters) => squareMeters.ToString("0.###", Invariant) + " m2";
        public static string Kilonewtons(float newtons) =>
            (newtons * 0.001f).ToString(newtons >= 20000f ? "0" : "0.0", Invariant) + " kN";
        public static string DegreesPerSecond(float degPerSec) => degPerSec.ToString("0", Invariant) + "°/s";
        public static string Degrees(float deg) => deg.ToString("0", Invariant) + "°";

        public static string FormatDelta(float value, float other, bool smallerIsBetter, out int better)
        {
            better = 0;
            if (!(value > 0f) || !(other > 0f)) return "";
            float ratio = value / other;
            int percent = (int)System.Math.Round((ratio - 1f) * 100f);
            if (percent == 0) return "same";
            better = percent > 0 != smallerIsBetter ? 1 : -1;
            if (ratio < 2f && ratio > 0.5f)
                return (percent > 0 ? "+" : "") + percent.ToString(Invariant) + "%";
            float times = ratio >= 1f ? ratio : 1f / ratio;
            string number = times.ToString(times < 10f ? "0.#" : "0", Invariant);
            return ratio >= 1f ? number + "x more" : number + "x less";
        }

        // ---- Stations bar ----

        public const string StationBlocked = "Blocked";
        public const string StationEmpty = "Empty";
        public const string StationBlockedTip = "Another station's store takes this one's place";
        public const string StationEmptyTip = "Empty station. Click to pick a store.";
        public const string EmptyAll = "Empty all";
        public const string UndoTip = "Undo the last change";
        public const string RedoTip = "Do it again";
        public const string EmptyAllTip = "Take every store off";
        public const string HardpointsCollapseTip = "Hide hardpoint tiles";
        public const string HardpointsExpandTip = "Show hardpoint tiles";
        public static string HardpointsArmed(int armed, int total) =>
            "HARDPOINTS  ·  " + armed.ToString(Invariant) + " / " + total.ToString(Invariant) + " ARMED";
        public static string HardpointsCollapsed(int armed, int total) =>
            "HARDPOINTS  ·  " + armed.ToString(Invariant) + " / " + total.ToString(Invariant) + " ARMED  ·  HIDDEN";
        public static string HardpointsScrollable(int armed, int total) =>
            "HARDPOINTS  ·  " + armed.ToString(Invariant) + " / " + total.ToString(Invariant) + " ARMED  ·  SCROLL";

        public static string StationFilledTip(string name, string countOrLoad) =>
            string.IsNullOrEmpty(countOrLoad)
                ? name + " (right-click to empty)"
                : name + " (" + countOrLoad + ", right-click to empty)";

        // ---- Integrated comms/killfeed pill ----

        public const string FeedTitle = "Feed";
        public const string FeedQuiet = "Feed · Quiet";
        public const string FeedExpandTip = "Show recent messages and killfeed";
        public const string FeedCollapseTip = "Hide feed";

        // ---- Sortie card ----

        public const string StatTwr = "T/W";
        public const string StatRadar = "Radar";
        public const string StatStores = "Stores";
        public const string Weight = "Weight";
        public const string Fuel = "Fuel";
        public const string FuelTip = "Drag, or turn the wheel over it. Less fuel is less weight.";
        public const string Purchase = "Purchase";
        public const string Requisition = "Requisition";
        public const string Sell = "Sell";
        public const string ReturnLoan = "Return it";
        public const string Fly = "Fly";
        public const string FlyTip = "Take off from this airfield";
        public const string ActionUnavailable = "Unavailable right now";

        public static string FuelReadout(string percentText, string weightText) => percentText + "   " + weightText;
        public static string PurchaseFor(string price) => "Purchase  " + price;
        public static string SellFor(string price) => "Sell for " + price;

        // Ordinal matches HangarAccess: 0=Owned, 1=OnLoan, 2=Buy, 3=Request, 4=Rank.
        public static string AccessBadge(int accessOrdinal, int owned, string price, int rankNeeded) => accessOrdinal switch
        {
            0 => owned > 1 ? "Owned x" + owned.ToString(Invariant) : "Owned",
            1 => "On loan",
            3 => "Request",
            4 => "Rank " + rankNeeded.ToString(Invariant),
            _ => price,
        };

        // ---- Aircraft page ----

        public static readonly string[] RoleFilterLabels =
            { "All", "Fighter", "Attack", "Bomber", "Rotor", "Support", "Owned", "Starred" };

        public static readonly string[] StatNames =
            { "Top speed", "Agility", "Payload", "Stealth" };

        public const string StarTip = "Star this aircraft. A right click on its card does the same.";
        public const string Go = "Go";
        public const string SearchPlaceholder = "Search aircraft...";
        public const string AircraftCardTip = "Click to select. Double-click an available aircraft to open Weapons. Right-click to star.";
        public const string AtThisAirfield = "At this airfield";
        public const string NotAtThisAirfield = "Not at this airfield";
        public const string NoAircraftMatch = "No aircraft matches the search and the role.";
        public const string ShowAllAircraft = "Show all aircraft";
        public const string NoneOfAirfieldsHasIt = "None of your airfields has it";
        public const string AccessOnLoan = "On loan to you";
        public const string AccessBuy = "You can buy it";
        public const string AccessRequest = "You can requisition it";

        public static string GoToAirfield(string name) => "Go to " + name;
        public static string CompareVersus(string code) => "vs " + code;
        public static string AccessOwned(int count) => "You own " + count.ToString(Invariant);
        public static string AccessNeedsRank(int rank) => "Needs more money or rank " + rank.ToString(Invariant);
        public static string AccessWithSupply(string line, int supply) => line + "  ·  " + supply.ToString(Invariant) + " in stock";

        public static string AircraftFacts(string roles, int rank, string price) =>
            string.IsNullOrEmpty(roles)
                ? "Rank " + rank.ToString(Invariant) + "   " + price
                : roles + "   Rank " + rank.ToString(Invariant) + "   " + price;

        // Bitmask matches HangarRole: 1=Fighter, 2=Attack, 4=Bomber, 8=Rotor, 16=Support.
        public static string RoleLabel(int roleMask)
        {
            string text = "";
            AppendRole(ref text, (roleMask & 1) != 0, "Fighter");
            AppendRole(ref text, (roleMask & 2) != 0, "Attack");
            AppendRole(ref text, (roleMask & 4) != 0, "Bomber");
            AppendRole(ref text, (roleMask & 8) != 0, "Rotor");
            AppendRole(ref text, (roleMask & 16) != 0, "Support");
            return text;
        }

        private static void AppendRole(ref string text, bool present, string label)
        {
            if (present) text += text.Length == 0 ? label : " / " + label;
        }

        // Ordinal matches HangarAircraftPage.Sort: 0=Price, 1=Rank, 2=Speed, 3=Payload, 4=Stealth.
        public static string SortLabel(int sortOrdinal) => sortOrdinal switch
        {
            1 => "Lowest rank first",
            2 => "Fastest first",
            3 => "Largest payload first",
            4 => "Hardest to see first",
            _ => "Cheapest first",
        };

        // ---- Weapons page & store categories ----

        public static readonly string[] StoreFactLabels =
            { "Range", "Seeker", "Pierce", "Blast", "Weight", "Price", "Radar", "Drag" };

        public static readonly string[] StoreCategoryLabels =
            { "Air to air", "Air to ground", "Bombs", "Nuclear", "Guns", "Pods, tanks and decoys", "Cargo and troops" };

        public static readonly string[] GrozaRoleLabels =
            { "Cargo", "Carrier", "Destroyer", "AWACS" };

        public static readonly string[] GrozaKitLabels =
            { "Standard", "Air to air", "Strike" };

        public const string EmptyStation = "Empty station";
        public const string NothingOnStation = "Nothing on this station";
        public const string SearchStoresPlaceholder = "Search stores...";
        public const string StoreFilterAll = "All";
        public static readonly string[] StoreFilterShortLabels =
            { "A2A", "A2G", "Bomb", "Nuke", "Gun", "Pod", "Cargo" };
        public const string PrevStationTip = "Previous station";
        public const string NextStationTip = "Next station";
        public const string StationPagerTip = "Switch weapon station";
        public const string FitMatchingStations = "Fit matching";
        public const string FitMatchingTip = "Fit this store on all other compatible stations";
        public static string FittedAcrossStations(string storeName, int count) =>
            "Fitted " + (string.IsNullOrEmpty(storeName) ? "store" : storeName) + " on " +
            count.ToString(Invariant) + (count == 1 ? " station" : " stations");
        public static string StationPagerText(int index, int total) =>
            index.ToString("00", Invariant) + "/" + total.ToString("00", Invariant);
        public const string Configuration = "Configuration";
        public const string GrozaKitTip = "Weapons of the fighters it carries";
        public const string Sides = "Sides";
        public const string ArmSidesSeparately = "Arm each side alone";
        public const string SameOnBothSides = "Same on both sides";
        public const string LoadCargo = "Load cargo";
        public const string NotAvailableHere = "Not available here";
        public const string StoreUnavailableMission = "Not allowed in this mission";
        public const string StoreUnavailableLandOnly = "Only from an airfield on land";
        public const string StoreUnavailableNuclearUnreleased = "Nuclear weapons are not released yet";
        public const string StoreUnavailableStrategicUnreleased = "Strategic weapons are not released yet";
        public const string StoreUnavailableWarheads = "Not enough warheads at this airfield";
        public const string StationBlockedByOther = "Blocked by the store on another station";

        public static string StoreCategoryLabel(int storeOrdinal) =>
            storeOrdinal >= 0 && storeOrdinal < StoreCategoryLabels.Length ? StoreCategoryLabels[storeOrdinal] : StoreCategoryLabels[5];

        public static string RoundsCount(string countText) => countText + " rounds";
        public static string CountAndWeight(string countText, string weightText) => countText + ", " + weightText;
        public static string CargoRoomShort(string weightText) => "Room for " + weightText;
        public static string CargoRoomDescription(string weightText) =>
            "Room for " + weightText + " of vehicles and supplies. Load cargo lists what fits.";
        public static string StoreUnavailableRank(int rank) => "Needs rank " + rank.ToString(Invariant);

        // ---- Store summaries ----

        public static string FormatPurpose(bool nuclear, bool troops, bool cargo, bool jammer, int air, int ground, int bombs, int guns) =>
            nuclear ? "Nuclear strike"
            : troops ? "Troops"
            : cargo ? "Cargo"
            : jammer ? "Jamming"
            : air > 0 && ground + bombs > 0 ? "Multirole"
            : air > 0 ? "Air to air"
            : ground > 0 ? "Strike"
            : bombs > 0 ? "Bombing"
            : guns > 0 ? "Guns only" : "Clean";

        public static string FormatStoresText(bool nuclear, int air, int ground, int bombs, int guns, bool jammer, bool cargo, bool troops)
        {
            string text = "";
            AddStoreItem(ref text, nuclear, "nuclear");
            AddStoreItem(ref text, air > 0, air.ToString(Invariant) + " AAM");
            AddStoreItem(ref text, ground > 0, ground.ToString(Invariant) + " AGM");
            AddStoreItem(ref text, bombs > 0, bombs.ToString(Invariant) + (bombs == 1 ? " bomb" : " bombs"));
            AddStoreItem(ref text, guns > 0, "gun");
            AddStoreItem(ref text, jammer, "jammer");
            AddStoreItem(ref text, cargo, "cargo");
            AddStoreItem(ref text, troops, "troops");
            return text.Length == 0 ? "no stores" : text;
        }

        private static void AddStoreItem(ref string text, bool carried, string item)
        {
            if (carried) text += text.Length == 0 ? item : ", " + item;
        }

        // ---- Livery page ----

        public static readonly string[] LiveryViewLabels =
            { "3/4 view", "Side", "Top", "Front" };

        public const string Liveries = "Liveries";
        public const string LiveryNoPicture = "No picture";
        public const string LiveryPainting = "Painting...";
        public const string LiveryEmpty = "No liveries available for this aircraft.";
        public const string LiveryActiveBadge = "ACTIVE";
        // Technical suffixes stripped from livery display names.
        public const string LiverySuffixWorkshop = " (workshop)";
        public const string LiverySuffixAppData = " (app data)";

        // ---- Setups page ----

        public const string KeepCurrentSetup = "Keep the current setup";
        public const string Save = "Save";
        public const string SavedForAircraft = "Saved for this aircraft";
        public const string SetupsEmpty = "Nothing saved yet. A setup holds the stores, the fuel, the livery and the tuning.";
        public const string ReadyMade = "Ready-made";
        public const string ReadyMadeCaption = "keeps your livery and tuning";
        public const string AllSlotsTaken = "All places are taken. Replace or delete one below.";
        public const string ReplaceSetupTip = "Replace it with the current setup";
        public const string ConfirmReplaceTip = "Click again to replace it";
        public const string DeleteSetupTip = "Delete it";
        public const string ConfirmDeleteTip = "Click again to delete it";
        public const string ConfirmReplaceDetail = "Click save again to replace with current setup";
        public const string ConfirmDeleteDetail = "Click trash again to delete this setup";
        public const string FactoryDefault = "Factory default";
        public const string SetupCurrentBadge = "ACTIVE";

        public static string NumberedSetupName(string purpose, int number) => purpose + " " + number.ToString(Invariant);
        public static string SlotCountOf(int count, int limit) => count.ToString(Invariant) + " of " + limit.ToString(Invariant);

        public static string SetupSummary(string stores, string fuelPercent, int tuningPoints) =>
            tuningPoints > 0
                ? stores + ", " + fuelPercent + " fuel, " + tuningPoints.ToString(Invariant) + " pts tuning"
                : stores + ", " + fuelPercent + " fuel";

        // ---- Airfield page ----

        public const string YourAirfields = "Your airfields";
        public const string NoFriendlyAirfields = "No friendly airfields available right now.";
        public const string EnemyAirfield = "Enemy airfield";
        public const string NeutralAirfield = "Neutral airfield";
        public const string AirfieldHereBadge = "HERE";

        public static string AirfieldAvailable(string code) => code + " available";
        public static string AirfieldMissingType(string code) => "No " + code + " here";

        // Ordinal matches AirfieldUse: 2=NoAircraft, 3=NoHangars, 4=OutOfAction, 5=Enemy, 6=Neutral.
        public static string AirfieldWhyUnavailable(int useOrdinal, string fallback) => useOrdinal switch
        {
            2 => "No aircraft here",
            3 => "No hangars left",
            4 => "Out of action",
            5 => "Enemy airfield",
            6 => "Neutral airfield",
            _ => string.IsNullOrEmpty(fallback) ? "" : char.ToUpperInvariant(fallback[0]) + fallback.Substring(1),
        };

        public static string AirfieldFacts(bool here, string distance, bool atSea, string runwayLength, int typeCount, int warheads)
        {
            string where = here ? "You are here" : distance + " away";
            string strip = atSea ? "at sea" : !string.IsNullOrEmpty(runwayLength) ? runwayLength + " runway" : "pads only";
            string types = typeCount.ToString(Invariant) + (typeCount == 1 ? " type" : " types");
            string text = where + ", " + strip + ", " + types;
            if (warheads <= 0) return text;
            return text + ", " + warheads.ToString(Invariant) + (warheads == 1 ? " warhead" : " warheads");
        }

        // ---- Tuning page ----

        public const string Stock = "Stock";
        public const string TuningGroupEngine = "Engine";
        public const string TuningGroupFlightControl = "Flight control";
        public const string TuningGroupAirframe = "Airframe";
        public const string TuningWithParts = "With these parts";
        public const string NoEffectOnAircraft = "No effect on this aircraft";
        public const string TuningOffTitle = "Tuning is off";
        public const string TuningOffBody = "The host has turned tuning off for this session. Your parts are kept for the next one.";
        public const string TuningIdleTitle = "Tuning parts";
        public const string TuningIdleBody = "Every part costs points and works on this aircraft type only. Point at one to see what it does.";

        public static string PointsUsed(int used, int budget) =>
            used.ToString(Invariant) + " of " + budget.ToString(Invariant) + " points used";
        public static string PointsNeedMore(int extra) => "Needs " + extra.ToString(Invariant) + " more";
        public static string PointsWithChange(int after) => after.ToString(Invariant) + " with this change";
        public static string PointsFree(int free) => free.ToString(Invariant) + " free";
        public static string PointCost(int cost) => cost.ToString(Invariant) + (cost == 1 ? " point" : " points");
        public static string FittedWithCost(string points) => "Fitted, " + points;

        public static string AoaPartDescription(float carefreeDeg, float stockDeg, string overrideKey, float ceilingDeg) =>
            "Safe up to " + carefreeDeg.ToString("0", Invariant) + "° instead of " + stockDeg.ToString("0", Invariant) +
            "°. Hold " + overrideKey + " in flight to go past that, up to " + ceilingDeg.ToString("0", Invariant) + "°.";

        // Ordinal matches TuningChannel: 0=Thrust, 1=Reheat, 2=FuelBurn, 3=GLimit, 4=RollRate,
        // 5=FuelCapacity, 6=AoaLimiter, 7=SpoolRate, 8=GTolerance, 9=Rcs, 10=PowerCap.
        public static string TuningChannelName(int channelOrdinal) => channelOrdinal switch
        {
            0 => "Thrust",
            1 => "Reheat",
            2 => "Fuel burn",
            3 => "G limit",
            4 => "Roll rate",
            6 => "Max AoA",
            7 => "Spool-up",
            8 => "G tolerance",
            9 => "Radar return",
            10 => "Capacitor",
            _ => "Fuel",
        };

        public static string TuningKitName(int kitIndex, string fallback) => kitIndex switch
        {
            0 => "Dogfight",
            1 => "Speed",
            2 => "Range",
            3 => "Stealth",
            _ => fallback,
        };

        public static string TuningPartName(string id, string fallback) => id switch
        {
            "HPT" => "High-pressure turbine",
            "RHI" => "Reheat injectors",
            "LFS" => "Lean fuel schedule",
            "GLM" => "Relaxed G-limiter",
            "RRU" => "Roll-rate unlock",
            "CFC" => "Conformal fuel cells",
            "AOA" => "AoA limiter & paddle",
            "SPG" => "Quick-spool FADEC",
            "CGS" => "Anti-G pressure suit",
            "RAM" => "RAM surface coating",
            "CAP" => "High-density capacitor",
            _ => fallback,
        };

        public static string TuningPartDescription(string id, string fallback) => id switch
        {
            "HPT" => "Single-crystal turbine blades raise core pressure ratio for +8% dry thrust at +12% fuel burn.",
            "RHI" => "High-flow spraybars boost afterburner thrust +15% at +5% fuel burn.",
            "LFS" => "FADEC cruise trim cuts fuel consumption 15% for longer endurance at -3% thrust.",
            "GLM" => "Recalibrates FBW load-factor stops +15% for tighter high-speed turns; watch pilot G-LOC.",
            "RRU" => "Opens aileron and flaperon rate demand +20% for snappier defensive breaks and reversals.",
            "CFC" => "Low-drag saddle tanks expand internal fuel capacity +20% without using weapon stations.",
            "AOA" => "Raises carefree alpha ceiling +24% and unlocks FCS Paddle Override for post-stall maneuvering.",
            "SPG" => "Aggressive compressor scheduling speeds throttle spool +35% for go-arounds and dogfights.",
            "CGS" => "Full-coverage pneumatic G-suit raises sustained G-LOC floor +20% and speeds stamina recovery.",
            "RAM" => "Ferrite-composite skin treatment cuts base airframe RCS 30% with added weight and fuel burn.",
            "CAP" => "Solid-state power bus expands EW/radar capacitance and alternator recharge rate +35%.",
            _ => fallback,
        };

        // ---- CH-56 Modular Pod Strip ----

        public const string Ch56StripHeader = "SPINE BAY · MODULAR POD";

        public static string Ch56StripActive(string label) => "ACTIVE · " + label;

        // Ordinal matches Ch56PodKind: 0=Bare, 1=Cargo, 2=Assault, 3=Farp, 4=Gunship, 5=EwDrone.
        public static string Ch56PodButtonLabel(int podKind, string fallback) => podKind switch
        {
            0 => "0 · BARE",
            1 => "1 · CARGO",
            2 => "2 · ASSAULT",
            3 => "3 · FARP",
            4 => "4 · GUNSHIP",
            5 => "5 · EW HIVE",
            _ => fallback,
        };

        public static string Ch56PodShortLabel(int podKind, string fallback) => podKind switch
        {
            0 => "Bare",
            1 => "Cargo",
            2 => "Assault",
            3 => "FARP",
            4 => "Gunship",
            5 => "EW Hive",
            _ => fallback,
        };

        public static string Ch56PodSubtitle(int podKind, string fallback) => podKind switch
        {
            0 => "BARE · 11.5t Sling + 2 Stubs",
            1 => "CARGO · UnitCargo Hold",
            2 => "ASSAULT · 24 Troops + 2 Stubs",
            3 => "FARP · 5t Fuel/Rearm/Repair",
            4 => "GUNSHIP · 30mm + 4 Heavy Stubs",
            5 => "EW HIVE · 360° AESA + 12 UAV + 4 Stubs",
            _ => fallback,
        };
    }
}
