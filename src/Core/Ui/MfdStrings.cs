namespace BoscaliSummer.Core.Ui;

// English MFD copy. Keep navigation routes, settings keys and external data at their call sites.
// Format methods keep values typed and allow a translation to reorder the fields.
internal static class MfdStrings
{
    // Tab routes also serve as deep links for the cockpit menu and external callers.
    internal static string TabCaption(string id) => id switch
    {
        "BEHAVIOUR" => "BEHAVIOUR",
        "Board" => "Board",
        "Brief" => "Brief",
        "Broadcast" => "Broadcast",
        "CHAIN OF COMMAND" => "CHAIN OF COMMAND",
        "COMMAND" => "COMMAND",
        "CYBER" => "CYBER",
        "Calls" => "Calls",
        "Cheats" => "Cheats",
        "Drones" => "Drones",
        "Economy" => "Economy",
        "FIRES" => "FIRES",
        "FOB" => "FOB",
        "FORMATION" => "FORMATION",
        "Filter" => "Filter",
        "Gamemode" => "Gamemode",
        "HUD" => "HUD",
        "INTEL" => "INTEL",
        "Jobs" => "Jobs",
        "Layers" => "Layers",
        "Log" => "Log",
        "Map" => "Map",
        "Military" => "Military",
        "Music" => "Music",
        "Net" => "Net",
        "ORDERS" => "ORDERS",
        "PILOT" => "PILOT",
        "Panels" => "Panels",
        "Perf" => "Perf",
        "Politics" => "Politics",
        "Powers" => "Powers",
        "ROUTE" => "ROUTE",
        "SKILLS" => "AUTHORIZATIONS",
        "SOF" => "SOF",
        "SPACE" => "SPACE",
        "STORES" => "STORES",
        "STUDIO" => "STUDIO",
        "SUPPLY" => "SUPPLY",
        "Saves" => "Saves",
        "Spawn" => "Spawn",
        "Spooktober" => "Spooktober",
        "TUNING" => "TUNING",
        "Targets" => "Targets",
        "Tasks" => "Tasks",
        "Tools" => "Tools",
        "Visuals" => "Visuals",
        "War effort" => "War effort",
        _ => id,
    };

    // Registry sections are stable keys shared with feature settings and saved configuration.
    internal static string SectionCaption(string id) => id switch
    {
        "ATMOSPHERE" => "Atmosphere",
        "BASE GAME" => "Base game",
        "CAMERAS" => "Cameras",
        "CLOUDS" => "Clouds",
        "COCKPIT MENU" => "Cockpit menu",
        "COLOUR GRADE" => "Colour grade",
        "COMBAT" => "Combat",
        "COMMS" => "Comms",
        "CONTACTS & MOUSE" => "Contacts & mouse",
        "CONTROLLER" => "Controller",
        "DAMAGE" => "Damage",
        "DYNAMIC OPERATIONS" => "Dynamic operations",
        "EFFECTS" => "Effects",
        "FAR UNITS" => "Far units",
        "FIRE AND DESTRUCTION" => "Fire and destruction",
        "FLIGHT AIDS" => "Flight aids",
        "FRAME BUDGET" => "Frame budget",
        "HIGH COMMAND" => "High command",
        "HX42" => "HX-42",
        "IMMERSION" => "Immersion",
        "MAP" => "Map",
        "MAP CONSOLE" => "Map console",
        "MAP DISPLAY" => "Map display",
        "MAP GRID" => "Map grid",
        "MISSIONS" => "Missions",
        "NATION" => "Nation",
        "NIGHT" => "Night",
        "OTHER MODS" => "Other mods",
        "PROGRESSION" => "Progression",
        "QUICK MAP" => "Quick map",
        "RAIN" => "Rain",
        "RENDERING" => "Rendering",
        "SCREENS" => "Screens",
        "SEA" => "Sea",
        "SKY" => "Sky",
        "SQUAD AND ACES" => "Squad and aces",
        "SQUADRON" => "Squadron",
        "SUPPORT CALL-INS" => "Support call-ins",
        "TERRAIN" => "Terrain",
        "THEATER OPS" => "Theater ops",
        "TRENCHES" => "Trenches",
        "URBAN COMBAT" => "Urban combat",
        "WEATHER" => "Weather",
        "WORLD" => "World",
        "WORLD EVENTS" => "World events",
        "WORLD FX" => "World FX",
        _ => id,
    };

    internal static class Comms
    {
        public const string PositionCalls = "Position reports";
        public static string CallLabel(string code) => code switch
        {
            "ON MY WAY" => "On my way", "NEED SUPPORT" => "Need support", "ENGAGING" => "Engaging",
            "SPIKE" => "Spike", "WINCHESTER" => "Winchester", "BINGO FUEL" => "Bingo fuel",
            "RTB" => "RTB", "SPLASH ONE" => "Splash one", "COPY" => "Copy", "NEGATIVE" => "Negative",
            "THANKS" => "Thanks", "GG" => "GG", _ => code
        };
        public const string FlightStatus = "Flight status";
        public const string Replies = "Replies";
        public const string Undo = "Undo";
        public const string EndDrawing = "Tool off";
        public const string All = "ALL";
        public const string AllDisabledTip = "The host has disabled the All channel.";
        public const string AllMarkTip = "Place the next map mark or ping for everyone (resets to TEAM after one mark).";
        public const string AllPrefix = "[ALL] ";
        public const string ArmedArrow = "Armed · Arrow";
        public const string ArmedBox = "Armed · Box";
        public const string ArmedCircle = "Armed · Circle";
        public const string ArmedEraser = "Armed · Eraser";
        public const string ArmedLine = "Armed · Line";
        public const string ArmedPen = "Armed · Pen";
        public const string ArmedPing = "Armed · Ping";
        public const string ArmedRuler = "Armed · Ruler";
        public const string ArmedText = "Armed · Text";
        public const string Arrow = "Arrow";
        public const string ArrowTip = "Right-drag from the tail to the arrowhead.";
        public const string BoardTabTip = "Place map pings, drawings, labels and measurements.";
        public const string Box = "Box";
        public const string BoxTip = "Right-drag from corner to corner.";
        public const string Channel = "CHANNEL";
        public const string Circle = "Circle";
        public const string CircleTip = "Right-drag from the center to the edge.";
        public const string ClearAll = "Clear all";
        public const string ClearAllTip = "Clear every player's marks. Only the host can do this.";
        public const string ClearMine = "Clear mine";
        public const string ClearMineTip = "Clear only the marks you placed.";
        public const string DefaultPilot = "PILOT";
        public const string DrawingDisabledByHost = "Drawing disabled by host";
        public const string EndDrawingTip = "Stop drawing and clear your measurement.";
        public const string Erase = "Erase";
        public const string EraserTip = "Right-click a mark to erase it. Only the host can erase other players' marks.";
        public const string HostNotAnsweringNeedsBoscaliSummer = "HOST NOT ANSWERING · NEEDS BOSCALI SUMMER";
        public const string HostSilent = "HOST SILENT";
        public const string HostSilentSub = "Local map marks only · remote stations unavailable";
        public const string HostSilentTitle = "Host silent. Boscali Summer is required on the host.";
        public const string InkEmpty = "Ink · —";
        public const string LAlt = "L-ALT";
        public const string LCtrl = "L-CTRL";
        public const string LShift = "L-SHIFT";
        public const string LabelFarpHereCapEast = "Label…";
        public const string Line = "Line";
        public const string LineEmpty = "Line · —";
        public const string LineTip = "Right-drag from the start to the end of the line.";
        public const string LinkUp = "LINK UP";
        public const string LinkUpHosting = "LINK UP · HOSTING";
        public const string LocalStationOffline = "Local station offline";
        public const string LocalStationOnline = "Local station online";
        public const string Map = "MAP";
        public const string MapFree = "map free";
        public const string MarkChannel = "MARK CHANNEL (1×)";
        public const string MarksFadeHint = "Marks fade on their own; the host sets how long they last.";
        public const string MeasureTip = "Right-drag to measure distance and bearing.";
        public const string MiddleMouse = "MIDDLE MOUSE";
        public const string Mouse4 = "MOUSE 4";
        public const string Mouse5 = "MOUSE 5";
        public const string Mute = "MUTE";
        public const string Muted = "Muted";
        public const string NetTabTip = "Send team brevity calls, read traffic feed and mute stations.";
        public const string NoCallsYet = "No calls yet";
        public const string NoLink = "NO LINK";
        public const string NoTacticalTrafficHeardOnThisNet = "No net traffic yet.";
        public const string Pen = "Pen";
        public const string PenTip = "Hold the right mouse button and drag to draw.";
        public const string Ping = "Ping";
        public const string PingMarker = "Ping marker";
        public const string PingTileTip = "Select this marker, then right-click the map to place it.";
        public const string Place = "Place";
        public const string PlaceTip = "Use your text as a label. Right-click the map to place it.";
        public const string RShift = "R-SHIFT";
        public const string Ruler = "Ruler";
        public const string SharesPositionSuffix = " Shares your position.";
        public const string SketchAndLabel = "Sketch & label";
        public const string StationsHeard = "Stations heard";
        public const string TagCall = "CALL";
        public const string TagPing = "PING";
        public const string TagSys = "SYS";
        public const string Team = "TEAM";
        public const string TeamAll = "team & all";
        public const string TeamMarkTip = "Place the next map mark or ping for your team only.";
        public const string Text = "Text";
        public const string Title = "Comms";
        public const string TrafficFeed = "Traffic feed";
        public const string UndoTip = "Undo your last map mark.";
        public const string Unmute = "UNMUTE";
        public const string WaitingForNetworkLink = "Waiting for network link";
        public const string You = "YOU";
        public static string ArmedPingFormat(string code) => "Armed · Ping · " + code;
        public static string Entries(string value) => value + " entries";
        public static string HoldToDrawPrefix(string key) => "Hold " + key + " and drag on the map to draw at any time. ";
        public static string InkFormat(string name) => "Ink · " + name;
        public static string LineFormat(string name) => "Line · " + name;
        public static string MinutesAgo(int minutes) => minutes + " min ago";
        public static string SecondsAgo(int seconds) => seconds + " s ago";
        public static string StationCount(string count, bool single) => single ? count + " station" : count + " stations";
        public static string StationsWithMuted(string stations, string muted) => stations + " · " + muted + " muted";
    }

    internal static class Console
    {
        public const string More = "MORE…";
        public const string Next = "NEXT";
        public const string None = "NONE";
        public const string Prev = "PREV";
        public const string Value0Of0 = "0 OF 0";
        public static string PageOf(int value1, int pages) => "PAGE " + value1 + " OF " + pages;
    }

    internal static class Display
    {
        public const string A2a = "A2A";
        public const string A2g = "A2G";
        public const string Air = "Air";
        public const string AirDef = "Air def";
        public const string All = "All";
        public const string Armor = "Armor";
        public const string Bases = "Bases";
        public const string Clear = "Clear";
        public const string Ew = "EW";
        public const string Friendly = "Friendly";
        public const string Full = "FULL";
        public const string Gates = "Gates";
        public const string Ground = "Ground";
        public const string GroundTypes = "Ground types";
        public const string Gun = "GUN";
        public const string Hostile = "Hostile";
        public const string HudMode = "HUD mode";
        public const string Icon = "ICON";
        public const string Log = "LOG";
        public const string Military = "Military";
        public const string Missiles = "Missiles";
        public const string Nav = "NAV";
        public const string Off = "OFF";
        public const string Strike = "Strike";
        public const string StructureTypes = "Structure types";
    }

    internal static class Drones
    {
        public const string Unarmed = "Unarmed";
        public const string NoAutoTarget = "auto, none on the nose";
        public static string RemoteArmament(string weapon, string target) => weapon + "  ·  Target " + target;
        public const string Airborne = "Airborne";
        public const string Auto = "AUTO";
        public const string Bays = "Bays";
        public const string ChaseView = "Chase view";
        public const string DroneBaysReady0Airborne = "Drone bays ready · 0 airborne";
        public const string Fitted = "Fitted";
        public const string HudFeed = "HUD feed";
        public const string Idle = "IDLE";
        public const string LaunchDronesFromYourWingBaysOr = "Launch drones from your wing bays or pick a shared teammate track when airborne.";
        public const string Link = "Link";
        public const string Locate = "Locate";
        public const string Locked = "LOCKED";
        public const string Next = "Next ›";
        public const string NextTarget = "Next target";
        public const string NoDroneBaysFittedOnCurrentAirframe = "No drone bays on this aircraft";
        public const string NoSelection = "no selection";
        public const string NoSignal = "No signal";
        public const string None = "None";
        public const string PickAnAirborneOrSharedDroneAbove = "Pick an airborne or shared drone above to view its sensor feed and controls.";
        public const string Pilot = "PILOT";
        public const string Prev = "‹ Prev";
        public const string Private = "Private";
        public const string Ready = "Ready";
        public const string ReadyUpper = "READY";
        public const string RemoteFlight = "Remote flight";
        public const string ReturnToAircraft = "Return to aircraft";
        public const string SelectADroneTrack = "Select a drone track";
        public const string Sensor = "Sensor";
        public const string ShareWithTeam = "Share with team";
        public const string Shared = "Shared";
        public const string SharedByTeammate = "Shared by teammate";
        public const string SwitchWeapon = "Switch weapon";
        public const string TakeControl = "Take control";
        public const string Team = "Team";
        public const string TeamSharedAirborneDronesStillAppearHere = "Drones shared by your team will appear here.";
        public const string Title = "Drones";
        public const string ViewTv = "View · TV";
        public const string Zoom1 = "Zoom · 1×";
        public static string CannotTakeControl(string blocked) => "Cannot take control: " + blocked;
        public static string Altitude(string meters) => meters + " m";
        public static string RangeAndAltitude(string km, string meters) => km + " km · " + meters + " m";
        public static string TelemetryState(string telemetry, string state) => telemetry + " · " + state;
        public static string View(string lookWord) => "View · " + lookWord;
        public static string Zoom(string zoomWord) => "Zoom · " + zoomWord;
    }

    internal static class Encyclopedia
    {
        public const string ClearFilter = "CLEAR FILTER";
        public const string EmptyFilter = "No entries match your search.";
        public const string EmptyRecords = "No matching records.";
        public const string EventsDisabledTip = "Theater events are disabled in Settings.";
        public const string FieldNotes = "FIELD NOTES";
        public const string FileBadge = "FILE";
        public const string FilterPlaceholder = "Filter name, code, role...";
        public const string FooterDoc = "";
        public const string FooterUnit = "Drag 3D recognition plate to orbit.";
        public const string FullView = "FULL VIEW";
        public const string FullViewTip = "Open the full-screen Field Encyclopedia with a wide 3D turntable.";
        public const string Index = "INDEX";
        public const string LiveNow = "LIVE NOW";
        public const string LoggedThisMission = "LOGGED THIS MISSION";
        public const string OpenDossier = "OPEN FULL DOSSIER";
        public const string OpenTurntable = "OPEN 3D TURNTABLE & SPECS";
        public const string SearchPlaceholder = "Search airframe, unit, weapon, event...";
        public const string Title = "Encyclopedia";
        public const string WindowTitle = "FIELD ENCYCLOPEDIA · RECOGNITION & ARCHIVE";
        public const string ZeroEntries = "0 ENTRIES";
        public static string BrowseShelfTip(string shelfName) => "Browse " + shelfName + ".";
        public static string CatalogMeta(string id, int pct) => "CATALOG ID: " + id + " · CURRENT EFFECT STRENGTH: " + pct + "%";
        public static string DimensionsCompact(string l, string w, string h) => "DIM  L " + l + " m · W " + w + " m · H " + h + " m";
        public static string DimensionsFull(string l, string w, string h) => "PHYSICAL DIMENSIONS   LENGTH " + l + " M   ·   WIDTH/SPAN " + w + " M   ·   HEIGHT " + h + " M";
        public static string IndexCount(string shelf, string shown, string total) => shelf + " · " + shown + " OF " + total;
        public static string PageSlash(string page, string total) => "Page " + page + " / " + total;
        public static string ReportedCompact(string name) => " · REPORTED \"" + name + "\"";
        public static string ReportedFull(string name) => " · REPORTING NAME \"" + name + "\"";
        public static string Seeker(string detail) => " · SEEKER " + detail;
        public static string TargetRule(string target, string duration) => "TARGET RULE · " + target + " · NOMINAL DURATION " + duration;
        public static string TargetShort(string target) => "TARGET · " + target;
    }

