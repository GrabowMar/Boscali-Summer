using System;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Theater.Patches;
using BoscaliSummer.Features.Theater.Patches.AirSurvival;
using BoscaliSummer.Features.Theater.Patches.CombatAdjust;
using BoscaliSummer.Features.Theater.Patches.DynamicOperations;
using BoscaliSummer.Features.Theater.Patches.TheaterOps;
using BoscaliSummer.Features.Theater.Patches.UrbanCombat;
using BoscaliSummer.Features.Theater.Presentation.Events;
using BoscaliSummer.Features.Theater.Presentation.TheaterOps;
using BoscaliSummer.Features.Theater.Presentation.Trenches;
using BoscaliSummer.Features.Theater.Presentation.UrbanCombat;
using BoscaliSummer.Features.Theater.Presentation.War;
using BoscaliSummer.Features.Theater.Runtime.CombatAdjust;
using BoscaliSummer.Features.Theater.Runtime.DynamicOperations;
using BoscaliSummer.Features.Theater.Runtime.Events;
using BoscaliSummer.Features.Theater.Runtime.HighCommand;
using BoscaliSummer.Features.Theater.Runtime.Nation;
using BoscaliSummer.Features.Theater.Runtime.Strategic;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.Trenches;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;
using BoscaliSummer.Features.Theater.Runtime.War;
using BoscaliSummer.Features.Theater.Visuals.Trenches;
using BoscaliSummer.Features.Theater.Visuals.UrbanCombat.Warzone;

namespace BoscaliSummer.Features.Theater;

internal sealed class TheaterModule : FeatureModule
{
    private const string ExternalCombatGuid = "com.cnoevil.nuclearoption.overhaul";

    public override string Id => "theater";
    public override string DisplayName => "Strategic Theater, Living Front, Operations, Combat & Urban Warfare";

    public override ModuleMetadata[] SubSystems => new[]
    {
        new ModuleMetadata("strategic", "Strategic layer: territory, morale, census"),
        new ModuleMetadata("high-command", "Chain of command and VIP staff"),
        new ModuleMetadata("dynamic-operations", "Dynamic secondary operations"),
        new ModuleMetadata("events", "World events and their modifiers"),
        new ModuleMetadata("trenches", "Dynamic modular trench networks"),
        new ModuleMetadata("theater-ops", "Living Front staff and ground steering"),
        new ModuleMetadata("air-survival", "AI combat stationing and countermeasure survival", "theater-ops"),
        new ModuleMetadata("combat", "Link discipline, track fog, missile faults, smoke, decoys, SAM EMCON"),
        new ModuleMetadata("urban-combat", "Zone garrisons, air defense camps, urban siege, air assault, warzone"),
    };

