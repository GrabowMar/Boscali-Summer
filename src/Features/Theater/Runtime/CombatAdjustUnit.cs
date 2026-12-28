using System;
using BepInEx.Bootstrap;
using BoscaliSummer.Features.Theater.Patches;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Installs the combat tweaks and lists their Harmony patches; link, fog, track expiry and missile faults stand down when
/// the external combat overhaul mod is loaded.
/// </summary>
internal sealed class CombatAdjustUnit : ExtensionUnit
{
    private const string ExternalCombatGuid = "com.cnoevil.nuclearoption.overhaul";

    public override string UnitId => "combat-adjust";

    public override Type[] PatchTypes => new[]
    {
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
    };

    public override void Install(ModuleContext ctx)
    {
        bool externalCombat = Chainloader.PluginInfos.ContainsKey(ExternalCombatGuid);
        var combatSettings = new CombatAdjustSettings(ctx, () => externalCombat);
        if (externalCombat)
            ctx.Logger.LogInfo("External combat overhaul loaded: combat link, fog, expiry and missile faults stand down; smoke, decoys and EMCON stay.");
        CombatAdjustService combatAdjust = ctx.AddRunner(new CombatAdjustService(), TickMask.Frame, NetRole.Any, "combat", resetOrder: 60);
        combatAdjust.Configure(combatSettings, externalCombat);
        ctx.BindState(combatAdjust.Bind, combatAdjust.Unbind);
    }
}