    internal static class Extras
    {
        public const string KaijuFile = "Kaiju";
        public const string FallenAceFile = "Fallen Ace";
        public const string HellsArmyFile = "Hell's Army";
        public const string GigaflyFile = "Gigafly";
        public const string SantaFile = "Santa";
        public const string Abort = "Abort";
        public const string Air = "Air";
        public const string AllAnomaliesContained = "All five anomalies contained";
        public const string AltAir = "Alt (air)";
        public const string ArmedEscCancels = "armed · Esc cancels";
        public const string AtAClick = "at a click";
        public const string Banish = "Banish";
        public const string BoostX2 = "Boost x2";
        public const string BulletTime = "Bullet time";
        public const string BypassReqs = "Bypass reqs";
        public const string ClearAll = "Clear all";
        public const string ClearFallout = "Clear fallout";
        public const string ClearMine = "Clear mine";
        public const string ClickConfirmResetWithin4STo = "CLICK CONFIRM RESET WITHIN 4 SECONDS TO CLEAR RECORD.";
        public const string ConfirmReset = "Confirm reset";
        public const string Contained0 = "Contained 0 / 5";
        public const string Count = "Count";
        public const string Dev = "Dev";
        public const string DevTools = "Dev tools";
        public const string EnableVanguardToArmSa74nFlashback = "Enable Vanguard to arm SA-74N Flashback.";
        public const string EnableWingSquadAndRestartToInstall = "Enable Wing/Squad and restart to install Hunting Wing debug controls.";
        public const string EnableWingSquadAndRestartToInstallLabel = "Enable Wing/Squad and restart to install Squad.";
        public const string EncounterRecordCleared = "ENCOUNTER RECORD CLEARED (0 / 5).";
        public const string ForTheSpawnSide = "for the spawn side";
        public const string FourAircraft = "Four aircraft";
        public const string GetAirborne = "Get airborne";
        public const string GodMode = "God mode";
        public const string Ground = "Ground";
        public const string Host = "host";
        public const string HostOnly = "host only";
        public const string HostOnlyLabel = "Host only";
        public const string Hour = "Hour";
        public const string HuntingWing = "Hunting wing";
        public const string IncidentFiles = "Incident files";
        public const string InfiniteAmmo = "Infinite ammo";
        public const string InfiniteFlares = "Infinite flares";
        public const string InfiniteFuel = "Infinite fuel";
        public const string Kits = "Kits";
        public const string LaunchIcbm = "Launch ICBM";
        public const string LowGravity = "Low gravity";
        public const string Misc = "Misc";
        public const string MiscExtras = "MISC  /  EXTRAS";
        public const string MiscUpper = "MISC";
        public const string ModuleOffline = "Module offline";
        public const string MpOk = "MP OK";
        public const string Naval = "Naval";
        public const string NoBlackout = "No blackout";
        public const string NoContainmentsRecorded = "No containments recorded";
        public const string NoDefeatsOnFileToReset = "NO DEFEATS ON FILE TO RESET.";
        public const string NoExtraToolsOrIncidentFilesAre = "No extra tools or incident files are enabled for this session.";
        public const string NoOpsCooldown = "No OPS cooldown";
        public const string NoPagesAvailable = "no pages available";
        public const string OneHitKills = "One-hit kills";
        public const string Ops = "Ops";
        public const string PersistentDefeatRecord = "Persistent defeat record";
        public const string PlaceOnMap = "Place";
        public const string ReplaceActive = "Replace active";
        public const string ResetRecord = "Reset record";
        public const string RevealAll = "Reveal all";
        public const string Sa74nFlashbackIcbm = "SA-74N Flashback · ICBM";
        public const string Side = "Side";
        public const string SoloOnly = "SOLO ONLY";
        public const string SoloOnlyLabel = "Solo only";
        public const string SpawnWing = "Spawn wing";
        public const string SpeedSp = "Speed (SP)";
        public const string StopPlacing = "Stop placing";
        public const string Strike = "Strike";
        public const string Struct = "Struct";
        public const string Summon = "Summon";
        public const string SummonAgain = "Summon again";
        public const string TestingAids = "testing aids";
        public const string ThisMachine = "this machine";
        public const string ThreeAircraft = "Three aircraft";
        public const string Tier = "Tier";
        public const string Time = "Time";
        public const string TimeStop = "Time stop";
        public const string Title = "Extras";
        public const string TwoAircraft = "Two aircraft";
        public const string Undo = "Undo";
        public const string VerboseLog = "Verbose log";
        public const string WingLog = "Wing log";
        public const string YourAircraft = "your aircraft";
        public static string Contained(int chain) => "Contained " + chain + " / 5";
        public static string DossierImageUnavailable(string name) => name + " · DOSSIER IMAGE UNAVAILABLE";
        public static string Types(int itemCount) => itemCount + " types";
    }

    internal static class Faction
    {
        public const string TerritoryUpper = "TERRITORY";
        public const string NoHq = "NO HQ";
        public const string Mobilized = "MOBILIZED";
        public const string Steady = "STEADY";
        public const string Weary = "WEARY";
        public const string Crisis = "CRISIS";
        public const string TotalWar = "TOTAL WAR";
        public const string Fortress = "FORTRESS";
        public const string ShadowWar = "SHADOW WAR";
        public const string Zones = "ZONES";
        public const string Airbases = "Airbases";
        public const string Aircraft = "AIRCRAFT";
        public const string Bdf = "BDF";
        public const string Buildings = "BUILDINGS";
        public const string CabinetInCrisis = "CABINET IN CRISIS";
        public const string Directory = "Directory";
        public const string Funds = "FUNDS";
        public const string Live = "Live";
        public const string Losses = "LOSSES";
        public const string Lost = "Lost";
        public const string Manpower = "MANPOWER";
        public const string MobilizedHomeFront = "MOBILIZED HOME FRONT";
        public const string Morale = "MORALE";
        public const string NoActiveCraft = "NO ACTIVE CRAFT";
        public const string NoReturnFromFactionHq = "NO RETURN FROM FACTION HQ";
        public const string NoUnitsRecorded = "No units recorded";
        public const string None = "NONE";
        public const string Off = "OFF";
        public const string OrderOfBattle = "Order of battle";
        public const string Owed = "OWED";
        public const string Pala = "PALA";
        public const string Players = "Players";
        public const string ReportUnavailable = "REPORT UNAVAILABLE";
        public const string Ships = "SHIPS";
        public const string SteadfastMandate = "STEADFAST MANDATE";
        public const string SyncingFaction = "Syncing faction";
        public const string Title = "FACTION";
        public const string TypeDesignation = "Type / designation";
        public const string Unavailable = "UNAVAILABLE";
        public const string Unit = "UNIT";
        public const string Unknown = "UNKNOWN";
        public const string Value = "VALUE";
        public const string Vehicles = "VEHICLES";
        public const string WarWeary = "WAR WEARY";
        public static string StatisticsUnavailable(string value) => value + " · STATISTICS UNAVAILABLE";
        public static string TypesLiveLost(int count, int live, int lost) => count + " TYPES · " + live + " LIVE · " + lost + " LOST";
    }

    internal static class Map
    {
        public const string MapViews = "Map views";
        public const string TacticalMap = "Tactical map";
        public const string LogisticsMap = "Logistics";
        public const string Rotorcraft = "Rotorcraft";
        public const string MissileContact = "Missile";
        public const string TruckContact = "Truck";
        public const string RadarAndAirDefence = "Radar / AA";
        public const string Vehicle = "Vehicle";
        public const string Airfield = "Airfield";
        public const string Site = "Site";
        public const string SymbolScale = "Symbol scale";
        public const string HighPressure = "High pressure";
        public const string NeutralGround = "Neutral ground";
        public const string OpenWater = "Open water";
        public const string ContestedGround = "Contested ground";
        public const string ControlUnavailable = "Ground control unavailable";
        public const string UnidentifiedContact = "Unidentified contact";
        public const string LastReportedContact = "Last reported contact";
        public const string TiltView = "Tilt view";
        public const string FitTheatre = "Fit theater";
        public const string FollowAircraft = "Follow aircraft";
        public const string ZoomOutLabel = "Zoom out";
        public const string ZoomInLabel = "Zoom in";
        public const string Theater = "Theater";
        public const string Overlays = "Overlays";
        internal static string RightMouseNow(string action) => $"Right mouse now: {action}";
        public const string LogAll = "All";
        public const string LogCombat = "Combat";
        public const string LogWire = "Wire";
        public const string ACardOnTheSpot = "Card at the click";
        public const string AddToSelection = "ADD TO SELECTION";
        public const string AiCommand = "AI COMMAND";
        public const string Airbases = "Airbases";
        public const string Aircraft = "Aircraft";
        public const string AllOn = "All on";
        public const string Ammunition = "Ammunition";
        public const string AntiAir = "Anti-air";
        public const string AreaFramed = "AREA FRAMED";
        public const string ArmedTool = "Armed tool";
        public const string Armour = "Armour";
        public const string Artillery = "Artillery";
        public const string Bearing = "Bearing";
        public const string BoxAll = "Box: all";
        public const string BoxHostile = "Box: hostile";
        public const string BoxOwn = "Box: own";
        public const string CameraMoved = "CAMERA MOVED";
        public const string CameraOnUnit = "CAMERA ON UNIT";
        public const string Cell = "Cell";
        public const string Center = "CENTER";
        public const string ClearLabel = "Clear";
        public const string ClearLz = "CLEAR LZ";
        public const string ClearUpper = "CLEAR";
        public const string CmdSeated = "CMD SEATED";
        public const string Contested = "Contested";
        public const string Control = "Control";
        public const string ControlField = "Control field";
        public const string Convoys = "Convoys";
        public const string CopyFix = "Copy fix";
        public const string Cursor = "CURSOR";
        public const string Defaults = "Defaults";
        public const string Display = "Display";
        public const string DisplayShaderUnavailableUsingTheNativeMap = "Display shader unavailable; using the native map.";
        public const string DropFromSelection = "DROP FROM SELECTION";
        public const string EventLog = "Event log";
        public const string FitMap = "Fit map";
        public const string Fix = "Fix";
        public const string Follow = "FOLLOW";
        public const string FollowLabel = "Follow";
        public const string Frame = "FRAME";
        public const string FrameLabel = "Frame";
        public const string Friendly = "Friendly";
        public const string FriendlyGround = "Friendly ground";
        public const string FrontLine = "Front line";
        public const string Fronts = "Fronts";
        public const string GoToPlace = "GO TO PLACE";
        public const string GoToUnit = "GO TO UNIT";
        public const string GridLabels = "Grid labels";
        public const string GroundFix = "GROUND FIX";
        public const string GroundFixCopied = "GROUND FIX COPIED";
        public const string HideAll = "Hide all";
        public const string HostileGround = "Hostile ground";
        public const string HostileLabel = "Hostile";
        public const string HoverReadoutSymbolScale = "hover readout · symbol scale";
        public const string Industry = "Industry";
        public const string Jamming = "Jamming";
        public const string LandingZone = "LANDING ZONE";
        public const string LandingZoneCleared = "LANDING ZONE CLEARED";
        public const string LandingZoneLabel = "Landing zone";
        public const string LandingZoneSetParatroopersAndGlidersAim = "LANDING ZONE SET";
        public const string Large = "Large";
        public const string Layers = "Layers";
        public const string Light = "Light";
        public const string Live = "Live";
        public const string LzSet = "LZ set";
        public const string Mark = "Mark";
        public const string Medium = "Medium";
        public const string MoveLz = "MOVE LZ";
        public const string MoveWing = "Move wing";
        public const string NoCombatEventsYet = "No combat events yet";
        public const string NoData = "No data";
        public const string NoEventsYet = "No events yet";
        public const string NoFeedEventsYet = "No feed events yet";
        public const string NoFix = "No fix";
        public const string NoMatchingBakedTerrainUsingTheNative = "No matching baked terrain; using the native map.";
        public const string NoTheaterNewsYet = "No theater news yet";
        public const string NorthUp = "North up";
        public const string NothingSelected = "NOTHING SELECTED";
        public const string Objectives = "Objectives";
        public const string Off = "Off";
        public const string OpenDronesPanel = "OPEN DRONES PANEL";
        public const string Operations = "Operations";
        public const string Orders = "Orders";
        public const string Pilots = "Pilots";
        public const string PlotInk = "Plot ink";
        public const string Radar = "Radar";
        public const string Range = "Range";
        public const string RangeMarkAndLandingZoneCleared = "RANGE MARK AND LANDING ZONE CLEARED";
        public const string RangeMarkLzSet = "range mark · LZ set";
        public const string RangeMarkSet = "range mark set";
        public const string RangeMarkSetCursorLineReadsFrom = "RANGE MARK SET";
        public const string RenderPipelineCannotRenderTheTerrainUsing = "Render pipeline cannot render the terrain; using the native map.";
        public const string RightClickPlacesEscCancelsLeftButton = "RIGHT CLICK PLACES  ·  ESC CANCELS";
        public const string Roads = "Roads";
        public const string Sam = "SAM";
        public const string SameType = "SAME TYPE";
        public const string SameTypeLabel = "Same type";
        public const string Select = "Select";
        public const string SelectBase = "SELECT BASE";
        public const string SelectOnlyThis = "SELECT ONLY THIS";
        public const string SelectionCleared = "SELECTION CLEARED";
        public const string Ship = "Ship";
        public const string Small = "Small";
        public const string Sorties = "Sorties";
        public const string StrHidden = "STR HIDDEN";
        public const string Strategic = "Strategic";
        public const string Supply = "Supply";
        public const string SupplyRoutes = "Supply routes";
        public const string TargetDetails = "Target details";
        public const string TerrainAssetAccessDenied = "Terrain asset access denied.";
        public const string TerrainAssetHasTooLittleLand = "Terrain asset has too little land.";
        public const string TerrainAssetHeaderInvalidUsingTheNative = "Terrain asset header invalid; using the native map.";
        public const string TerrainAssetMapSizeDiffersUsingThe = "Terrain asset map size differs; using the native map.";
        public const string TerrainAssetMissingOrInvalidUsingThe = "Terrain asset missing or invalid; using the native map.";
        public const string Territory = "Territory";
        public const string TheMapIsBusyWithAnotherPick = "THE MAP IS BUSY WITH ANOTHER PICK";
        public const string TheaterOverlays = "Theater overlays";
        public const string TheaterWire = "THEATER WIRE";
        public const string Threats = "Threats";
        public const string TiltDown = "TILT DOWN";
        public const string TiltUp = "TILT UP";
        public const string Tilted3dRelief = "tilted 3D relief";
        public const string Top = "TOP";
        public const string Top3d = "Top / 3D";
        public const string TopDownChart = "top-down chart";
        public const string Track = "TRACK";
        public const string Trucks = "trucks";
        public const string UnitInfo = "Unit info";
        public const string Unknown = "Unknown";
        public const string Value3d = "3D";
        public const string Value3dReliefOff = "3D RELIEF OFF";
        public const string Value3dReliefOffLabel = "3D relief off";
        public const string Value5Km = "5 km · --";
        public const string View = "View";
        public const string ViewCentered = "VIEW CENTERED";
        public const string ViewOnTheTrack = "VIEW ON THE TRACK";
        public const string WaitingForMap = "Waiting for map";
        public const string Wasd = "WASD";
        public const string Waypoint = "Waypoint";
        public const string ZoomIn = "ZOOM IN";
        public static string AllOfThisType(int same) => "ALL OF THIS TYPE  ·  " + same;
        public static string Clear(string value) => "CLEAR " + value;
        public static string ClearSelection(int selected) => "CLEAR SELECTION  ·  " + selected;
        public static string Hostile(int hostile) => hostile + " HOSTILE";
        public static string Km(string value) => value + " km";
        public static string M(string value) => value + " m";
        public static string NearbyTracks(int nearby) => "NEARBY TRACKS  ·  " + nearby;
        public static string NearbyTracksSelected(int count) => count == 1 ? "1 NEARBY TRACK SELECTED" : count + " NEARBY TRACKS SELECTED";
        public static string Other(int other) => other + " OTHER";
        public static string Own(int own) => own + " OWN";
        public static string RmbPlaceEscCancel(string prompt) => prompt + " · Right-click places · Esc cancels";
        public static string Selected(int sel) => sel + " selected";
        public static string TerrainAssetCouldNotBeRead(string message) => "Terrain asset could not be read: " + message;
        public static string TheStackHere(int nearby) => "THE STACK HERE  ·  " + nearby;
        public static string TheaterWireFormat(string value) => value + "THEATER WIRE";
        public static string ToFront(string value) => value + " to front";
        public static string TracksAdded(int changed) => changed + " TRACKS ADDED";
        public static string TracksDropped(int changed) => changed + " TRACKS DROPPED";
        public static string ViewOnTracks(int n) => "VIEW ON " + n + " TRACKS";
    }

