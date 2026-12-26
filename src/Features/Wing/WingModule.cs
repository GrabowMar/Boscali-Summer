using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.UnitControl;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.UnitControl;
using BoscaliSummer.Features.Wing.Visuals;

namespace BoscaliSummer.Features.Wing;

internal sealed class WingModule : BoscaliExtension
{
    private static readonly ModuleMetadata[] Subs =
    {
        Subsystem("wing", "Wing Command"),
        Subsystem("squad", "Squad / ace hunts"),
        Subsystem("progression", "Progression", "squad"),
        Subsystem("unit-control", "Direct unit control"),
    };

    private static readonly Type[] Patches =
    {
        typeof(SquadDamagePatch),
        typeof(SquadPilotDeathPatch),
        typeof(AircraftEngineMapPatch),
        typeof(WingMapIconColorPatch),
        typeof(WingShowAirbasePatch),
        typeof(WmcMapControlsPatch),
        typeof(WmcMapClickIconPatch),
        typeof(BounceGuard),
        typeof(EjectGuard),
        typeof(RunwayLockPatch),
        typeof(SwitchStateGuard),
        typeof(WingEcmSpecialistPatch),
        typeof(WingFlareReflexPatch),
        typeof(WingKillMessagePatch),
        typeof(WingLuckPatch),
        typeof(WingPilotKillerPatch),
        typeof(SurvivorCapturePatch),
        typeof(SurvivorDisabledPatch),
        typeof(SurvivorSpawnPatch),
        typeof(SurvivorStatePatch),
        typeof(WingTakeoverPatches),
        typeof(WingTakeoverCanopyPatch),
        typeof(WingTargetPatch),
        typeof(UnitControlGroundUpdateJobPatch),
        typeof(UnitControlGroundApplyJobPatch),
        typeof(UnitControlGroundCheckObstaclesPatch),
        typeof(UnitControlGroundStopPatch),
        typeof(UnitControlGroundStowTurretsPatch),
        typeof(UnitControlGroundLeaveRoadPatch),
        typeof(UnitControlGroundReturnToRoadPatch),
        typeof(UnitControlUnitCommandDestinationPatch),
        typeof(GroundOrderSpreadPatch),
        typeof(UnitControlShipAiSteerPatch),
        typeof(UnitControlShipAiChooseTargetPatch),
        typeof(UnitControlShipAiHoldPositionPatch),
        typeof(UnitControlShipAiDelayedUpdatePatch),
        typeof(UnitControlAssaultCarrierUpdatePatch),
        typeof(UnitControlTurretFixedUpdatePatch),
        typeof(UnitControlFireControlAssessmentPatch),
        typeof(UnitControlFireControlDistributePatch),
        typeof(UnitControlFireControlStrategicPatch),
        typeof(UnitControlFireControlPlanSalvoPatch),
        typeof(UnitControlWeaponStationFirePatch),
        typeof(UnitControlUnitRegisterHitPatch),
        typeof(UnitControlUnitHitOnPhysicsFramePatch),
        typeof(UnitControlPilotFixedUpdatePatch),
        typeof(UnitControlPilotUpdatePatch),
        typeof(UnitControlCameraOrbitMovePatch),
        typeof(UnitControlGameplayUiResumePatch),
        typeof(UnitControlGameplayUiCloseJoinPatch),
        typeof(UnitControlGameplayUiSelectAircraftPatch),
        typeof(UnitControlGameplayUiShowJoinPatch),
        typeof(UnitControlJoinFactionReleasePatch),
        typeof(UnitControlExtraUiInputPatch),
        typeof(UnitControlPlayerShowMapPatch),
        typeof(UnitControlCameraFollowGuardPatch),
        typeof(UnitControlCameraShakePatch),
        typeof(UnitControlHudMarkerOcclusionPatch),
        typeof(UnitControlUnitDebugFollowPatch),
        typeof(UnitControlUnitDebugUpdatePatch),
    };

