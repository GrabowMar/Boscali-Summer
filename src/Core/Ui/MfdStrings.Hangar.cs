using System;
using System.Globalization;

namespace BoscaliSummer.Core.Ui;

internal static partial class MfdStrings
{
    internal static class Hangar
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // ---- Navigation pages & settings UI copy ----

        public static string PageAircraft = "Aircraft";
        public static string PageAircraftHelp = "Pick and compare aircraft";
        public static string PageWeapons = "Weapons";
        public static string PageWeaponsHelp = "Arm one station at a time";
        public static string PageLivery = "Livery";
        public static string PageLiveryHelp = "Pick a livery from pictures";
        public static string PageTuning = "Tuning";
        public static string PageTuningHelp = "Fit tuning parts";
        public static string PageSetups = "Setups";
        public static string PageSetupsHelp = "Save and load complete setups";
        public static string PageAirfield = "Airfield";
        public static string PageAirfieldHelp = "Start from another airfield";

        public static string SettingLoadoutToolsTitle = "New aircraft screen";
        public static string SettingLoadoutToolsHelp = "Pick aircraft, weapons, liveries, setups, tuning and airfields in one screen. Off brings back the game's own menu and keeps your setups.";
        public static string SettingAoaOverrideTitle = "AOA paddle override";
        public static string SettingAoaOverrideHelp = "Hold in flight to engage FCS Paddle Override when the AOA Limiter & Paddle tuning part is fitted (also toggleable in the C flight menu).";

        // ---- Rail, header & global controls ----

        public static string Back = "Back";
        public static string BackTip = "Back to the map. Your setup is kept.";
        public static string PageFailedTip = "This page stopped working. The rest of the screen is fine.";
        public static string ReturnToNewMenu = "New menu";
        public static string PrevAirfieldTip = "Previous airfield with aircraft";
        public static string NextAirfieldTip = "Next airfield with aircraft";
        public static string PickAirfieldTip = "Pick an airfield on the map";
        public static string Donate = "Donate";
        public static string DonateTip = "Give funds, aircraft or vehicles to your faction";
        public static string Classic = "Classic";
        public static string ClassicTip = "Show the game's own menu this time";
        public static string ThemeActiveTag = "Active";

        public static string ThemeTipText = "MFD theme: {0} (click to switch)";
        public static string ThemeTip(string themeName) =>
            F(ThemeTipText, themeName);

        public static string WarheadsTipText = "Warheads: {0} here, {1} in the faction's stockpile";
        public static string WarheadsTip(int here, int stockpile) =>
            F(WarheadsTipText, here, stockpile);

        public static string FactionTipText = "{0}\nFunds {1}\nScore {2}";
        public static string FactionTip(string factionName, string funds, string score) =>
            F(FactionTipText, factionName, funds, score);

        // ---- Status messages & errors ----

        public static string LastSetupRestored = "Your last setup is back on";
        public static string ChangeApplyFailed = "Could not apply this change. Check the current setup.";
        public static string StatusOverweight = "Above maximum takeoff weight. You can still try.";
        public static string StatusReady = "Ready to fly";
        public static string StatusAcquireToFly = "Purchase or requisition it to fly";
        public static string StatusStoresUnaffordable = "The stores cost more than you have";
        public static string StatusLowWarheads = "Not enough warheads at this airfield";
        public static string StatusPreparing = "Getting the aircraft ready";
        public static string NoOtherAirfieldWithAircraft = "No other airfield has aircraft for you";
        public static string OppositeSideIncompatible = "The other side cannot carry this store";
        public static string SetupSaveFailed = "This setup could not be saved";
        public static string SetupApplied = "Setup applied";
        public static string SetupAppliedTuningLocked = "Setup applied  /  Tuning locked by session";
        public static string SetupUnavailableHere = "Setup unavailable here";

        public static string ProblemLiveryUnavailable = "Saved livery unavailable here";
        public static string ProblemFuelOutOfLimits = "Saved fuel level outside this aircraft's limits";
        public static string ProblemRoleUnavailable = "Saved aircraft role unavailable";
        public static string ProblemTuningUnavailable = "Saved tuning no longer available";
        public static string ProblemPartIncompatible = "Saved part incompatible with this aircraft";
        public static string ProblemLayoutChanged = "Aircraft station layout changed";