    internal static class Mission
    {
        public const string OpenBrief = "Open brief";
        public const string CloseBrief = "Close brief";
        public const string BothGameModes = "SINGLE / MULTIPLAYER";
        public const string BriefingMissing = "No briefing filed";
        public const string ControllerStandby = "Standing by for mission controller";
        public const string JobSourcesOffline = "No job source running\nDynamic operations and Support are off in this mission.";
        public const string MultiplayerMode = "MULTIPLAYER";
        public const string NoMissionLoaded = "No mission loaded";
        public const string NoOtherJobs = "No other jobs open\nNew work is drawn from the live battlefield as the front moves.";
        public const string ObjectiveComplete = "DONE";
        public const string SinglePlayerMode = "SINGLEPLAYER";
        public const string UntitledMission = "Untitled mission";
        public const string OpsAuthorizationsYouEarnByFlyingAndWinning = "OPS authorizations you earn by flying and winning.";
        public const string Abort = "ABORT";
        public const string AbortThisFactionSAcceptedJobThe = "Abort this faction's accepted job? The host applies its failure consequence. No money or XP.";
        public const string Accept = "Accept";
        public const string AcceptToTakeThisWorkForThe = "Accept to take this work for the faction.";
        public const string AcceptanceIsSharedHudSelectionBelongsTo = "Acceptance is shared. HUD selection belongs to this pilot.";
        public const string ActiveOnYourHud = "Active · on your HUD";
        public const string AiAirSurvivalStations = "AI air survival, stations";
        public const string AiAircraftSurviveSmarterAndHoldCombat = "AI aircraft fire flares at incoming missiles and hold combat air stations over the front.";
        public const string AirStations = "AIR STATIONS";
        public const string ApplyRememberMission = "APPLY / REMEMBER MISSION";
        public const string ApplySystems = "APPLY SYSTEMS";
        public const string ApplyUseAsDefault = "APPLY / USE AS DEFAULT";
        public const string Ares = "ARES";
        public const string ArmedOilPlatformsAndSeaFortressesStand = "Armed oil platforms and sea fortresses stand off the coast; their decks, guns and legs tear apart point by point under fire and leave burning wrecks.";
        public const string Autopilot = "AUTOPILOT";
        public const string AutopilotHoldsAutoland = "Autopilot holds, autoland";
        public const string Available = "Available";
        public const string AvailableJobs = "Available jobs";
        public const string Avionics = "AVIONICS";
        public const string AwaitingFaction = "AWAITING FACTION";
        public const string BattlefieldSide = "BATTLEFIELD SIDE";
        public const string Battlespace = "BATTLESPACE";
        public const string BdfPala = "BDF / PALA";
        public const string Bearing = "BEARING";
        public const string BearingLabel = "Bearing label";
        public const string BoscaliSummerMissionControl = "BOSCALI SUMMER   /   MISSION CONTROL";
        public const string Briefing = "Briefing";
        public const string ChangesTheMission = "CHANGES THE MISSION";
        public const string ChartFrameUnavailable = "CHART FRAME UNAVAILABLE";
        public const string Chatter = "CHATTER";
        public const string CockpitRadioStations = "Cockpit radio stations";
        public const string CockpitSide = "COCKPIT SIDE";
        public const string Combat = "COMBAT";
        public const string Comms = "COMMS";
        public const string ConfirmAbort = "CONFIRM ABORT";
        public const string ContactLostNoCurrentFix = "CONTACT LOST / NO CURRENT FIX";
        public const string Contract = "CONTRACT";
        public const string Controls = "CONTROLS";
        public const string CustomMix = "CUSTOM MIX";
        public const string Deploy = "DEPLOY";
        public const string EnableAvailableSystems = "ENABLE AVAILABLE SYSTEMS";
        public const string EnlistmentClosed = "ENLISTMENT CLOSED";
        public const string Escalation = "Escalation";
        public const string Events = "EVENTS";
        public const string ExtraWeaponsAndGliders = "Extra weapons and gliders";
        public const string ExtraWeaponsDronesAndGlidersDecoysLasers = "Extra weapons, drones and gliders: decoys and chaff, lasers, recon pods and drone wingmen.";
        public const string F1Off = "F1 OFF";
        public const string FactionScore = "Faction score";
        public const string FireDestruction = "FIRE + DESTRUCTION";
        public const string FireSpreadLastingWrecks = "Fire spread, lasting wrecks";
        public const string FiresSpreadThroughForestsAndTownsAnd = "Fires spread through forests and towns, and wrecks stay where they fall.";
        public const string FlightDeck = "FLIGHT DECK";
        public const string FlightSettings = "FLIGHT SETTINGS";
        public const string FogMissileFailuresSmoke = "Fog, missile failures, smoke";
        public const string Free = "Free";
        public const string FrontLineTrenchLines = "Front-line trench lines";
        public const string FullExperience = "FULL EXPERIENCE";
        public const string GCuesVisorPilotBody = "G cues, visor, pilot body";
        public const string GameMasterTools = "Game master tools";
        public const string GarrisonsAirborneTroops = "Garrisons, airborne troops";
        public const string GarrisonsHoldTownsAsStrongpointsAirborneTroops = "Garrisons hold towns as strongpoints; airborne troops drop in to take them.";
        public const string HoldAutopilotLvlHdgAltVsSpd = "Hold autopilot (LVL, HDG, ALT, VS, SPD, NAV) and AUTOLAND for your own aircraft. The interaction menu stays on either way.";
        public const string HostBriefingUnavailableRefreshTheJobBoard = "Host briefing unavailable. Refresh the job board.";
        public const string HostOff = "HOST OFF";
        public const string HostOnlyCheatsOnMiscSpawnUnits = "Host-only cheats on MISC: spawn units, call strikes, set weather and time. These actions alter the mission.";
        public const string HostReportStalePositionWithheld = "HOST REPORT STALE / POSITION WITHHELD";
        public const string HostReportStaleTaskPositionIsWithheld = "HOST REPORT STALE\nTask position is withheld.";
        public const string HostReportUnavailableJobActionsAreDisabled = "Host report unavailable. Job actions are disabled.";
        public const string HumanPlayersGetHangarSlotsAheadOf = "Human players get hangar slots ahead of the AI.";
        public const string Immersion = "IMMERSION";
        public const string LeadObjective = "Lead objective";
        public const string LeavesTheMissionAlone = "LEAVES THE MISSION ALONE";
        public const string LessArcadeSameRulesForBothSides = "Less arcade, same rules for both sides: fewer contacts on the shared picture, old contacts drift and fade, some missiles fail, armour pops smoke, ships fire decoys, SAM radars go dark.";
        public const string Locate = "Locate";
        public const string Lock = "LOCK";
        public const string MapPingsPollsAndQuickTeamMessages = "Map pings, polls and quick team messages; brevity calls follow the caller.";
        public const string MapPingsPollsTeamComms = "Map pings, polls, team comms";
        public const string MatchObjective = "Match objective";
        public const string MatchRules = "Match rules";
        public const string MatchStatus = "Match status";
        public const string MfdPanelsAndTacticalMap = "MFD panels and tactical map";
        public const string MissionObjectives = "Mission objectives";
        public const string MusicAndTalkStationsYouTuneFrom = "Music and talk stations you tune from the cockpit.";
        public const string N = "N ↑";
        public const string NativeChartUnavailableTaskPositionIsNot = "NATIVE CHART UNAVAILABLE\nTask position is not plotted.";
        public const string NextFactions = "NEXT FACTIONS";
        public const string NoActiveObjective = "No active objective";
        public const string NoPermittedTaskFix = "NO PERMITTED TASK FIX";
        public const string NoTaskSelected = "NO TASK SELECTED";
        public const string NoTasksIssued = "No tasks issued";
        public const string North = "North";
        public const string Now = "NOW";
        public const string ObjectiveLinkLost = "OBJECTIVE LINK LOST";
        public const string OffInThisMission = "OFF IN THIS MISSION";
        public const string OfferNoPermittedFix = "OFFER / NO PERMITTED FIX";
        public const string OfferPositionNotReported = "OFFER / POSITION NOT REPORTED";
        public const string OilPlatformsSeaForts = "Oil platforms, sea forts";
        public const string OnInThisMission = "ON IN THIS MISSION";
        public const string Ops = "OPS";
        public const string Ownship = "Ownship";
        public const string OwnshipUpper = "OWNSHIP";
        public const string PaidWhenTheHostConfirmsCompletion = "Paid when the host confirms completion.";
        public const string OpsAuthorizations = "OPS authorizations";
        public const string PermittedPositionStatus = "Permitted position status";
        public const string PilotCareer = "PILOT CAREER";
        public const string PlayersGetHangarsFirst = "Players get hangars first";
        public const string PlotHeading = "Plot heading";
        public const string Progression = "PROGRESSION";
        public const string QualityOfLife = "QUALITY OF LIFE";
        public const string QuitMission = "QUIT MISSION";
        public const string Radio = "RADIO";
        public const string RadioAndWing = "RADIO AND WING";
        public const string Release = "Release";
        public const string ReleaseUpper = "RELEASE";
        public const string ReturnToMission = "RETURN TO MISSION";
        public const string Route = "Route";
        public const string SeaStructures = "SEA STRUCTURES";
        public const string SeasonalHauntings = "Seasonal hauntings";
        public const string SelectATask = "SELECT A TASK";
        public const string SkyAndWorld = "SKY AND WORLD";
        public const string SmallCockpitConveniences = "Small cockpit conveniences";
        public const string SmallCockpitConveniencesThatSaveAFew = "Small cockpit conveniences that save a few clicks.";
        public const string SpawnPriority = "SPAWN PRIORITY";
        public const string Specials = "SPECIALS";
        public const string Spectate = "SPECTATE";
        public const string Spooktober = "SPOOKTOBER";
        public const string Squad = "SQUAD";
        public const string SquadronAndAceHunts = "Squadron and ace hunts";
        public const string StaticWeatherRainStormsCloudLayers = "Static weather: rain, storms, cloud layers and fog stay in place over the map.";
        public const string Str = "STR";
        public const string SystemCard = "SYSTEM CARD";
        public const string TacticalPlot = "TACTICAL PLOT";
        public const string Task = "TASK";
        public const string TaskClosedNoActiveFix = "TASK CLOSED / NO ACTIVE FIX";
        public const string TaskContact = "Task contact";
        public const string TaskFeedOffline = "Task feed offline";
        public const string TasksComplete = "Tasks complete";
        public const string TeamScore = "Team score";
        public const string TheMfdPagesAndTheTacticalMap = "The MFD pages and the tactical map: relief map, threat scope, systems and the rail of screens behind the map.";
        public const string ThePilotSBodyAndSensesG = "The pilot's body and senses: G-LOC and grey-out, visor, heartbeat, cockpit voices and night lighting.";
        public const string TheSeasonalEventAMenuOfHaunted = "The seasonal event, with a menu of haunted bosses on MISC, including the mountain-sized kaiju.";
        public const string TheaterCommandAStrategicMapWithStriped = "A strategic map with striped front lines, offensive arrows and plans you draw yourself.";
        public const string TheaterCommandWarMap = "Theater command, war map";
        public const string ThisMissionUsesItsStandardBriefingAnd = "This mission uses its standard briefing and task list. No special gamemode is running.";
        public const string TimeRemaining = "Time remaining";
        public const string TrenchLinesDugAlongTheFrontFor = "Trench lines dug along the front for ground forces to fight from.";
        public const string Trenches = "TRENCHES";
        public const string Unavailable = "UNAVAILABLE";
        public const string UnavailableChartNotice = "Unavailable chart notice";
        public const string UrbanCombat = "URBAN COMBAT";
        public const string Value0Active = "0 active";
        public const string Value0Open = "0 open";
        public const string Vanguard = "VANGUARD";
        public const string VanillaPlus = "VANILLA+";
        public const string VanillaPlusStrAndOpsOnly = "VANILLA+ / NO LIVING WAR";
        public const string LivingWar = "LIVING WAR";
        public const string AiGeneralsRunTheWar = "AI generals run the war";
        public const string AiGeneralsPlanAndSteerTheGroundWar = "AI generals plan offensives and steer ground forces, factories build to their plan, and convoys, plants and AI OPS join in. When off, the base game runs the battle and STR only watches it.";
        public const string VoicePacksOnTheRadioNetsTower = "Voice packs on the radio nets: tower, flight, AWACS and ground calls that react to the fight.";
        public const string VoicesOnTheRadioNets = "Voices on the radio nets";
        public const string WaitForAFreshHostReport = "Wait for a fresh host report.";
        public const string WaitingForHost = "WAITING FOR HOST";
        public const string WaitingForHostAcknowledgment = "WAITING FOR HOST ACKNOWLEDGMENT";
        public const string WarRoom = "WAR ROOM";
        public const string Weather = "WEATHER";
        public const string WeatherAndClouds = "Weather and clouds";
        public const string Wing = "WING";
        public const string WingmenOnYourOrders = "Wingmen on your orders";
        public const string WorldEventsModifiers = "World events, modifiers";
        public const string WorldEventsThatShakeUpTheMission = "World events that change the mission with temporary modifiers, such as a supply crisis.";
        public const string YourJobs = "Your jobs";
        public const string YourOwnAiWingmenTheyTaxiTake = "Your own AI wingmen taxi, take off, hold formation and fly the orders you give from the map or the interaction menu.";
        public const string YourSquadronRosterAndHuntsForNamed = "Your squadron roster and hunts for named enemy aces.";
        public const string Aircraft = "AIRCRAFT";
        public const string AiFleetsTakeNavalTasks = "AI fleets take naval tasks: patrol the sea lanes, screen the coast, support the fight ashore or withdraw.";
        public const string CyberFiresSofSpace = "Cyber, fires, SOF, space";
        public const string EverythingOn = "EVERYTHING ON";
        public const string FlyingExtrasOnly = "JUST THE FLYING EXTRAS";
        public const string ChooseSystems = "CHOOSE SYSTEMS";
        public const string FleetsWorkTheSeaLanes = "Fleets work the sea lanes";
        public const string Gigafly = "GIGAFLY";
        public const string HangarAircraftParts = "Aircraft parts in the hangar";
        public const string HangarPartsTradeFuelForThrust = "Hangar parts that add thrust, reheat, G limit or roll rate, usually for more fuel burn.";
        public const string JokeAirframeAndAnomaly = "Joke airframe, anomaly";
        public const string NavalFront = "NAVAL FRONT";
        public const string OpsLaunchedFromSitesYourSideHolds = "OPS: cyber, fires, special forces and space operations, launched from sites your side holds.";
        public const string QuadFanVtolScout = "Quad-fan VTOL scout";
        public const string Skylark = "SKYLARK";
        public const string ObjectiveLabel = "OBJECTIVE";
        // Each side's national motto, carried on its poster's banner (world bible: boscali-republic.md, primeva-pala.md).
        public const string MottoBoscali = "LIBRE · LOI · BOSC";
        public const string MottoPrimeva = "MESURA · TREBALL · LLIBERTAT";
        public const string SitrepConditions = "CONDITIONS";
        public const string SitrepRoute = "ROUTE";
        public const string SitrepRules = "RULES";
        public const string SitrepTheater = "THEATER";
        public const string SitrepWind = "WIND";
        public const string SkyClear = "CLEAR";
        public const string SkyDawn = "DAWN";
        public const string SkyDay = "DAY";
        public const string SkyDusk = "DUSK";
        public const string SkyNight = "NIGHT";
        public const string SkyOvercast = "OVERCAST";
        public const string SkyScattered = "SCATTERED";
        public const string SkyStorm = "STORM";
        public const string StrengthAirbases = "AIRBASES";
        public const string StrengthPilots = "PILOTS";
        public const string StrengthScore = "SCORE";
        public const string StrengthUnits = "UNITS";
        public const string StrengthWarheads = "WARHEADS";
        public const string Versus = "VS";
        public const string WindCalm = "CALM";
        public static string CloudBase(int metres) => "BASE " + metres + " M";
        public const string TheGigaflyJokeAirframe = "The Gigafly is a joke airframe with an eye laser and a JSID-500 Sloplent missile canister, and a Spooktober anomaly.";
        public const string TheVs4SkylarkStealthyQuadFan = "The VS-4 Skylark is a stealthy quad-fan VTOL scout that runs silent on battery and commands drones.";
        public const string Tuning = "TUNING";
        public static string SystemsTab(int on, int total) => "SYSTEMS  " + on + " / " + total;
        public static string AbortThisFactionSAcceptedJob(string value) => "Abort this faction's accepted job? " + value;
        public static string Active(int hudShown) => hudShown + " active";
        public static string BoscaliSummer(string pluginVersion) => "BOSCALI SUMMER " + pluginVersion;
        public static string HostResponse(string value) => "HOST RESPONSE / " + value;
        public static string LastKnown(int id) => "LAST KNOWN / #" + id;
        public static string Open(int openShown) => openShown + " open";
        public static string OwnshipUnavailable(string quality) => quality + " / OWNSHIP UNAVAILABLE";
        public static string TaskFormat(int id) => "TASK / #" + id;
    }

    internal static class Navigation
    {
        public static string NativeAdapterError(string name) => "NATIVE ADAPTER ERROR: " + name;
    }

