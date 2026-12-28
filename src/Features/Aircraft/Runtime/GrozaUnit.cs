using System;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Installs the KY-44 Groza carrier plane and the Palaglider: patches, settings, network messages and the capability ports
/// for bays, guns and target cycling; also the tuning-kit sync message.
/// </summary>
internal sealed class GrozaUnit : ExtensionUnit
{
    public override string UnitId => "groza";

    public override Type[] PatchTypes =>
    [
        // KY-44 Groza (Megaplane) & Palaglider
        typeof(MegaplaneAeroInitializePatch),
        typeof(MegaplanePhysicsLodPatch),
        typeof(MegaplaneSimplePhysicsBreakGuardPatch),
        typeof(MegaplaneParentDetachPatch),
        typeof(MegaplaneShockwaveBreakGuardPatch),
        typeof(MegaplaneFragTracePatch),
        typeof(PalagliderPhysicsPatch),
        typeof(PalagliderSeatPatch),
        typeof(PalagliderStockPatch),
        typeof(PalagliderJumpPatch),
        typeof(PalagliderMapPatch),
        typeof(MegaplaneMassPatch),
        typeof(MegaplaneSelfHitPatch),
        typeof(MegaplaneTurretPatch),
        typeof(MegaplaneCargoSpawnCorridorPatch),
        typeof(MegaplaneLoadoutPatch),
        typeof(MegaplaneSavedLoadoutPatch),
        typeof(MegaplaneCargoStationPatch),
        typeof(MegaplaneBatteryFirePatch),
        typeof(MegaplaneBatterySafetyPatch),
        typeof(MegaplaneBatteryBulletPatch),
        typeof(MegaplaneBatteryVolleyPatch),
        typeof(MegaplaneFreeAimPatch),
        typeof(MegaplaneCrosshairPatch),
        typeof(MegaplaneBatteryAimPatch),
        typeof(MegaplaneGunLayPatch),
        typeof(MegaplaneCargoRollPatch),
        typeof(MegaplaneGunInterlockPatch),
        typeof(MegaplaneTurretSearchPatch),
        typeof(MegaplaneKeepSelectionPatch),
        typeof(MegaplaneTurretPriorityPatch),
        typeof(MegaplaneTurretScopePatch),
        typeof(MegaplaneTurretRpcPatch),
        typeof(MegaplaneTargetCycleLaunchPatch),
        typeof(MegaplaneTargetCycleGunPatch),
        typeof(MegaplaneSiloSelectPatch),
        typeof(MegaplaneSiloFirePatch),
        typeof(MegaplanePreviewPatch),
        typeof(MegaplaneHideSelectionPatch),
        typeof(MegaplaneSelectionDestroyPatch),
        typeof(MegaplaneHangarAirStartPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(
            () => MegaplaneSettings.Current = new MegaplaneSettings(ctx.Settings("Megaplane")),
            () => MegaplaneSettings.Current = null);

        ctx.OnTeardown(() =>
        {
            MegaplaneTargetCycle.ClearPending();
            MegaplanePreviewPatch.ClearDisplaced();
        });
        ctx.BindPort(AircraftCapabilityState.CarrierBaySlot, new CarrierBayCapabilityAdapter());
        ctx.BindPort(AircraftCapabilityState.GrozaSlot, new GrozaCapabilityAdapter());
        ctx.BindPort(AircraftCapabilityState.TargetCycleSlot, new TargetCycleCapabilityAdapter());

        ctx.AddSceneService<MegaplaneNet>(55);
        ctx.AddNetMessage<MegaplaneStateMessage>(MegaplaneWire.WriteState, MegaplaneWire.ReadState, onClient: MegaplaneNet.ReceiveState);
        ctx.AddNetMessage<MegaplaneAskMessage>(MegaplaneWire.WriteAsk, MegaplaneWire.ReadAsk, onServer: MegaplaneNet.ReceiveAsk);
        ctx.AddNetMessage<MegaplaneDamageSeed>(MegaplaneDamageSeed.Write, MegaplaneDamageSeed.Read, onClient: MegaplaneNet.ReceiveDamage);
        ctx.BindPeerAuth(MegaplaneNet.OnClientAuthenticated);
        ctx.BindPeerDisconnect(MegaplaneNet.OnPeerDisconnected);
        ctx.AddNetMessage<TuningKitMessage>(TuningNet.Write, TuningNet.Read, onServer: TuningNet.FromOwner, onClient: TuningNet.FromHost);
        ctx.BindPeerAuth(TuningNet.Replay);
        if (!Application.isBatchMode) ctx.AddSceneService<MegaplaneOperationsHud>(57);

        // Palaglider
        PalagliderJumpNet.Configure(ctx.Net);
        ctx.AddNetMessage<PalagliderStick>(PalagliderJumpNet.Write, PalagliderJumpNet.Read, onServer: PalagliderJumpNet.Receive);
        ctx.BindPeerDisconnect(PalagliderJumpNet.OnPeerDisconnected);
    }

    private sealed class CarrierBayCapabilityAdapter : ICarrierBayCapabilityPort
    {
        public bool TryRead(out CarrierBayStatus status) => MegaplaneBayControls.TryRead(out status);
        public void Request(CarrierBayAction action) => MegaplaneBayControls.Request(action);
        public int OpenDockSlots() => MegaplaneBayControls.OpenDockSlots();
        public bool CanDockAircraft(Aircraft fighter) => MegaplaneBayControls.CanDockAircraft(fighter);
        public bool DockAircraft(Aircraft fighter) => MegaplaneBayControls.DockAircraft(fighter);
    }

    private sealed class GrozaCapabilityAdapter : IGrozaCapabilityPort
    {
        public bool TryRead(out GrozaControlStatus status) => MegaplaneControls.TryRead(out status);
        public void CycleFireMode() => MegaplaneControls.CycleFireMode();
        public void CycleRailMode() => MegaplaneControls.CycleRailMode();
        public void ToggleRampHold() => MegaplaneControls.ToggleRampHold();
        public void ToggleCargoDropAll() => MegaplaneControls.ToggleCargoDropAll();
    }

    private sealed class TargetCycleCapabilityAdapter : ITargetCyclePort
    {
        public bool Enabled => MegaplaneTargetCycle.Enabled;
        public void Toggle() => MegaplaneTargetCycle.Toggle();
    }
}
