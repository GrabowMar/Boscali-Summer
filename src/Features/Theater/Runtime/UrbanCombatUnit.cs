using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Theater.Patches;
using BoscaliSummer.Features.Theater.Presentation;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Installs city fighting: rooftop garrisons and sieges, base alarm, air assault, rope exfil and landing zones, with their
/// patches, network messages and links to other features.
/// </summary>
internal sealed class UrbanCombatUnit : ExtensionUnit
{
    public override string UnitId => "urban-combat";

    public override Type[] PatchTypes => new[]
    {
        typeof(AirbaseCapturePatch),
        typeof(GarrisonClientVisualPatch),
        typeof(MountedTroopsFirePatch),
        typeof(TroopRearmPatch),
        typeof(ShellDamagePatch),
        typeof(StrongpointClientGuardPatch),
        typeof(JoinedGunfirePatch),
        typeof(DestroyCommandGuardPatch),
        typeof(ShellDestructPatch),
        typeof(UrbanDefensePatch),
        typeof(SiegeFloorPatch),
        typeof(UrbanArmorPatch),
        typeof(StrikeSuppressionBlastPatch),
        typeof(PinnedNestGunPatch),
        typeof(WarzoneBlastPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var urbanSettings = new UrbanCombatSettings(ctx);
        ZoneGarrisonManager garrisons = ctx.AddSceneService<ZoneGarrisonManager>(63);
        garrisons.Configure(urbanSettings, ctx.Registry.Diagnostics);
        BaseDefenseAlarmService alarm = ctx.AddRunner(new BaseDefenseAlarmService(), TickMask.None, NetRole.Any, resetOrder: 64);
        ctx.BindState(alarm.Bind, alarm.Unbind);
        ctx.Every(BaseDefenseAlarmService.PollInterval, alarm.Poll, NetRole.Any, "urban-combat", unscaled: false, label: "BaseDefenseAlarm");
        AirAssaultController assault = ctx.AddSceneService<AirAssaultController>(65);
        assault.Configure(urbanSettings);
        AirAssaultNet assaultNet = ctx.AddSceneService<AirAssaultNet>(66);
        LandingZoneNet lzNet = ctx.AddSceneService<LandingZoneNet>(66);
        ctx.Every(0.25f, lzNet.Tick, NetRole.Any, "urban-combat", label: "LandingZoneNet");
        if (!Application.isBatchMode)
        {
            ctx.EveryFrame(OccupiedBuildingMarking.TickAll, TickPhase.Update, NetRole.Any, "urban-combat", label: "OccupiedBuildingMarking");
            ctx.BindState(null, OccupiedBuildingMarking.Teardown);
            ctx.AddSceneService<LandingZoneCue>(67);
            ctx.AddSceneService<UrbanSiegeHudLine>(67);
            ctx.AddSceneService<UrbanSiegeMapLayer>(67);
            UrbanBattleDirector warzone = ctx.AddSceneService<UrbanBattleDirector>(68);
            warzone.Configure(urbanSettings);
            ctx.AddClientEffect(warzone);
        }

        ctx.BindState(
            () => ZoneGarrisonManager.SiegeEvent += UrbanSiegeNet.Relay,
            () => ZoneGarrisonManager.SiegeEvent -= UrbanSiegeNet.Relay);
        ctx.AddNetMessage<UrbanSiegeNotice>(UrbanSiegeNet.Write, UrbanSiegeNet.Read, onClient: UrbanSiegeNet.Receive);
        ctx.AddNetMessage<UrbanBreachNotice>(UrbanSiegeNet.WriteBreach, UrbanSiegeNet.ReadBreach, onClient: UrbanSiegeNet.ReceiveBreach);
        ctx.AddNetMessage<RopeExfilRequest>(AirAssaultNet.WriteRequest, AirAssaultNet.ReadRequest, onServer: assaultNet.ReceiveRequest);
        ctx.AddNetMessage<RopeExfilEvent>(AirAssaultNet.WriteEvent, AirAssaultNet.ReadEvent, onClient: assaultNet.ReceiveEvent);
        ctx.AddNetMessage<RopeExfilDone>(AirAssaultNet.WriteDone, AirAssaultNet.ReadDone, onClient: assaultNet.ReceiveDone);
        ctx.BindPeerDisconnect(assaultNet.OnPeerDisconnected);
        ctx.BindState(
            () => assault.SquadAboard += assaultNet.BroadcastExfilDone,
            () => { if (assault != null) assault.SquadAboard -= assaultNet.BroadcastExfilDone; });
        ctx.AddNetMessage<LandingZoneOrder>(LandingZoneNet.WriteOrder, LandingZoneNet.ReadOrder, onServer: lzNet.ReceiveOrder);
        ctx.AddNetMessage<LandingZoneEvent>(LandingZoneNet.WriteEvent, LandingZoneNet.ReadEvent, onClient: lzNet.ReceiveEvent);
        ctx.BindPeerAuth(lzNet.OnServerAuthenticated);
        ctx.BindPeerDisconnect(lzNet.OnPeerDisconnected);

        ctx.BindPort<ITheaterUrbanPort>(TheaterState.UrbanSlot, new TheaterUrbanPortAdapter(alarm, garrisons));
        ctx.BindPort<ITheaterZoneUrbanPort>(TheaterState.ZoneUrbanSlot, new TheaterZoneUrbanPortAdapter(garrisons));
        ctx.BindPort<TheaterState.IAirAssaultHandler>(TheaterState.AirAssaultSlot, new AirAssaultHandler(assault, assaultNet));
        ctx.BindPort<ILandingZonePort>(LandingZoneState.LandingZoneSlot, new LandingZonePortAdapter(lzNet));

        ctx.BindState(
            () => WorldFireService.IsBuildingOccupied = GarrisonOccupancy.IsOccupied,
            () =>
            {
                if (assault != null) assault.TeardownReset();
                if (garrisons != null) garrisons.TeardownReset();
                SiegeFloorPatch.Reset();
                WorldFireService.IsBuildingOccupied = null;
            });
    }

    private sealed class LandingZonePortAdapter : ILandingZonePort
    {
        private readonly LandingZoneNet lzNet;

        public LandingZonePortAdapter(LandingZoneNet lzNet) => this.lzNet = lzNet;

        public bool HasLocal => lzNet != null && lzNet.HasLocal;

        public bool TryGetLocal(out GlobalPosition point)
        {
            if (lzNet != null) return lzNet.TryGetLocal(out point);
            point = default;
            return false;
        }

        public void SetLocal(GlobalPosition point) { if (lzNet != null) lzNet.SetLocal(point); }
        public void ClearLocal() { if (lzNet != null) lzNet.ClearLocal(); }
        public float ReachM(bool halo, float heightAboveZone) => lzNet != null ? lzNet.ReachM(halo, heightAboveZone) : 0f;
    }

    private sealed class TheaterUrbanPortAdapter : ITheaterUrbanPort
    {
        private readonly BaseDefenseAlarmService alarm;
        private readonly ZoneGarrisonManager garrisons;

        public TheaterUrbanPortAdapter(BaseDefenseAlarmService alarm, ZoneGarrisonManager garrisons)
        {
            this.alarm = alarm;
            this.garrisons = garrisons;
        }

        public TheaterState.IUrbanSiegeHandler UrbanSiege => alarm;
        public bool IsBaseUnderAttack => alarm != null && alarm.IsBaseUnderAttack;

        public bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells) =>
            garrisons != null && garrisons.TryFortify(airbase, owner, requester, shells);

        public bool TryFortifyAi(Airbase airbase, FactionHQ owner, int shells) =>
            garrisons != null && garrisons.Fortify(airbase, owner, shells);
    }