    internal static class News
    {
        // Each bulletin carries its news desk ID so edits to the copy preserve its category.
        internal static readonly (string Desk, string Text)[] Bulletins =
        {
            ("DISPATCH", "MINISTRY OF SUPPLY DENIES RADAR TUBE SHORTAGE; HOARDING OF SILICON ARSENIDE DECLARED CAPITAL OFFENSE"),
            ("DISPATCH", "CIVIL DEFENSE SIREN TEST SCHEDULED 1400 HOURS; RESIDENTS INSTRUCTED TO IGNORE PERSISTENT SONIC BOOMS"),
            ("WIRE", "PRIME BROADCAST CLAIMS OF RADAR NETWORK COLLAPSE DENIED BY REGIONAL COMMAND"),
            ("WIRE", "QUARTERMASTER ISSUES STRICT WARNING: JET FUEL IS NOT AUTHORIZED FOR HEATING BARRACKS STOVES"),
            ("WIRE", "AIR INTELLIGENCE: UNCONFIRMED SIGHTING OF EXPERIMENTAL STEALTH AIRFRAME OVER EASTERN RIDGE"),
            ("DOCTRINE", "HIGH COMMAND REMINDS ALL AIRCREWS: STRATEGIC RELEASE CODES ROTATE AT 0000Z SHARP"),
            ("WIRE", "COUNCIL OF COMMERCE CONDEMNS INDISCRIMINATE ARTILLERY STRIKES WHILE APPROVING FURTHER MUNITIONS SHIPMENTS"),
            ("MET", "WEATHER SERVICE WARNS OF HEAVY THERMAL UP-DRAFTS AND ASH CORRIDORS AROUND SMOLDERING INDUSTRIAL PARKS"),
            ("INTEL", "INTERCEPTED MILITIA TRAFFIC REPORTS ENEMY REINFORCEMENTS STALLED BY WASHED-OUT BRIDGES IN SOUTHERN RIVER"),
            ("WIRE", "PROVOST MARSHAL ANNOUNCES IMMEDIATE CRACKDOWN ON BLACK MARKET TRANSISTORS AND GYROSCOPE ASSEMBLIES"),
            ("DOCTRINE", "TACTICAL DOCTRINE ADVISORY: EXTENDED AFTERBURNER USE INCREASES INFRARED LOCK ENVELOPE"),
            ("MET", "METEOROLOGICAL OFFICE REPORTS ANOMALOUS IONIZATION BLOOMS NEAR PREVIOUS TEST DETONATION BASINS"),
            ("DISPATCH", "CIVILIAN NOTICE INTERCEPT: 'CURFEW IN CAPITAL DISTRICT EXTENDED TO 0500 HOURS; BLACKOUT DRAPES MANDATORY'"),
            ("DISPATCH", "DEFENSE MINISTRY REAFFIRMS NUCLEAR NO-FIRST-USE PLEDGE SUBJECT TO REGIONAL THEATER DISCRETION"),
            ("WIRE", "FORWARD AIR CONTROLLERS WARN STRIKE FLIGHTS OF CONCEALED MANPADS POSITIONS IN ABANDONED QUARRY CRATERS"),
            ("WIRE", "REGIONAL LOGISTICS REPORT: CRUDE OIL SHIPMENTS BY RAIL DIVERTED TO HARDENED MOUNTAIN REFINERIES"),
            ("WIRE", "SQUADRON SCUTTLEBUTT: FIGHTER PILOT KNOWN AS 'SMOKEJUMPER' CREDITED WITH EMERGENCY DEADSTICK CARRIER TRAP"),
            ("INTEL", "ELECTRONIC WARFARE ALERT: UNIDENTIFIED BURST TRANSMISSIONS DETECTED SWEEPING LOW-FREQUENCY SENSOR ARRAYS"),
            ("WIRE", "NAVAL DISTRICT 3 ADVISES ALL MERCHANT SHIPPING TO AVOID WESTERN GULF WATERS DUE TO DRIFTING SEA MINES"),
            ("DISPATCH", "CIVILIAN HOSPITAL CORPS APPEALS FOR EMERGENCY BLOOD DONATIONS FOLLOWING PROLONGED ARTILLERY CLASHES"),
            ("WIRE", "ARMAMENT DEPOT 9 CONFIRMS SUCCESSFUL STATIC BENCH TESTING OF HIGH-YIELD THERMOBARIC WARHEAD VARIANT"),
            ("WIRE", "BORDER RADAR STATION REPORTED BRIEFLY ILLUMINATED BY PHASED-ARRAY SEARCH EMISSION; NO SIGHTINGS CONFIRMED"),
            ("WIRE", "DEPARTMENT OF RECONNAISSANCE IDENTIFIES EXPANDED TRENCH PERIMETERS AND HEAVY BUNKER REINFORCEMENTS"),
            ("WIRE", "SUPPLY BULLETIN: RATION COUPONS FOR CANNED COFFEE AND TOBACCO DISPATCHED TO FORWARD OPERATING BASES"),
            ("WIRE", "THEATER DISPATCH: ALL ASSETS REMINDED THAT VISUAL CONFIRMATION IS MANDATORY BEFORE FIRING INTO SMOKE FIELDS"),
            ("WIRE", "PILOT CHATTER: SIGHTING OF UNMARKED RADAR DRONE RETURNING TOWARD OFFSHORE CARRIER FLOTILLA"),
            ("INTEL", "RADIO INTERCEPT: 'PRIME LOGISTICS BATTALION EXPERIENCING SEVERE SHORTAGE OF SPARE HEAVY ROAD WHEELS'"),
            ("WIRE", "WAR CORRESPONDENT REPORT: INFANTRY SQUADS AT FORWARD OUTPOSTS CONSTRUCTING REINFORCED LOG BUNKERS"),
            ("DISPATCH", "DEFENSE COMMITTEE APPROVES EXPEDITED MANUFACTURE OF ANTI-RADIATION HARDENED FLIGHT AVIONICS"),
            ("WIRE", "WARNING: COASTAL RADAR BLIND SPOTS OBSERVED DURING SEVERE NIGHTTIME SEA FOG CONDENSATION"),
            ("WIRE", "SECURITY BUREAU OPENS INQUIRY INTO MISSING CRATES OF CHROME-TINTED PILOT CANOPY POLISH"),
            ("DOCTRINE", "TACTICAL REMINDER: AUTOMATIC RADAR CHAFF CARTRIDGES DO NOT DECOY INFRARED-GUIDED POINT DEFENSE"),
            ("INTEL", "INTERCEPT: ENEMY AIR COMMAND EXPRESSES ANGER OVER LOSS OF HIGH-VALUE FUEL CONVOY IN NARROW PASS"),
            ("WIRE", "PUBLIC SAFETY ADVISORY: UNEXPLODED SUBMUNITIONS IN VACANT FARMLAND MUST BE REPORTED TO GENDARMERIE"),
            ("DOCTRINE", "STRATEGIC COMMAND: AIRBORNE EARLY WARNING AND CONTROL PATROLS MAINTAINING 24-HOUR RADAR COVERAGE"),
            ("WIRE", "FRONT LINE FIELD DISPATCH: 'TROOPS CELEBRATE TIMELY ARRIVAL OF WARM STEW AND DRY FIELD BOOTS'"),
            ("DISPATCH", "MINISTRY OF INFORMATION COMMENDS CIVILIAN WORKERS FOR RECORD OUTPUT AT HEAVY FORGE FACILITY 4"),
            ("INTEL", "ELECTRONIC SURVEILLANCE NOTES HIGH-DENSITY RADAR COMMUNICATIONS ORIGINATING FROM UNCHARTED HILLSIDE"),
            ("WIRE", "NOTICE TO FLIGHT CREWS: HIGH-ALTITUDE CONTRAILS PERSISTING LONGER THAN USUAL DUE TO COLD AIR MASS"),
            ("WIRE", "PROVOST OFFICE REMINDS ALL PERSONNEL: SCAVENGING HEAVY COPPER FROM DOWNED ENEMY WRECKS IS FORBIDDEN"),
            ("HOME FRONT", "RAIL WORKERS DECLARE CAST-IRON OUTPUT RECORD DESPITE NIGHT-SHIFT BLACKOUTS"),
            ("HOME FRONT", "CIVILIAN EVACUATION TRAINS REROUTED AROUND THE SOUTHERN BRIDGE CORRIDORS"),
            ("ECONOMY", "FISHING FLEETS DIVERTED WHILE MINE SWEEPERS CLEAR THE WESTERN APPROACH CHANNELS"),
            ("ECONOMY", "SYNTHETIC RUBBER RATION WIDENED TO INCLUDE AIRCRAFT FACTORY MOLDING SHOPS"),
            ("RUMOR", "LOUD NIGHT SORTIES FROM THE FORWARD STRIP DISMISSED AS 'TRAINING ACCIDENTS' BY LOCAL PRESS"),
            ("RUMOR", "DESERTERS REPORT ENEMY UNITS TRADING FUEL FOR CIGARETTES IN THE CEASEFIRE VILLAGES"),
            ("INTEL", "RADIO INTERCEPT: 'PRIME COMMAND WANTS THE HILL BY DAWN. DOUBLE THE ARTILLERY, NO EXCUSES'"),
            ("INTEL", "RADIO INTERCEPT: 'WE ARE OUT OF CANNON AMMUNITION AND DOWN TO ONE SERVICEABLE RADAR VAN'"),
            ("MET", "WEATHER: ELECTRIC STORMS FORECAST OVER THE CENTRAL RIDGE. INSTRUMENT APPROACHES SUSPENDED"),
            ("INTEL", "DOCTRINE: INTERCEPTORS REMINDED TO PRESERVE ENERGY WHEN BUGGING OUT BEHIND FRIENDLY SAM COVER"),
            ("WIRE", "SUPPLY BULLETIN: FORWARD DEPOTS URGED TO BURY MUNITIONS UNDER SANDBAGS BEFORE THE NEXT BARRAGE"),
            ("HOME FRONT", "MOTHERS' LEAGUE PETITIONS FOR LETTER CENSORS TO ALLOW PHOTOS OF NEWBORN CHILDREN"),
            ("DOCTRINE", "TACTICAL DOCTRINE ADVISORY: WINGMEN REMINDED TO CALL 'BLIND' RATHER THAN GUESS A MERGE"),
            ("MET", "METEOROLOGICAL OFFICE: LOW CEILING EXPECTED OVER THE COAST THROUGH THE MORNING WATCH"),
            ("WIRE", "GROUND CONTROL BULLETIN: TAXIWAY LIGHTING REPAIRS COMPLETE AT THE FORWARD STRIP"),
            ("DISPATCH", "MINISTRY OF SUPPLY: RATIONED COPPER WIRE RELEASED FOR FIELD RADIO REPAIR KITS"),
            ("WIRE", "SQUADRON SCUTTLEBUTT: GROUND CREW WAGERS RUNNING ON WHICH FLIGHT LANDS LAST TONIGHT"),
            ("INTEL", "INTERCEPT: ENEMY GROUND CONTROLLER HEARD COUNTING AIRCRAFT ON AN OPEN CHANNEL"),
            ("ECONOMY", "SHIPYARD REPORTS AHEAD OF SCHEDULE ON THE PATROL BOAT REFIT PROGRAM"),
            ("RUMOR", "A DOWNED PILOT WAS RETURNED THROUGH NEUTRAL LINES UNDER A WHITE FLAG"),
            ("HOME FRONT", "SCHOOLCHILDREN'S LETTERS TO THE FRONT DELAYED BY THE MAIL BACKLOG"),
            ("DOCTRINE", "TACTICAL REMINDER: DECLARE BINGO FUEL EARLY. THE RECOVERY PATTERN GETS CROWDED"),
            ("DOCTRINE", "STRATEGIC COMMAND NOTES QUIET NIGHT ALONG THE NORTHERN SECTOR FOR THE THIRD DAY RUNNING"),
            ("MET", "WEATHER: MORNING FOG EXPECTED TO BURN OFF BEFORE THE FIRST LAUNCH WINDOW"),
            ("DISPATCH", "DEFENSE MINISTRY CONFIRMS ROUTINE ROTATION OF FORWARD AIR CONTROLLERS THIS WEEK"),
            ("INTEL", "RADIO INTERCEPT: 'TELL MAINTENANCE THE LEFT GEAR DOOR IS STILL RATTLING'"),
            ("WIRE", "PROVOST OFFICE REPORTS A QUIET WEEK IN THE REAR AREAS, FOR ONCE"),
            ("WIRE", "SUPPLY BULLETIN: FIELD KITCHENS ISSUED EXTRA COAL RATIONS FOR THE COLD SNAP"),
            ("WIRE", "WAR CORRESPONDENT REPORT: GROUND CREWS PATCH A FLAK-DAMAGED WING BEFORE DAWN LAUNCH"),
        };

        public static string DeskCaption(string desk) => desk switch
        {
            "AIR SUPREMACY" => "AIR SUPREMACY",
            "BASE DEFENSE" => "BASE DEFENSE",
            "CRITICAL ALERT" => "CRITICAL ALERT",
            "CRITICAL KILL" => "CRITICAL KILL",
            "CSAR" => "CSAR",
            "DEFCON ALERT" => "DEFCON ALERT",
            "DEFENSE ALERT" => "DEFENSE ALERT",
            "DEMOLITION" => "DEMOLITION",
            "DISPATCH" => "DISPATCH",
            "DOCTRINE" => "DOCTRINE",
            "ECONOMY" => "ECONOMY",
            "FLASH" => "FLASH",
            "FRONT ADVANCE" => "FRONT ADVANCE",
            "HOME FRONT" => "HOME FRONT",
            "HOT ZONE" => "HOT ZONE",
            "INTEL" => "INTEL",
            "LOGISTICS" => "LOGISTICS",
            "MET" => "MET",
            "PATROL" => "PATROL",
            "POW" => "POW",
            "RUMOR" => "RUMOR",
            "SITREP" => "SITREP",
            "WARNET" => "WARNET",
            "WIRE" => "WIRE",
            "WIRE FOLLOW-UP" => "WIRE FOLLOW-UP",
            _ => desk,
        };

        public const string CapturedFacilityReaction = "PROVISIONAL AUTHORITY ASSUMES CONTROL OF THE CAPTURED FACILITY. CIVIL AFFAIRS TEAMS ARE EN ROUTE";
        public const string LaunchReaction = "FALLOUT MONITORING STATIONS ACTIVATED THEATER-WIDE. PROTECTIVE POSTURE ORDERED";
        public const string AceLossReaction = "ENEMY PROPAGANDA DISMISSES THE LOSS AS A 'SCHEDULED PILOT ROTATION'";
        public const string ShipLossReaction = "ESCORT SCREENS TIGHTENED AND SALVAGE TUGS TASKED ACROSS THE APPROACH CORRIDORS";
        public const string BaseDefenseReaction = "CIVIL DEFENSE CREDITS AIR DEFENSE CREWS FOR A TEXTBOOK SHIELD";
        public const string CapturedPilotReaction = "RED CROSS RELAY REQUESTED FOR AIRCREW HELD IN THE SECTOR";
        public const string UplinkEstablished = "THEATER WIRE UPLINK ESTABLISHED. FIELD DESK NOW TRACKS ALL FRONTS";
        public const string LaunchDetected = "STRATEGIC WEAPON LAUNCH DETECTED. THEATER EXCLUSION ZONE ACTIVE. EVACUATION CORRIDORS ENFORCED";
        public const string AceDefeated = "HOSTILE ACE PILOT CONFIRMED SPLASHED OVER FRONT. COMBAT RECORD UPDATED";
        public const string UnknownBase = "THE AIRBASE";
        public const string VolunteerShipment = "VOLUNTEER PROVISIONS AND REINFORCEMENTS REACH FORWARD BASES";
        public const string BaseContested = "FORWARD CONTEST: RESISTANCE REPORTED AT CONTESTED BASE PERIMETERS. CIVIL AFFAIRS TEAMS STANDING BY";
        public const string AlertRaised = "THEATER DEFCON RAISED. STRATEGIC ALERT IN EFFECT ACROSS ALL SECTORS";
        public const string FrontsEngaged = "FRONT ENGAGEMENTS REPORTED ACROSS THE THEATER. FIELD DESKS FILING AROUND THE CLOCK";
        public const string AlliedAdvance = "STRATEGIC ASSESSMENT: ALLIED GROUND FORCES ADVANCING ALONG THE FRONT";
        public const string AlliedRetreat = "FRONT ASSESSMENT: ALLIED FORCES FALLING BACK. DEFENSE CORRIDORS UNDER STRAIN";
        public const string PatrolUpdate = "NO DECISIVE MOVEMENT ON THE FRONT. RECON PATROLS REPORT EMPTY SKIES OVER THE SECTOR";
        public const string ContestedSkies = "AIR CORRIDORS CONTESTED BUT HELD. INTERCEPTOR SCREENS REPORTING ON STATION";
        public const string ConvoyUpdate = "THEATER LOGISTICS: SUPPLY CONVOYS MOVING UNDER ESCORT. FORWARD DEPOTS AT NOMINAL STOCK";

