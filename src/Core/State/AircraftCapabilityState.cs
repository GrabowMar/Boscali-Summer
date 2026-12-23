using System;
using UnityEngine;

namespace BoscaliSummer.Core.State;

internal enum CarrierBayAction { Launch, LaunchBoth, Recall, WaveOff, TaskTargets }

internal struct CarrierBayStatus
{
    internal string Slots;
    internal string LaunchBlocked;
    internal string LaunchBothBlocked;
    internal string RecallBlocked;
    internal string WaveOffBlocked;
    internal string TaskBlocked;
}

internal enum GrozaFireMode : byte { AllThreats = 0, SelectedOnly = 1, HoldFire = 2 }

internal enum GrozaRailMode : byte { Auto = 0, Deploy = 1, Stow = 2 }

internal struct GrozaControlStatus
{
    internal GrozaFireMode FireMode;
    internal string BellyGun; // its name, null when none is fitted
    internal GrozaRailMode RailMode;
    internal string RailState;
    internal bool HasCargo;
    internal int CargoRemaining;
    internal int CargoQueued;
    internal bool RampHeld;
}

internal enum DroneTacticalOrder : byte { TargetedAssault, DispersedAssault, GroundStrike, Cover, RadarDecoy, Follow, Ramming }

internal static class AircraftCapabilityState
{
    public static Predicate<Aircraft> IsOrbitalSortie;
    /// <summary>The key an airframe keeps for its own view (the CH-56's crane view): there the quick map opens only while it is held.</summary>
    public static Func<Aircraft, KeyCode> OwnViewKey;
    public static Predicate<Aircraft> OrbitalCapableProvider { get; set; }
    public static Predicate<Aircraft> OrbitalBoosterFittedProvider { get; set; }

    // The Palaglider and the VX-77, which no autopilot can fly yet: factories do not build them, factions do not stock them
    // (players buy them), wings do not hire them.
    internal static bool PlayersOnly(UnitDefinition unit) => unit != null && (unit.jsonKey == "BS_Palaglider" || unit.jsonKey == "BS_VX77Stargazer");

    internal static class Skylark
    {
        private static Func<bool> active;
        private static Func<int> drive;
        private static Func<int> vector;
        private static Func<string> battery;
        private static Action<int> setDrive;
        private static Action<int> setVector;
        private static Func<bool> mastDeployed;
        private static Action toggleMast;
        private static Func<bool> getAutopilotOwnsFans;
        private static Action<bool> setAutopilotOwnsFans;

        public static bool Available => active != null;
        public static bool Active => active != null && active();
        public static int Drive => drive != null ? drive() : 0;
        public static int Vector => vector != null ? vector() : 0;
        public static string Battery => battery != null ? battery() : string.Empty;
        public static void SetDrive(int mode) => setDrive?.Invoke(mode);
        public static void SetVector(int mode) => setVector?.Invoke(mode);
        public static bool MastDeployed => mastDeployed != null && mastDeployed();
        public static void ToggleMast() => toggleMast?.Invoke();
        public static bool AutopilotOwnsFans
        {
            get => getAutopilotOwnsFans != null && getAutopilotOwnsFans();
            set => setAutopilotOwnsFans?.Invoke(value);
        }

        public static void Bind(
            Func<bool> onActive,
            Func<int> onDrive,
            Func<int> onVector,
            Func<string> onBattery,
            Action<int> onSetDrive,
            Action<int> onSetVector,
            Func<bool> onMastDeployed,
            Action onToggleMast,
            Func<bool> onGetAutopilotOwnsFans,
            Action<bool> onSetAutopilotOwnsFans)
        {
            active = onActive;
            drive = onDrive;
            vector = onVector;
            battery = onBattery;
            setDrive = onSetDrive;
            setVector = onSetVector;
            mastDeployed = onMastDeployed;
            toggleMast = onToggleMast;
            getAutopilotOwnsFans = onGetAutopilotOwnsFans;
            setAutopilotOwnsFans = onSetAutopilotOwnsFans;
        }

