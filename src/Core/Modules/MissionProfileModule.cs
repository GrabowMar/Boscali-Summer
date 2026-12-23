using System;

namespace BoscaliSummer.Core.Modules;

internal sealed class MissionProfileModule : FeatureModule
{
    public override string Id => "mission-profile";
    public override string DisplayName => "Mission start prompt";

    public override Type[] PatchTypes =>
    [
        .. BoscaliMission.PatchTypes,
        .. AiPilotPatches.PatchTypes,
        typeof(MapLoadPatch),
        typeof(UnitReportKilledPatch),
        typeof(SandboxAirframe.InventoryReturn),
        typeof(Core.Ui.PauseSaveButtonPatch),
        typeof(Core.Ui.QuitUnsavedPatch),
        typeof(Core.Ui.RestartUnsavedPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        BoscaliMission.EnsureRegistered(ctx.Registry);
        FieldRepair.Register(ctx);
    }
}