        public static string BaseCaptured(string baseName, string faction) =>
            $"{baseName.ToUpperInvariant()} CAPTURED BY {faction.ToUpperInvariant()} FORCES. PERIMETER DEFENSE REPORTED SECURED";
        public static string PilotRecovered(string rescued, string rescuer) =>
            $"{rescued.ToUpperInvariant()} RECOVERED BY {rescuer.ToUpperInvariant()}. COMBAT SEARCH AND RESCUE SUCCESS";
        public static string PilotCaptured(string captive, string captor) =>
            $"{captive.ToUpperInvariant()} TAKEN PRISONER BY {captor.ToUpperInvariant()}. AIRCREW LISTED MIA";
        public static string WarheadIntercepted(string location) =>
            $"INCOMING WARHEAD DESTROYED BY POINT DEFENSE AT {location.ToUpperInvariant()}";
        public static string ShipSunk(string sunk, string raider) =>
            $"{sunk.ToUpperInvariant()} SUNK BY {raider.ToUpperInvariant()}";
        public static string StructureDestroyed(string structure, string demolitionist) =>
            $"{structure.ToUpperInvariant()} LEVELLED BY {demolitionist.ToUpperInvariant()}";
        public static string WeaponIntercepted(string defender, string ordnance) =>
            $"{defender.ToUpperInvariant()} INTERCEPTED INCOMING {ordnance.ToUpperInvariant()}";
        public static string StrategicUnitDestroyed(string victim, string attacker) =>
            $"{victim.ToUpperInvariant()} REPORTED DESTROYED IN COMBAT BY {attacker.ToUpperInvariant()}";
        public static string SupplyDelivered(string who) =>
            $"{who.ToUpperInvariant()} DELIVERS A SUPPLY SHIPMENT TO THE WAR EFFORT";
    }

    internal static class Operations
    {
        public const string RequisitionPool = "Pool";
        public const string RequisitionIncome = "Income";
        public const string Funds = "Funds";
        public const string OpsPoints = "Ops Points";
        public const string OpIncome = "Points income";
        public const string BaseCapacity = "FOB slots";
        public const string ActiveTasks = "Tasks";
        public const string PlaceFob = "PLACE FOB";
        public const string Placing = "PLACING";
        public const string SettingUp = "SETTING UP";
        public const string Arriving = "ARRIVING";
        public const string Auth = "AUTH";
        public const string ArtilleryBattery = "Artillery battery";
        public const string Assets = "Assets";
        public const string Battery = "BATTERY";
        public const string Build = "BUILD";
        public const string Busy = "BUSY";
        public const string Cancel = "CANCEL";
        public const string RightClickNewGroundForTheWholeBase = "Right-click new ground for the whole base";
        public const string RightClickOpenLevelGroundInYourTerritory = "Right-click level friendly ground at least 2.5 km from airfields";
        public const string PlaceFobHint = "Select PLACE FOB, then right-click friendly ground 2.5 km or more from airfields";
        public const string PackedUpDrivingToNewGround = "Packed up, driving to new ground";
        public const string EveryModuleLost = "Every module was lost.";
        public const string RightClickAZoneOnTheMap = "Right-click a zone on the map";
        public const string AimingRightClickAZoneOrCancel = "Aiming · right-click a zone on the map, or Cancel";
        public const string PressTaskOrRightClickAZone = "press Task/Fire or right-click a zone on the map";
        public const string RightClickAnotherZone = " · right-click another zone";
        public const string FooterPlaceFob = "Place FOB · right-click open, level ground in your territory · Esc cancels";
        public const string FooterMoveFob = "Move FOB · right-click new ground for the whole base · Esc cancels";
        public const string FooterSettingUp = "Trucks are driving in";
        public const string FooterMoving = "FOB is moving";
        public const string PromptPlaceFob = "PLACE FOB · RIGHT-CLICK OPEN GROUND";
        public const string PromptMoveFob = "MOVE FOB · RIGHT-CLICK NEW GROUND";
        public const string PromptTarget = "OPS TARGET · RIGHT-CLICK A ZONE";
        public const string MapBusyFinishOrCancel = "The map is busy with another tool.";
        public const string DataCenter = "DATA CENTER";
        public const string DataCenterLabel = "Data center";
        public const string Denied = "DENIED";
        public const string EwTruck = "EW TRUCK";
        public const string EwTruckLabel = "EW truck";
        public const string FobCommandPost = "Forward base (FOB)";
        public const string FobOnTheMove = "FOB on the move";
        public const string FobStandby = "FOB standby";
        public const string Focus = "FOCUS";
        public const string FoundFobFirst = "Found FOB first";
        public const string HeliFlyingTheTeamIn = "Heli flying the team in";
        public const string HostileAsatDeniesSpaceForNow = "Hostile ASAT denies space for now";
        public const string Idle = "IDLE";
        public const string ImagingTarget = "Imaging target";
        public const string Inbound = "INBOUND";
        public const string InboundLabel = "Inbound";
        public const string JoinAFactionToFoundYourForward = "Join a faction to found your forward operating base";
        public const string JoinASideToUseOps = "Join a side to use OPS";
        public const string LaunchPad = "Launch pad";
        public const string LaunchSite = "LAUNCH SITE";
        public const string Lost = "LOST";
        public const string Min = "/MIN";
        public const string Op = "OP";
        public const string OpMin = "OP/MIN";
        public const string Moving = "MOVING";
        public const string MovingWithTheFob = "Moving with the FOB";
        public const string NoCore = "No core";
        public const string NoFob = "NO FOB";
        public const string NoFobDeployed = "No FOB deployed";
        public const string NoHostileSatelliteInOrbit = "No hostile satellite in orbit";
        public const string NoSat = "NO SAT";
        public const string Online = "ONLINE";
        public const string Ops = "Ops";
        public const string OpsSite = "OPS SITE";
        public const string OpsSiteLabel = "OPS site";
        public const string OpsStandbyNoActiveTheater = "OPS standby · no active theater.";
        public const string OpsUpper = "OPS";
        public const string Out = "OUT";
        public const string P = "P";
        public const string Pack = "PACK";
        public const string PickTargetRightClickAZoneOnTheMap = "Pick target · right-click a zone on the map · Esc cancels";
        public const string ReadyToLaunch = "Ready to launch";
        public const string Rear = "REAR";
        public const string Road = "ROAD";
        public const string Rolling = "ROLLING";
        public const string RollingLabel = "Rolling";
        public const string Running = "RUNNING";
        public const string Satellite = "SATELLITE";
        public const string SatelliteLabel = "Satellite";
        public const string SofCamp = "SOF CAMP";
        public const string SofCampLabel = "SOF camp";
        public const string SpaceDenied = "Space denied";
        public const string Standby = "STANDBY";
        public const string StandbyLabel = "Standby";
        public const string Tasked = "TASKED";
        public const string TaskedLabel = "Tasked";
        public const string TeamOnTheGround = "Team on the ground";
        public const string Theater = "THEATER";
        public const string TruckDrivingInFromTheRear = "Truck driving in from the rear";
        public const string TruckDrivingOutToFiringPoint = "Truck driving out to firing point";
        public const string TruckEnRoute = "Truck en route";
        public const string TruckLostRebuildForHalf = "Truck lost · rebuild for half";
        public const string TruckOutOnAMission = "Truck out on a mission";
        public const string TruckStillDrivingIn = "Truck still driving in";
        public const string Up = "UP";
        public const string Value00Up = "0 / 0 UP";
        public const string WaitingForPassOverTarget = "Waiting for pass over target";
        public const string War = "WAR";
        public static string AimEscCancels(string value1, string why) => "Aim " + value1 + " · " + why + ". Esc cancels.";
        public static string PromptAim(string label) => "AIM " + label + " · RIGHT-CLICK A ZONE";
        public static string PlaceFobFormat(string value) => "PLACE FOB " + value;
        public static string NeedFundsToFound(string cost, string have) => "Need " + cost + " to found a FOB · you have " + have;
        public static string NeedPoolToFound(string cost, string have) => NeedFundsToFound(cost, have);
        public static string NeedFunds(string cost, string have) => "Need " + cost + " · you have " + have;
        public static string NeedOp(string cost, string have) => "Need " + cost + " · you have " + have;
        public static string TrucksInbound(int count) => count == 1 ? "1 truck inbound" : count + " trucks inbound";
        public static string SettingUpTrucks(string trucks, string first) =>
            string.IsNullOrEmpty(first) ? "Setting up · " + trucks : "Setting up · " + trucks + " · first in " + first;
        public static string EtaFormat(string clock) => "ETA " + clock;
        public static string BelowHorizon(string value) => "Below horizon · " + value;
        public static string BusyWith(string value1, string value2) => value1 + " busy with " + value2;
        public static string Cd(string value) => "CD " + value;
        public static string CoolingDown(string value) => value + " cooling down";
        public static string Fob(string value) => "FOB · " + value;
        public static string Live(string value) => "LIVE " + value;
        public static string LiveFormat(string value) => "Live " + value;
        public static string Move(string value) => "MOVE FOB " + value;
        public static string Reinforce(string value) => "REINFORCE " + value;
        public static string DroneTruck(string value) => "DLV-2 " + value;
        public static string Over(string value) => "Over " + value;
        public static string Ready(string value) => value + " READY";
        public static string Rebuild(string value) => "REBUILD " + value;
        public static string RunningOn(string value) => "Running on " + value;
        public static string UpFormat(string value1, string value2) => value1 + " / " + value2 + " UP";
        public static string Zone(int id) => "ZONE " + id;
    }

    internal static class Radio
    {
        public const string BroadcastVolume = "Broadcast volume";
        public const string ChooseAnotherFolderOrAddMp3Ogg = "Choose another folder or add MP3/OGG/WAV files and press Rescan.";
        public const string CommsModuleOff = "Comms module off";
        public const string FolderEmpty = "Folder empty";
        public const string Full = "FULL";
        public const string Khz = "kHz";
        public const string Mhz = "MHz";
        public const string MilitaryRadioChatterIsNotLoadedFor = "Military radio chatter is not loaded for this mission.";
        public const string MilitaryRx = "Military Rx";
        public const string MilitaryRxOff = "Military Rx · Off";
        public const string Minimal = "MINIMAL";
        public const string Music = "Music";
        public const string NoLib = "No lib";
        public const string NoMusicOnFile = "No music on file";
        public const string NoStations = "no stations";
        public const string Pause = "Pause";
        public const string Play = "Play";
        public const string Position = "Position";
        public const string PutMp3OggOrWavFilesIn = "Put MP3, OGG or WAV files in BepInEx/config/BoscaliSummer/Music, then press Rescan.";
        public const string RadioLevelOffDetail = "Military radio chatter is set to Off in Settings. Channels are disabled until re-enabled.";
        public const string RadioLevelOffTitle = "Radio chatter off";
        public const string ReceivingLabel = "Receiving";
        public const string Repeat = "Repeat";
        public const string Resume = "Resume";
        public const string Shuffle = "Shuffle";
        public const string Sig = "SIG";
        public const string SignalLost = "SIGNAL LOST";
        public const string SignalLostLabel = "Signal lost";
        public const string Standard = "STANDARD";
        public const string Stations = "Stations";
        public const string StopAll = "Stop all";
        public const string System = "SYSTEM";
        public const string Title = "Radio";
        public const string TrackLabel = "Track";
        public const string TrafficDensity = "Traffic density";
        public const string TunedIdle = "TUNED · IDLE";
        public const string TunedOnAir = "TUNED · ON AIR";
        public const string TunedPaused = "TUNED · PAUSED";
        public const string TunedStatic = "TUNED · STATIC";
        public const string Value1080Mhz = "108.0 MHz";
        public static string ChannelsOn(string value1, string value2) => value1 + " / " + value2 + " channels on";
        public static string MilitaryRxFormat(string value) => "Military Rx · " + value;
        public static string Of(string value1, string value2, string value3) => value1 + "-" + value2 + " of " + value3;
        public static string Off(string value) => value + " Off";
        public static string TrkFormat(string value1, string value2, string value3) => value1 + " / " + value2 + " · " + value3 + " trk";
    }

    internal static class Rail
    {
        public const string BoscaliHq = "Boscali HQ";
        public const string Client = "Client";
        public const string Comms = "Comms";
        public const string Display = "Display";
        public const string Drones = "Drones";
        public const string Faction = "Faction";
        public const string FoldConsole = "Fold console";
        public const string Host = "Host";
        public const string Map = "Map";
        public const string MapUpper = "MAP";
        public const string Misc = "Misc";
        public const string MiscUpper = "MISC";
        public const string Missions = "Missions";
        public const string Ops = "Ops";
        public const string PalaHq = "PALA HQ";
        public const string Pilot = "Pilot";
        public const string Radio = "Radio";
        public const string Settings = "Settings";
        public const string Sortie = "SORTIE";
        public const string System = "SYSTEM";
        public const string T000 = "T+0:00";
        public const string Targets = "Targets";
        public const string Theater = "Theater";
        public const string War = "WAR";
        public const string Weather = "Weather";
        public const string Wing = "Wing";
    }

    internal static class Scope
    {
        public const string AircraftCountSuffix = " AC";
        public const string ApproachIdleHint = "LOWER THE GEAR NEAR A RUNWAY";
        public const string ApproachIdleStatus = "NO APPROACH";
        public const string ApproachPageTitle = "APPROACH";
        public const string BearingOneDigit = "BRG 00";
        public const string BearingPrefix = "BRG ";
        public const string BearingTwoDigits = "BRG 0";
        public const string CelsiusUnit = "°C";
        public const string DockIdleHint = "NO SKYWELL TANKER TO DOCK WITH";
        public const string DockIdleStatus = "NO TANKER";
        public const string Evade = "EVADE";
        public const string FahrenheitUnit = "°F";
        public const string FeetSuffix = " FT";
        public const string FeetToSlotSuffix = " FT TO SLOT";
        public const string HullHitPrefix = "HIT, HULL ";
        public const string MetersSuffix = " M";
        public const string MetersToSlotSuffix = " M TO SLOT";
        public const string ObjectiveIdleHint = "NO CONTRACT SELECTED FOR THE HUD";
        public const string ObjectiveIdleStatus = "NO OBJECTIVE";
        public const string ObjectivePageTitle = "OBJECTIVE";
        public const string OffsetDownSuffix = " D";
        public const string OffsetLeft = "L";
        public const string OffsetRight = "R";
        public const string OffsetUpSuffix = " U";
        public const string RadarCountSuffix = " RDR";
        public const string RejoinPrefix = "REJOIN ";
        public const string SamEnvelopeCountPrefix = "SAM ENV x";
        public const string SatellitePrefix = "SAT ";
        public const string ShotIdleHint = "NONE OF YOUR WEAPONS IN FLIGHT";
        public const string ShotIdleStatus = "NO SHOTS";
        public const string SlotErrorSeparator = ", ERR ";
        public const string SlotPrefix = "SLOT ";
        public const string StationPrefix = "STA ";
        public const string StrikeIdleHint = "NO STRIKE, SAT PASS OR CYBER ATTACK UP";
        public const string StrikeIdleStatus = "NO STRIKES";
        public const string StrikePageTitle = "STRIKE";
        public const string SystemsPageTitle = "SYSTEMS";
        public const string TargetCountSuffix = " TGT";
        public const string ThreatIdleHint = "NO RADAR OR MISSILE WARNING";
        public const string ThreatIdleStatus = "CLEAR";
        public const string ThreatPageTitle = "THREAT";
        public const string WingIdleHint = "NO WINGMEN FLYING WITH YOU";
        public const string WingIdleStatus = "NO WING";
        public const string App = "APP";
        public const string Autopilot = "AUTOPILOT";
        public const string Bdf = "BDF";
        public const string BeamAndChaff = "BEAM AND CHAFF";
        public const string Bingo = "BINGO";
        public const string Burst = "BURST";
        public const string Calm = "CALM";
        public const string Centre = "CENTRE";
        public const string Closing = "CLOSING";
        public const string Clr = "CLR";
        public const string Cm = "CM";
        public const string CyberPrefix = "CYBER ";
        public const string Active = "ACTIVE";
        public const string Inside = "INSIDE";
        public const string Rolling = "ROLLING";
        public const string Defeated = "DEFEATED";
        public const string Dngr = "DNGR";
        public const string Dock = "DOCK";
        public const string Drop = "DROP";
        public const string Due = "DUE";
        public const string Engage = "ENGAGE";
        public const string Engaged = "ENGAGED";
        public const string Fires = "FIRES";
        public const string Flares = "FLARES";
        public const string Ft = "FT";
        public const string G = "G";
        public const string Gear = "GEAR";
        public const string GunEnv = "GUN ENV";
        public const string Hit = "HIT";
        public const string Hits = "HITS";
        public const string Imc = "IMC";
        public const string Impact = "IMPACT";
        public const string InSlot = "IN SLOT";
        public const string InView = "IN VIEW";
        public const string Info = "INFO";
        public const string Joker = "JOKER";
        public const string Kj = "kJ";
        public const string Kt = "KT";
        public const string Landing = "LANDING";
        public const string Left = "LEFT";
        public const string Link = "LINK";
        public const string Lock = "LOCK";
        public const string M = "M";
        public const string MS = "M/S";
        public const string Miss = "MISS";
        public const string MissileDefending = "MISSILE, DEFENDING";
        public const string Msl = "MSL";
        public const string Msl1 = "MSL 1";
        public const string Msl2 = "MSL 2";
        public const string Msl3 = "MSL 3";
        public const string Msl4 = "MSL 4";
        public const string Msl5 = "MSL 5";
        public const string Msl6 = "MSL 6";
        public const string Msl7 = "MSL 7";
        public const string Msl8 = "MSL 8";
        public const string N = "N";
        public const string NoAmmunition = "NO AMMUNITION";
        public const string NoContact = "NO CONTACT";
        public const string NoLos = "NO LOS";
        public const string NoTgt = "NO TGT";
        public const string NoTrack = "NO TRACK";
        public const string Nominal = "NOMINAL";
        public const string NotClosing = "NOT CLOSING";
        public const string Obj = "OBJ";
        public const string OffCentre = "OFF CENTRE";
        public const string Offset = "OFFSET";
        public const string OnTheGround = "ON THE GROUND";
        public const string Pad = "PAD";
        public const string PageError = "PAGE ERROR";
        public const string Pala = "PALA";
        public const string R1Recon = "R1 RECON";
        public const string R2Camera = "R2 CAMERA";
        public const string Reach = "REACH";
        public const string Refit = "REFIT";
        public const string Returning = "RETURNING";
        public const string Right = "RIGHT";
        public const string Rtb = "RTB";
        public const string Runway = "RUNWAY";
        public const string Rwr = "RWR";
        public const string S = "S";
        public const string SamEnv = "SAM ENV";
        public const string SatOptical = "SAT OPTICAL";
        public const string SatRadar = "SAT RADAR";
        public const string Shot = "SHOT";
        public const string Sink = "SINK";
        public const string Skywell = "SKYWELL";
        public const string Sof = "SOF";
        public const string StripError = "STRIP ERROR";
        public const string Sys = "SYS";
        public const string T = "T+";
        public const string Target = "TARGET";
        public const string Tgt = "TGT";
        public const string TooFast = "TOO FAST";
        public const string TooLow = "TOO LOW";
        public const string TrtAuto = "TRT AUTO";
        public const string Turb = "TURB";
        public const string Wing = "WING";
        public const string WingFuel = "WING FUEL";
        public const string Wingman = "WINGMAN";
        public const string Zone = "ZONE";
        public static string ActiveFormat(string name) => name + " ACTIVE";
        public static string Out(int out_) => out_ + " OUT";
        public static string Ph(int value1, int phaseCount) => "PH " + value1 + "/" + phaseCount;
    }