    public override string Id => "wing";
    public override string DisplayName => "Wing Command, Squad & Progression";
    public override ModuleMetadata[] SubSystems => Subs;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var settings = new WingSettings(ctx);
        WingLog.Init(ctx.Logger);
        WingSavedPilots.Me = settings.PilotProfile;
        WingNet.Init(ctx);
        WingData.Load();
        ctx.BindState(
            () => EmblemMarks.Source = () => AssetStore.Bytes("BoscaliSummer.Progression.emblem-art.bin"),
            () =>
            {
                EmblemMarks.Source = null;
                EmblemMarks.Reset();
                WingSavedPilots.Reset();
                WingPilotRoster.Reset();
                PilotPortrait.Reset();
                WmcStanceFiles.Reset();
                WingLoadoutTemplates.Reset();
                WingLoadoutCatalog.Reset();
                WingLedger.Reset();
                WingAdoption.Reset();
                WingRequisition.Reset();
                WingAcks.Feed.Clear();
                WingToast.Clear();
                EmblemRenderer.Clear();
                IconFactory.Clear();
                WingMarkerBadge.ReleaseMaterial();
                WingUi.Clear();
                WmcMapInput.ClearActive();
                WingData.Reset();
                WingNet.Release();
                WingLog.Release();
                settings.Release();
            });

        // Squad runtime & hooks
        SquadManager squad = ctx.AddRunner(new SquadManager(), TickMask.Frame, resetOrder: 44);
        SquadNet squadNet = ctx.AddComponent<SquadNet>();
        squad.Configure(settings, squadNet);
        ctx.BindState(squad.ReleaseInstance);
        squadNet.Configure(squad, ctx);
        ctx.BindState(
            () => UnitReportKilledPatch.AfterReport += SquadKillPatch.RecordKill,
            () => UnitReportKilledPatch.AfterReport -= SquadKillPatch.RecordKill);
        var scopeGauge = new AceScopeGauge(squad);
        ctx.BindState(scopeGauge.Register, scopeGauge.Unregister);

        // Progression runtime & hooks
        ProgressionManager progression = ctx.AddRunner(new ProgressionManager(), TickMask.Frame, resetOrder: 45);
        ProgressionNet progNet = ctx.AddComponent<ProgressionNet>();
        progNet.Configure(progression, ctx);
        progression.Configure(settings, ctx.Logger, progNet, squad);
        ctx.BindState(progression.ReleaseInstance);
        progression.ConfigureBypass(ctx.Registry.Diagnostics.BypassRequirements);
        ctx.BindState(BattleSaves.Register("progression",
            () => progression.IsActive ? JObject.FromObject(progression.SavePicks()) : null,
            saved => { if (progression.IsActive) progression.LoadPicks(saved.ToObject<Dictionary<ulong, uint>>()); }));
        ctx.BindState(BattleSaves.Register("squad",
            () => MissionProfile.AllowsModule("squad") ? squad.SaveCareers() : null,
            saved => { if (MissionProfile.AllowsModule("squad")) { squad.LoadCareers(saved); progression.KeepPicks(); } }));

        // Direct Unit Control subsystem (ground vehicles, ships, emplacements, friendly aircraft/drones)
        var unitControlSettings = new UnitControlSettings(ctx);
        var unitControlNet = new UnitControlNet();
        UnitControlService unitControl = ctx.AddRunner(
            new UnitControlService(),
            TickMask.Frame | TickMask.Physics,
            resetOrder: 58);
        unitControl.Configure(unitControlSettings, unitControlNet);
        unitControlNet.Configure(unitControl, ctx);
        UnitControlPresenter unitControlPresenter = null;
        if (!Application.isBatchMode)
        {
            unitControlPresenter = ctx.AddSceneService<UnitControlPresenter>(59);
            unitControlPresenter.Configure(unitControlSettings, ctx.Logger);
        }
        ctx.BindState(
            () => UnitReportKilledPatch.AfterReport += unitControl.OnUnitKilledGlobal,
            () =>
            {
                UnitReportKilledPatch.AfterReport -= unitControl.OnUnitKilledGlobal;
                unitControl.Teardown();
                if (unitControlPresenter != null) unitControlPresenter.Teardown();
                unitControlSettings.Release();
            });

        // Wing mission coordinator & services (Mission.Release invokes each service's release callback once)
        WingManager runtime = ctx.AddSceneService<WingManager>(60);
        runtime.Configure(settings);
        ctx.BindState(runtime.ReleaseInstance);

        var wing = new WingService();
        runtime.Mission.Register(wing, WingUpdates.Frame | WingUpdates.Physics, hostOnly: true, release: wing.ReleaseInstance);
        void PublishRoster() => WingMembership.Publish(wing.Members);
        wing.RosterChanged += PublishRoster;

