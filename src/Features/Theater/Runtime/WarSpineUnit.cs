using System;
using UnityEngine;
using BoscaliSummer.Features.Theater.Patches;
using BoscaliSummer.Features.Theater.Presentation;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Installs the living war: its services, war net messages, save entry, ports, HUD feedback, front map layer, event banner
/// and encyclopedia; needs the territory and naval unit.
/// </summary>
internal sealed class WarSpineUnit : ExtensionUnit
{
    public override string UnitId => "war-spine";
    public override string[] DependsOnUnits => new[] { "territory-and-naval" };

    public override Type[] PatchTypes => new[]
    {
        typeof(WarProductionCyclePatch),
        typeof(MissionPositionAdvancePriorityPatch),
        typeof(MissionPositionDeliveryPriorityPatch),
        typeof(GroundFrontDepotPatch),
        typeof(AirPackageTargetPatch),
        typeof(AirMissionStationPatch),
        typeof(WarAirDeployPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var eventsSettings = new EventsSettings(ctx);
        var airFormationSettings = new AirFormationSettings(ctx);
        ctx.Services.TryGet(out TheaterOpsSettings theaterOpsSettings);

        WarNet warNet = ctx.AddRunner(new WarNet(), TickMask.None, NetRole.Any, resetOrder: 69);
        WarRegimentSteerer warSteerer = ctx.AddSceneService<WarRegimentSteerer>(61);
        WarSpineService warSpine = ctx.AddSceneService<WarSpineService>(60);
        TheaterAirDirector airDirector = ctx.AddSceneService<TheaterAirDirector>(62);
        airDirector.Configure(airFormationSettings, ctx.Logger);
        warSteerer.Configure(
            warSpine,
            () => theaterOpsSettings != null && theaterOpsSettings.FrontlineTacticsEnabled.Value && WarSpineService.Living);
        warSpine.Configure(warNet, warSteerer, ctx.Logger, eventsSettings);
        warSpine.SetAirDirector(airDirector);
        warNet.Configure(warSpine);
        WarPlantService warPlants = ctx.AddRunner(new WarPlantService(), TickMask.None, NetRole.Any, resetOrder: 70);
        warPlants.Configure(warSpine, ctx.Logger);
        warSpine.SetPlantService(warPlants);
        ctx.Every(WarPlantService.PollS, warPlants.Poll, NetRole.Any, unscaled: false, label: "WarPlants");
        ctx.AddNetMessage<WarGraphMessage>(WarNet.WriteGraph, WarNet.ReadGraph, onClient: warNet.ReceiveGraph);
        ctx.AddNetMessage<WarSnapshotMessage>(WarNet.WriteSnapshot, WarNet.ReadSnapshot, onClient: warNet.ReceiveSnapshot);
        ctx.AddNetMessage<WarDeltaMessage>(WarNet.WriteDelta, WarNet.ReadDelta, onClient: warNet.ReceiveDelta);
        ctx.AddNetMessage<WarOrderMessage>(WarNet.WriteOrder, WarNet.ReadOrder, onServer: warNet.ReceiveOrder);
        ctx.AddNetMessage<WarOrderReplyMessage>(WarNet.WriteOrderReply, WarNet.ReadOrderReply, onClient: warNet.ReceiveOrderReply);
        ctx.AddNetMessage<WarNoticeMessage>(WarNet.WriteNotice, WarNet.ReadNotice, onClient: warNet.ReceiveNotice);
        ctx.Every(1.0f, warNet.PollClientSide, NetRole.Client, label: "WarNet.ClientSide");
        ctx.BindPeerDisconnect(warNet.OnPeerDisconnected);
        ctx.BindState(
            () =>
            {
                NetHub.ClientStateChanged += warNet.OnClientState;
                BattleSaves.Saving += warSpine.FlushSpawnQueue;
                UnitReportKilledPatch.AfterReport += warSpine.OnUnitKilled;
            },
            () =>
            {
                NetHub.ClientStateChanged -= warNet.OnClientState;
                BattleSaves.Saving -= warSpine.FlushSpawnQueue;
                UnitReportKilledPatch.AfterReport -= warSpine.OnUnitKilled;
            });
        ctx.BindPeerAuth(warNet.OnServerAuthenticated);
        ctx.BindState(BattleSaves.Register("war", warSpine.CaptureSaveStub, warSpine.RestoreSaveStub));
        if (!Application.isBatchMode)
        {
            WarHudFeedbackRunner warHud = ctx.AddRunner(new WarHudFeedbackRunner(), TickMask.None, NetRole.Any, resetOrder: 68);
            ctx.Every(WarHudFeedbackRunner.IntervalSeconds, warHud.Tick, NetRole.Any, label: "WarHudFeedback");
            ctx.BindState(null, warHud.ReleaseZoneChip);
            ctx.AddSceneService<WarFrontMapLayer>(68);
            ctx.AddRunner(new EventsAlertBanner(), TickMask.Frame, NetRole.Any, "events", resetOrder: 75).Configure(eventsSettings);
            EncyclopediaWindow encyclopedia = ctx.AddRunner(new EncyclopediaWindow(), TickMask.Frame, NetRole.Any, resetOrder: 76);
            encyclopedia.Configure(eventsSettings);
            ctx.BindState(null, encyclopedia.Unbind);
            ctx.AddMfdPage(new EncyclopediaMfdPanel(eventsSettings));
        }

        ctx.BindPort<IWarCommandPort>(WarState.CommandSlot, warSpine);
        ctx.BindPort<IWarOpsHostPort>(WarState.OpsHostSlot, warSpine);
        ctx.BindPort<ITheaterWarPort>(TheaterState.WarSlot, new TheaterWarPortAdapter(warSpine));

        ctx.BindState(
            () =>
            {
                SecondaryObjectivesState.Bind(warSpine.Adapters);
                JobBoardState.RegisterSource(warSpine.Adapters.CreateJobBoardSource());
            },
            () =>
            {
                if (airDirector != null) airDirector.TeardownReset();
                if (warSpine != null) warSpine.TeardownReset();
                WarResources.ClearPlants();
                SecondaryObjectivesState.Unbind();
                JobBoardState.UnregisterSource("operations");
                PoliticsWire.Clear();
            });
    }

    private sealed class TheaterWarPortAdapter : ITheaterWarPort
    {
        private readonly WarSpineService spine;

        public TheaterWarPortAdapter(WarSpineService spine) => this.spine = spine;

        public bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
        {
            if (spine != null) return spine.Adapters.TryMeasureCensus(hq, out census);
            census = TheaterCensus.Unmeasured;
            return false;
        }

        public bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled)
        {
            if (spine != null) return spine.Adapters.TryGetLatestCensus(out census, out appliedAtUnscaled);
            census = TheaterCensus.Unmeasured;
            appliedAtUnscaled = -1f;
            return false;
        }

        public bool TryGetContractMultiplier(int factionId, out float multiplier)
        {
            if (spine != null) return spine.Adapters.TryGetContractMultiplier(factionId, out multiplier);
            multiplier = 1f;
            return false;
        }

        public bool TryGetMorale(int factionId, out float morale)
        {
            if (spine != null) return spine.Adapters.TryGetMorale(factionId, out morale);
            morale = 0f;
            return false;
        }

        public bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
        {
            if (spine != null) return spine.Adapters.TryGetShownMorale(factionId, out morale, out contractMultiplier);
            morale = 0f;
            contractMultiplier = 1f;
            return false;
        }

        public void AwardMorale(int factionId, float delta)
        {
            if (spine != null) spine.Adapters.AwardMorale(factionId, delta);
        }

        public bool TryGetMainEffort(string factionName, out string objectiveLabel)
        {
            if (spine != null) return spine.TryGetMainEffortLabel(factionName, out objectiveLabel);
            objectiveLabel = null;
            return false;
        }

        public TheaterState.IHighCommandHandler HighCommand => spine != null ? spine.Adapters : null;
        public TheaterState.IActiveEventsHandler ActiveEvents => spine != null ? spine.Adapters : null;
    }
}