    internal static class Settings
    {
        public static string SchemeCaption(string key) => key switch
        {
            "PORTAL" => "Portal", "STEEL" => "Steel", "ACE" => "Ace", "PHOSPHOR" => "Phosphor",
            "FIELD OPS" => "Field Ops", "AMBER CRT" => "Amber CRT", "GLASS MFD" => "Glass MFD",
            "NIGHT OPS" => "Night Ops", "CUSTOM" => "Custom", "TACTICAL" => "Tactical", _ => key,
        };
        public static string SelectedScheme(string name) => "Colour scheme · " + SchemeCaption(name);

        public const string AdCampsPerZone = "AD CAMPS PER ZONE";
        public const string AdaptiveFx = "ADAPTIVE FX";
        public const string AirfieldLights = "AIRFIELD LIGHTS";
        public const string AirfieldTower = "AIRFIELD TOWER";
        public const string AirframeCreaks = "AIRFRAME CREAKS";
        public const string AllChannel = "ALL CHANNEL";
        public const string AlliedFlights = "ALLIED FLIGHTS";
        public const string ArApproachTunnel = "AR APPROACH TUNNEL";
        public const string ArmorAssaultBonus = "ARMOR ASSAULT BONUS";
        public const string ArmourSmoke = "ARMOUR SMOKE";
        public const string AtmosHaze = "ATMOS HAZE";
        public const string AuroraSprites = "AURORA & SPRITES";
        public const string AutoLight = "Auto light";
        public const string AwacsComms = "AWACS COMMS";
        public const string Backdrops = "Backdrops";
        public const string BattleAudio = "BATTLE AUDIO";
        public const string BattleSaves = "Battle saves";
        public const string Beacons = "Beacons";
        public const string Board = "Board";
        public const string Boscali = "BOSCALI";
        public const string BuildingsPerZone = "BUILDINGS PER ZONE";
        public const string BurnDownShells = "BURN DOWN SHELLS";
        public const string CacheCleared = "Cache cleared.";
        public const string Cancel = "Cancel";
        public const string CanopyDroplets = "CANOPY DROPLETS";
        public const string CanopyMuffle = "CANOPY MUFFLE";
        public const string CanopyWind = "CANOPY WIND";
        public const string CentreAlerts = "Centre alerts";
        public const string ChaffKey = "CHAFF KEY";
        public const string CinematicBloom = "CINEMATIC BLOOM";
        public const string CinematicGrade = "CINEMATIC GRADE";
        public const string CityLights = "CITY LIGHTS";
        public const string ClearCache = "Clear cache";
        public const string ClearestSky = "CLEAREST SKY";
        public const string ClientReadOnlyShowingLiveServerRules = "CLIENT READ-ONLY · Showing live server rules controlled by the host.";
        public const string CloseRange = "CLOSE RANGE";
        public const string CloudQuality = "CLOUD QUALITY";
        public const string CockpitAlarms = "COCKPIT ALARMS";
        public const string CockpitPings = "COCKPIT PINGS";
        public const string CockpitVisor = "Cockpit visor";
        public const string Colour = "COLOUR";
        public const string ColourScheme = "Colour scheme";
        public const string ComfortMotion = "COMFORT MOTION";
        public const string Compat = "COMPAT";
        public const string ConfirmClear = "Confirm clear";
        public const string ConfirmLabel = "Confirm";
        public const string ConfirmReset = "Confirm reset";
        public const string Contrails = "CONTRAILS";
        public const string Contrast = "CONTRAST";
        public const string Controls = "Controls";
        public const string CouldNotDeleteThatSave = "Could not delete that save.";
        public const string Countermeasures = "COUNTERMEASURES";
        public const string Custom = "CUSTOM";
        public const string CustomGrade = "CUSTOM GRADE";
        public const string DamageSurfaces = "DAMAGE SURFACES";
        public const string DarkNights = "DARK NIGHTS";
        public const string DefenseScale = "DEFENSE SCALE";
        public const string Delete = "Delete";
        public const string DetailCap = "DETAIL CAP";
        public const string DoubleClickZoom = "DOUBLE-CLICK ZOOM";
        public const string DrawKey = "DRAW KEY";
        public const string DrawingLife = "DRAWING LIFE";
        public const string DustRunwayWake = "DUST & RUNWAY WAKE";
        public const string EffectStrength = "EFFECT STRENGTH";
        public const string EnemyAceHunts = "ENEMY ACE HUNTS";
        public const string EventPictures = "EVENT PICTURES";
        public const string ExpansionLink = "EXPANSION LINK";
        public const string ExtraOverlays = "EXTRA OVERLAYS";
        public const string ExtraShake = "EXTRA SHAKE";
        public const string FactoryReset = "Factory reset";
        public const string FactorySettingsRestored = "Factory settings restored.";
        public const string FarDetail = "FAR DETAIL";
        public const string FeedAndMap = "Feed and map";
        public const string FilmGrain = "FILM GRAIN";
        public const string FireIgnition = "FIRE IGNITION";
        public const string FireIntensity = "FIRE INTENSITY";
        public const string FlightAids = "Flight aids";
        public const string FogScale = "FOG SCALE";
        public const string FrontlineTactics = "FRONTLINE TACTICS";
        public const string FuelThrottleArcs = "Fuel & throttle arcs";
        public const string Fused = "FUSED";
        public const string Game = "GAME";
        public const string Garrisons = "GARRISONS";
        public const string GlassHue = "Glass hue";
        public const string GlassTint = "Glass tint";
        public const string GradeStrength = "GRADE STRENGTH";
        public const string GrowthInterval = "GROWTH INTERVAL";
        public const string GunAimAssist = "GUN AIM ASSIST";
        public const string ExpandSelection = "MAP RADIUS SELECT";
        public const string HalfResClouds = "HALF-RES CLOUDS";
        public const string HandMotion = "HAND MOTION";
        public const string HeadMotion = "HEAD MOTION";
        public const string HeadStrength = "HEAD STRENGTH";
        public const string HelmetVisor = "HELMET VISOR";
        public const string High = "HIGH";
        public const string HostAuthorityChangesApplyLiveToThe = "HOST AUTHORITY · Changes apply live to the session and autosave.";
        public const string HudNotices = "HUD NOTICES";
        public const string HudReactions = "HUD reactions";
        public const string IlsApproach = "ILS APPROACH";
        public const string ImmersionMaster = "IMMERSION MASTER";
        public const string ImpactScorch = "IMPACT SCORCH";
        public const string InfantryPerDrop = "INFANTRY PER DROP";
        public const string KellyS = "KELLY'S";
        public const string KellySLink = "KELLY'S LINK";
        public const string KeyHue = "Key hue";
        public const string Keys = "Keys";
        public const string LabelLife = "LABEL LIFE";
        public const string LampsAndGauges = "Lamps and gauges";
        public const string LensVignette = "LENS VIGNETTE";
        public const string LighterLogs = "LIGHTER LOGS";
        public const string Lightning = "LIGHTNING";
        public const string LinkChance = "LINK CHANCE";
        public const string LinkDiscipline = "LINK DISCIPLINE";
        public const string Load = "Load";
        public const string LockedHostOnly = "locked · host only";
        public const string LodCap = "LOD CAP";
        public const string Low = "LOW";
        public const string LowVis = "LOW-VIS";
        public const string MachBuffet = "MACH BUFFET";
        public const string Maintenance = "Maintenance";
        public const string MaintenanceFinishedWithWarnings = "Maintenance finished with warnings.";
        public const string MapDisplay = "Map display";
        public const string MapDrawing = "MAP DRAWING";
        public const string MapHoldKey = "QUICK MAP KEY";
        public const string OpsCallKey = "OPS CALL KEY";
        public const string MapInk = "MAP INK";
        public const string MapMarkers = "MAP MARKERS";
        public const string MapSymbols = "MAP SYMBOLS";
        public const string MarkKey = "MARK KEY";
        public const string MaxFireSites = "MAX FIRE SITES";
        public const string MaxNetworks = "MAX NETWORKS";
        public const string Medium = "MEDIUM";
        public const string MenuKey = "MENU KEY";
        public const string MfdNightGlow = "MFD NIGHT GLOW";
        public const string MissileBoom = "MISSILE BOOM";
        public const string MissileCam = "MISSILE CAM";
        public const string MissileFailures = "MISSILE FAILURES";
        public const string MissileLines = "Missile lines";
        public const string MotionAndSound = "Motion and sound";
        public const string MoveClashingKeys = "MOVE CLASHING KEYS";
        public const string MsaaCap = "MSAA CAP";
        public const string NearDetail = "NEAR DETAIL";
        public const string NearMissCrack = "NEAR-MISS CRACK";
        public const string NewsTicker = "NEWS TICKER";
        public const string NightVision = "NIGHT VISION";
        public const string NoSettingsArePublishedHereTheFeatures = "No settings are published here. The features that own them are not running in this session.";
        public const string NoShadows = "NO SHADOWS";
        public const string Noatmofx = "NOATMOFX";
        public const string NoatmofxLink = "NOATMOFX LINK";
        public const string NoatmofxSky = "NOATMOFX SKY";
        public const string NotInstalled = "not installed";
        public const string NothingInstalledForThisPage = "Nothing installed for this page.";
        public const string Notices = "Notices";
        public const string OceanWaves = "OCEAN WAVES";
        public const string Off = "OFF";
        public const string On = "ON";
        public const string Overlaps = "OVERLAPS";
        public const string PadOpensCMenu = "PAD OPENS C MENU";
        public const string PanelOpacity = "Panel opacity";
        public const string PilotBody = "PILOT BODY";
        public const string PilotBreathing = "PILOT BREATHING";
        public const string PilotLives = "PILOT LIVES";
        public const string PilotReflection = "PILOT REFLECTION";
        public const string PingLife = "PING LIFE";
        public const string PingSound = "PING SOUND";
        public const string QuickMapNorthUp = "QUICK MAP NORTH-UP";
        public const string QuickMapOpacity = "QUICK MAP OPACITY";
        public const string QuickMapOverlays = "QUICK MAP OVERLAYS";
        public const string QuickMapSize = "QUICK MAP SIZE";
        public const string QuietParkedAi = "QUIET PARKED AI";
        public const string RadialPresets = "RADIAL PRESETS";
        public const string Rain = "RAIN";
        public const string RainDensity = "RAIN DENSITY";
        public const string RainFx = "RAIN FX";
        public const string RainSound = "RAIN SOUND";
        public const string ReduceWingMotion = "Reduce wing motion";
        public const string ReducedFlashes = "REDUCED FLASHES";
        public const string Refresh = "Refresh";
        public const string RenderScale = "RENDER SCALE";
        public const string ResetTacBoard = "Reset TAC BOARD";
        public const string Resolution = "RESOLUTION";
        public const string RightDragTurns = "RIGHT-DRAG TURNS";
        public const string SamEmcon = "SAM EMCON";
        public const string Saturation = "SATURATION";
        public const string SaveBattle = "Save battle";
        public const string Scope = "SCOPE";
        public const string ScorePerPick = "SCORE PER PICK";
        public const string SeaSpray = "SEA SPRAY";
        public const string SectorRefresh = "SECTOR REFRESH";
        public const string SeparateSpeedbrake = "SEPARATE SPEEDBRAKE";
        public const string Server = "SERVER";
        public const string ShadowCap = "SHADOW CAP";
        public const string ShakeStrength = "SHAKE STRENGTH";
        public const string ShipAaRules = "SHIP AA RULES";
        public const string ShipDecoys = "SHIP DECOYS";
        public const string ShipHaze = "SHIP HAZE";
        public const string SinglePlayer = "single player";
        public const string Size = "Size";
        public const string SkipIdleSearch = "SKIP IDLE SEARCH";
        public const string SkyOptics = "SKY OPTICS";
        public const string SleepFarUnits = "SLEEP FAR UNITS";
        public const string SpeedbrakeKey = "SPEEDBRAKE KEY";
        public const string StoresAndPower = "Stores and power";
        public const string StormiestSky = "STORMIEST SKY";
        public const string StrikeSuppression = "STRIKE SUPPRESSION";
        public const string SunGlare = "SUN GLARE";
        public const string SunShafts = "SUN SHAFTS";
        public const string Superevents = "SUPEREVENTS";
        public const string SurfaceWakes = "SURFACE WAKES";
        public const string System = "SYSTEM";
        public const string SystemsBlock = "Systems block";
        public const string TacBoard = "Tac board";
        public const string TacBoardNotInstalled = "TAC BOARD not installed.";
        public const string TacBoardOptionsResetToDefaults = "TAC BOARD options reset to defaults.";
        public const string TacBoardParts = "Tac board parts";
        public const string TacBoardUpper = "TAC BOARD";
        public const string TacticalCursor = "TACTICAL CURSOR";
        public const string TailFinPaint = "TAIL FIN PAINT";
        public const string TargetCam = "TARGET CAM";
        public const string ChaseCam = "CHASE CAM";
        public const string TemporalClouds = "TEMPORAL CLOUDS";
        public const string TerrainGhost = "TERRAIN GHOST";
        public const string TerrainImage = "TERRAIN IMAGE";
        public const string TerrainSnow = "TERRAIN SNOW";
        public const string TerrainWetPass = "TERRAIN WET PASS";
        public const string TextEdge = "Text edge";
        public const string TgtPreset1 = "TGT PRESET 1";
        public const string TgtPreset2 = "TGT PRESET 2";
        public const string TgtPreset3 = "TGT PRESET 3";
        public const string ThinFarTracers = "THIN FAR TRACERS";
        public const string ThisPilot = "THIS PILOT";
        public const string Title = "Settings";
        public const string TrackFog = "TRACK FOG";
        public const string TrackMemory = "TRACK MEMORY";
        public const string Turbulence = "TURBULENCE";
        public const string TurnSpeed = "TURN SPEED";
        public const string UiVolume = "UI volume";
        public const string UiplusHud = "UIPLUS HUD";
        public const string UiplusLink = "UIPLUS LINK";
        public const string Ultra = "ULTRA";
        public const string Unavailable = "unavailable";
        public const string UrbanBattles = "URBAN BATTLES";
        public const string UrbanSiege = "URBAN SIEGE";
        public const string Value2x = "2X";
        public const string Value3dRelief = "3D RELIEF";
        public const string Value4x = "4X";
        public const string Vapour = "VAPOUR";
        public const string Visor = "Visor";
        public const string VisorFrame = "Visor frame";
        public const string VisorPowerOn = "Visor power-on";
        public const string VisorReactions = "Visor reactions";
        public const string VisorSound = "Visor sound";
        public const string VisorSway = "Visor sway";
        public const string VisualPresets = "Visual presets";
        public const string Visuals = "Visuals";
        public const string VoiceWarnings = "VOICE WARNINGS";
        public const string Warmth = "WARMTH";
        public const string WeatherLink = "WEATHER LINK";
        public const string White = "WHITE";
        public const string WindVariability = "WIND VARIABILITY";
        public const string WingOnly = "WING ONLY";
        public const string WingPanel = "Wing panel";
        public const string WingTargets = "WING & TARGETS";
        public const string WorldMarkers = "World markers";
        public const string WorldRules = "World rules";
        public const string ZoomStep = "ZOOM STEP";
        public static string Deleted(string value) => "Deleted " + value + ".";
        public static string Locked(string help) => "LOCKED · " + help;
        public static string OptionsResetToDefaults(string name) => name + " options reset to defaults.";
        public static string Preset(string value) => "PRESET: " + value;
        public static string PressAKeyEscKeeps(string key) => "PRESS A KEY (ESC KEEPS " + key + ")";
        public static string Reset(string value) => "Reset " + value;
    }

