using System;
using BepInEx.Configuration;
using BoscaliSummer.Features.Mission.Patches;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Switches on the extra factions such as the Private Military (PMC) mercenaries and binds the PMC tag, full name and icon
/// colour from the config file.
/// </summary>
internal sealed class PmcUnit : ExtensionUnit
{
    public override string UnitId => "pmc";

    public override Type[] PatchTypes => PmcPatches.All;

    public override void Install(ModuleContext ctx)
    {
        SettingsSection sec = ctx.Settings("Pmc");
        ConfigEntry<string> tag = sec.Entry("Tag", "PMC",
            "Short tag shown on unit icons and map lists for the mercenary side. Applies on restart.");
        ConfigEntry<string> displayName = sec.Entry("DisplayName", "Private Military",
            "Full name shown on the faction selection screen. Applies on restart.");
        ConfigEntry<string> color = sec.Entry("Color", "0.2, 0.8, 0.2, 1",
            "Icon and UI colour for PMC, as four RGBA numbers from 0 to 1. Applies on restart.");

        ctx.BindState(
            () => ExtraSides.Install(tag, displayName, color, ctx.Logger),
            ExtraSides.Uninstall);
    }
}