        public static void Unbind()
        {
            active = mastDeployed = getAutopilotOwnsFans = null;
            drive = vector = null;
            battery = null;
            setDrive = setVector = null;
            toggleMast = null;
            setAutopilotOwnsFans = null;
        }
    }

    internal static class Skywell
    {
        internal interface IWingService
        {
            bool Equipped(Aircraft tanker);
            string RequestRearm(Aircraft tanker, Aircraft receiver);
            bool Rearming(Aircraft tanker, Aircraft receiver);
            void CancelRearm(Aircraft tanker, Aircraft receiver);
            Vector3 ServiceOffset(Aircraft tanker);
            float ServiceSpeed(Aircraft tanker);
            bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity);
            void HoldStation(Aircraft tanker, Vector3 position, Vector3 velocity);
        }

        private static IWingService wing;

        // The SKYWELL pallet rides in a C-75 hold as cargo (Features/Aircraft registers it); a WING template books that
        // hold with the pallet aboard as one store key.
        public const string PalletKey = "VG_Skywell_Pallet", HoldTemplateKey = "VG_Skywell_Mercator", CarrierKey = "CargoJet1";

        public static UnitDefinition Pallet(UnitDefinition airframe) =>
            airframe != null && airframe.jsonKey == CarrierKey && Encyclopedia.Lookup != null &&
            Encyclopedia.Lookup.TryGetValue(PalletKey, out UnitDefinition pallet) ? pallet : null;