    internal static class Squadron
    {
        public const string SavedPilot = "Saved pilot";
        public const string RecordPending = "Record pending";
        public const string NoSquadron = "No squadron";
        public const string AircraftFallback = "Aircraft";
        public const string KilledInAction = "KIA";
        public static string PilotGeneration(string number) => "Gen " + number;

        public const string Ace = "ACE";
        public const string AceBonus = "ACE BONUS";
        public const string AceWatch = "Ace watch";
        public const string Airborne = "AIRBORNE";
        public const string Airframe = "AIRFRAME";
        public const string All = "ALL";
        public const string Art = "ART";
        public const string BoscaliSummer = "BOSCALI SUMMER";
        public const string Card = "CARD";
        public const string Colour = "COLOUR";
        public const string CommitGrade = "COMMIT AUTHORIZATION";
        public const string Condition = "CONDITION";
        public const string ContrastLowMarkMayNotRead = "CONTRAST LOW · MARK MAY NOT READ";
        public const string ContrastOkReadsAtDistance = "CONTRAST OK · READS AT DISTANCE";
        public const string Deaths = "DEATHS";
        public const string Debug = "DEBUG";
        public const string DebugBypassEveryGradeOpen = "DEBUG BYPASS · EVERY GRADE OPEN";
        public const string Disabled = "DISABLED";
        public const string Extreme = "EXTREME";
        public const string Field = "FIELD";
        public const string FitToFly = "Fit to fly";
        public const string FlightLog = "Flight log";
        public const string FlyNext = "FLY NEXT";
        public const string FliesNext = "FLIES NEXT";
        public const string FreeEarned = "FREE / EARNED";
        public const string Fuel = "FUEL";
        public const string Generated = "GENERATED";
        public const string Ground = "GROUND";
        public const string High = "HIGH";
        public const string HuntActiveLabel = "Hunt active";
        public const string Inactive = "INACTIVE";
        public const string Ink = "INK";
        public const string InsigniaSquadronNameAndFinPaintAre = "Insignia, squadron name and fin paint are local cosmetics; nothing is uploaded.";
        public const string Kneeboard = "Kneeboard";
        public const string Landed = "LANDED";
        public const string Layers = "Layers";
        public const string LifeMode = "LIFE MODE";
        public const string Low = "LOW";
        public const string LowVis = "LOW-VIS";
        public const string Mark = "MARK";
        public const string Max = "MAX";
        public const string Mission = "MISSION";
        public const string Mod = "MOD";
        public const string Next = "Next ›";
        public const string NextPick = "NEXT PICK";
        public const string NoAceWingsOnRecord = "NO ACE WINGS ON RECORD";
        public const string NoAircraft = "NO AIRCRAFT";
        public const string NoArt = "NO ART";
        public const string NoGradeSelected = "NO AUTHORIZATION SELECTED";
        public const string NoPickInHand = "NO PICK IN HAND";
        public const string NoPngFilesInTheBoscalisummerEmblems = "No PNG files in the BoscaliSummer\\Emblems config folder.";
        public const string NoSavedPilotsYetOpenStudioIn = "No saved pilots yet.";
        public const string NoAuthorizations = "NO AUTHORIZATIONS";
        public const string NoUnspentPickFlyCaptureOrRescue = "No unspent pick.";
        public const string NewRandomPilot = "NEW RANDOM PILOT";
        public const string NextWarRandom = "A new random pilot flies your next war.";
        public const string NoVisual = "NO VISUAL";
        public const string Number = "NUMBER";
        public const string Off = "OFF";
        public const string OneLife = "ONE LIFE";
        public const string Paint = "PAINT";
        public const string PickLedger = "Authorization picks";
        public const string PickSent = "PICK SENT";
        public const string Pilot = "PILOT";
        public const string PilotLabel = "Pilot";
        public const string Previous = "‹ Previous";
        public const string ProofSheet = "Proof sheet";
        public const string Rank = "RANK";
        public const string Respawning = "RESPAWNING";
        public const string Roll = "ROLL";
        public const string SaveKeeps = "A save keeps name, callsign, voice, background, look and service record. Rank, skills and authorizations start over each war.";
        public const string SavePilot = "SAVE PILOT";
        public const string Saved = "SAVED";
        public const string Score = "SCORE";
        public const string Second = "SECOND";
        public const string Severe = "SEVERE";
        public const string Shape = "SHAPE";
        public const string Sortie = "SORTIE";
        public const string Split = "SPLIT";
        public const string SquadronInsignia = "Squadron insignia";
        public const string SquadronName = "SQUADRON NAME";
        public const string SquadronTheWingModuleIsOff = "SQUADRON · THE WING MODULE IS OFF";
        public const string TargetNormalOperations = "Target: Normal operations";
        public const string TheGradeBeforeItIsNotCommitted = "The grade before it is not committed yet.";
        public const string Trim = "TRIM";
        public const string WaitingForTheHost = "WAITING FOR THE HOST";
        public const string WingNoLongerActive = "Wing no longer active";
        public const string Written = "WRITTEN";
        public const string YourPilot = "Your pilot";
        public static string Alive(string value1, string value2) => value1 + " / " + value2 + " alive";
        public static string G(string lane, string value2, string value3) => lane + " · G" + value2 + " · " + value3;
        public static string Grade(string value) => "GRADE " + value;
        public static string HuntActive(string aceSummary) => "Hunt active · " + aceSummary;
        public static string R(string pilotTitle, string value2) => pilotTitle + " · R" + value2;
        public static string Target(string targetName) => "Target: " + targetName;
        public static string TheMarkIsCloseInToneTo(string set) => set + " The mark is close in tone to its field and may not read at distance.";
        public static string FliesNextWar(string value) => value + " flies as you from the next war.";
    }

    internal static class Targets
    {
        public const string AirClass = "AIR";
        public const string BuildingClass = "BLD";
        public const string GroundClass = "GND";
        public const string MissileClass = "MSL";
        public const string ShipClass = "SHP";
        public const string AZ0914Characters = "A-Z 0-9, 14 characters";
        public const string All = "All";
        public const string ApplyAProfileFirstThenPickIts = "APPLY A PROFILE FIRST, THEN PICK ITS KEY";
        public const string Cancel = "CANCEL";
        public const string Confirm = "CONFIRM";
        public const string ContactNotAvailableToTheTargetList = "CONTACT NOT AVAILABLE TO THE TARGET LIST";
        public const string DeleteCancelled = "Delete cancelled";
        public const string DeleteCancelledUpper = "DELETE CANCELLED";
        public const string EditCancelled = "EDIT CANCELLED";
        public const string FilterReset = "Filter reset";
        public const string Friendly = "FRIENDLY";
        public const string Hostile = "HOSTILE";
        public const string InReach = "In reach";
        public const string NameRequiredAZ0914 = "NAME REQUIRED: A-Z, 0-9, 14 CHARACTERS";
        public const string NoChange = "NO CHANGE";
        public const string NoDatalinkContacts = "No datalink contacts";
        public const string NoKey = "NO KEY";
        public const string NoTargetsHeld = "No targets held";
        public const string Profile = "Profile";
        public const string RenameRejectedNameInUseOrReserved = "RENAME REJECTED. NAME IN USE OR RESERVED";
        public const string SaveTheFilterAs = "SAVE THE FILTER AS";
        public const string Unit = "UNIT";
        public const string Unknown = "UNKNOWN";
        public const string UnknownTarget = "UNKNOWN TARGET";
        public const string Value100Km = "100 km";
        public const string Value10Km = "10 km";
        public const string Value25Km = "25 km";
        public const string Value50Km = "50 km";
        public const string WaitingForTargetFilters = "WAITING FOR TARGET FILTERS";
        public const string WaitingForTheTargetFilters = "Waiting for the target filters.";
        public static string Added(string value) => "ADDED " + value;
        public static string Applied(string name) => "APPLIED " + name;
        public static string DeletePressDeleteAgain(string name) => "DELETE " + name + "? PRESS DELETE AGAIN";
        public static string Deleted(string name) => "DELETED " + name;
        public static string Dropped(string value) => "DROPPED " + value;
        public static string ExistsUseOverwriteToReplaceIt(string name) => name + " EXISTS";
        public static string GroupTheFilterAllowsNoneOfIts(int value) => "GROUP " + value + ": THE FILTER ALLOWS NONE OF ITS TARGETS";
        public static string IsABuiltInProfileName(string name) => name + " IS A BUILT-IN PROFILE NAME";
        public static string KeyFreed(string key) => "KEY " + key + " FREED";
        public static string KeyIsUnassignedAssignOnFilterTab(int value) => "Key " + value + " is unassigned";
        public static string Km(string value) => value + " km";
        public static string LibraryFullMaxDeleteOneFirst(int maxCustomPresets) => "LIBRARY FULL (" + maxCustomPresets + " MAX)";
        public static string OnKey(string selectedPreset, string key) => selectedPreset + " ON KEY " + key;
        public static string Overwrote(string name) => "OVERWROTE " + name;
        public static string RecalledTargetsFromGroup(int recalled, int value2) => "RECALLED " + recalled + " TARGETS FROM GROUP " + value2;
        public static string RenameFormat(string name) => "RENAME " + name;
        public static string RenamedTo(string name) => "RENAMED TO " + name;
        public static string Saved(int count, int maxCustomPresets) => count + " / " + maxCustomPresets + " SAVED";
        public static string SavedFormat(string name) => "SAVED " + name;
        public static string SavedProfileMissing(string name) => "Saved profile " + name + " missing";
        public static string StoredTargetsInGroup(int count, int value2) => "STORED " + count + " TARGETS IN GROUP " + value2;
    }

    internal static class Theater
    {
        public const string Active = "ACTIVE";
        public const string AiGeneral = "AI in command";
        public const string Appoint = "APPOINT";
        public const string BalanceOfForces = "Balance of forces";
        public const string Balanced = "BALANCED";
        public const string Careful = "CAREFUL";
        public const string Co = "CO";
        public const string Commander = "Commander";
        public const string DoctrineUpper = "DOCTRINE";
        public const string Enact = "ENACT";
        public const string JoinAFactionToCommand = "JOIN A FACTION TO COMMAND";
        public const string JoinAFactionToCommandItsWar = "JOIN A FACTION TO COMMAND ITS WAR";
        public const string NoFaction = "No faction";
        public const string ReadOnly = "Read only";
        public const string ReadOnlyLivingWarOff = "Read only · living war is off in this mission";
        public const string LivingWarOffStrWatches = "Living war is off in this mission. Turn on LIVING WAR in Mission Control, or play WarBox, to command.";
        public const string Release = "HAND TO AI";
        public const string Rush = "RUSH";
        public const string TakeSeat = "TAKE COMMAND";
        public const string Tempo = "TEMPO";
        public const string TheaterInactive = "THEATER INACTIVE";
        public const string TheaterOffline = "Theater offline";
        public const string TheaterWarNotActive = "THEATER WAR NOT ACTIVE";
        public const string Them = "Them";
        public const string Title = "Theater";
        public const string TitleUpper = "THEATER";
        public const string Us = "Us";
        public const string War = "WAR";
        public static string SeatHeldBy(string value) => "Seat held by " + value + ".";
    }

    internal static class Weather
    {
        public const string NoActiveHazards = "No active hazards";
        public static string NextTransition(string value, string description) => value + "  ·  " + description;
        public const string RainDry = "Dry";
        public const string ChanceOfRain = "Chance of rain";
        public const string ChanceOfSnow = "Chance of snow";
        public const string SnowNow = "Snow";
        public const string HeavyRainNow = "Heavy rain";
        public const string ShowersNow = "Showers";
        public static string CeilingSummary(string metres, string sky, string visibility) => $"Ceiling {metres} m {sky} · {visibility}";
        public const string PinnedTileSuffix = " · SET";
        public const string OverheadTileSuffix = " · OVERHEAD";
        public static string SkyTile(string name, int number, string code, string state) => name + "\n#" + number + " · " + code + state;
        public const string SquallLineTile = "SQUALL LINE", SupercellTile = "SUPERCELL", EyewallTile = "EYEWALL", WaveTile = "WAVE CLOUDS", FogBankTile = "FOG BANK";
        public const string AirDensity = "AIR DENSITY";
        public const string AlongTheWind = "ALONG THE WIND";
        public const string AutoMissionWeather = "AUTO\nMISSION WEATHER";
        public const string Broken = "broken";
        public const string BrokenLabel = "Broken";
        public const string CameraUnavailable = "Camera unavailable";
        public const string Clear = "clear";
        public const string ClearLabel = "Clear";
        public const string ClearUpper = "CLEAR";
        public const string CloudProfile = "Cloud profile";
        public const string Clouds = "Clouds";
        public const string ConsoleButton = "CONSOLE";
        public const string Cover = "COVER";
        public const string Daylight = "daylight";
        public const string Env = "ENV";
        public const string Fair = "Fair";
        public const string Few = "few";
        public const string FlightCategory = "FLIGHT CATEGORY";
        public const string Fog = "FOG";
        public const string Gusts = "GUSTS";
        public const string Held = "HELD";
        public const string HeldTapePaused = "Held · Tape paused";
        public const string High = "HIGH";
        public const string HostAllPlayers = "HOST // ALL PLAYERS";
        public const string Icing = "ICING";
        public const string Lightning = "LIGHTNING";
        public const string Low = "LOW";
        public const string Low0 = "Low · 0%";
        public const string Metar = "METAR";
        public const string Mid = "MID";
        public const string Moon = "MOON";
        public const string NA = "N/A";
        public const string NewMoon = "new moon";
        public const string NextChange = "NEXT CHANGE";
        public const string Night = "night";
        public const string NoFrontNear = "NO FRONT NEAR";
        public const string NoMissionLoaded = "NO MISSION LOADED";
        public const string NoSkyYet = "NO SKY YET";
        public const string Now = "Now";
        public const string OpenConsoleTip = "Open or close the Met Office weather console (Ctrl+O).";
        public const string Outlook = "Outlook";
        public const string Overcast = "overcast";
        public const string OvercastLabel = "Overcast";
        public const string PolarDay = "polar day";
        public const string PolarNight = "polar night";
        public const string Rain = "RAIN";
        public const string RainLabel = "Rain";
        public const string ReRoll = "RE-ROLL";
        public const string ReadOnly = "READ ONLY";
        public const string Scattered = "scattered";
        public const string ScatteredLabel = "Scattered";
        public const string Shear = "SHEAR";
        public const string Showers = "Showers";
        public const string SkyOverhead = "SKY OVERHEAD";
        public const string SkySetByTheHostOneSky = "SKY SET BY THE HOST · ONE SKY EVERYWHERE, NO FRONTS";
        public const string Snow = "Snow";
        public const string Steady = "steady";
        public const string Storm = "Storm";
        public const string StormRisk = "Storm risk";
        public const string Sun = "SUN";
        public const string Sunrise = "sunrise";
        public const string Sunset = "sunset";
        public const string System = "SYSTEM";
        public const string TapePaused = "tape paused";
        public const string Title = "Weather";
        public const string Twilight = "twilight";
        public const string Unavailable = "unavailable";
        public const string Upwind150Km = "UPWIND 150 KM";
        public const string Value150KmDownwind = "150 KM DOWNWIND";
        public const string Visibility = "VISIBILITY";
        public const string VisibilityNA = "visibility N/A";
        public const string Waning = "waning";
        public const string Waxing = "waxing";
        public const string WeatherConsole = "WEATHER CONSOLE";
        public const string Wind = "WIND";
        public const string WindFronts = "WIND & FRONTS";
        public const string You = "YOU";
        public static string AirAtCamera(string air) => "Air at camera · " + air;
        public static string BaseKm(string baseKm) => "Base " + baseKm + " km";
        public static string C(string value) => value + "°C";
        public static string CloudMoisture(string value1, string fall, string value3, string value4) => "Cloud " + value1 + " · " + fall + " " + value3 + " · Moisture " + value4;
        public static string H(int value) => "+" + value + " h";
        public static string HeldCtrlO(string name) => "Held (Ctrl+O) · " + name;
        public static string KgM3(string value) => value + " kg/m³";
        public static string Km(string value1, string value2) => value1 + " KM " + value2;
        public static string KmFormat(int value) => value + " KM";
        public static string KmFormat2(string value) => value + " km";
        public static string Kt(string value) => value + " kt";
        public static string M(int minutes) => "+" + minutes + " m";
        public static string Overhead(string skyRole) => "OVERHEAD · " + skyRole;
        public static string Pattern(string value) => "PATTERN · " + value;
        public static string SlKgM(int slPct, string value2) => slPct + "% SL · " + value2 + " kg/m³";
        public static string Tape(string story) => "Tape · " + story;
        public static string Turb(string value) => "Turb " + value;
        public static string VisibilityKm(string value) => "visibility " + value + " km";
        public static string YouM(string value) => "You " + value + " m";
    }