        public static string NoAircraftAtAirfieldText = "No {0} at this airfield";
        public static string NoAircraftAtAirfield(string code) => F(NoAircraftAtAirfieldText, code);
        public static string SetupSavedAsText = "Saved as {0}";
        public static string SetupSavedAs(string name) => F(SetupSavedAsText, name);
        public static string SetupDeletedText = "{0} deleted";
        public static string SetupDeleted(string name) => F(SetupDeletedText, name);
        public static string ProblemAmbiguousStationText = "Ambiguous selection at station {0}";
        public static string ProblemAmbiguousStation(int number) => F(ProblemAmbiguousStationText, number);
        public static string ProblemStationUnavailableText = "Station {0} selection unavailable here";
        public static string ProblemStationUnavailable(int number) => F(ProblemStationUnavailableText, number);
        public static string ProblemStationConflictText = "Station {0} conflicts with another selection";
        public static string ProblemStationConflict(int number) => F(ProblemStationConflictText, number);

        // ---- Shared numeric & unit formatting ----

        public static string Percent(int value) => value.ToString(Invariant) + "%";
        public static string CountMultiplierText = "x{0}";
        public static string CountMultiplier(int count) => F(CountMultiplierText, count);
        public static string AgilityValueText = "{0} g";
        public static string AgilityValue(float g) => F(AgilityValueText, g.ToString("0.#", Invariant));
        public static string AgilityFixedText = "{0} g";
        public static string AgilityFixed(float g) => F(AgilityFixedText, g.ToString("0.0", Invariant));
        public static string RcsValueText = "{0} m2";
        public static string RcsValue(float squareMeters) => F(RcsValueText, squareMeters.ToString("0.####", Invariant));
        public static string RcsCompactText = "{0} m2";
        public static string RcsCompact(float squareMeters) => F(RcsCompactText, squareMeters.ToString("0.###", Invariant));
        public static string KilonewtonsText = "{0} kN";
        public static string Kilonewtons(float newtons) =>
            F(KilonewtonsText, (newtons * 0.001f).ToString(newtons >= 20000f ? "0" : "0.0", Invariant));
        public static string DegreesPerSecondText = "{0}°/s";
        public static string DegreesPerSecond(float degPerSec) => F(DegreesPerSecondText, degPerSec.ToString("0", Invariant));
        public static string Degrees(float deg) => deg.ToString("0", Invariant) + "°";

        public static string FormatDeltaText = "same";
        public static string FormatDeltaText2 = "{0}x more";
        public static string FormatDeltaText3 = "{0}x less";
        public static string FormatDelta(float value, float other, bool smallerIsBetter, out int better)
        {
            better = 0;
            if (!(value > 0f) || !(other > 0f)) return "";
            float ratio = value / other;
            int percent = (int)System.Math.Round((ratio - 1f) * 100f);
            if (percent == 0) return FormatDeltaText;
            better = percent > 0 != smallerIsBetter ? 1 : -1;
            if (ratio < 2f && ratio > 0.5f)
                return (percent > 0 ? "+" : "") + percent.ToString(Invariant) + "%";
            float times = ratio >= 1f ? ratio : 1f / ratio;
            string number = times.ToString(times < 10f ? "0.#" : "0", Invariant);
            return ratio >= 1f ? F(FormatDeltaText2, number) : F(FormatDeltaText3, number);
        }

        // ---- Stations bar ----

        public static string StationBlocked = "Blocked";
        public static string StationEmpty = "Empty";
        public static string StationBlockedTip = "Another station's store takes this one's place";
        public static string StationEmptyTip = "Empty station. Click to pick a store.";
        public static string EmptyAll = "Empty all";
        public static string UndoTip = "Undo the last change";
        public static string RedoTip = "Do it again";
        public static string EmptyAllTip = "Take every store off";
        public static string HardpointsCollapseTip = "Hide hardpoint tiles";
        public static string HardpointsExpandTip = "Show hardpoint tiles";
        public static string HardpointsArmedText = "Hardpoints  ·  {0} / {1} armed";
        public static string HardpointsArmed(int armed, int total) =>
            F(HardpointsArmedText, armed, total);
        public static string HardpointsCollapsedText = "Hardpoints  ·  {0} / {1} armed  ·  hidden";
        public static string HardpointsCollapsed(int armed, int total) =>
            F(HardpointsCollapsedText, armed, total);
        public static string HardpointsScrollableText = "Hardpoints  ·  {0} / {1} armed  ·  scroll";
        public static string HardpointsScrollable(int armed, int total) =>
            F(HardpointsScrollableText, armed, total);

