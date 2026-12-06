using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Support.Presentation;

namespace BoscaliSummer.Features.Support;

internal sealed class SupportModule : FeatureModule
{
    private static readonly string[] Deps = { "wing" };

    public override string Id => "support";
    public override string DisplayName => "Support operations";
    public override string[] Dependencies => Deps;
    public override Type[] PatchTypes => Array.Empty<Type>();

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        SettingsSection settings = ctx.Settings("Support");
        ConfigEntry<bool> enabled = settings.Switch("Enabled", true,
            "Enable the Boscali support board. Turning this off skips the whole feature, " +
            "including its network handlers and the SUPPORT page. " +
            "Host-authoritative: on a server, only the host's value applies.");

        if (!Application.isBatchMode)
            ctx.AddMfdPage(new OpsWipPanel(enabled));
    }
}