    internal static class Wing
    {
        public const string NoWing = "No wing";
        public static string WingLink(bool stale, string count) => (stale ? "Link lost · " : "Client · host's ") + count;
        public static string WingReadiness(string members, string capacity, string airborne, string inbound) =>
            members + " / " + capacity + " · " + airborne + " airborne" + (inbound == null ? "" : " · " + inbound + " inbound");

        public const string CallWingman = "Call wingman";
        public const string AwaitingHost = "Awaiting host";
        public const string NoWingmen = "No wingmen";
        public static string CallAtPrice(string price) => CallWingman + " · " + price;
        public const string Action = "ACTION";
        public const string AddPointsFirst = "Add points first";
        public const string Adopt = "ADOPT";
        public const string AdoptUpper = "ADOPT?";
        public const string Air = "AIR";
        public const string AirSar = "AIR SAR";
        public const string AircraftUpper = "AIRCRAFT";
        public const string Airframes = "AIRFRAMES";
        public const string All = "ALL";
        public const string AllClear = "ALL CLEAR";
        public const string AllShapes = "ALL SHAPES ›";
        public const string AlreadyAsCloseAsThisShapeGoes = "Already as close as this shape goes";
        public const string AlreadyAsWideAsThisShapeGoes = "Already as wide as this shape goes";
        public const string Altitude = "ALTITUDE";
        public const string AmmoMin = "AMMO MIN";
        public const string AnotherMapToolIsArmedCancelIt = "Another map tool is armed. Cancel it first";
        public const string AnyField = "ANY FIELD";
        public const string ApOff = "AP OFF";
        public const string Apply = "APPLY";
        public const string Area = "AREA";
        public const string Assigned = "ASSIGNED";
        public const string Auto = "AUTO";
        public const string AutopilotDisengaged = "AUTOPILOT DISENGAGED";
        public const string AutopilotUnavailable = "Autopilot unavailable";
        public const string AutopilotUnavailableUpper = "AUTOPILOT UNAVAILABLE";
        public const string AvailableAircraft = "Available aircraft";
        public const string Bingo = "BINGO";
        public const string Bio = "BIO";
        public const string Both = "BOTH";
        public const string Break = "BREAK";
        public const string Buster = "BUSTER";
        public const string Callsign = "CALLSIGN";
        public const string Cancel = "CANCEL";
        public const string Clear = "CLEAR";
        public const string ClearAgainToStopTheRunningPlan = "CLEAR again to stop the running plan and drop it";
        public const string ClearLabel = "Clear";
        public const string ClearPng = "CLEAR PNG";
        public const string ClickAPointRowFirst = "Click a point row first";
        public const string Clone = "CLONE";
        public const string Close = "CLOSE";
        public const string CouldNotSaveYourProfilesSeeThe = "Could not save your profiles. See the log";
        public const string Cover = "COVER";
        public const string CrewBase = "CREW & BASE";
        public const string CustomUpper = "CUSTOM";
        public const string DelPt = "DEL PT";
        public const string Delete = "DELETE";
        public const string DeleteUpper = "DELETE?";
        public const string Dmg = "DMG";
        public const string Draw = "DRAW";
        public const string EditLoadout = "EDIT LOADOUT";
        public const string EditedMark = "EDITED";
        public const string Empty = "EMPTY";
        public const string EngagementTune = "Engagement tune";
        public const string Equipment = "EQUIPMENT";
        public const string ErrorState = "Error · state";
        public const string Essential = "ESSENTIAL";
        public const string Export = "EXPORT";
        public const string ExportFailedSeeTheLog = "EXPORT failed. See the log";
        public const string Family = "Family";
        public const string Favourites = "Favourites";
        public const string FitFuel = "Fit & fuel";
        public const string FlightMode = "Flight mode";
        public const string FlyNext = "FLY NEXT";
        public const string FliesNext = "FLIES NEXT";
        public const string Folder = "FOLDER";
        public const string Form = "Form";
        public const string FormationAllShapes = "Formation · All shapes";
        public const string FplnArmed = "[FPLN // ARMED]";
        public const string FplnStandby = "[FPLN // STANDBY]";
        public const string Fuel = "FUEL";
        public const string FuelMin = "FUEL MIN";
        public const string Full = "FULL";
        public const string Funds = "FUNDS";
        public const string Gate = "GATE";
        public const string Generate = "GENERATE";
        public const string Ground = "GROUND";
        public const string Gun = "GUN";
        public const string Hardpoints = "Hardpoints";
        public const string Here = "HERE";
        public const string HideCommandReference = "HIDE COMMAND REFERENCE";
        public const string Hold = "HOLD";
        public const string HoldSlot = "HOLD SLOT";
        public const string HostOnly = "Host only";
        public const string Identity = "Identity";
        public const string Import = "IMPORT";
        public const string Joker = "JOKER";
        public const string K = "K";
        public const string LaunchBase = "Launch base";
        public const string LaunchFrom = "LAUNCH FROM";
        public const string Lead = "LEAD";
        public const string Livery = "LIVERY";
        public const string LoadPng = "LOAD PNG";
        public const string LocalSar = "LOCAL SAR";
        public const string Look = "Look";
        public const string Loop = "LOOP";
        public const string MapToolCancelled = "Map tool cancelled";
        public const string Members = "Members";
        public const string Missile = "MISSILE";
        public const string MyAutopilot = "My autopilot";
        public const string Name = "NAME";
        public const string Nav = "NAV";
        public const string Nearest = "NEAREST";
        public const string Never = "NEVER";
        public const string New = "NEW";
        public const string NoAG = "NO A-G";
        public const string NoAirframe = "NO AIRFRAME";
        public const string NoMembers = "No members";
        public const string NoRibbons = "NO RIBBONS";
        public const string NoneListed = "NONE LISTED";
        public const string Off = "OFF";
        public const string On = "ON";
        public const string Once = "ONCE";
        public const string OpenSupply = "OPEN SUPPLY";
        public const string OpenTheMapToPlaceOrders = "Open the map to place orders";
        public const string OrdersAreHostOnlyForNow = "Orders are host only for now";
        public const string Overrides = "Overrides";
        public const string Pilot = "Pilot";
        public const string PilotCrew = "Pilot & crew";
        public const string PilotPerks = "Pilot perks";
        public const string PilotUpper = "PILOT";
        public const string PingPong = "PING-PONG";
        public const string PlanRunning = "Plan running";
        public const string PngPortrait = "PNG PORTRAIT";
        public const string PngPortraitDroppedTheSteppedLookIs = "PNG portrait dropped. The stepped look is back";
        public const string Press = "PRESS";
        public const string Problem = "PROBLEM";
        public const string ProgressionOff = "PROGRESSION OFF";
        public const string Pt = "PT";
        public const string Queue = "Queue";
        public const string Radio = "RADIO";
        public const string Random = "RANDOM";
        public const string Recruit = "RECRUIT";
        public const string Refit = "REFIT";
        public const string Rejoin = "REJOIN";
        public const string Release = "RELEASE";
        public const string ReleaseEveryWingmanToTheGameS = "Release every wingman to the game's AI? Press DISMISS again";
        public const string Requisition = "REQUISITION";
        public const string Revert = "REVERT";
        public const string RightClickAPointOnTheMap = "Right-click a point on the map · Shift adds";
        public const string RightClickAnAreaOnTheMap = "Right-click an area on the map · drag sets radius";
        public const string RightClickAnEnemyOnTheMap = "Right-click an enemy on the map";
        public const string RightClickAnEnemyOnTheMapLabel = "Right-click an enemy on the map · Shift adds";
        public const string RightClickTheMapToAddPoints = "Right-click the map to add points";
        public const string Roster = "ROSTER";
        public const string Route = "Route";
        public const string Rtb = "RTB";
        public const string Run = "Run";
        public const string Save = "SAVE";
        public const string SaveNew = "SAVE NEW";
        public const string SavePng = "SAVE PNG";
        public const string SavedProfiles = "Saved profiles";
        public const string Scope = "SCOPE";
        public const string SelectTheWingmenToDetach = "Select the wingmen to detach";
        public const string SendToWing = "SEND TO WING";
        public const string ServiceBio = "Service bio";
        public const string Shape = "Shape";
        public const string Shapes = "Shapes";
        public const string ShowCommandReference = "SHOW COMMAND REFERENCE";
        public const string Silent = "SILENT";
        public const string SkipLeg = "SKIP LEG";
        public const string Sortie = "SORTIE";
        public const string Spacing = "Spacing";
        public const string Speed = "SPEED";
        public const string Srt = "SRT";
        public const string Stack = "STACK";
        public const string Standby = "Standby";
        public const string Station = "Station";
        public const string Status = "STATUS";
        public const string Stores = "STORES";
        public const string Studio = "STUDIO";
        public const string Tgt = "TGT";
        public const string TheDraftIsEmpty = "The draft is empty";
        public const string ThePlanIsRunningClearOnOrders = "The plan is running.";
        public const string TheRouteIsFull16Points = "The route is full (16 points)";
        public const string TheScopeHasNoRouteLegTo = "The scope has no route leg to skip";
        public const string TheWmcCouldNotInstallOnThe = "The WMC could not install on the map's bezel. See the log.";
        public const string Title = "Wing";
        public const string TitleUpper = "WING";
        public const string Unassigned = "UNASSIGNED";
        public const string Undo = "UNDO";
        public const string Update = "UPDATE";
        public const string Value12Km = "12 KM";
        public const string Value1StationEmptiedTheNewStoreBlocks = "1 station emptied. The new store blocks it";
        public const string Value6Km = "6 KM";
        public const string Waypoint = "Waypoint";
        public const string WholeWing = "Whole wing";
        public const string Win = "WIN";
        public const string WingCommandIsNotReady = "Wing Command is not ready";
        public const string WingKey = "WING KEY";
        public const string WingKey16 = "Wing key + 1-6";
        public const string WingProfile = "Wing profile";
        public const string WingRules = "Wing rules";
        public const string WmcOrdersAreHostOnlyForNow = "WMC orders are host only for now";
        public const string You = "YOU";
        public const string YourLoadout = "YOUR LOADOUT";
        public static string AdoptAircraftForPressAdoptAgain(string value1, string value2) => "Adopt " + value1 + " aircraft for " + value2 + "? Press ADOPT again";
        public static string Aircraft(string value) => value + " AIRCRAFT";
        public static string Armed(string value) => "Armed: " + value;
        public static string CouldNotDischarge(string callsign) => "Could not discharge " + callsign;
        public static string CouldNotRecruit(string callsign) => "Could not recruit " + callsign;
        public static string Custom(string scopeLabel) => scopeLabel + " · CUSTOM";
        public static string DeleteAgainToDelete(string name) => "DELETE again to delete " + name;
        public static string Deleted(string name) => "Deleted " + name;
        public static string DeletedFromTheSavedPilots(string callsign) => "Deleted " + callsign + " from the saved pilots";
        public static string DischargeFromThisMissionPressDischargeAgain(string callsign) => "Discharge " + callsign + " from this mission? Press DISCHARGE again";
        public static string DischargedFromThisMission(string callsign) => "Discharged " + callsign + " from this mission";
        public static string ElementErrorState(string value) => "Element " + value + " · error · state";
        public static string FavouritesElement(string value) => "Favourites · Element " + value;
        public static string FuelFormat(string value1, int fuel) => value1 + " · " + fuel + " % FUEL";
        public static string HdgGridM(string value1, string value2) => "HDG " + value1 + "   GRID " + value2 + " M";
        public static string IsOnWingKey(string name, int value2) => name + " is on wing key + " + value2;
        public static string Km(string pts, string value2) => pts + " · " + value2 + " km";
        public static string LaneIsFull12Steps(string value) => "Lane " + value + " is full (12 steps)";
        public static string LaunchFromFormat(string value) => "Launch from " + value;
        public static string M(string value) => value + " m";
        public static string MFormat(string value) => value + " M";
        public static string Mixed(string scopeLabel) => scopeLabel + " · MIXED";
        public static string Plan(string value) => "Plan: " + value;
        public static string PointAdded(int count) => "Point " + count + " added";
        public static string PortraitFor(string callsign) => "Portrait for " + callsign;
        public static string PortraitLoadedFor(string callsign) => "Portrait loaded for " + callsign;
        public static string PortraitSaved(string value) => "Portrait saved: " + value;
        public static string QueuedOnRunStartsTheQueue(string value1, string value2, int count) => "Queued " + value1 + " on " + value2 + " (" + count + ")";
        public static string RecruitedForThisMission(string callsign) => "Recruited " + callsign + " for this mission";
        public static string S(int value) => "S" + value;
        public static string SaveThePortraitOf(string callsign) => "Save the portrait of " + callsign;
        public static string Saved(string name) => "Saved " + name;
        public static string Slot(int value) => "SLOT " + value;
        public static string StationsEmptiedTheNewStoreBlocksThem(string value) => value + " stations emptied. The new store blocks them";
        public static string TheProfileListIsFullFormat(int maxStances) => "The profile list is full (" + maxStances + ")";
        public static string UpdateFormat(string name) => "UPDATE " + name;
        public static string Updated(string name) => "Updated " + name;
        public static string W(int value) => "W+" + value;
        public static string FliesNextWar(string callsign) => callsign + " flies as you from the next war";
    }

    internal static class ChartReadout
    {
        public const string Lost = "Lost";
        public const string Moving = "Moving";
        public const string Resupplying = "Resupplying";
        public const string Tasked = "Tasked";
        public const string Active = "Active";
        public const string Cooldown = "Cooling down";
        public const string Ready = "Ready";

        public static string ContactDetail(string name, string detail) => name + " \u00b7 " + detail;
        public static string Ground(string control, int elevation) => control + " \u00b7 " + elevation + " m";
        public static string View(int heading, float zoom) => "View " + heading.ToString("000") + "\u00b0 \u00b7 " + zoom.ToString("0.0") + "\u00d7";

        public const string FundsUnavailable = "Faction funds unavailable";
        public static string Funds(string money) => "Faction funds " + money;

        private static string Sites(int count) => count == 1 ? "1 site" : count + " sites";

        public static string Site(string name, int tier, string state, string action, int seconds = 0)
        {
            string site = tier < 0 ? name : name + " T" + tier;
            if (seconds > 0) state += " " + seconds + "s";
            return string.IsNullOrEmpty(action) ? site + " \u00b7 " + state :
                site + " \u00b7 " + state + " \u00b7 " + action;
        }

        public const string YourFob = "Your FOB";
        public const string FriendlyFob = "Friendly FOB";
        public const string EnemyFob = "Enemy FOB";
        public const string FobOnline = "Online";
        public const string FobSettingUp = "Setting up";
        public const string FobMoving = "Moving";
        public const string FobWrecked = "All modules lost";
        public const string OpenGround = "Open ground";

        public static string Trucks(int count) => count == 1 ? "1 truck inbound" : count + " trucks inbound";
        public static string Eta(int seconds) => "ETA " + seconds / 60 + ":" + (seconds % 60).ToString("00");

        public static string Fob(string whose, string zone, string state, string progress) =>
            whose + " \u00b7 " + zone + (string.IsNullOrEmpty(state) ? "" : " \u00b7 " + state) +
            (string.IsNullOrEmpty(progress) ? "" : " \u00b7 " + progress);

        public static string OpsSummary(int bases, int sites, int missions, int links, int launch, bool pending)
        {
            if (launch > 0) return "Satellite ascending \u00b7 Orbit in " + launch + "s";
            if (bases + sites + missions + links == 0 && !pending) return "No operations in view";
            string fobs = bases == 1 ? "1 FOB" : bases + " FOBs";
            if (bases > 0 && sites + missions + links == 0 && !pending) return fobs;
            string line = Sites(sites) + " \u00b7 " + (missions == 1 ? "1 mission" : missions + " missions");
            if (bases > 0) line = fobs + " \u00b7 " + line;
            if (links > 0) line += " \u00b7 " + (links == 1 ? "1 link" : links + " links");
            return pending ? line + " \u00b7 Next pass dashed" : line;
        }
    }
}