        public static string StationFilledTipText = "{0} (right-click to empty)";
        public static string StationFilledTipText2 = "{0} ({1}, right-click to empty)";
        public static string StationFilledTip(string name, string countOrLoad) =>
            string.IsNullOrEmpty(countOrLoad) ? F(StationFilledTipText, name) : F(StationFilledTipText2, name, countOrLoad);

        // ---- Integrated comms/killfeed pill ----

        public static string FeedTitle = "Feed";
        public static string FeedQuiet = "Feed · Quiet";
        public static string FeedExpandTip = "Show recent messages and killfeed";
        public static string FeedCollapseTip = "Hide feed";

        // ---- Sortie card ----

        public static string StatTwr = "T/W";
        public static string StatRadar = "Radar";
        public static string StatStores = "Stores";
        public static string Weight = "Weight";
        public static string Fuel = "Fuel";
        public static string FuelTip = "Drag, or turn the wheel over it. Less fuel is less weight.";
        public static string Purchase = "Purchase";
        public static string Requisition = "Requisition";
        public static string Sell = "Sell";
        public static string ReturnLoan = "Return it";
        public static string Fly = "Fly";
        public static string FlyTip = "Take off from this airfield";
        public static string ActionUnavailable = "Unavailable right now";

        public static string FuelReadout(string percentText, string weightText) => percentText + "   " + weightText;
        public static string PurchaseForText = "Purchase  {0}";
        public static string PurchaseFor(string price) => F(PurchaseForText, price);
        public static string SellForText = "Sell for {0}";
        public static string SellFor(string price) => F(SellForText, price);

        public static string AccessBadge0 = "Owned x{0}";
        public static string AccessBadge02 = "Owned";
        public static string AccessBadge1 = "On loan";
        public static string AccessBadge3 = "Request";
        public static string AccessBadge4 = "Rank {0}";
        // Ordinal matches HangarAccess: 0=Owned, 1=OnLoan, 2=Buy, 3=Request, 4=Rank.
        public static string AccessBadge(int accessOrdinal, int owned, string price, int rankNeeded) => accessOrdinal switch
        {
            0 => owned > 1 ? F(AccessBadge0, owned) : AccessBadge02,
            1 => AccessBadge1,
            3 => AccessBadge3,
            4 => F(AccessBadge4, rankNeeded),
            _ => price,
        };

        // ---- Aircraft page ----

        public static readonly string[] RoleFilterLabels =
            { "All", "Fighter", "Attack", "Bomber", "Rotor", "Support", "Owned", "Starred" };

        public static readonly string[] StatNames =
            { "Top speed", "Agility", "Payload", "Stealth" };

        public static string StarTip = "Star this aircraft. A right click on its card does the same.";
        public static string Go = "Go";
        public static string SearchPlaceholder = "Search aircraft...";
        public static string AircraftCardTip = "Click to select. Double-click an available aircraft to open Weapons. Right-click to star.";
        public static string AtThisAirfield = "At this airfield";
        public static string NotAtThisAirfield = "Not at this airfield";
        public static string NoAircraftMatch = "No aircraft matches the search and the role.";
        public static string ShowAllAircraft = "Show all aircraft";
        public static string NoneOfAirfieldsHasIt = "None of your airfields has it";
        public static string AccessOnLoan = "On loan to you";
        public static string AccessBuy = "You can buy it";
        public static string AccessRequest = "You can requisition it";

        public static string GoToAirfieldText = "Go to {0}";
        public static string GoToAirfield(string name) => F(GoToAirfieldText, name);
        public static string CompareVersusText = "vs {0}";
        public static string CompareVersus(string code) => F(CompareVersusText, code);
        public static string AccessOwnedText = "You own {0}";
        public static string AccessOwned(int count) => F(AccessOwnedText, count);
        public static string AccessNeedsRankText = "Needs more money or rank {0}";
        public static string AccessNeedsRank(int rank) => F(AccessNeedsRankText, rank);
        public static string AccessWithSupplyText = "{0}  ·  {1} in stock";
        public static string AccessWithSupply(string line, int supply) => F(AccessWithSupplyText, line, supply);

        public static string AircraftFactsText = "Rank {0}   {1}";
        public static string AircraftFactsText2 = "{0}   Rank {1}   {2}";
        public static string AircraftFacts(string roles, int rank, string price) =>
            string.IsNullOrEmpty(roles) ? F(AircraftFactsText, rank, price) : F(AircraftFactsText2, roles, rank, price);

