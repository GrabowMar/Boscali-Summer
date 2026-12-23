using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;
    internal enum GearPhase : byte { None, Up, Down, Extending, Retracting }

    internal enum ViewKind : byte { Other, Cockpit, Orbit }

    internal enum StationClass : byte { Other, Gun, Missile, Agm, Bomb, Turret }

    internal sealed class WorldStation
    {
        public string Name = "";
        public int Ammo;
        public StationClass Class;
        public CargoKind Cargo;
    }

    internal sealed class WorldShape
    {
        public string Name = "";

        public string Family = "";
        public bool Active;
    }

    internal sealed class WorldPitStation
    {
        public int Index;
        public string Label = "", State = "";
        public bool First;
    }

    internal sealed class WorldFilter
    {
        public string Name = "";
        public bool Active;
        public bool Allowed = true;

        public int Slot;
    }

    internal sealed class WorldExternalAction
    {
        public string Id = "";
        public string Label = "";
        public string State = "";
        public bool Caution;
        public object NativeIcon;
        public int Index;
    }

    internal sealed class MenuWorld
    {
        public string Aircraft = "SELF";

        public bool Airborne = true;
        public int Targets;

        public float NearestKm = -1f;
        public bool HudReady = true;

        public int Threats;
        public float ThreatKm = -1f;

        public int Inbound;

        public GearPhase Gear = GearPhase.Up;
        public bool GearAllowedOnGround;
        public bool HasAssist, Assist, HasHover, Hover;
        public bool HasAoaLimiter, AoaOverrideEngaged, AoaOverrideLatched;
        public float AoaLimiterDeg;
        public string AoaKeyLabel = "";
        public bool HasAutoland, AutolandEngaged;

        public string AutolandBlock;
        public bool Ignition = true;
        public bool CanEject = true;

        public bool HasNav, NavOn;
        public bool HasLandingLight;

        public int LandingLight;
        public bool KneeboardAvailable;
        public string KneeboardCard = "";

        public bool HasNvg, NvgOn;

        public bool HasNvgGain;
        public int NvgGain;

        public List<WorldStation> Stations = new List<WorldStation>();
        public int ActiveStation;
        public bool HasMultipleGuns;
        public bool GunsLinked;
        public bool HasTurrets;
        public bool TurretAuto;

        public bool HasJettisonStores, JettisonHostAllowed = true;
        public int JettisonStoreCount;
        public bool HasSlingload, SlingloadDeployed;
        public string SlingloadState = "";
        public bool HasLaser, LaserArmed = true;
        public bool HasCockpitLights;
        public int CockpitLightMode = 1;

        public bool AutopilotAvailable, AutopilotEngaged, AutopilotNavActive;
        public string AutopilotStatus = "";
        public bool HasVanillaVtol, VanillaVtolUp;

        public bool HasBayDoors, BayDoorsOpen;
        public bool HasFighterBay;
        public string FighterBaySlots, LaunchFighterBlocked, LaunchBothBlocked, RecallFightersBlocked, WaveOffBlocked, TaskFightersBlocked;

        public bool HasGrozaControl;
        public int GrozaFireMode;
        public string GrozaBellyGun = "";
        public int GrozaRailMode;
        public string GrozaRailState = "";
        public bool GrozaHasCargo;
        public int GrozaCargoRemaining, GrozaCargoQueued;
        public bool GrozaRampHeld;

        public bool HasTargetCycle, TargetCycleOn;

        public bool CargoZoneAvailable, CargoZoneSet, CargoZoneCapable, CargoFixAvailable;
        public string CargoZoneLeg = "", CargoFixName = "";

        public bool HasCountermeasures;

        public bool HasFlares;
        public int Flares, FlaresMax;

        public string Countermeasure = "";

        public string NextCountermeasure = "";

        public int CountermeasureIndex;
        public bool HasRadar, RadarOn;

        public bool HasChaff;
        public int Chaff, ChaffMax;

        public bool HasDrones, OwnDrones, OwnRemora, DronesStriking, DronesCanStrike;
        public bool HasTacticalDrones;
        public string TargetedAssaultBlock, DispersedAssaultBlock, FollowBlock, RammingBlock;

        public List<string> DroneNames = new List<string>(), DroneStates = new List<string>();
        public int DroneLinked = -1;
        public bool DronePiloting, DroneFeed, DroneRamMode, DroneCanPilot;
        public string DroneLookWord = "", DroneZoomWord = "";
        public string DronePilotBlock = "", DroneWeapon = "", DroneTarget = "";
        public bool DroneCanSwitchWeapon, DroneCanTarget, DroneChase;

        public bool CameraFollowing = true;
        public ViewKind Camera = ViewKind.Cockpit;
        public bool HasCockpitPoint = true;

        public bool CinematicCamera = true;
        public bool MapAvailable = true;
        public bool MissileViewAvailable;
        public bool MissileViewActive;
        public bool CanEnterMissileView;
        public int Missiles;
        public string MissileStatus = "";
        public string MissileCurrent = "";

        // The camera presets of the FLIGHT page's VIEWS list.
        public bool CameraViewsReady;
        public CameraViewKind CameraView;
        public string EnemyViewBlock = "NO TARGET";
        public bool WeaponInFlight;

        public bool TerrainAvailable;

        public int TerrainGhost;
        public bool KeyHintsAvailable, KeyHintsOn;

        public bool BoardAvailable;
        public bool BoardOn;

        public int BoardScope;
        public int BoardDeclutter;
        public bool  MissileCamOn = true;
        public bool MarkpointAvailable, MarkpointActive;
        public string MarkpointLabel = "MK1";

        public bool SkywellCarried, SkywellDeployed;
        public bool SkywellWingman, SkywellRequested;

        public bool SkylarkActive, SkylarkMast;
        public int SkylarkDrive, SkylarkVector;
        public string SkylarkBattery = "";
        public bool Sv78Active, Sv78DoorsOpen, Sv78HoistDeployed, Sv78QuietRotor, Sv78TfrNoe;
        public int Sv78Mode, Sv78EmconMode;
        public string Sv78Phase = "", Sv78DoorsBlock, Sv78HoistBlock, Sv78EmconStatus = "";
        public bool Rh68Active, Rh68AlphaBaysOpen, Rh68TfrNoe, Rh68CcaLink, Rh68DeckFolded, Rh68HatchOpen;
        public int Rh68FlightMode, Rh68DriveMode, Rh68EmconMode;
        public string Rh68Phase = "", Rh68DriveStatus = "", Rh68EmconStatus = "", Rh68DeckFoldBlock, Rh68HatchBlock;
        public bool Kr37Active, Kr37WingFolded, Kr37VerticalSelected, Kr37VectoringBlocked;
        public string Kr37WingFoldBlock;
        public bool Cb43Active, Cb43PreOpenBays, Cb43RampHeld, Cb43DircmOn;
        public int Cb43EngineMode;
        public string Cb43Regime = "", Cb43RcsText = "", Cb43DircmStatus = "";
        public string SkywellStock = "";
        public bool PitAvailable;
        public byte PitMode;
        public List<WorldPitStation> PitStations = new List<WorldPitStation>();
        public bool CanExfil;

        public bool DeckAvailable, DeckPlaying;
        public string DeckTitle = "";
        public bool ReceiverAvailable, ReceiverOn;
        public string Station = "";

        public bool CallsAvailable, CanCall;
        public List<string> CallLabels = new List<string>();
        public bool PingsAvailable, CanPing;
        public string PingTargetLabel = "";
        public bool MilitaryChatterAvailable, MilitaryChatterOn;

        public int Wingmen;
        public string Shape = "";
        public bool WingExtendedAvailable, CanRecallToBay;
        public string RecallToBayBlock;

        public List<WorldShape> Shapes = new List<WorldShape>();

        public List<WorldFilter> Filters = new List<WorldFilter>();

        public bool ExternalMenuSwapped;
        public List<WorldExternalAction> ExternalActions = new List<WorldExternalAction>();
    }
