using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Mission.Patches;
using BoscaliSummer.Features.Mission.Presentation;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Installs the ARES game-master console: its on/off setting, patches, tabs, live editor with its shortcut key, and the
/// aircraft repair that other code borrows.
/// </summary>
internal sealed class AresUnit : ExtensionUnit
{
    private ConfigEntry<bool> aresEnabledEntry;

    public override string UnitId => "ares";

    public override Type[] PatchTypes => AresPatches.All;

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        aresEnabledEntry = settings.Section("Ares").Toggle("Enabled", true,
            "ARES game-master console on the MISC screen: spawn and manage units, god powers and cheats. " +
            "Host only. Applies at the next launch.");
    }

    protected override bool IsEnabled(SettingsRegistry settings) => aresEnabledEntry == null || aresEnabledEntry.Value;

    public override void Install(ModuleContext ctx)
    {
        AresHost host = ctx.AddSceneService<AresHost>(79);
        ctx.BindState(
            () => FieldRepair.SystemsRepair = AresHost.RepairAircraftSystems,
            () =>
            {
                if (FieldRepair.SystemsRepair == AresHost.RepairAircraftSystems)
                    FieldRepair.SystemsRepair = null;
            });
        AresTabs tabs = Application.isBatchMode ? null : new AresTabs(host, ctx.Registry);
        host.Configure(ctx.Logger, tabs);
        ctx.BindState(
            () => MissionProfile.Changed += OnProfileChanged,
            () => MissionProfile.Changed -= OnProfileChanged);
        if (tabs == null) return;

        var editor = new AresEditor();
        editor.Configure(
            host,
            tabs,
            ctx.Settings("Ares").Shortcut("LiveEditorKey", new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl),
                "Opens and closes the ARES live editor (host only)."),
            ctx.RuntimeRoot != null ? ctx.RuntimeRoot.transform : null);
        ctx.AddRunner(editor, TickMask.Frame | TickMask.Late, resetOrder: 79);
        ctx.OnTeardown(editor.Dispose);
    }

    private static void OnProfileChanged()
    {
        if (AresHost.Active != null) AresHost.Active.RefreshAccess();
    }
}
