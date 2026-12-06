using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed class OpsWipPanel : MfdPage
{
    private readonly ConfigEntry<bool> enabled;

    public OpsWipPanel(ConfigEntry<bool> enabled)
        : base(MfdSlots.Ops, "SUPPORT", "BoscaliOperations.Screen", true, MfdMount.Claim)
    {
        Rail = new MfdRailInfo("SUPPORT", AvIcon.CallDown, MfdRailGroup.War, 2);
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => enabled.Value && MissionProfile.AllowsModule("support");

    protected override void Compose(AvConsole console)
    {
        AvFlow page = console.Page(0);
        page.Section(AvIcon.CallDown, "OPS — REWORK IN PROGRESS");
        AvRow row = page.Add(new AvRow(page.Content));
        row.Set(
            "SITE-GROUNDED REBUILD",
            "Support calls, SPACE, CYBER and SOF are being rebuilt as site-grounded actions.",
            "WIP",
            AvState.Info);
    }
}
