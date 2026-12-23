using System;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Theater.Patches.AirSurvival;
using BoscaliSummer.Features.Theater.Patches.CombatAdjust;
using BoscaliSummer.Features.Theater.Patches.TheaterOps;
using BoscaliSummer.Features.Theater.Patches.Trenches;
using BoscaliSummer.Features.Theater.Patches.UrbanCombat;
using BoscaliSummer.Features.Theater.Presentation.Events;
using BoscaliSummer.Features.Theater.Presentation.Trenches;
using BoscaliSummer.Features.Theater.Presentation.UrbanCombat;
using BoscaliSummer.Features.Theater.Presentation.War;
using BoscaliSummer.Features.Theater.Runtime.CombatAdjust;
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
        new ModuleMetadata("living-war", "Living war: AI generals, war production, convoys, reinforcements, resource plants, AI OPS"),
        new ModuleMetadata("events", "World events and their modifiers"),
        new ModuleMetadata("trenches", "Dynamic modular trench networks"),
        new ModuleMetadata("theater-ops", "Naval front"),
        new ModuleMetadata("air-survival", "AI combat stationing and countermeasure survival", "theater-ops"),
        new ModuleMetadata("combat", "Link discipline, track fog, missile faults, smoke, decoys, SAM EMCON"),
        new ModuleMetadata("urban-combat", "Zone garrisons, air defense camps, urban siege, air assault, warzone"),
    };

    public override Type[] PatchTypes => new[]
    {
        typeof(WarProductionCyclePatch),
        typeof(TrenchNestClientPatch),
        typeof(TrenchNestServerPatch),
        typeof(MissionPositionAdvancePriorityPatch),
        typeof(MissionPositionDeliveryPriorityPatch),
        typeof(GroundFrontDepotPatch),
        typeof(PathfindingAbeamArrivalPatch),
        typeof(GroundVehicleBumpReverseSettlePatch),
        typeof(RepairerAntiHijackPatch),
        typeof(RoadPathfinderAStarPatch),
        typeof(GroundFollowerSteeringPatch),
        typeof(GroundCheckObstaclesLobotomyPatch),
        typeof(GroundObstaclesJobLobotomyPatch),
        typeof(GroundVehicleSleepPatch),
        typeof(GroundVehicleDamageWakePatch),
        typeof(GroundSettledPathfinderPatch),
        typeof(GroundFarLodNetSyncPatch),
        typeof(GroupSharedSensorPatch),
        typeof(MobileArtilleryDriveLobotomyPatch),
        typeof(RearmVehicleDriveLobotomyPatch),
        typeof(WreckCollectorFindWreckLobotomyPatch),
        typeof(WreckCollectorFindDepotLobotomyPatch),
        typeof(AirFixedWingOn10sLobotomyPatch),
        typeof(AirFixedWingOn5sLobotomyPatch),
        typeof(AirFixedWingOn1sLobotomyPatch),
        typeof(AirFixedWingFixedUpdateLobotomyPatch),
        typeof(AirHeloOn10sLobotomyPatch),
        typeof(AirHeloOn5sLobotomyPatch),
        typeof(AirHeloOn1sLobotomyPatch),
        typeof(AirHeloFixedUpdateLobotomyPatch),
        typeof(AirPackageTargetPatch),
        typeof(AirSimplePhysicsSetModePatch),
        typeof(AirSimplePhysicsCheckRadarAltPatch),
        typeof(TurretStancePriorityPatch),
        typeof(TurretControllerStancePatch),
        typeof(FireControlSalvoStancePatch),
        typeof(CombatAiStanceWeightPatch),
        typeof(CaptureScaledTimePatch),
        typeof(TurretEngagedRescanThrottlePatch),
        typeof(TurretConeScanThrottlePatch),
        typeof(TurretOutOfReachPatch),
        typeof(ThreatTrackerDeadLoopPatch),
        typeof(FactionHqTrackingDedupPatch),
        typeof(NavalFrontChooseTargetPatch),
        typeof(AirMissionStationPatch),
        typeof(WarAirDeployPatch),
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
        // Settings (bound in original section names for backwards config compatibility). Nation, HighCommand and
        // DynamicOperations are retired: the War spine replaced them and BepInEx keeps their values as orphans.
        var eventsSettings = new EventsSettings(ctx);
        var trenchSettings = new TrenchesSettings(ctx);
        var theaterOpsSettings = new TheaterOpsSettings(ctx, WarRegimentSteerer.HasRtsCommander);
        var lobotomySettings = new UnitLobotomySettings(ctx);
        var airFormationSettings = new AirFormationSettings(ctx);

        UnitLobotomyRuntime lobotomyRuntime = ctx.AddSceneService<UnitLobotomyRuntime>(45);
        lobotomyRuntime.Configure(lobotomySettings);

        bool externalCombat = Chainloader.PluginInfos.ContainsKey(ExternalCombatGuid);
        var combatSettings = new CombatAdjustSettings(ctx, () => externalCombat);
        var urbanSettings = new UrbanCombatSettings(ctx);

        // Territory control view (census & morale are served by WarSpineService adapters)
        TerritoryControlView territory = ctx.AddSceneService<TerritoryControlView>(52);
        float cellSize = ctx.Registry.TryGet("Command", "GridCellSizeMetres", out ConfigEntry<int> gridCell)
            ? gridCell.Value
            : TacticalSectorGrid.DefaultCellSize;
        territory.Configure(cellSize, ctx.Logger);

        // Trenches: the host plans lines along the measured front, grows and garrisons them; clients mirror the geometry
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

        // TheaterOps: naval stays active; ground steering and logistics replaced by War Spine + WarRegimentSteerer.
        NavalFrontService naval = ctx.AddSceneService<NavalFrontService>(50);
        naval.Configure(theaterOpsSettings);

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

        ZoneGarrisonManager.SiegeEvent += UrbanSiegeNet.Relay;
        ctx.OnTeardown(() => ZoneGarrisonManager.SiegeEvent -= UrbanSiegeNet.Relay);
        ctx.AddNetMessage<UrbanSiegeNotice>(UrbanSiegeNet.Write, UrbanSiegeNet.Read, onClient: UrbanSiegeNet.Receive);
        ctx.AddNetMessage<UrbanBreachNotice>(UrbanSiegeNet.WriteBreach, UrbanSiegeNet.ReadBreach, onClient: UrbanSiegeNet.ReceiveBreach);
        ctx.AddNetMessage<RopeExfilRequest>(AirAssaultNet.WriteRequest, AirAssaultNet.ReadRequest, onServer: assaultNet.ReceiveRequest);
        ctx.AddNetMessage<RopeExfilEvent>(AirAssaultNet.WriteEvent, AirAssaultNet.ReadEvent, onClient: assaultNet.ReceiveEvent);
        ctx.AddNetMessage<RopeExfilDone>(AirAssaultNet.WriteDone, AirAssaultNet.ReadDone, onClient: assaultNet.ReceiveDone);
        assault.SquadAboard += assaultNet.BroadcastExfilDone;
        ctx.AddNetMessage<LandingZoneOrder>(LandingZoneNet.WriteOrder, LandingZoneNet.ReadOrder, onServer: lzNet.ReceiveOrder);
        ctx.AddNetMessage<LandingZoneEvent>(LandingZoneNet.WriteEvent, LandingZoneNet.ReadEvent, onClient: lzNet.ReceiveEvent);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += lzNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= lzNet.OnServerAuthenticated);
        }

        // War Spine (unified strategic model, AI general, group steering, air director, net sync, adapters, map layer)
        WarNet warNet = ctx.AddSceneService<WarNet>(69);
        WarRegimentSteerer warSteerer = ctx.AddSceneService<WarRegimentSteerer>(61);
        WarSpineService warSpine = ctx.AddSceneService<WarSpineService>(60);
        TheaterAirDirector airDirector = ctx.AddSceneService<TheaterAirDirector>(62);
        airDirector.Configure(airFormationSettings, ctx.Logger);
        warSteerer.Configure(warSpine, () => theaterOpsSettings.FrontlineTacticsEnabled.Value && WarSpineService.Living);
        warSpine.Configure(warNet, warSteerer, ctx.Logger, eventsSettings);
        warSpine.SetAirDirector(airDirector);
        warNet.Configure(warSpine);
        WarPlantService warPlants = ctx.AddSceneService<WarPlantService>(70);
        warPlants.Configure(warSpine, ctx.Logger);
        warSpine.SetPlantService(warPlants);
        ctx.AddNetMessage<WarGraphMessage>(WarNet.WriteGraph, WarNet.ReadGraph, onClient: warNet.ReceiveGraph);
        ctx.AddNetMessage<WarSnapshotMessage>(WarNet.WriteSnapshot, WarNet.ReadSnapshot, onClient: warNet.ReceiveSnapshot);
        ctx.AddNetMessage<WarDeltaMessage>(WarNet.WriteDelta, WarNet.ReadDelta, onClient: warNet.ReceiveDelta);
        ctx.AddNetMessage<WarOrderMessage>(WarNet.WriteOrder, WarNet.ReadOrder, onServer: warNet.ReceiveOrder);
        ctx.AddNetMessage<WarOrderReplyMessage>(WarNet.WriteOrderReply, WarNet.ReadOrderReply, onClient: warNet.ReceiveOrderReply);
            ctx.AddNetMessage<WarNoticeMessage>(WarNet.WriteNotice, WarNet.ReadNotice, onClient: warNet.ReceiveNotice);
        NetHub.ClientStateChanged += warNet.OnClientState;
        ctx.OnTeardown(() => NetHub.ClientStateChanged -= warNet.OnClientState);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += warNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= warNet.OnServerAuthenticated);
        }
        ctx.OnTeardown(BattleSaves.Register("war", warSpine.CaptureSaveStub, warSpine.RestoreSaveStub));
        BattleSaves.Saving += warSpine.FlushSpawnQueue;
        ctx.OnTeardown(() => BattleSaves.Saving -= warSpine.FlushSpawnQueue);
        UnitReportKilledPatch.AfterReport += warSpine.OnUnitKilled;
        ctx.OnTeardown(() => UnitReportKilledPatch.AfterReport -= warSpine.OnUnitKilled);
        if (!Application.isBatchMode)
        {
            ctx.AddSceneService<WarFrontMapLayer>(68);
            ctx.AddSceneService<EventsAlertBanner>(75).Configure(eventsSettings);
            ctx.AddSceneService<EncyclopediaWindow>(76).Configure(eventsSettings);
            ctx.AddMfdPage(new EncyclopediaMfdPanel(eventsSettings));
        }

        // Core.State & Core.Effects bindings (all theater layers unified via WarSpineService adapters)
        WorldFireService.IsBuildingOccupied = GarrisonOccupancy.IsOccupied;
        LandingZoneState.Bind(() => lzNet.HasLocal, lzNet.TryGetLocal, lzNet.SetLocal, lzNet.ClearLocal, lzNet.ReachM);
        TheaterState.BindCensus(warSpine.Adapters.TryMeasureCensus, warSpine.Adapters.TryGetLatestCensus);
        TheaterState.BindMorale(warSpine.Adapters.TryGetContractMultiplier, warSpine.Adapters.TryGetMorale,
            warSpine.Adapters.TryGetShownMorale, warSpine.Adapters.AwardMorale);
        TheaterState.BindTerritory(territory);
        TheaterState.BindHighCommand(warSpine.Adapters);
        TheaterState.BindActiveEvents(warSpine.Adapters);
        TheaterState.BindMainEffort(warSpine.TryGetMainEffortLabel);
        TheaterState.BindUrbanSiege(alarm);
        TheaterState.BindBaseDefenseAlarm(() => alarm.IsBaseUnderAttack);
        TheaterState.BindFortification(garrisons.TryFortify, garrisons.Fortify);
        TheaterState.BindZoneUrban(garrisons.TryFortifyZone, garrisons.QueryZoneUrban);
        TheaterState.AirAssault.Bind(new AirAssaultHandler(assault, assaultNet));
        SecondaryObjectivesState.Bind(warSpine.Adapters);
        JobBoardState.RegisterSource(warSpine.Adapters.CreateJobBoardSource());

        ctx.OnTeardown(() =>
        {
            // On quit Unity destroys them first; their OnDestroy already ran TeardownReset.
            if (assault != null) assault.TeardownReset();
            if (garrisons != null) garrisons.TeardownReset();
            if (airDirector != null) airDirector.TeardownReset();
            if (warSpine != null) warSpine.TeardownReset();
            if (lobotomyRuntime != null) lobotomyRuntime.ResetForScene();
            SiegeFloorPatch.Reset();
            AirLobotomyBridge.Reset();
            GroundControlBridge.Reset();
            TheaterState.ClearBindings();
            WarState.Unbind();
            WarResources.ClearPlants();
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
