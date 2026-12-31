using System;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Vanguard weapons live in the content pack; without it their patches and services would chase missing definitions.
internal sealed class VanguardArsenalUnit : ExtensionUnit
{
    public override string UnitId => "vanguard-arsenal";

    protected override bool IsEnabled(SettingsRegistry settings) => ContentPack.Present;

    public override Type[] PatchTypes =>
    [
        // Vanguard weapons, pods & flight
        typeof(VanguardArticulationPatch),
        typeof(VanguardInitializePatch),
        typeof(VanguardSeekPatch),
        typeof(VanguardSlowChecksPatch),
        typeof(SkywellLaunchPatch),
        typeof(SkywellHoldPatch),
        typeof(SkywellFilterPatch),
        typeof(SkywellPalletArtPatch),
        typeof(SkywellPalletDropPatch),
        typeof(SkywellPalletShownPatch),
        typeof(SkywellPalletListingPatch),
        typeof(SkywellPalletOfferPatch),
        typeof(SkywellPalletStoragePatch),
        typeof(TorpedoCollisionsPatch),
        typeof(LanceFirePatch),
        typeof(LanceAttachPatch),
        typeof(LanceRemoteShotPatch),
        typeof(LanceArmorPenetratePatch),
        typeof(LanceTurbineThrottlePatch),
        typeof(HawcxGlowPatch),
        typeof(DroneWreckPatch),

        // Drone pilot & roster
        typeof(DronePilotAxesPatch),
        typeof(DronePilotActionsPatch),
        typeof(DronePilotSteeringPatch),
        typeof(DronePrefabRegistrationPatch),
        typeof(DroneParkedMissilePatch),
        typeof(DroneAirframeEjectPatch),
        typeof(DroneAirframeOrbitMovePatch),
        typeof(DroneAirframeChaseMovePatch),

        // Countermeasure pods & runtime stores
        typeof(VanguardWeaponRegisterPatch),
        typeof(AegisCountermeasureOrderPatch),
        typeof(AegisCountermeasureRemovalPatch),
        typeof(AegisCountermeasureRearmPatch),
        typeof(AegisIndicatorPatch),
        typeof(Countermeasure3dPatch),
        typeof(AegisCombatHudPatch),
        typeof(AegisFinsPatch),
        typeof(AiLoadoutFilterPatch),
        typeof(AiLoadoutBlockPatch),
        typeof(StorePrefabsPatch),
        typeof(StoreBlockedPatch),

        // SA-74N fallout & blast
        typeof(Sa74DetonatePatch),
        typeof(Sa74ReleasedPatch),
        typeof(Sa74DetonationReplayPatch),
        typeof(Sa74SavedLoadoutPatch),
        typeof(Sa74BlastTargetsPatch),
        typeof(Sa74WinterPatch),
        typeof(Sa74PressureTimingPatch),
        typeof(Sa74LightningPatch),
        typeof(Sa74NativeBlastAudioPatch),
        typeof(Sa74BuildingRegistrationPatch),
        typeof(Sa74MapBuildingRegistrationPatch),

        .. Vanguard2EwWiring.PatchTypes,
        .. Vanguard2OrdnanceWiring.PatchTypes,
        .. Vanguard2GroundWiring.PatchTypes,
    ];