    private sealed class TheaterZoneUrbanPortAdapter : ITheaterZoneUrbanPort
    {
        private readonly ZoneGarrisonManager garrisons;

        public TheaterZoneUrbanPortAdapter(ZoneGarrisonManager garrisons) => this.garrisons = garrisons;

        public bool TryFortifyZone(int zoneId, byte side) =>
            garrisons != null && garrisons.TryFortifyZone(zoneId, side);

        public bool QueryZoneUrban(int zoneId, out int tier, out int intactNests, out int initialNests)
        {
            if (garrisons != null) return garrisons.QueryZoneUrban(zoneId, out tier, out intactNests, out initialNests);
            tier = 0;
            intactNests = 0;
            initialNests = 0;
            return false;
        }
    }

    private sealed class AirAssaultHandler : TheaterState.IAirAssaultHandler
    {
        private readonly AirAssaultController controller;
        private readonly AirAssaultNet net;

        public AirAssaultHandler(AirAssaultController controller, AirAssaultNet net)
        {
            this.controller = controller;
            this.net = net;
        }

        public bool ObservationAvailable => controller != null && controller.Available;

        public event Action<int, float, float, int> Landed
        {
            add { if (controller != null) controller.Landed += value; }
            remove { if (controller != null) controller.Landed -= value; }
        }

        public bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
        {
            if (controller != null) return controller.TryRooftop(x, z, out shellId, out roofX, out roofZ);
            shellId = 0;
            roofX = roofZ = 0f;
            return false;
        }

        public bool IsRooftopAvailable(int shellId) => controller != null && controller.IsRooftopAvailable(shellId);
        public bool CanRequestExfil => net != null && net.CanRequestExfil;
        public void RequestExfil() { if (net != null) net.RequestExfil(); }
    }
}