        var plans = new WingPlans(wing);
        runtime.Mission.Register(plans, WingUpdates.Frame, hostOnly: true, release: plans.ReleaseInstance);
        var chatter = new WingChatter(wing);
        runtime.Mission.Register(chatter, WingUpdates.Frame, hostOnly: true, release: chatter.ReleaseInstance);
        var spawns = new SpawnService(wing);
        runtime.Mission.Register(spawns, WingUpdates.Physics, hostOnly: true, release: spawns.ReleaseInstance);
        runtime.Mission.Register(new WingSortieOrders(wing), WingUpdates.Frame, hostOnly: true);
        runtime.Mission.Register(new WingHotkeys(), WingUpdates.Frame);
        runtime.Mission.Register(new WingHudPanel(), WingUpdates.Frame);
        if (!Application.isBatchMode) runtime.Mission.Register(new WingHmdMarkers(), WingUpdates.Frame);
        runtime.Mission.Register(new WingScopeFeed(), WingUpdates.None);

        var squadService = new WingSquadService();
        var radialOrders = new WingRadialOrders(wing);
        var mapMenu = new WingMapMenu(wing);
        SqdMfdPanel sqdPanel = null;

        if (!Application.isBatchMode)
        {
            WmcPanel panel = ctx.AddMfdPage(new WmcPanel());
            runtime.Mission.Register(panel, WingUpdates.Frame, release: panel.ReleaseInstance, late: panel.Overlay.LateTick);

            sqdPanel = ctx.AddMfdPage(new SqdMfdPanel(progression, squad, settings));
            ctx.AddSceneService<AceHuntHud>(54).Configure(squad);
            var insignia = new SquadronInsignia(settings);
            ctx.BindState(insignia.Release);
            TailPaint tailPaint = ctx.AddRunner(new TailPaint(), TickMask.None, resetOrder: 56);
            tailPaint.Configure(settings, ctx.Logger, progNet.Crests, progNet);
            ctx.Every(1f, tailPaint.Poll, label: "TailPaint");
            ctx.OnTeardown(tailPaint.Teardown);
        }

        void SyncProfileBindings()
        {
            bool wingOn = MissionProfile.AllowsModule("wing");
            bool squadOn = MissionProfile.AllowsModule("squad");
            bool progOn = progression.IsActive;

            WingRosterState.BindSquad(squadService);
            WingRosterState.BindRosterView(squadOn ? squad : null);
            WingRosterState.TaskExclusionPredicate = squadOn ? squad.IsExcluded : null;
            WingRosterState.SpawnDebugWing = squadOn ? squad.DebugSpawnWing : null;
            WingRosterState.ClearDebugWings = squadOn ? squad.DebugClearWings : null;

            WingRosterState.BindOrders(wingOn ? radialOrders : null);
            WingRosterState.AutoAdoptFighter = wingOn ? wing.AdoptBayFighter : null;
            if (wingOn) radialOrders.BindExtended();
            else WingRosterState.ExtendedOrders.Unbind();
            WingRosterState.BindMapMenu(wingOn ? mapMenu : null);
            if (!wingOn) WingRosterState.ResetForScene();

            ProgressionState.AuthorizationGradeProvider = progOn ? progression.Grade : null;
        }

        void OnProfileChanged()
        {
            SyncProfileBindings();
            if (sqdPanel != null)
            {
                if (sqdPanel.Screen != null && sqdPanel.Screen.isActive)
                    sqdPanel.Screen.CloseScreen(sqdPanel.Screen.transform.localPosition);
                sqdPanel.Reset();
            }
        }

        void OnProgressionSettingChanged(object sender, EventArgs args) => OnProfileChanged();

        ctx.BindState(
            () =>
            {
                SyncProfileBindings();
                MissionProfile.Changed += OnProfileChanged;
                settings.ProgressionEnabled.SettingChanged += OnProgressionSettingChanged;
            },
            () =>
            {
                MissionProfile.Changed -= OnProfileChanged;
                settings.ProgressionEnabled.SettingChanged -= OnProgressionSettingChanged;
                wing.RosterChanged -= PublishRoster;
                WingTargetPatch.Reset();
                ProgressionState.ClearBindings();
                WingRosterState.ExtendedOrders.Unbind();
                WingRosterState.ClearBindings();
            });

        ctx.Logger.LogInfo($"Wing {WingLog.FullVersion} loaded.");
        ctx.Logger.LogInfo("Plugin ready");
        if (WingSettings.SimRun)
            ctx.Logger.LogInfo("Wing simulation records go to " + WingSettings.RecordsRoot);
        WingLog.Verbose($"DevTools={settings.DevTools.Value} DataRoot={WingSettings.DataRoot}");
    }
}