    public override void Install(ModuleContext ctx)
    {
        var droneControls = new DroneControlSettings(ctx.Settings("DroneControls"));

        TorchBoost.Register(ctx);
        SunspearPod.Register(ctx);
        StormcellPod.Register(ctx);
        MantaStore.Register();
        ApogeeStore.Register();
        Sa74Store.Register(ctx);
        // Fixed Vanguard 2.0 RuntimeStores order (identical on host and clients): EW -> Ordnance/Utilities -> Ground/Glider.
        Vanguard2EwWiring.RegisterStores(ctx);
        Vanguard2OrdnanceWiring.RegisterStores(ctx);
        Vanguard2GroundWiring.RegisterStores(ctx);

        ctx.AddSceneService<RuntimeStoreService>(55);
        ctx.AddSceneService<VanguardPricing>(60);
        ctx.AddSceneService<VanguardHudFeeds>(60);
        ctx.AddSceneService<AegisService>(60);
        ctx.AddSceneService<LanceService>(60);
        ctx.AddSceneService<MaldxService>(60);
        ctx.AddSceneService<LanceFxPlayer>(60);
        ctx.AddSceneService<LanceEngineDraw>(60);
        SkywellService skywell = ctx.AddSceneService<SkywellService>(60);
        ctx.AddSceneService<SkywellVisuals>(60);
        SkywellHud skywellHud = ctx.AddSceneService<SkywellHud>(60);
        ctx.AddSceneService<RemoraHud>(60);
        ctx.AddSceneService<SkywellScopeFeed>(60);

        VanguardNet net = ctx.AddSceneService<VanguardNet>(60);
        ctx.AddSceneService<SkywellNet>(60);
        ctx.AddSceneService<LanceNet>(60);
        ctx.AddSceneService<RemoraNet>(60);
        ctx.AddSceneService<Sa74Net>(60);
        if (!Application.isBatchMode) ctx.AddSceneService<Sa74MapLayer>(65);

        ctx.AddNetMessage<VanguardDroneOrder>(VanguardNet.WriteOrder, VanguardNet.ReadOrder, onServer: VanguardNet.ReceiveOrder);
        ctx.AddNetMessage<VanguardDroneState>(VanguardNet.WriteState, VanguardNet.ReadState, onClient: VanguardNet.ReceiveState);
        ctx.AddNetMessage<VanguardDroneControls>(VanguardNet.WriteControls, VanguardNet.ReadControls, onServer: VanguardNet.ReceiveControls);
        ctx.AddNetMessage<SkywellIntent>(SkywellNet.WriteIntent, SkywellNet.ReadIntent, onServer: SkywellNet.ReceiveIntent);
        ctx.AddNetMessage<SkywellState>(SkywellNet.WriteState, SkywellNet.ReadState, onClient: SkywellNet.ReceiveState);
        ctx.AddNetMessage<LanceIntent>(LanceNet.WriteIntent, LanceNet.ReadIntent, onServer: LanceNet.ReceiveIntent);
        ctx.AddNetMessage<LanceFx>(LanceNet.WriteFx, LanceNet.ReadFx, onClient: LanceNet.ReceiveFx);
        ctx.AddNetMessage<RemoraState>(RemoraNet.WriteState, RemoraNet.ReadState, onClient: RemoraNet.Receive);
        ctx.AddNetMessage<Sa74State>(Sa74Net.WriteState, Sa74Net.ReadState, onClient: Sa74Net.Receive);
        ctx.AddNetMessage<AegisEvent>(AegisNet.Write, AegisNet.Read, onClient: AegisNet.Receive);
        ctx.AddNetMessage<AlexEjection>(AlexNet.Write, AlexNet.Read, onClient: AlexNet.Receive);
        ctx.AddNetMessage<GlaiveOpening>(GlaiveOpening.Write, GlaiveOpening.Read, onClient: GlaiveOpening.Receive);
        ctx.AddNetMessage<KestrelState>(KestrelNet.Write, KestrelNet.Read, onClient: KestrelNet.Receive);
        ctx.AddNetMessage<MaldjEvent>(MaldjNet.Write, MaldjNet.Read, onClient: MaldjNet.Receive);
        ctx.AddNetMessage<MaldxEvent>(MaldxNet.Write, MaldxNet.Read, onClient: MaldxNet.Receive);
        ctx.AddNetMessage<OrcaNotice>(OrcaNet.Write, OrcaNet.Read, onClient: OrcaNet.Receive);
        Vanguard2EwWiring.RegisterNet(ctx);
        Vanguard2OrdnanceWiring.RegisterNet(ctx);
        Vanguard2GroundWiring.RegisterNet(ctx);

        ctx.BindPeerAuth(VanguardNet.OnClientAuthenticated);
        ctx.BindPeerAuth(SkywellNet.OnClientAuthenticated);
        ctx.BindPeerAuth(RemoraNet.OnClientAuthenticated);
        ctx.BindPeerAuth(Sa74Net.OnClientAuthenticated);
        ctx.BindPeerDisconnect(VanguardNet.OnPeerDisconnected);

        ctx.AddSceneService<DronePilot>(60).Configure(net, droneControls);
        ctx.AddSceneService<DroneFlightView>(60);
        ctx.AddSceneService<DroneFlightHud>(60).Configure(droneControls);
        ctx.AddSceneService<DroneAirframeService>(60);
        ctx.AddSceneService<DroneLinkFrame>(60);
        DroneLinkService drones = ctx.AddSceneService<DroneLinkService>(60);
        drones.Configure(net);

        Action<UnitControlKind> onLocalUnitPossession = _ =>
        {
            DronePilot dp = DronePilot.Active;
            if (dp != null && dp.Current != null) dp.Release();
            else if (drones != null && drones.Piloting) drones.StopPiloting();
        };
        var scopeGauges = new VanguardScopeGauges(drones);
        Func<UnitDefinition, GameObject> flownArt = Vanguard2EwWiring.FlownArt;
        ctx.BindState(
            () =>
            {
                UnitControlState.LocalPossessionEntered += onLocalUnitPossession;
                scopeGauges.Register();
                AircraftCapabilityState.FlownArt = flownArt;
                MenuReturnCleanup.Register("aircraft.sa74-vfx", Sa74ThermonuclearVfx.ReleaseVfxBundle, order: 50);
            },
            () =>
            {
                MenuReturnCleanup.Unregister("aircraft.sa74-vfx");
                Sa74ThermonuclearVfx.ReleaseVfxBundle();
                UnitControlState.LocalPossessionEntered -= onLocalUnitPossession;
                scopeGauges.Unregister();
                if (AircraftCapabilityState.FlownArt == flownArt) AircraftCapabilityState.FlownArt = null;
                ThreatScan.Clear();
                SkywellBoard.Clear();
                SkywellStations.Clear();
                Vanguard2EwWiring.OnTeardown();
                Vanguard2OrdnanceWiring.OnTeardown();
                Vanguard2GroundWiring.OnTeardown();
                ApogeeStore.Reset();
                VanguardLabels.Reset();
                VanguardWarheadFx.Reset();
            });
        ctx.BindPort(AircraftCapabilityState.SkywellWingSlot, skywell);
        ctx.BindPort(AircraftCapabilityState.SkywellHudSlot, new SkywellHudAdapter(skywellHud));
        ctx.BindPort(AircraftCapabilityState.DronesSlot, drones);
    }

    private sealed class SkywellHudAdapter : ISkywellHudPort
    {
        private readonly SkywellHud hud;

        public SkywellHudAdapter(SkywellHud hud) => this.hud = hud;

        public bool Carried => hud != null && hud.Carried;
        public bool Deployed => hud != null && hud.Deployed;
        public string Stock => hud != null ? hud.Stock : string.Empty;
        public bool PitAvailable => hud != null && hud.PitAvailable;
        public byte PitMode => hud != null ? hud.PitMode : (byte)0;
        public int PitStationCount => hud != null ? hud.PitStationCount : 0;

        public void Toggle() { if (hud != null) hud.Toggle(); }
        public void SetPitMode(byte mode) { if (hud != null) hud.SetPitMode(mode); }
        public int PitStationAt(int slot) => hud != null ? hud.PitStationAt(slot) : -1;
        public string PitStationLabel(int station) => hud != null ? hud.PitStationLabel(station) : null;
        public string PitStationStatus(int station) => hud != null ? hud.PitStationStatus(station) : null;
        public void PrioritiseStation(int station) { if (hud != null) hud.PrioritiseStation(station); }
    }
}