        public static bool Equipped(Aircraft tanker) => wing != null && wing.Equipped(tanker);
        public static string RequestRearm(Aircraft tanker, Aircraft receiver) =>
            wing != null ? wing.RequestRearm(tanker, receiver) : "SKYWELL UNAVAILABLE";
        public static bool Rearming(Aircraft tanker, Aircraft receiver) => wing != null && wing.Rearming(tanker, receiver);
        public static void CancelRearm(Aircraft tanker, Aircraft receiver) => wing?.CancelRearm(tanker, receiver);
        public static Vector3 ServiceOffset(Aircraft tanker) => wing != null ? wing.ServiceOffset(tanker) : Vector3.zero;
        public static float ServiceSpeed(Aircraft tanker) => wing != null ? wing.ServiceSpeed(tanker) : 0f;
        public static bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity) =>
            wing != null && wing.FlyTender(tanker, position, velocity);
        public static void HoldStation(Aircraft tanker, Vector3 position, Vector3 velocity) => wing?.HoldStation(tanker, position, velocity);

        private static Func<bool> carried;
        private static Func<bool> deployed;
        private static Func<string> stock;
        private static Action toggle;
        private static Func<bool> pitAvailable;
        private static Func<byte> pitMode;
        private static Action<byte> setPitMode;
        private static Func<int> pitStationCount;
        private static Func<int, int> pitStationAt;
        private static Func<int, string> pitStationLabel;
        private static Func<int, string> pitStationStatus;
        private static Action<int> prioritiseStation;

        public static bool Available => carried != null || pitAvailable != null;
        public static bool Carried => carried != null && carried();
        public static bool Deployed => deployed != null && deployed();
        public static string Stock => stock != null ? stock() : string.Empty;
        public static void Toggle() => toggle?.Invoke();
        public static bool PitAvailable => pitAvailable != null && pitAvailable();
        public static byte PitMode => pitMode != null ? pitMode() : (byte)0;
        public static void SetPitMode(byte mode) => setPitMode?.Invoke(mode);
        public static int PitStationCount => pitStationCount != null ? pitStationCount() : 0;
        public static int PitStationAt(int slot) => pitStationAt != null ? pitStationAt(slot) : -1;
        public static string PitStationLabel(int station) => pitStationLabel != null ? pitStationLabel(station) : null;
        public static string PitStationStatus(int station) => pitStationStatus != null ? pitStationStatus(station) : null;
        public static void PrioritiseStation(int station) => prioritiseStation?.Invoke(station);

        public static void Bind(
            IWingService wingService,
            Func<bool> onCarried,
            Func<bool> onDeployed,
            Func<string> onStock,
            Action onToggle,
            Func<bool> onPitAvailable,
            Func<byte> onPitMode,
            Action<byte> onSetPitMode,
            Func<int> onPitStationCount,
            Func<int, int> onPitStationAt,
            Func<int, string> onPitStationLabel,
            Func<int, string> onPitStationStatus,
            Action<int> onPrioritiseStation)
        {
            wing = wingService;
            carried = onCarried;
            deployed = onDeployed;
            stock = onStock;
            toggle = onToggle;
            pitAvailable = onPitAvailable;
            pitMode = onPitMode;
            setPitMode = onSetPitMode;
            pitStationCount = onPitStationCount;
            pitStationAt = onPitStationAt;
            pitStationLabel = onPitStationLabel;
            pitStationStatus = onPitStationStatus;
            prioritiseStation = onPrioritiseStation;
        }

        public static void Unbind()
        {
            wing = null;
            carried = deployed = pitAvailable = null;
            stock = null;
            toggle = null;
            pitMode = null;
            setPitMode = null;
            pitStationCount = null;
            pitStationAt = null;
            pitStationLabel = pitStationStatus = null;
            prioritiseStation = null;
        }
    }

    internal static class CarrierBay
    {
        public delegate bool StatusReader(out CarrierBayStatus status);

        private static StatusReader reader;
        private static Action<CarrierBayAction> requester;
        private static Func<int> openDockSlots;
        private static Func<Aircraft, bool> canDockAircraft;
        private static Func<Aircraft, bool> dockAircraft;

        public static bool Available => reader != null;

        public static bool TryRead(out CarrierBayStatus status)
        {
            if (reader != null) return reader(out status);
            status = default;
            return false;
        }

        public static void Request(CarrierBayAction action) => requester?.Invoke(action);
        public static int OpenDockSlots() => openDockSlots != null ? openDockSlots() : 0;
        public static bool CanDockAircraft(Aircraft fighter) => canDockAircraft != null && canDockAircraft(fighter);
        public static bool DockAircraft(Aircraft fighter) => dockAircraft != null && dockAircraft(fighter);

        public static void Bind(
            StatusReader onRead,
            Action<CarrierBayAction> onRequest,
            Func<int> onOpenDockSlots = null,
            Func<Aircraft, bool> onCanDockAircraft = null,
            Func<Aircraft, bool> onDockAircraft = null)
        {
            reader = onRead;
            requester = onRequest;
            openDockSlots = onOpenDockSlots;
            canDockAircraft = onCanDockAircraft;
            dockAircraft = onDockAircraft;
        }

        public static void Unbind()
        {
            reader = null;
            requester = null;
            openDockSlots = null;
            canDockAircraft = null;
            dockAircraft = null;
        }
    }

    internal static class Drones
    {
        internal interface IHandler
        {
            bool Striking { get; }
            bool CanStrike { get; }
            int Ready { get; }
            void Strike();
            void Screen();
            bool RamMode { get; }
            void ToggleRamMode();
            bool HasTacticalDrones { get; }
            string TacticalOrderBlock(DroneTacticalOrder order);
            void IssueTacticalOrder(DroneTacticalOrder order);
            int Linkable { get; }
            int LinkedIndex { get; }
            Unit Track(int index);
            string Name(int index);
            string State(int index);
            void Link(int index);
            bool Owns(int index);
            bool IsShared(int index);
            bool CanPilot(int index);
            string PilotBlock(int index);
            bool Piloting { get; }
            void ToggleShare(int index);
            void Pilot(int index);
            void StopPiloting();
            string PilotWeapon { get; }
            string PilotTarget { get; }
            bool PilotCanSwitchWeapon { get; }
            bool PilotCanTarget { get; }
            bool PilotChase { get; }
            void PilotSwitchWeapon();
            void PilotNextTarget();
            void PilotSwitchView();
            string LookWord { get; }
            string ZoomWord { get; }
            void ToggleLook();
            void CycleZoom();
            Texture WantFeed();
        }

        private static IHandler handler;

        public static bool Available => handler != null;
        public static bool Striking => handler != null && handler.Striking;
        public static bool CanStrike => handler != null && handler.CanStrike;
        public static int Ready => handler != null ? handler.Ready : 0;
        public static void Strike() => handler?.Strike();
        public static void Screen() => handler?.Screen();
        public static bool RamMode => handler != null && handler.RamMode;
        public static void ToggleRamMode() => handler?.ToggleRamMode();
        public static bool HasTacticalDrones => handler != null && handler.HasTacticalDrones;
        public static string TacticalOrderBlock(DroneTacticalOrder order) => handler != null ? handler.TacticalOrderBlock(order) : null;
        public static void IssueTacticalOrder(DroneTacticalOrder order) => handler?.IssueTacticalOrder(order);
        public static int Linkable => handler != null ? handler.Linkable : 0;
        public static int LinkedIndex => handler != null ? handler.LinkedIndex : -1;
        public static Unit Track(int index) => handler != null ? handler.Track(index) : null;
        public static string Name(int index) => handler != null ? handler.Name(index) : string.Empty;
        public static string State(int index) => handler != null ? handler.State(index) : string.Empty;
        public static void Link(int index) => handler?.Link(index);
        public static bool Owns(int index) => handler != null && handler.Owns(index);
        public static bool IsShared(int index) => handler != null && handler.IsShared(index);
        public static bool CanPilot(int index) => handler != null && handler.CanPilot(index);
        public static string PilotBlock(int index) => handler != null ? handler.PilotBlock(index) : string.Empty;
        public static bool Piloting => handler != null && handler.Piloting;
        public static void ToggleShare(int index) => handler?.ToggleShare(index);
        public static void Pilot(int index) => handler?.Pilot(index);
        public static void StopPiloting() => handler?.StopPiloting();
        public static string PilotWeapon => handler != null ? handler.PilotWeapon : string.Empty;
        public static string PilotTarget => handler != null ? handler.PilotTarget : string.Empty;
        public static bool PilotCanSwitchWeapon => handler != null && handler.PilotCanSwitchWeapon;
        public static bool PilotCanTarget => handler != null && handler.PilotCanTarget;
        public static bool PilotChase => handler != null && handler.PilotChase;
        public static void PilotSwitchWeapon() => handler?.PilotSwitchWeapon();
        public static void PilotNextTarget() => handler?.PilotNextTarget();
        public static void PilotSwitchView() => handler?.PilotSwitchView();
        public static string LookWord => handler != null ? handler.LookWord : string.Empty;
        public static string ZoomWord => handler != null ? handler.ZoomWord : string.Empty;
        public static void ToggleLook() => handler?.ToggleLook();
        public static void CycleZoom() => handler?.CycleZoom();
        public static Texture WantFeed() => handler != null ? handler.WantFeed() : null;

        public static void Bind(IHandler impl) => handler = impl;
        public static void Unbind() => handler = null;
    }

    internal static class Groza
    {
        public delegate bool StatusReader(out GrozaControlStatus status);

        private static StatusReader reader;
        private static Action cycleFireMode;
        private static Action cycleRailMode;
        private static Action toggleRampHold;
        private static Action toggleCargoDropAll;

        public static bool Available => reader != null;

        public static bool TryRead(out GrozaControlStatus status)
        {
            if (reader != null) return reader(out status);
            status = default;
            return false;
        }

        public static void CycleFireMode() => cycleFireMode?.Invoke();
        public static void CycleRailMode() => cycleRailMode?.Invoke();
        public static void ToggleRampHold() => toggleRampHold?.Invoke();
        public static void ToggleCargoDropAll() => toggleCargoDropAll?.Invoke();

        public static void Bind(
            StatusReader onRead,
            Action onCycleFireMode,
            Action onCycleRailMode,
            Action onToggleRampHold,
            Action onToggleCargoDropAll)
        {
            reader = onRead;
            cycleFireMode = onCycleFireMode;
            cycleRailMode = onCycleRailMode;
            toggleRampHold = onToggleRampHold;
            toggleCargoDropAll = onToggleCargoDropAll;
        }

        public static void Unbind()
        {
            reader = null;
            cycleFireMode = null;
            cycleRailMode = null;
            toggleRampHold = null;
            toggleCargoDropAll = null;
        }
    }

    internal static class TargetCycle
    {
        private static Func<bool> getEnabled;
        private static Action toggleEnabled;

        public static bool Available => getEnabled != null;
        public static bool Enabled => getEnabled != null && getEnabled();
        public static void Toggle() => toggleEnabled?.Invoke();

        public static void Bind(Func<bool> onGetEnabled, Action onToggle)
        {
            getEnabled = onGetEnabled;
            toggleEnabled = onToggle;
        }

        public static void Unbind()
        {
            getEnabled = null;
            toggleEnabled = null;
        }
    }

    internal static class Sv78
    {
        private static Func<bool> active;
        private static Func<int> mode;
        private static Func<string> phase;
        private static Func<bool> doorsOpen;
        private static Func<string> doorsBlock;
        private static Func<bool> hoistDeployed;
        private static Func<string> hoistBlock;
        private static Func<int> emconMode;
        private static Func<string> emconStatus;
        private static Func<bool> quietRotor;
        private static Func<bool> tfrNoe;
        private static Action<int> setMode;
        private static Action toggleDoors;
        private static Action toggleHoist;
        private static Action<int> setEmcon;
        private static Action toggleQuietRotor;
        private static Action toggleTfrNoe;

        public static bool Available => active != null;
        public static bool Active => active != null && active();
        public static int Mode => mode != null ? mode() : 0;
        public static string Phase => phase != null ? phase() : string.Empty;
        public static bool DoorsOpen => doorsOpen != null && doorsOpen();
        public static string DoorsBlock => doorsBlock != null ? doorsBlock() : null;
        public static bool HoistDeployed => hoistDeployed != null && hoistDeployed();
        public static string HoistBlock => hoistBlock != null ? hoistBlock() : null;
        public static int EmconMode => emconMode != null ? emconMode() : 0;
        public static string EmconStatus => emconStatus != null ? emconStatus() : string.Empty;
        public static bool QuietRotor => quietRotor != null && quietRotor();
        public static bool TfrNoe => tfrNoe != null && tfrNoe();
        public static void SetMode(int value) => setMode?.Invoke(value);
        public static void ToggleDoors() => toggleDoors?.Invoke();
        public static void ToggleHoist() => toggleHoist?.Invoke();
        public static void SetEmcon(int value) => setEmcon?.Invoke(value);
        public static void ToggleQuietRotor() => toggleQuietRotor?.Invoke();
        public static void ToggleTfrNoe() => toggleTfrNoe?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<int> onMode,
            Func<string> onPhase,
            Func<bool> onDoorsOpen,
            Func<string> onDoorsBlock,
            Func<bool> onHoistDeployed,
            Func<string> onHoistBlock,
            Func<int> onEmconMode,
            Func<string> onEmconStatus,
            Func<bool> onQuietRotor,
            Func<bool> onTfrNoe,
            Action<int> onSetMode,
            Action onToggleDoors,
            Action onToggleHoist,
            Action<int> onSetEmcon,
            Action onToggleQuietRotor,
            Action onToggleTfrNoe)
        {
            active = onActive;
            mode = onMode;
            phase = onPhase;
            doorsOpen = onDoorsOpen;
            doorsBlock = onDoorsBlock;
            hoistDeployed = onHoistDeployed;
            hoistBlock = onHoistBlock;
            emconMode = onEmconMode;
            emconStatus = onEmconStatus;
            quietRotor = onQuietRotor;
            tfrNoe = onTfrNoe;
            setMode = onSetMode;
            toggleDoors = onToggleDoors;
            toggleHoist = onToggleHoist;
            setEmcon = onSetEmcon;
            toggleQuietRotor = onToggleQuietRotor;
            toggleTfrNoe = onToggleTfrNoe;
        }

        public static void Unbind()
        {
            active = doorsOpen = hoistDeployed = quietRotor = tfrNoe = null;
            mode = emconMode = null;
            phase = doorsBlock = hoistBlock = emconStatus = null;
            setMode = setEmcon = null;
            toggleDoors = toggleHoist = toggleQuietRotor = toggleTfrNoe = null;
        }
    }

    internal static class Rh68
    {
        private static Func<bool> active;
        private static Func<int> flightMode;
        private static Func<string> phase;
        private static Func<int> driveMode;
        private static Func<string> driveStatus;
        private static Func<int> emconMode;
        private static Func<string> emconStatus;
        private static Func<bool> alphaBaysOpen;
        private static Func<bool> tfrNoe;
        private static Func<bool> ccaLink;
        private static Func<bool> deckFolded;
        private static Func<string> deckFoldBlock;
        private static Func<bool> hatchOpen;
        private static Func<string> hatchBlock;
        private static Action<int> setFlightMode;
        private static Action<int> setDriveMode;
        private static Action<int> setEmcon;
        private static Action toggleAlphaBays;
        private static Action toggleTfrNoe;
        private static Action toggleCcaLink;
        private static Action toggleDeckFold;
        private static Action toggleHatch;

        public static bool Available => active != null;
        public static bool Active => active != null && active();
        public static int FlightMode => flightMode != null ? flightMode() : 0;
        public static string Phase => phase != null ? phase() : string.Empty;
        public static int DriveMode => driveMode != null ? driveMode() : 0;
        public static string DriveStatus => driveStatus != null ? driveStatus() : string.Empty;
        public static int EmconMode => emconMode != null ? emconMode() : 0;
        public static string EmconStatus => emconStatus != null ? emconStatus() : string.Empty;
        public static bool AlphaBaysOpen => alphaBaysOpen != null && alphaBaysOpen();
        public static bool TfrNoe => tfrNoe != null && tfrNoe();
        public static bool CcaLink => ccaLink != null && ccaLink();
        public static bool DeckFolded => deckFolded != null && deckFolded();
        public static string DeckFoldBlock => deckFoldBlock != null ? deckFoldBlock() : null;
        public static bool HatchOpen => hatchOpen != null && hatchOpen();
        public static string HatchBlock => hatchBlock != null ? hatchBlock() : null;
        public static void SetFlightMode(int value) => setFlightMode?.Invoke(value);
        public static void SetDriveMode(int value) => setDriveMode?.Invoke(value);
        public static void SetEmcon(int value) => setEmcon?.Invoke(value);
        public static void ToggleAlphaBays() => toggleAlphaBays?.Invoke();
        public static void ToggleTfrNoe() => toggleTfrNoe?.Invoke();
        public static void ToggleCcaLink() => toggleCcaLink?.Invoke();
        public static void ToggleDeckFold() => toggleDeckFold?.Invoke();
        public static void ToggleHatch() => toggleHatch?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<int> onFlightMode,
            Func<string> onPhase,
            Func<int> onDriveMode,
            Func<string> onDriveStatus,
            Func<int> onEmconMode,
            Func<string> onEmconStatus,
            Func<bool> onAlphaBaysOpen,
            Func<bool> onTfrNoe,
            Func<bool> onCcaLink,
            Func<bool> onDeckFolded,
            Func<string> onDeckFoldBlock,
            Func<bool> onHatchOpen,
            Func<string> onHatchBlock,
            Action<int> onSetFlightMode,
            Action<int> onSetDriveMode,
            Action<int> onSetEmcon,
            Action onToggleAlphaBays,
            Action onToggleTfrNoe,
            Action onToggleCcaLink,
            Action onToggleDeckFold,
            Action onToggleHatch)
        {
            active = onActive;
            flightMode = onFlightMode;
            phase = onPhase;
            driveMode = onDriveMode;
            driveStatus = onDriveStatus;
            emconMode = onEmconMode;
            emconStatus = onEmconStatus;
            alphaBaysOpen = onAlphaBaysOpen;
            tfrNoe = onTfrNoe;
            ccaLink = onCcaLink;
            deckFolded = onDeckFolded;
            deckFoldBlock = onDeckFoldBlock;
            hatchOpen = onHatchOpen;
            hatchBlock = onHatchBlock;
            setFlightMode = onSetFlightMode;
            setDriveMode = onSetDriveMode;
            setEmcon = onSetEmcon;
            toggleAlphaBays = onToggleAlphaBays;
            toggleTfrNoe = onToggleTfrNoe;
            toggleCcaLink = onToggleCcaLink;
            toggleDeckFold = onToggleDeckFold;
            toggleHatch = onToggleHatch;
        }

        public static void Unbind()
        {
            active = alphaBaysOpen = tfrNoe = ccaLink = deckFolded = hatchOpen = null;
            flightMode = driveMode = emconMode = null;
            phase = driveStatus = emconStatus = deckFoldBlock = hatchBlock = null;
            setFlightMode = setDriveMode = setEmcon = null;
            toggleAlphaBays = toggleTfrNoe = toggleCcaLink = toggleDeckFold = toggleHatch = null;
        }
    }

    internal static class Kr37
    {
        private static Func<bool> isActive;
        private static Func<bool> getWingFolded;
        private static Func<string> getWingFoldBlock;
        private static Action toggleWingFold;
        private static Func<bool> verticalSelected;
        private static Func<bool> vectoringBlocked;
        private static Action toggleVectoring;

        public static bool Available => isActive != null;
        public static bool Active => isActive != null && isActive();
        public static bool WingFolded => getWingFolded != null && getWingFolded();
        public static string WingFoldBlocked => getWingFoldBlock?.Invoke();
        public static void ToggleWingFold() => toggleWingFold?.Invoke();
        public static bool VerticalSelected => verticalSelected != null && verticalSelected();
        public static bool VectoringBlocked => vectoringBlocked != null && vectoringBlocked();
        public static void ToggleVectoring() => toggleVectoring?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<bool> onWingFolded,
            Func<string> onWingFoldBlock,
            Action onToggleWingFold,
            Func<bool> onVerticalSelected,
            Func<bool> onVectoringBlocked,
            Action onToggleVectoring)
        {
            isActive = onActive;
            getWingFolded = onWingFolded;
            getWingFoldBlock = onWingFoldBlock;
            toggleWingFold = onToggleWingFold;
            verticalSelected = onVerticalSelected;
            vectoringBlocked = onVectoringBlocked;
            toggleVectoring = onToggleVectoring;
        }

        public static void Unbind()
        {
            isActive = null;
            getWingFolded = null;
            getWingFoldBlock = null;
            toggleWingFold = null;
            verticalSelected = vectoringBlocked = null;
            toggleVectoring = null;
        }
    }

    internal static class Cb43
    {
        private static Func<bool> isActive;
        private static Func<int> engineMode;
        private static Func<string> regime;
        private static Func<string> rcsText;
        private static Func<bool> preOpenBays;
        private static Func<bool> rampHeld;
        private static Func<bool> dircmOn;
        private static Func<string> dircmStatus;
        private static Action<int> setEngineMode;
        private static Action togglePreOpenBays;
        private static Action toggleRampHold;
        private static Action toggleDircm;

        public static bool Available => isActive != null;
        public static bool Active => isActive != null && isActive();
        public static int EngineMode => engineMode != null ? engineMode() : 0;
        public static string Regime => regime != null ? regime() : string.Empty;
        public static string RcsText => rcsText != null ? rcsText() : string.Empty;
        public static bool PreOpenBays => preOpenBays != null && preOpenBays();
        public static bool RampHeld => rampHeld != null && rampHeld();
        public static bool DircmOn => dircmOn != null && dircmOn();
        public static string DircmStatus => dircmStatus != null ? dircmStatus() : string.Empty;
        public static void SetEngineMode(int mode) => setEngineMode?.Invoke(mode);
        public static void TogglePreOpenBays() => togglePreOpenBays?.Invoke();
        public static void ToggleRampHold() => toggleRampHold?.Invoke();
        public static void ToggleDircm() => toggleDircm?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<int> onEngineMode,
            Func<string> onRegime,
            Func<string> onRcsText,
            Func<bool> onPreOpenBays,
            Func<bool> onRampHeld,
            Func<bool> onDircmOn,
            Func<string> onDircmStatus,
            Action<int> onSetEngineMode,
            Action onTogglePreOpenBays,
            Action onToggleRampHold,
            Action onToggleDircm)
        {
            isActive = onActive;
            engineMode = onEngineMode;
            regime = onRegime;
            rcsText = onRcsText;
            preOpenBays = onPreOpenBays;
            rampHeld = onRampHeld;
            dircmOn = onDircmOn;
            dircmStatus = onDircmStatus;
            setEngineMode = onSetEngineMode;
            togglePreOpenBays = onTogglePreOpenBays;
            toggleRampHold = onToggleRampHold;
            toggleDircm = onToggleDircm;
        }

        public static void Unbind()
        {
            isActive = preOpenBays = rampHeld = dircmOn = null;
            engineMode = null;
            regime = rcsText = dircmStatus = null;
            setEngineMode = null;
            togglePreOpenBays = toggleRampHold = toggleDircm = null;
        }
    }

    internal static class Aoa
    {
        public delegate bool TelemetryReader(out AoaTelemetry telemetry);

        private static TelemetryReader reader;
        private static Func<bool> fitted;
        private static Func<bool> overrideEngaged;
        private static Func<bool> overrideLatched;
        private static Func<string> keyLabel;
        private static Action toggleOverride;
        public static bool Fitted => fitted != null && fitted();
        public static bool OverrideEngaged => overrideEngaged != null && overrideEngaged();
        public static bool OverrideLatched => overrideLatched != null && overrideLatched();
        public static string KeyLabel => keyLabel != null ? keyLabel() : string.Empty;

        public static bool TryRead(out AoaTelemetry telemetry)
        {
            if (reader != null) return reader(out telemetry);
            telemetry = default;
            return false;
        }

        public static void ToggleOverride() => toggleOverride?.Invoke();

        public static void Bind(
            TelemetryReader onRead,
            Func<bool> onFitted,
            Func<bool> onOverrideEngaged,
            Func<bool> onOverrideLatched,
            Func<string> onKeyLabel,
            Action onToggleOverride)
        {
            reader = onRead;
            fitted = onFitted;
            overrideEngaged = onOverrideEngaged;
            overrideLatched = onOverrideLatched;
            keyLabel = onKeyLabel;
            toggleOverride = onToggleOverride;
        }

        public static void Unbind()
        {
            reader = null;
            fitted = overrideEngaged = overrideLatched = null;
            keyLabel = null;
            toggleOverride = null;
        }
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        IsOrbitalSortie = null;
        OwnViewKey = null;
        OrbitalCapableProvider = null;
        OrbitalBoosterFittedProvider = null;
        Skylark.Unbind();
        Sv78.Unbind();
        Rh68.Unbind();
        Skywell.Unbind();
        CarrierBay.Unbind();
        Groza.Unbind();
        TargetCycle.Unbind();
        Kr37.Unbind();
        Cb43.Unbind();
        Aoa.Unbind();
        Drones.Unbind();
    }
}
