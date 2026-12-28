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
    internal static readonly StateSlot<IAoaCapabilityPort> AoaSlot = new StateSlot<IAoaCapabilityPort>("Aircraft.Aoa");
    internal static readonly StateSlot<ISkylarkCapabilityPort> SkylarkSlot = new StateSlot<ISkylarkCapabilityPort>("Aircraft.Skylark");
    internal static readonly StateSlot<ISv78CapabilityPort> Sv78Slot = new StateSlot<ISv78CapabilityPort>("Aircraft.Sv78");
    internal static readonly StateSlot<IRh68CapabilityPort> Rh68Slot = new StateSlot<IRh68CapabilityPort>("Aircraft.Rh68");
    internal static readonly StateSlot<IKr37CapabilityPort> Kr37Slot = new StateSlot<IKr37CapabilityPort>("Aircraft.Kr37");
    internal static readonly StateSlot<ICb43CapabilityPort> Cb43Slot = new StateSlot<ICb43CapabilityPort>("Aircraft.Cb43");
    internal static readonly StateSlot<IGrozaCapabilityPort> GrozaSlot = new StateSlot<IGrozaCapabilityPort>("Aircraft.Groza");
    internal static readonly StateSlot<ICarrierBayCapabilityPort> CarrierBaySlot = new StateSlot<ICarrierBayCapabilityPort>("Aircraft.CarrierBay");
    internal static readonly StateSlot<ITargetCyclePort> TargetCycleSlot = new StateSlot<ITargetCyclePort>("Aircraft.TargetCycle");
    internal static readonly StateSlot<ISkywellHudPort> SkywellHudSlot = new StateSlot<ISkywellHudPort>("Aircraft.SkywellHud");
    internal static readonly StateSlot<Skywell.IWingService> SkywellWingSlot = new StateSlot<Skywell.IWingService>("Aircraft.SkywellWing");
    internal static readonly StateSlot<Drones.IHandler> DronesSlot = new StateSlot<Drones.IHandler>("Aircraft.Drones");

    public static Predicate<Aircraft> IsOrbitalSortie;
    /// <summary>The key an airframe keeps for its own view (the CH-56's crane view): there the quick map opens only while it is held.</summary>
    public static Func<Aircraft, KeyCode> OwnViewKey;
    public static Predicate<Aircraft> OrbitalCapableProvider { get; set; }
    public static Predicate<Aircraft> OrbitalBoosterFittedProvider { get; set; }

    // The Palaglider, the VX-77, the JF-45, the KM-24 and the QV-7, which no autopilot has been seen flying yet: factories do not build them, factions do not stock them
    // (players buy them), wings do not hire them.
    internal static bool PlayersOnly(UnitDefinition unit) => unit != null && (unit.jsonKey == "BS_Palaglider" || unit.jsonKey == "BS_VX77Stargazer" || unit.jsonKey == "BS_JF45Lanner" || unit.jsonKey == "BS_KM24Kaiman" || unit.jsonKey == "BS_QV7Lancehead");

    internal static class Skylark
    {
        public static bool Available => SkylarkSlot.Available;
        public static bool Active { get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null && p.Active; } }
        public static int Drive { get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null ? p.Drive : 0; } }
        public static int Vector { get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null ? p.Vector : 0; } }
        public static string Battery { get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null ? p.Battery : string.Empty; } }
        public static void SetDrive(int mode) { ISkylarkCapabilityPort p = SkylarkSlot.Current; if (p != null) p.SetDrive(mode); }
        public static void SetVector(int mode) { ISkylarkCapabilityPort p = SkylarkSlot.Current; if (p != null) p.SetVector(mode); }
        public static bool MastDeployed { get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null && p.MastDeployed; } }
        public static void ToggleMast() { ISkylarkCapabilityPort p = SkylarkSlot.Current; if (p != null) p.ToggleMast(); }
        public static bool AutopilotOwnsFans
        {
            get { ISkylarkCapabilityPort p = SkylarkSlot.Current; return p != null && p.AutopilotOwnsFans; }
            set { ISkylarkCapabilityPort p = SkylarkSlot.Current; if (p != null) p.AutopilotOwnsFans = value; }
        }

        public static void Bind(ISkylarkCapabilityPort provider) => SkylarkSlot.Bind(provider);
        public static void Unbind() => SkylarkSlot.Unbind();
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

        // The SKYWELL pallet rides in a C-75 hold as cargo (Features/Aircraft registers it); a WING template books that
        // hold with the pallet aboard as one store key.
        public const string PalletKey = "VG_Skywell_Pallet", HoldTemplateKey = "VG_Skywell_Mercator", CarrierKey = "CargoJet1";

        public static UnitDefinition Pallet(UnitDefinition airframe) =>
            airframe != null && airframe.jsonKey == CarrierKey && Encyclopedia.Lookup != null &&
            Encyclopedia.Lookup.TryGetValue(PalletKey, out UnitDefinition pallet) ? pallet : null;

        public static bool Equipped(Aircraft tanker) { IWingService w = SkywellWingSlot.Current; return w != null && w.Equipped(tanker); }
        public static string RequestRearm(Aircraft tanker, Aircraft receiver)
        {
            IWingService w = SkywellWingSlot.Current;
            return w != null ? w.RequestRearm(tanker, receiver) : "SKYWELL UNAVAILABLE";
        }
        public static bool Rearming(Aircraft tanker, Aircraft receiver) { IWingService w = SkywellWingSlot.Current; return w != null && w.Rearming(tanker, receiver); }
        public static void CancelRearm(Aircraft tanker, Aircraft receiver) { IWingService w = SkywellWingSlot.Current; if (w != null) w.CancelRearm(tanker, receiver); }
        public static Vector3 ServiceOffset(Aircraft tanker) { IWingService w = SkywellWingSlot.Current; return w != null ? w.ServiceOffset(tanker) : Vector3.zero; }
        public static float ServiceSpeed(Aircraft tanker) { IWingService w = SkywellWingSlot.Current; return w != null ? w.ServiceSpeed(tanker) : 0f; }
        public static bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity)
        {
            IWingService w = SkywellWingSlot.Current;
            return w != null && w.FlyTender(tanker, position, velocity);
        }
        public static void HoldStation(Aircraft tanker, Vector3 position, Vector3 velocity) { IWingService w = SkywellWingSlot.Current; if (w != null) w.HoldStation(tanker, position, velocity); }

        public static bool Available => SkywellHudSlot.Available;
        public static bool Carried { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null && p.Carried; } }
        public static bool Deployed { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null && p.Deployed; } }
        public static string Stock { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.Stock : string.Empty; } }
        public static void Toggle() { ISkywellHudPort p = SkywellHudSlot.Current; if (p != null) p.Toggle(); }
        public static bool PitAvailable { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null && p.PitAvailable; } }
        public static byte PitMode { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.PitMode : (byte)0; } }
        public static void SetPitMode(byte mode) { ISkywellHudPort p = SkywellHudSlot.Current; if (p != null) p.SetPitMode(mode); }
        public static int PitStationCount { get { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.PitStationCount : 0; } }
        public static int PitStationAt(int slot) { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.PitStationAt(slot) : -1; }
        public static string PitStationLabel(int station) { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.PitStationLabel(station) : null; }
        public static string PitStationStatus(int station) { ISkywellHudPort p = SkywellHudSlot.Current; return p != null ? p.PitStationStatus(station) : null; }
        public static void PrioritiseStation(int station) { ISkywellHudPort p = SkywellHudSlot.Current; if (p != null) p.PrioritiseStation(station); }

        public static void Bind(IWingService wingService, ISkywellHudPort hud)
        {
            SkywellWingSlot.Bind(wingService);
            SkywellHudSlot.Bind(hud);
        }

        public static void Unbind()
        {
            SkywellWingSlot.Unbind();
            SkywellHudSlot.Unbind();
        }
    }

    internal static class CarrierBay
    {
        public static bool Available => CarrierBaySlot.Available;

        public static bool TryRead(out CarrierBayStatus status)
        {
            ICarrierBayCapabilityPort p = CarrierBaySlot.Current;
            if (p != null) return p.TryRead(out status);
            status = default;
            return false;
        }

        public static void Request(CarrierBayAction action) { ICarrierBayCapabilityPort p = CarrierBaySlot.Current; if (p != null) p.Request(action); }
        public static int OpenDockSlots() { ICarrierBayCapabilityPort p = CarrierBaySlot.Current; return p != null ? p.OpenDockSlots() : 0; }
        public static bool CanDockAircraft(Aircraft fighter) { ICarrierBayCapabilityPort p = CarrierBaySlot.Current; return p != null && p.CanDockAircraft(fighter); }
        public static bool DockAircraft(Aircraft fighter) { ICarrierBayCapabilityPort p = CarrierBaySlot.Current; return p != null && p.DockAircraft(fighter); }

        public static void Bind(ICarrierBayCapabilityPort provider) => CarrierBaySlot.Bind(provider);
        public static void Unbind() => CarrierBaySlot.Unbind();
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

        public static bool Available => DronesSlot.Available;
        public static bool Striking { get { IHandler h = DronesSlot.Current; return h != null && h.Striking; } }
        public static bool CanStrike { get { IHandler h = DronesSlot.Current; return h != null && h.CanStrike; } }
        public static int Ready { get { IHandler h = DronesSlot.Current; return h != null ? h.Ready : 0; } }
        public static void Strike() { IHandler h = DronesSlot.Current; if (h != null) h.Strike(); }
        public static void Screen() { IHandler h = DronesSlot.Current; if (h != null) h.Screen(); }
        public static bool RamMode { get { IHandler h = DronesSlot.Current; return h != null && h.RamMode; } }
        public static void ToggleRamMode() { IHandler h = DronesSlot.Current; if (h != null) h.ToggleRamMode(); }
        public static bool HasTacticalDrones { get { IHandler h = DronesSlot.Current; return h != null && h.HasTacticalDrones; } }
        public static string TacticalOrderBlock(DroneTacticalOrder order) { IHandler h = DronesSlot.Current; return h != null ? h.TacticalOrderBlock(order) : null; }
        public static void IssueTacticalOrder(DroneTacticalOrder order) { IHandler h = DronesSlot.Current; if (h != null) h.IssueTacticalOrder(order); }
        public static int Linkable { get { IHandler h = DronesSlot.Current; return h != null ? h.Linkable : 0; } }
        public static int LinkedIndex { get { IHandler h = DronesSlot.Current; return h != null ? h.LinkedIndex : -1; } }
        public static Unit Track(int index) { IHandler h = DronesSlot.Current; return h != null ? h.Track(index) : null; }
        public static string Name(int index) { IHandler h = DronesSlot.Current; return h != null ? h.Name(index) : string.Empty; }
        public static string State(int index) { IHandler h = DronesSlot.Current; return h != null ? h.State(index) : string.Empty; }
        public static void Link(int index) { IHandler h = DronesSlot.Current; if (h != null) h.Link(index); }
        public static bool Owns(int index) { IHandler h = DronesSlot.Current; return h != null && h.Owns(index); }
        public static bool IsShared(int index) { IHandler h = DronesSlot.Current; return h != null && h.IsShared(index); }
        public static bool CanPilot(int index) { IHandler h = DronesSlot.Current; return h != null && h.CanPilot(index); }
        public static string PilotBlock(int index) { IHandler h = DronesSlot.Current; return h != null ? h.PilotBlock(index) : string.Empty; }
        public static bool Piloting { get { IHandler h = DronesSlot.Current; return h != null && h.Piloting; } }
        public static void ToggleShare(int index) { IHandler h = DronesSlot.Current; if (h != null) h.ToggleShare(index); }
        public static void Pilot(int index) { IHandler h = DronesSlot.Current; if (h != null) h.Pilot(index); }
        public static void StopPiloting() { IHandler h = DronesSlot.Current; if (h != null) h.StopPiloting(); }
        public static string PilotWeapon { get { IHandler h = DronesSlot.Current; return h != null ? h.PilotWeapon : string.Empty; } }
        public static string PilotTarget { get { IHandler h = DronesSlot.Current; return h != null ? h.PilotTarget : string.Empty; } }
        public static bool PilotCanSwitchWeapon { get { IHandler h = DronesSlot.Current; return h != null && h.PilotCanSwitchWeapon; } }
        public static bool PilotCanTarget { get { IHandler h = DronesSlot.Current; return h != null && h.PilotCanTarget; } }
        public static bool PilotChase { get { IHandler h = DronesSlot.Current; return h != null && h.PilotChase; } }
        public static void PilotSwitchWeapon() { IHandler h = DronesSlot.Current; if (h != null) h.PilotSwitchWeapon(); }
        public static void PilotNextTarget() { IHandler h = DronesSlot.Current; if (h != null) h.PilotNextTarget(); }
        public static void PilotSwitchView() { IHandler h = DronesSlot.Current; if (h != null) h.PilotSwitchView(); }
        public static string LookWord { get { IHandler h = DronesSlot.Current; return h != null ? h.LookWord : string.Empty; } }
        public static string ZoomWord { get { IHandler h = DronesSlot.Current; return h != null ? h.ZoomWord : string.Empty; } }
        public static void ToggleLook() { IHandler h = DronesSlot.Current; if (h != null) h.ToggleLook(); }
        public static void CycleZoom() { IHandler h = DronesSlot.Current; if (h != null) h.CycleZoom(); }
        public static Texture WantFeed() { IHandler h = DronesSlot.Current; return h != null ? h.WantFeed() : null; }

        public static void Bind(IHandler impl) => DronesSlot.Bind(impl);
        public static void Unbind() => DronesSlot.Unbind();
    }

    internal static class Groza
    {
        public static bool Available => GrozaSlot.Available;

        public static bool TryRead(out GrozaControlStatus status)
        {
            IGrozaCapabilityPort p = GrozaSlot.Current;
            if (p != null) return p.TryRead(out status);
            status = default;
            return false;
        }

        public static void CycleFireMode() { IGrozaCapabilityPort p = GrozaSlot.Current; if (p != null) p.CycleFireMode(); }
        public static void CycleRailMode() { IGrozaCapabilityPort p = GrozaSlot.Current; if (p != null) p.CycleRailMode(); }
        public static void ToggleRampHold() { IGrozaCapabilityPort p = GrozaSlot.Current; if (p != null) p.ToggleRampHold(); }
        public static void ToggleCargoDropAll() { IGrozaCapabilityPort p = GrozaSlot.Current; if (p != null) p.ToggleCargoDropAll(); }

        public static void Bind(IGrozaCapabilityPort provider) => GrozaSlot.Bind(provider);
        public static void Unbind() => GrozaSlot.Unbind();
    }

    internal static class TargetCycle
    {
        public static bool Available => TargetCycleSlot.Available;
        public static bool Enabled { get { ITargetCyclePort p = TargetCycleSlot.Current; return p != null && p.Enabled; } }
        public static void Toggle() { ITargetCyclePort p = TargetCycleSlot.Current; if (p != null) p.Toggle(); }

        public static void Bind(ITargetCyclePort provider) => TargetCycleSlot.Bind(provider);
        public static void Unbind() => TargetCycleSlot.Unbind();
    }

    internal static class Sv78
    {
        public static bool Available => Sv78Slot.Available;
        public static bool Active { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null && p.Active; } }
        public static int Mode { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.Mode : 0; } }
        public static string Phase { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.Phase : string.Empty; } }
        public static bool DoorsOpen { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null && p.DoorsOpen; } }
        public static string DoorsBlock { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.DoorsBlock : null; } }
        public static bool HoistDeployed { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null && p.HoistDeployed; } }
        public static string HoistBlock { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.HoistBlock : null; } }
        public static int EmconMode { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.EmconMode : 0; } }
        public static string EmconStatus { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null ? p.EmconStatus : string.Empty; } }
        public static bool QuietRotor { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null && p.QuietRotor; } }
        public static bool TfrNoe { get { ISv78CapabilityPort p = Sv78Slot.Current; return p != null && p.TfrNoe; } }
        public static void SetMode(int value) { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.SetMode(value); }
        public static void ToggleDoors() { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.ToggleDoors(); }
        public static void ToggleHoist() { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.ToggleHoist(); }
        public static void SetEmcon(int value) { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.SetEmcon(value); }
        public static void ToggleQuietRotor() { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.ToggleQuietRotor(); }
        public static void ToggleTfrNoe() { ISv78CapabilityPort p = Sv78Slot.Current; if (p != null) p.ToggleTfrNoe(); }

        public static void Bind(ISv78CapabilityPort provider) => Sv78Slot.Bind(provider);
        public static void Unbind() => Sv78Slot.Unbind();
    }

    internal static class Rh68
    {
        public static bool Available => Rh68Slot.Available;
        public static bool Active { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.Active; } }
        public static int FlightMode { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.FlightMode : 0; } }
        public static string Phase { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.Phase : string.Empty; } }
        public static int DriveMode { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.DriveMode : 0; } }
        public static string DriveStatus { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.DriveStatus : string.Empty; } }
        public static int EmconMode { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.EmconMode : 0; } }
        public static string EmconStatus { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.EmconStatus : string.Empty; } }
        public static bool AlphaBaysOpen { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.AlphaBaysOpen; } }
        public static bool TfrNoe { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.TfrNoe; } }
        public static bool CcaLink { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.CcaLink; } }
        public static bool DeckFolded { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.DeckFolded; } }
        public static string DeckFoldBlock { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.DeckFoldBlock : null; } }
        public static bool HatchOpen { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null && p.HatchOpen; } }
        public static string HatchBlock { get { IRh68CapabilityPort p = Rh68Slot.Current; return p != null ? p.HatchBlock : null; } }
        public static void SetFlightMode(int value) { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.SetFlightMode(value); }
        public static void SetDriveMode(int value) { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.SetDriveMode(value); }
        public static void SetEmcon(int value) { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.SetEmcon(value); }
        public static void ToggleAlphaBays() { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.ToggleAlphaBays(); }
        public static void ToggleTfrNoe() { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.ToggleTfrNoe(); }
        public static void ToggleCcaLink() { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.ToggleCcaLink(); }
        public static void ToggleDeckFold() { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.ToggleDeckFold(); }
        public static void ToggleHatch() { IRh68CapabilityPort p = Rh68Slot.Current; if (p != null) p.ToggleHatch(); }

        public static void Bind(IRh68CapabilityPort provider) => Rh68Slot.Bind(provider);
        public static void Unbind() => Rh68Slot.Unbind();
    }

    internal static class Kr37
    {
        public static bool Available => Kr37Slot.Available;
        public static bool Active { get { IKr37CapabilityPort p = Kr37Slot.Current; return p != null && p.Active; } }
        public static bool WingFolded { get { IKr37CapabilityPort p = Kr37Slot.Current; return p != null && p.WingFolded; } }
        public static string WingFoldBlocked { get { IKr37CapabilityPort p = Kr37Slot.Current; return p != null ? p.WingFoldBlocked : null; } }
        public static void ToggleWingFold() { IKr37CapabilityPort p = Kr37Slot.Current; if (p != null) p.ToggleWingFold(); }
        public static bool VerticalSelected { get { IKr37CapabilityPort p = Kr37Slot.Current; return p != null && p.VerticalSelected; } }
        public static bool VectoringBlocked { get { IKr37CapabilityPort p = Kr37Slot.Current; return p != null && p.VectoringBlocked; } }
        public static void ToggleVectoring() { IKr37CapabilityPort p = Kr37Slot.Current; if (p != null) p.ToggleVectoring(); }

        public static void Bind(IKr37CapabilityPort provider) => Kr37Slot.Bind(provider);
        public static void Unbind() => Kr37Slot.Unbind();
    }

    internal static class Cb43
    {
        public static bool Available => Cb43Slot.Available;
        public static bool Active { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null && p.Active; } }
        public static int EngineMode { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null ? p.EngineMode : 0; } }
        public static string Regime { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null ? p.Regime : string.Empty; } }
        public static string RcsText { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null ? p.RcsText : string.Empty; } }
        public static bool PreOpenBays { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null && p.PreOpenBays; } }
        public static bool RampHeld { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null && p.RampHeld; } }
        public static bool DircmOn { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null && p.DircmOn; } }
        public static string DircmStatus { get { ICb43CapabilityPort p = Cb43Slot.Current; return p != null ? p.DircmStatus : string.Empty; } }
        public static void SetEngineMode(int mode) { ICb43CapabilityPort p = Cb43Slot.Current; if (p != null) p.SetEngineMode(mode); }
        public static void TogglePreOpenBays() { ICb43CapabilityPort p = Cb43Slot.Current; if (p != null) p.TogglePreOpenBays(); }
        public static void ToggleRampHold() { ICb43CapabilityPort p = Cb43Slot.Current; if (p != null) p.ToggleRampHold(); }
        public static void ToggleDircm() { ICb43CapabilityPort p = Cb43Slot.Current; if (p != null) p.ToggleDircm(); }

        public static void Bind(ICb43CapabilityPort provider) => Cb43Slot.Bind(provider);
        public static void Unbind() => Cb43Slot.Unbind();
    }

    internal static class Aoa
    {
        public static bool Fitted { get { IAoaCapabilityPort p = AoaSlot.Current; return p != null && p.Fitted; } }
        public static bool OverrideEngaged { get { IAoaCapabilityPort p = AoaSlot.Current; return p != null && p.OverrideEngaged; } }
        public static bool OverrideLatched { get { IAoaCapabilityPort p = AoaSlot.Current; return p != null && p.OverrideLatched; } }
        public static string KeyLabel { get { IAoaCapabilityPort p = AoaSlot.Current; return p != null ? p.KeyLabel : string.Empty; } }

        public static bool TryRead(out AoaTelemetry telemetry)
        {
            IAoaCapabilityPort p = AoaSlot.Current;
            if (p != null) return p.TryRead(out telemetry);
            telemetry = default;
            return false;
        }

        public static void ToggleOverride() { IAoaCapabilityPort p = AoaSlot.Current; if (p != null) p.ToggleOverride(); }

        public static void Bind(IAoaCapabilityPort provider) => AoaSlot.Bind(provider);
        public static void Unbind() => AoaSlot.Unbind();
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