        public static string RoleLabelText = "Fighter";
        public static string RoleLabelText2 = "Attack";
        public static string RoleLabelText3 = "Bomber";
        public static string RoleLabelText4 = "Rotor";
        public static string RoleLabelText5 = "Support";
        // Bitmask matches HangarRole: 1=Fighter, 2=Attack, 4=Bomber, 8=Rotor, 16=Support.
        public static string RoleLabel(int roleMask)
        {
            string text = "";
            AppendRole(ref text, (roleMask & 1) != 0, RoleLabelText);
            AppendRole(ref text, (roleMask & 2) != 0, RoleLabelText2);
            AppendRole(ref text, (roleMask & 4) != 0, RoleLabelText3);
            AppendRole(ref text, (roleMask & 8) != 0, RoleLabelText4);
            AppendRole(ref text, (roleMask & 16) != 0, RoleLabelText5);
            return text;
        }

        private static void AppendRole(ref string text, bool present, string label)
        {
            if (present) text += text.Length == 0 ? label : " / " + label;
        }

        public static string SortLabel1 = "Lowest rank first";
        public static string SortLabel2 = "Fastest first";
        public static string SortLabel3 = "Largest payload first";
        public static string SortLabel4 = "Hardest to see first";
        public static string SortLabelOther = "Cheapest first";
        // Ordinal matches HangarAircraftPage.Sort: 0=Price, 1=Rank, 2=Speed, 3=Payload, 4=Stealth.
        public static string SortLabel(int sortOrdinal) => sortOrdinal switch
        {
            1 => SortLabel1,
            2 => SortLabel2,
            3 => SortLabel3,
            4 => SortLabel4,
            _ => SortLabelOther,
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

        public static string EmptyStation = "Empty station";
        public static string NothingOnStation = "Nothing on this station";
        public static string SearchStoresPlaceholder = "Search stores...";
        public static string StoreFilterAll = "All";
        public static readonly string[] StoreFilterShortLabels =
            { "A2A", "A2G", "Bomb", "Nuke", "Gun", "Pod", "Cargo" };
        public static string PrevStationTip = "Previous station";
        public static string NextStationTip = "Next station";
        public static string StationPagerTip = "Switch weapon station";
        public static string FitMatchingStations = "Fit matching";
        public static string FitMatchingTip = "Fit this store on all other compatible stations";
        public static string FittedAcrossStationsText = "store";
        public static string FittedAcrossStationsText2 = "Fitted {0} on {1} {1:station|stations}";
        public static string FittedAcrossStations(string storeName, int count) =>
            F(FittedAcrossStationsText2, string.IsNullOrEmpty(storeName) ? FittedAcrossStationsText : storeName, count);
        public static string StationPagerText(int index, int total) =>
            index.ToString("00", Invariant) + "/" + total.ToString("00", Invariant);
        public static string Configuration = "Configuration";
        public static string GrozaKitTip = "Weapons of the fighters it carries";
        public static string Sides = "Sides";
        public static string ArmSidesSeparately = "Arm each side alone";
        public static string SameOnBothSides = "Same on both sides";
        public static string LoadCargo = "Load cargo";
        public static string NotAvailableHere = "Not available here";
        public static string StoreUnavailableMission = "Not allowed in this mission";
        public static string StoreUnavailableLandOnly = "Only from an airfield on land";
        public static string StoreUnavailableNuclearUnreleased = "Nuclear weapons are not released yet";
        public static string StoreUnavailableStrategicUnreleased = "Strategic weapons are not released yet";
        public static string StoreUnavailableWarheads = "Not enough warheads at this airfield";
        public static string StationBlockedByOther = "Blocked by the store on another station";

        public static string StoreCategoryLabel(int storeOrdinal) =>
            storeOrdinal >= 0 && storeOrdinal < StoreCategoryLabels.Length ? StoreCategoryLabels[storeOrdinal] : StoreCategoryLabels[5];

        public static string RoundsCountText = "{0} rounds";
        public static string RoundsCount(string countText) => F(RoundsCountText, countText);
        public static string CountAndWeight(string countText, string weightText) => countText + ", " + weightText;
        public static string CargoRoomShortText = "Room for {0}";
        public static string CargoRoomShort(string weightText) => F(CargoRoomShortText, weightText);
        public static string CargoRoomDescriptionText = "Room for {0} of vehicles and supplies. Load cargo lists what fits.";
        public static string CargoRoomDescription(string weightText) =>
            F(CargoRoomDescriptionText, weightText);
        public static string StoreUnavailableRankText = "Needs rank {0}";
        public static string StoreUnavailableRank(int rank) => F(StoreUnavailableRankText, rank);

        // ---- Store summaries ----

        public static string FormatPurposeText = "Nuclear strike";
        public static string FormatPurposeText2 = "Troops";
        public static string FormatPurposeText3 = "Cargo";
        public static string FormatPurposeText4 = "Jamming";
        public static string FormatPurposeText5 = "Multirole";
        public static string FormatPurposeText6 = "Air to air";
        public static string FormatPurposeText7 = "Strike";
        public static string FormatPurposeText8 = "Bombing";
        public static string FormatPurposeText9 = "Guns only";
        public static string FormatPurposeText10 = "Clean";
        public static string FormatPurpose(bool nuclear, bool troops, bool cargo, bool jammer, int air, int ground, int bombs, int guns) =>
            nuclear ? FormatPurposeText : troops ? FormatPurposeText2 : cargo ? FormatPurposeText3 : jammer ? FormatPurposeText4 : air > 0 && ground + bombs > 0 ? FormatPurposeText5 : air > 0 ? FormatPurposeText6 : ground > 0 ? FormatPurposeText7 : bombs > 0 ? FormatPurposeText8 : guns > 0 ? FormatPurposeText9 : FormatPurposeText10;

        public static string FormatStoresTextText = "nuclear";
        public static string FormatStoresTextText2 = "{0} AAM";
        public static string FormatStoresTextText3 = "{0} AGM";
        public static string FormatStoresTextText4 = "{0} {0:bomb|bombs}";
        public static string FormatStoresTextText5 = "gun";
        public static string FormatStoresTextText6 = "jammer";
        public static string FormatStoresTextText7 = "cargo";
        public static string FormatStoresTextText8 = "troops";
        public static string FormatStoresTextText9 = "no stores";
        public static string FormatStoresText(bool nuclear, int air, int ground, int bombs, int guns, bool jammer, bool cargo, bool troops)
        {
            string text = "";
            AddStoreItem(ref text, nuclear, FormatStoresTextText);
            AddStoreItem(ref text, air > 0, F(FormatStoresTextText2, air));
            AddStoreItem(ref text, ground > 0, F(FormatStoresTextText3, ground));
            AddStoreItem(ref text, bombs > 0, F(FormatStoresTextText4, bombs));
            AddStoreItem(ref text, guns > 0, FormatStoresTextText5);
            AddStoreItem(ref text, jammer, FormatStoresTextText6);
            AddStoreItem(ref text, cargo, FormatStoresTextText7);
            AddStoreItem(ref text, troops, FormatStoresTextText8);
            return text.Length == 0 ? FormatStoresTextText9 : text;
        }

        private static void AddStoreItem(ref string text, bool carried, string item)
        {
            if (carried) text += text.Length == 0 ? item : ", " + item;
        }

        // ---- Livery page ----

        public static readonly string[] LiveryViewLabels =
            { "3/4 view", "Side", "Top", "Front" };

        public static string Liveries = "Liveries";
        public static string LiveryNoPicture = "No picture";
        public static string LiveryPainting = "Painting...";
        public static string LiveryEmpty = "No liveries available for this aircraft.";
        public static string LiveryActiveBadge = "Active";
        // Technical suffixes stripped from livery display names.
        public static string LiverySuffixWorkshop = " (workshop)";
        public static string LiverySuffixAppData = " (app data)";

        // ---- Setups page ----

        public static string KeepCurrentSetup = "Keep the current setup";
        public static string Save = "Save";
        public static string SavedForAircraft = "Saved for this aircraft";
        public static string SetupsEmpty = "Nothing saved yet. A setup holds the stores, the fuel, the livery and the tuning.";
        public static string ReadyMade = "Ready-made";
        public static string ReadyMadeCaption = "keeps your livery and tuning";
        public static string AllSlotsTaken = "All places are taken. Replace or delete one below.";
        public static string ReplaceSetupTip = "Replace it with the current setup";
        public static string ConfirmReplaceTip = "Click again to replace it";
        public static string DeleteSetupTip = "Delete it";
        public static string ConfirmDeleteTip = "Click again to delete it";
        public static string ConfirmReplaceDetail = "Click save again to replace with current setup";
        public static string ConfirmDeleteDetail = "Click trash again to delete this setup";
        public static string FactoryDefault = "Factory default";
        public static string SetupCurrentBadge = "Active";

        public static string NumberedSetupName(string purpose, int number) => purpose + " " + number.ToString(Invariant);
        public static string SlotCountOfText = "{0} of {1}";
        public static string SlotCountOf(int count, int limit) => F(SlotCountOfText, count, limit);

        public static string SetupSummaryText = "{0}, {1} fuel, {2} pts tuning";
        public static string SetupSummaryText2 = "{0}, {1} fuel";
        public static string SetupSummary(string stores, string fuelPercent, int tuningPoints) =>
            tuningPoints > 0 ? F(SetupSummaryText, stores, fuelPercent, tuningPoints) : F(SetupSummaryText2, stores, fuelPercent);

        // ---- Airfield page ----

        public static string YourAirfields = "Your airfields";
        public static string NoFriendlyAirfields = "No friendly airfields available right now.";
        public static string EnemyAirfield = "Enemy airfield";
        public static string NeutralAirfield = "Neutral airfield";
        public static string AirfieldHereBadge = "Here";

        public static string AirfieldAvailableText = "{0} available";
        public static string AirfieldAvailable(string code) => F(AirfieldAvailableText, code);
        public static string AirfieldMissingTypeText = "No {0} here";
        public static string AirfieldMissingType(string code) => F(AirfieldMissingTypeText, code);

        public static string AirfieldWhyUnavailable2 = "No aircraft here";
        public static string AirfieldWhyUnavailable3 = "No hangars left";
        public static string AirfieldWhyUnavailable4 = "Out of action";
        public static string AirfieldWhyUnavailable5 = "Enemy airfield";
        public static string AirfieldWhyUnavailable6 = "Neutral airfield";
        // Ordinal matches AirfieldUse: 2=NoAircraft, 3=NoHangars, 4=OutOfAction, 5=Enemy, 6=Neutral.
        public static string AirfieldWhyUnavailable(int useOrdinal, string fallback) => useOrdinal switch
        {
            2 => AirfieldWhyUnavailable2,
            3 => AirfieldWhyUnavailable3,
            4 => AirfieldWhyUnavailable4,
            5 => AirfieldWhyUnavailable5,
            6 => AirfieldWhyUnavailable6,
            _ => string.IsNullOrEmpty(fallback) ? "" : char.ToUpperInvariant(fallback[0]) + fallback.Substring(1),
        };

        public static string AirfieldFactsText = "You are here";
        public static string AirfieldFactsText2 = "{0} away";
        public static string AirfieldFactsText3 = "at sea";
        public static string AirfieldFactsText4 = "{0} runway";
        public static string AirfieldFactsText5 = "pads only";
        public static string AirfieldFactsText6 = "{0} {0:type|types}";
        public static string AirfieldFactsText7 = "{0}, {1} {1:warhead|warheads}";
        public static string AirfieldFacts(bool here, string distance, bool atSea, string runwayLength, int typeCount, int warheads)
        {
            string where = here ? AirfieldFactsText : F(AirfieldFactsText2, distance);
            string strip = atSea ? AirfieldFactsText3 : !string.IsNullOrEmpty(runwayLength) ? F(AirfieldFactsText4, runwayLength) : AirfieldFactsText5;
            string types = F(AirfieldFactsText6, typeCount);
            string text = where + ", " + strip + ", " + types;
            if (warheads <= 0) return text;
            return F(AirfieldFactsText7, text, warheads);
        }

        // ---- Tuning page ----

        public static string Stock = "Stock";
        public static string TuningGroupEngine = "Engine";
        public static string TuningGroupFlightControl = "Flight control";
        public static string TuningGroupAirframe = "Airframe";
        public static string TuningWithParts = "With these parts";
        public static string NoEffectOnAircraft = "No effect on this aircraft";
        public static string TuningOffTitle = "Tuning is off";
        public static string TuningOffBody = "The host has turned tuning off for this session. Your parts are kept for the next one.";
        public static string TuningIdleTitle = "Tuning parts";
        public static string TuningIdleBody = "Every part costs points and works on this aircraft type only. Point at one to see what it does.";

        public static string PointsUsedText = "{0} of {1} points used";
        public static string PointsUsed(int used, int budget) =>
            F(PointsUsedText, used, budget);
        public static string PointsNeedMoreText = "Needs {0} more";
        public static string PointsNeedMore(int extra) => F(PointsNeedMoreText, extra);
        public static string PointsWithChangeText = "{0} with this change";
        public static string PointsWithChange(int after) => F(PointsWithChangeText, after);
        public static string PointsFreeText = "{0} free";
        public static string PointsFree(int free) => F(PointsFreeText, free);
        public static string PointCostText = "{0} {0:point|points}";
        public static string PointCost(int cost) => F(PointCostText, cost);
        public static string FittedWithCostText = "Fitted, {0}";
        public static string FittedWithCost(string points) => F(FittedWithCostText, points);

        public static string AoaPartDescriptionText = "Safe up to {0}° instead of {1}°. Hold {2} in flight to go past that, up to {3}°.";
        public static string AoaPartDescription(float carefreeDeg, float stockDeg, string overrideKey, float ceilingDeg) =>
            F(AoaPartDescriptionText, carefreeDeg.ToString("0", Invariant), stockDeg.ToString("0", Invariant), overrideKey, ceilingDeg.ToString("0", Invariant));

        public static string TuningChannelName0 = "Thrust";
        public static string TuningChannelName1 = "Reheat";
        public static string TuningChannelName2 = "Fuel burn";
        public static string TuningChannelName3 = "G limit";
        public static string TuningChannelName4 = "Roll rate";
        public static string TuningChannelName6 = "Max AoA";
        public static string TuningChannelName7 = "Spool-up";
        public static string TuningChannelName8 = "G tolerance";
        public static string TuningChannelName9 = "Radar return";
        public static string TuningChannelName10 = "Capacitor";
        public static string TuningChannelNameOther = "Fuel";
        // Ordinal matches TuningChannel: 0=Thrust, 1=Reheat, 2=FuelBurn, 3=GLimit, 4=RollRate,
        // 5=FuelCapacity, 6=AoaLimiter, 7=SpoolRate, 8=GTolerance, 9=Rcs, 10=PowerCap.
        public static string TuningChannelName(int channelOrdinal) => channelOrdinal switch
        {
            0 => TuningChannelName0,
            1 => TuningChannelName1,
            2 => TuningChannelName2,
            3 => TuningChannelName3,
            4 => TuningChannelName4,
            6 => TuningChannelName6,
            7 => TuningChannelName7,
            8 => TuningChannelName8,
            9 => TuningChannelName9,
            10 => TuningChannelName10,
            _ => TuningChannelNameOther,
        };

        public static string TuningKitName0 = "Dogfight";
        public static string TuningKitName1 = "Speed";
        public static string TuningKitName2 = "Range";
        public static string TuningKitName3 = "Stealth";
        public static string TuningKitName(int kitIndex, string fallback) => kitIndex switch
        {
            0 => TuningKitName0,
            1 => TuningKitName1,
            2 => TuningKitName2,
            3 => TuningKitName3,
            _ => fallback,
        };

        public static string TuningPartNameHpt = "High-pressure turbine";
        public static string TuningPartNameRhi = "Reheat injectors";
        public static string TuningPartNameLfs = "Lean fuel schedule";
        public static string TuningPartNameGlm = "Relaxed G-limiter";
        public static string TuningPartNameRru = "Roll-rate unlock";
        public static string TuningPartNameCfc = "Conformal fuel cells";
        public static string TuningPartNameAoa = "AoA limiter & paddle";
        public static string TuningPartNameSpg = "Quick-spool FADEC";
        public static string TuningPartNameCgs = "Anti-G pressure suit";
        public static string TuningPartNameRam = "RAM surface coating";
        public static string TuningPartNameCap = "High-density capacitor";
        public static string TuningPartName(string id, string fallback) => id switch
        {
            "HPT" => TuningPartNameHpt,
            "RHI" => TuningPartNameRhi,
            "LFS" => TuningPartNameLfs,
            "GLM" => TuningPartNameGlm,
            "RRU" => TuningPartNameRru,
            "CFC" => TuningPartNameCfc,
            "AOA" => TuningPartNameAoa,
            "SPG" => TuningPartNameSpg,
            "CGS" => TuningPartNameCgs,
            "RAM" => TuningPartNameRam,
            "CAP" => TuningPartNameCap,
            _ => fallback,
        };

        public static string TuningPartDescriptionHpt = "Single-crystal turbine blades raise core pressure ratio for +8% dry thrust at +12% fuel burn.";
        public static string TuningPartDescriptionRhi = "High-flow spraybars boost afterburner thrust +15% at +5% fuel burn.";
        public static string TuningPartDescriptionLfs = "FADEC cruise trim cuts fuel consumption 15% for longer endurance at -3% thrust.";
        public static string TuningPartDescriptionGlm = "Recalibrates FBW load-factor stops +15% for tighter high-speed turns; watch pilot G-LOC.";
        public static string TuningPartDescriptionRru = "Opens aileron and flaperon rate demand +20% for snappier defensive breaks and reversals.";
        public static string TuningPartDescriptionCfc = "Low-drag saddle tanks expand internal fuel capacity +20% without using weapon stations.";
        public static string TuningPartDescriptionAoa = "Raises carefree alpha ceiling +24% and unlocks FCS Paddle Override for post-stall maneuvering.";
        public static string TuningPartDescriptionSpg = "Aggressive compressor scheduling speeds throttle spool +35% for go-arounds and dogfights.";
        public static string TuningPartDescriptionCgs = "Full-coverage pneumatic G-suit raises sustained G-LOC floor +20% and speeds stamina recovery.";
        public static string TuningPartDescriptionRam = "Ferrite-composite skin treatment cuts base airframe RCS 30% with added weight and fuel burn.";
        public static string TuningPartDescriptionCap = "Solid-state power bus expands EW/radar capacitance and alternator recharge rate +35%.";
        public static string TuningPartDescription(string id, string fallback) => id switch
        {
            "HPT" => TuningPartDescriptionHpt,
            "RHI" => TuningPartDescriptionRhi,
            "LFS" => TuningPartDescriptionLfs,
            "GLM" => TuningPartDescriptionGlm,
            "RRU" => TuningPartDescriptionRru,
            "CFC" => TuningPartDescriptionCfc,
            "AOA" => TuningPartDescriptionAoa,
            "SPG" => TuningPartDescriptionSpg,
            "CGS" => TuningPartDescriptionCgs,
            "RAM" => TuningPartDescriptionRam,
            "CAP" => TuningPartDescriptionCap,
            _ => fallback,
        };

        // ---- CH-56 Modular Pod Strip ----

        public static string Ch56StripHeader = "Spine bay · modular pod";

        public static string Ch56StripActiveText = "Active · {0}";
        public static string Ch56StripActive(string label) => F(Ch56StripActiveText, label);

        public static string Ch56PodButtonLabel0 = "0 · bare";
        public static string Ch56PodButtonLabel1 = "1 · cargo";
        public static string Ch56PodButtonLabel2 = "2 · assault";
        public static string Ch56PodButtonLabel3 = "3 · FARP";
        public static string Ch56PodButtonLabel4 = "4 · gunship";
        public static string Ch56PodButtonLabel5 = "5 · EW hive";
        // Ordinal matches Ch56PodKind: 0=Bare, 1=Cargo, 2=Assault, 3=Farp, 4=Gunship, 5=EwDrone.
        public static string Ch56PodButtonLabel(int podKind, string fallback) => podKind switch
        {
            0 => Ch56PodButtonLabel0,
            1 => Ch56PodButtonLabel1,
            2 => Ch56PodButtonLabel2,
            3 => Ch56PodButtonLabel3,
            4 => Ch56PodButtonLabel4,
            5 => Ch56PodButtonLabel5,
            _ => fallback,
        };

        public static string Ch56PodShortLabel0 = "Bare";
        public static string Ch56PodShortLabel1 = "Cargo";
        public static string Ch56PodShortLabel2 = "Assault";
        public static string Ch56PodShortLabel3 = "FARP";
        public static string Ch56PodShortLabel4 = "Gunship";
        public static string Ch56PodShortLabel5 = "EW Hive";
        public static string Ch56PodShortLabel(int podKind, string fallback) => podKind switch
        {
            0 => Ch56PodShortLabel0,
            1 => Ch56PodShortLabel1,
            2 => Ch56PodShortLabel2,
            3 => Ch56PodShortLabel3,
            4 => Ch56PodShortLabel4,
            5 => Ch56PodShortLabel5,
            _ => fallback,
        };

        public static string Ch56PodSubtitle0 = "Bare · 11.5t Sling + 2 Stubs";
        public static string Ch56PodSubtitle1 = "Cargo · UnitCargo Hold";
        public static string Ch56PodSubtitle2 = "Assault · 24 Troops + 2 Stubs";
        public static string Ch56PodSubtitle3 = "FARP · 5t Fuel/Rearm/Repair";
        public static string Ch56PodSubtitle4 = "Gunship · 30mm + 4 Heavy Stubs";
        public static string Ch56PodSubtitle5 = "EW Hive · 360° AESA + 12 UAV + 4 Stubs";
        public static string Ch56PodSubtitle(int podKind, string fallback) => podKind switch
        {
            0 => Ch56PodSubtitle0,
            1 => Ch56PodSubtitle1,
            2 => Ch56PodSubtitle2,
            3 => Ch56PodSubtitle3,
            4 => Ch56PodSubtitle4,
            5 => Ch56PodSubtitle5,
            _ => fallback,
        };
    }
}
