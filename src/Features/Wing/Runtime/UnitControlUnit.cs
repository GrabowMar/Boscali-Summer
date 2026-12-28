using System;
using UnityEngine;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Lets the player take over ground vehicles, ships, emplacements, AI aircraft and drones: installs the game patches,
/// settings, network messages, service and screen presenter for it.
/// </summary>
internal sealed class UnitControlUnit : ExtensionUnit
{
    private static readonly Type[] Patches =
    {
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

    public override string UnitId => "unit-control";
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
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
    }
}
