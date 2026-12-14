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
    internal bool HasTrident;
    internal GrozaRailMode RailMode;
    internal string RailState;
    internal bool HasCargo;
    internal int CargoRemaining;
    internal int CargoQueued;
    internal bool RampHeld;
}

internal enum DroneTacticalOrder : byte { TargetedAssault, DispersedAssault, GroundStrike, Cover, RadarDecoy }

internal static class AircraftCapabilityState
{
    public static Predicate<Aircraft> IsOrbitalSortie;
    public static Predicate<Aircraft> OrbitalCapableProvider { get; set; }
    public static Predicate<Aircraft> OrbitalBoosterFittedProvider { get; set; }

    public static bool IsOrbitalCapable(Aircraft a) =>
        a != null && (OrbitalCapableProvider?.Invoke(a) ?? false);

    public static bool IsOrbitalBoosterFitted(Aircraft a) =>
        a != null && (OrbitalBoosterFittedProvider?.Invoke(a) ?? false);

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
        }

        private static IWingService wing;
        public static bool Equipped(Aircraft tanker) => wing != null && wing.Equipped(tanker);
        public static string RequestRearm(Aircraft tanker, Aircraft receiver) =>
            wing != null ? wing.RequestRearm(tanker, receiver) : "SKYWELL UNAVAILABLE";
        public static bool Rearming(Aircraft tanker, Aircraft receiver) => wing != null && wing.Rearming(tanker, receiver);
        public static void CancelRearm(Aircraft tanker, Aircraft receiver) => wing?.CancelRearm(tanker, receiver);
        public static Vector3 ServiceOffset(Aircraft tanker) => wing != null ? wing.ServiceOffset(tanker) : Vector3.zero;
        public static float ServiceSpeed(Aircraft tanker) => wing != null ? wing.ServiceSpeed(tanker) : 0f;
        public static bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity) =>
            wing != null && wing.FlyTender(tanker, position, velocity);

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

        public static bool Available => reader != null;

        public static bool TryRead(out CarrierBayStatus status)
        {
            if (reader != null) return reader(out status);
            status = default;
            return false;
        }

        public static void Request(CarrierBayAction action) => requester?.Invoke(action);

        public static void Bind(StatusReader onRead, Action<CarrierBayAction> onRequest)
        {
            reader = onRead;
            requester = onRequest;
        }

        public static void Unbind()
        {
            reader = null;
            requester = null;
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
            bool FeedShown { get; }
            string LookWord { get; }
            string ZoomWord { get; }
            void ToggleFeed();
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
        public static bool FeedShown => handler != null && handler.FeedShown;
        public static string LookWord => handler != null ? handler.LookWord : string.Empty;
        public static string ZoomWord => handler != null ? handler.ZoomWord : string.Empty;
        public static void ToggleFeed() => handler?.ToggleFeed();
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
        private static Action cycleNow;

        public static bool Available => getEnabled != null;
        public static bool Enabled => getEnabled != null && getEnabled();
        public static void Toggle() => toggleEnabled?.Invoke();
        public static void Next() => cycleNow?.Invoke();

        public static void Bind(Func<bool> onGetEnabled, Action onToggle, Action onNext)
        {
            getEnabled = onGetEnabled;
            toggleEnabled = onToggle;
            cycleNow = onNext;
        }

        public static void Unbind()
        {
            getEnabled = null;
            toggleEnabled = null;
            cycleNow = null;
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

    internal static class Kr37
    {
        private static Func<bool> isActive;
        private static Func<bool> getWingFolded;
        private static Func<string> getWingFoldBlock;
        private static Action toggleWingFold;
        private static Func<float> getNozzleDeg;
        private static Func<bool> isAfterburnerLocked;
        private static Func<bool> verticalSelected;
        private static Func<bool> vectoringBlocked;
        private static Action toggleVectoring;

        public static bool Available => isActive != null;
        public static bool Active => isActive != null && isActive();
        public static bool WingFolded => getWingFolded != null && getWingFolded();
        public static string WingFoldBlocked => getWingFoldBlock?.Invoke();
        public static float NozzleDeg => getNozzleDeg != null ? getNozzleDeg() : 0f;
        public static bool AfterburnerLocked => isAfterburnerLocked != null && isAfterburnerLocked();
        public static void ToggleWingFold() => toggleWingFold?.Invoke();
        public static bool VerticalSelected => verticalSelected != null && verticalSelected();
        public static bool VectoringBlocked => vectoringBlocked != null && vectoringBlocked();
        public static void ToggleVectoring() => toggleVectoring?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<bool> onWingFolded,
            Func<string> onWingFoldBlock,
            Action onToggleWingFold,
            Func<float> onNozzleDeg,
            Func<bool> onAfterburnerLocked,
            Func<bool> onVerticalSelected,
            Func<bool> onVectoringBlocked,
            Action onToggleVectoring)
        {
            isActive = onActive;
            getWingFolded = onWingFolded;
            getWingFoldBlock = onWingFoldBlock;
            toggleWingFold = onToggleWingFold;
            getNozzleDeg = onNozzleDeg;
            isAfterburnerLocked = onAfterburnerLocked;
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
            getNozzleDeg = null;
            isAfterburnerLocked = null;
            verticalSelected = vectoringBlocked = null;
            toggleVectoring = null;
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
        private static Action<bool> setOverride;

        public static bool Available => reader != null;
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
        public static void SetOverride(bool engaged) => setOverride?.Invoke(engaged);

        public static void Bind(
            TelemetryReader onRead,
            Func<bool> onFitted,
            Func<bool> onOverrideEngaged,
            Func<bool> onOverrideLatched,
            Func<string> onKeyLabel,
            Action onToggleOverride,
            Action<bool> onSetOverride)
        {
            reader = onRead;
            fitted = onFitted;
            overrideEngaged = onOverrideEngaged;
            overrideLatched = onOverrideLatched;
            keyLabel = onKeyLabel;
            toggleOverride = onToggleOverride;
            setOverride = onSetOverride;
        }

        public static void Unbind()
        {
            reader = null;
            fitted = overrideEngaged = overrideLatched = null;
            keyLabel = null;
            toggleOverride = null;
            setOverride = null;
        }
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        IsOrbitalSortie = null;
        OrbitalCapableProvider = null;
        OrbitalBoosterFittedProvider = null;
        Skylark.Unbind();
        Sv78.Unbind();
        Skywell.Unbind();
        CarrierBay.Unbind();
        Groza.Unbind();
        TargetCycle.Unbind();
        Kr37.Unbind();
        Aoa.Unbind();
        Drones.Unbind();
    }
}