    public override Type[] PatchTypes => new[]
    {
        typeof(NationFactoryPatch),
        typeof(NationConvoyDrawPatch),
        typeof(NationConvoyGatePatch),
        typeof(NationKillPatch),
        typeof(HighCommandDamagePatch),
        typeof(OperationJamPatch),
        typeof(OperationRescuePatch),
        typeof(OperationRepairPatch),
        typeof(OperationSupplyPatch),
        typeof(OperationSupplyTransferPatch),
        typeof(TrenchNestClientPatch),
        typeof(TrenchNestServerPatch),
        typeof(TrenchWorksDetectionPatch),
        typeof(MissionPositionAdvancePriorityPatch),
        typeof(MissionPositionDeliveryPriorityPatch),
        typeof(GroundFrontDepotPatch),
        typeof(NavalFrontChooseTargetPatch),
        typeof(AirMissionStationPatch),
        typeof(AirMissileFlarePatch),
        typeof(CombatDetectScopePatch),
        typeof(CombatShareGatePatch),
        typeof(CombatFogPatch),
        typeof(CombatAccuracyScopePatch),
        typeof(CombatMissileStartPatch),
        typeof(CombatMissileLocalStartPatch),
        typeof(MissileWaterImpactPatch),
        typeof(CombatProxyFusePatch),
        typeof(CombatAimPatch),
        typeof(CombatSmokeLosPatch),
        typeof(AirbaseCapturePatch),
        typeof(GarrisonClientVisualPatch),
        typeof(MountedTroopsFirePatch),
        typeof(ShellDamagePatch),
        typeof(StrongpointClientGuardPatch),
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
        // Settings (bound in original section names for backwards config compatibility)
        var nationSettings = new NationSettings(ctx);
        var hcSettings = new HighCommandSettings(ctx);
        var opsSettings = new DynamicOperationsSettings(ctx);
        var eventsSettings = new EventsSettings(ctx);
        var trenchSettings = new TrenchesSettings(ctx);

        GroundFrontService groundFront = ctx.AddSceneService<GroundFrontService>(50);
        var theaterOpsSettings = new TheaterOpsSettings(ctx, groundFront.HasRtsCommander);

        bool externalCombat = Chainloader.PluginInfos.ContainsKey(ExternalCombatGuid);
        var combatSettings = new CombatAdjustSettings(ctx, () => externalCombat);
        var urbanSettings = new UrbanCombatSettings(ctx);

        // Strategic: territory, morale, census
        TheaterStateService theater = ctx.AddSceneService<TheaterStateService>(52);
        FactionMoraleNet moraleNet = ctx.AddComponent<FactionMoraleNet>();
        moraleNet.Configure(theater);
        TerritoryControlView territory = ctx.AddSceneService<TerritoryControlView>(52);
        float cellSize = ctx.Registry.TryGet("Command", "GridCellSizeMetres", out ConfigEntry<int> gridCell)
            ? gridCell.Value
            : TacticalSectorGrid.DefaultCellSize;
        territory.Configure(cellSize, ctx.Logger);
        theater.Configure(moraleNet, territory);

        ctx.AddNetMessage<FactionMoraleChanged>(FactionMoraleNet.Write, FactionMoraleNet.Read, onClient: moraleNet.Receive);
        NetHub.ClientStateChanged += moraleNet.OnClientState;
        ctx.OnTeardown(() => NetHub.ClientStateChanged -= moraleNet.OnClientState);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += moraleNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= moraleNet.OnServerAuthenticated);
        }
        ctx.OnTeardown(BattleSaves.Register("morale",
            () =>
            {
                var saved = new JObject();
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                    if (hq != null && hq.faction != null && theater.Morale.TryGet(hq.GetInstanceID(), out float morale))
                        saved[hq.faction.factionName] = morale;
                return saved;
            },
            saved =>
            {
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                    if (hq != null && hq.faction != null && saved[hq.faction.factionName] != null)
                        theater.Morale.TrySet(hq.GetInstanceID(), (float)saved[hq.faction.factionName]);
            }));

        // Nation
        NationNet nationNet = ctx.AddComponent<NationNet>();
        NationService nation = ctx.AddSceneService<NationService>(47);
        nation.Configure(nationSettings, nationNet);
        nationNet.Configure(nation);
        ctx.AddNetMessage<NationIntent>(NationNet.WriteIntent, NationNet.ReadIntent, onServer: nationNet.ReceiveIntent);
        ctx.AddNetMessage<NationReply>(NationNet.WriteReply, NationNet.ReadReply, onClient: nationNet.ReceiveReply);
        ctx.AddNetMessage<NationSnapshot>(NationNet.WriteSnapshot, NationNet.ReadSnapshot, onClient: nationNet.ReceiveSnapshot);
        NetHub.ServerStateChanged += nationNet.OnServerState;
        ctx.OnTeardown(() => NetHub.ServerStateChanged -= nationNet.OnServerState);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += nationNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= nationNet.OnServerAuthenticated);
        }

        // High Command
        HighCommandNet hcNet = ctx.AddComponent<HighCommandNet>();
        HighCommandManager hc = ctx.AddSceneService<HighCommandManager>(46);
        hc.Configure(hcSettings, hcNet);
        hcNet.Configure(hc);
        ctx.AddNetMessage<HighCommandQuery>(HighCommandNet.WriteQuery, HighCommandNet.ReadQuery, onServer: hcNet.ReceiveQuery);
        ctx.AddNetMessage<HighCommandSnapshot>(HighCommandNet.WriteSnapshot, HighCommandNet.ReadSnapshot, onClient: hcNet.ReceiveSnapshot);

        // Dynamic Operations
        OperationsManager ops = ctx.AddSceneService<OperationsManager>(51);
        OperationsNet opsNet = ctx.AddComponent<OperationsNet>();
        opsNet.Configure(ops);
        ops.Configure(opsSettings, opsNet);
        ctx.AddNetMessage<OperationsQuery>(OperationsNet.WriteQuery, OperationsNet.ReadQuery, onServer: opsNet.ReceiveQuery);
        ctx.AddNetMessage<OperationsSnapshot>(OperationsNet.WriteSnapshot, OperationsNet.ReadSnapshot, onClient: opsNet.ReceiveSnapshot);

        var jobs = new OperationJobs(ops);
        JobBoardState.RegisterSource(new JobBoardState.Source("operations", jobs.CopyJobs, jobs.Act, jobs.Release));
        SecondaryObjectivesState.Bind(ops);

        var scopeFeed = new ObjectiveScopeFeed(ops);
        scopeFeed.Register();
        ctx.OnTeardown(scopeFeed.Unregister);
        if (!Application.isBatchMode)
        {
            ctx.AddSceneService<ContractHud>(52).Configure(ops);
            ctx.AddSceneService<ContractMapHud>(53).Configure(ops);
            ctx.AddSceneService<OperationZoneHud>(54).Configure(ops);
        }

        // World Events & Cabinet Dispatch
        EventsManager events = ctx.AddSceneService<EventsManager>(62);
        var eventsNet = new EventsNet(events);
        events.Configure(eventsSettings, eventsNet);
        ctx.AddNetMessage<ActiveEventChanged>(EventsNet.Write, EventsNet.Read, onClient: eventsNet.ReceiveChanged);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += eventsNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= eventsNet.OnServerAuthenticated);
        }
        ctx.OnTeardown(BattleSaves.Register("events",
            () => new JArray(events.SaveRotation()),
            saved => events.LoadRotation(saved.ToObject<int[]>())));

        var cabinet = new CabinetDispatch();
        CabinetDispatch.Active = cabinet;
        ctx.OnTeardown(() => { if (ReferenceEquals(CabinetDispatch.Active, cabinet)) CabinetDispatch.Active = null; });
        if (!Application.isBatchMode)
        {
            ctx.AddMfdPage(new EventsMfdPanel(eventsSettings, events)).Cabinet = cabinet;
            SuperEventAlert alert = ctx.AddSceneService<SuperEventAlert>(67);
            alert.Configure(eventsSettings, events);
            alert.Cabinet = cabinet;
        }

        // Trenches
        TrenchInstancedRenderer trenchVisuals = ctx.AddSceneService<TrenchInstancedRenderer>(60);
        trenchVisuals.Configure(trenchSettings);
        TrenchManager trenches = ctx.AddSceneService<TrenchManager>(61);
        trenches.Configure(trenchSettings, trenchVisuals);
        if (!Application.isBatchMode)
            ctx.AddSceneService<TrenchMapOverlay>(62).Configure(trenchSettings, trenches);
        TrenchNet trenchNet = ctx.AddSceneService<TrenchNet>(63);
        trenchNet.Configure(trenches);
        ctx.AddNetMessage<TrenchGeometryMessage>(TrenchNet.WriteGeometry, TrenchNet.ReadGeometry, onClient: trenchNet.ReceiveGeometry);
        ctx.AddNetMessage<TrenchStateMessage>(TrenchNet.WriteState, TrenchNet.ReadState, onClient: trenchNet.ReceiveState);
        ctx.AddNetMessage<TrenchLineRemovedMessage>(TrenchNet.WriteRemoved, TrenchNet.ReadRemoved, onClient: trenchNet.ReceiveRemoved);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += trenchNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= trenchNet.OnServerAuthenticated);
        }

        // TheaterOps (Living Front)
        TheaterOpsNet priorityNet = ctx.AddComponent<TheaterOpsNet>();
        LivingFrontNet livingNet = ctx.AddComponent<LivingFrontNet>();
        TheaterPriorityService priority = ctx.AddSceneService<TheaterPriorityService>(50);
        TheaterLogisticsService logistics = ctx.AddSceneService<TheaterLogisticsService>(50);
        NavalFrontService naval = ctx.AddSceneService<NavalFrontService>(50);
        LivingFrontService living = ctx.AddSceneService<LivingFrontService>(50);
        priority.Configure(theaterOpsSettings, priorityNet);
        logistics.Configure(theaterOpsSettings);
        naval.Configure(theaterOpsSettings);
        living.Configure(theaterOpsSettings, priority, livingNet, naval);
        livingNet.Configure(living);
        groundFront.Configure(theaterOpsSettings, living);
        priorityNet.Configure(priority);
        if (!Application.isBatchMode)
            ctx.AddSceneService<TheaterOpsHudLine>(51).Configure(living);

        ctx.AddNetMessage<TheaterPriorityQuery>(TheaterOpsNet.WriteQuery, TheaterOpsNet.ReadQuery, onServer: priorityNet.ReceiveQuery);
        ctx.AddNetMessage<TheaterPrioritySnapshot>(TheaterOpsNet.WriteState, TheaterOpsNet.ReadState, onClient: priorityNet.ReceiveState);
        ctx.AddNetMessage<LivingFrontQuery>(LivingFrontNet.WriteQuery, LivingFrontNet.ReadQuery, onServer: livingNet.ReceiveQuery);
        ctx.AddNetMessage<LivingFrontIntent>(LivingFrontNet.WriteIntent, LivingFrontNet.ReadIntent, onServer: livingNet.ReceiveIntent);
        ctx.AddNetMessage<LivingFrontResult>(LivingFrontNet.WriteResult, LivingFrontNet.ReadResult, onClient: livingNet.ReceiveResult);
        ctx.AddNetMessage<LivingFrontSnapshot>(LivingFrontNet.WriteSnapshot, LivingFrontNet.ReadSnapshot, onClient: livingNet.ReceiveSnapshot);
        NetHub.ClientStateChanged += priorityNet.OnClientState;
        NetHub.ServerStateChanged += livingNet.OnServerState;
        NetHub.ClientStateChanged += livingNet.OnClientState;
        var currentNet = GameAccess.NetworkManagerOrNull;
        if (currentNet != null && currentNet.Server != null && currentNet.Server.Active)
            livingNet.OnServerState(true);
        if (currentNet != null && currentNet.Client != null && currentNet.Client.MessageHandler != null)
        {
            priorityNet.OnClientState(true);
            livingNet.OnClientState(true);
        }
        ctx.OnTeardown(() =>
        {
            NetHub.ClientStateChanged -= priorityNet.OnClientState;
            NetHub.ServerStateChanged -= livingNet.OnServerState;
            NetHub.ClientStateChanged -= livingNet.OnClientState;
        });
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += priorityNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= priorityNet.OnServerAuthenticated);
        }

        // CombatAdjust
        if (externalCombat)
            ctx.Logger.LogInfo("External combat overhaul loaded: combat link, fog, expiry and missile faults stand down; smoke, decoys and EMCON stay.");
        ctx.AddSceneService<CombatAdjustService>(60).Configure(combatSettings, externalCombat);

        // UrbanCombat
        ZoneGarrisonManager garrisons = ctx.AddSceneService<ZoneGarrisonManager>(63);
        garrisons.Configure(urbanSettings, ctx.Registry.Diagnostics);
        BaseDefenseAlarmService alarm = ctx.AddSceneService<BaseDefenseAlarmService>(64);
        AirAssaultController assault = ctx.AddSceneService<AirAssaultController>(65);
        assault.Configure(urbanSettings);
        AirAssaultNet assaultNet = ctx.AddSceneService<AirAssaultNet>(66);
        LandingZoneNet lzNet = ctx.AddSceneService<LandingZoneNet>(66);
        if (!Application.isBatchMode)
        {
            ctx.AddSceneService<LandingZoneCue>(67);
            ctx.AddSceneService<UrbanSiegeHudLine>(67);
            ctx.AddSceneService<UrbanSiegeMapLayer>(67);
            UrbanBattleDirector warzone = ctx.AddSceneService<UrbanBattleDirector>(68);
            warzone.Configure(urbanSettings);
            ctx.AddClientEffect(warzone);
        }

        ctx.AddNetMessage<RopeExfilRequest>(AirAssaultNet.WriteRequest, AirAssaultNet.ReadRequest, onServer: assaultNet.ReceiveRequest);
        ctx.AddNetMessage<RopeExfilEvent>(AirAssaultNet.WriteEvent, AirAssaultNet.ReadEvent, onClient: assaultNet.ReceiveEvent);
        ctx.AddNetMessage<LandingZoneOrder>(LandingZoneNet.WriteOrder, LandingZoneNet.ReadOrder, onServer: lzNet.ReceiveOrder);
        ctx.AddNetMessage<LandingZoneEvent>(LandingZoneNet.WriteEvent, LandingZoneNet.ReadEvent, onClient: lzNet.ReceiveEvent);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += lzNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= lzNet.OnServerAuthenticated);
        }

        // War Spine (Milestone 1 read-only backbone + front-line overlay)
        WarNet warNet = ctx.AddSceneService<WarNet>(69);
        WarSpineService warSpine = ctx.AddSceneService<WarSpineService>(60);
        warSpine.Configure(warNet, ctx.Logger);
        warNet.Configure(warSpine);
        ctx.AddNetMessage<WarSnapshotMessage>(WarNet.WriteSnapshot, WarNet.ReadSnapshot, onClient: warNet.ReceiveSnapshot);
        ctx.AddNetMessage<WarDeltaMessage>(WarNet.WriteDelta, WarNet.ReadDelta, onClient: warNet.ReceiveDelta);
        NetHub.ClientStateChanged += warNet.OnClientState;
        ctx.OnTeardown(() => NetHub.ClientStateChanged -= warNet.OnClientState);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += warNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= warNet.OnServerAuthenticated);
        }
        ctx.OnTeardown(BattleSaves.Register("war", warSpine.CaptureSaveStub, warSpine.RestoreSaveStub));
        if (!Application.isBatchMode)
            ctx.AddSceneService<WarFrontMapLayer>(68);

        // Core.State & Core.Effects bindings
        WorldFireService.IsBuildingOccupied = GarrisonOccupancy.IsOccupied;
        LandingZoneState.Bind(() => lzNet.HasLocal, lzNet.TryGetLocal, lzNet.SetLocal, lzNet.ClearLocal, lzNet.ReachM);
        TheaterState.BindCensus(theater.TryMeasure, theater.TryGetLatest);
        TheaterState.BindMorale(theater.TryGetContractMultiplier, theater.TryGetMorale, theater.TryGetShownMorale, theater.Award);
        TheaterState.BindTerritory(territory);
        TheaterState.BindNation(nation);
        TheaterState.BindHighCommand(hc);
        TheaterState.BindActiveEvents(events);
        TheaterState.BindWar(living);
        TheaterState.BindMainEffort(living.TryGetMainEffortLabel);
        TheaterState.BindUrbanSiege(alarm);
        TheaterState.BindBaseDefenseAlarm(() => alarm.IsBaseUnderAttack);
        TheaterState.BindFortification(garrisons.TryFortify, garrisons.Fortify);
        TheaterState.AirAssault.Bind(new AirAssaultHandler(assault, assaultNet));

        ctx.OnTeardown(() =>
        {
            // On quit Unity destroys them first; their OnDestroy already ran TeardownReset.
            if (assault != null) assault.TeardownReset();
            if (garrisons != null) garrisons.TeardownReset();
            if (warSpine != null) warSpine.TeardownReset();
            SiegeFloorPatch.Reset();
            AirMissileFlarePatch.Reset();
            TheaterState.ClearBindings();
            WarState.Unbind();
            SecondaryObjectivesState.Unbind();
            JobBoardState.UnregisterSource("operations");
            LandingZoneState.Unbind();
            WorldFireService.IsBuildingOccupied = null;
        });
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
