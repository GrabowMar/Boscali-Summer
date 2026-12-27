using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Presentation;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class ModularBaseSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> VanillaFallback { get; }
    public ConfigEntry<bool> ReplaceSeaFortSpawns { get; }
    public ConfigEntry<bool> ShowMapOverlay { get; }

    public ModularBaseSettings(SettingsSection section)
    {
        Enabled = section.Switch("Enabled", true,
            "Enable geography-aware modular fortified bases (Sea, Flat, Mountain across Tiers 1-3) spawned at mission start.");
        VanillaFallback = section.Switch("VanillaFallback", true,
            "On vanilla maps without map.json modularBases[], spawn deterministic mission-start fortified bastions at t = 0.");
        ReplaceSeaFortSpawns = section.Switch("ReplaceSeaFortSpawns", true,
            "Retire SeaStructureService's delayed mid-game SeaFort spawn while keeping offshore OilRig spawns unchanged.");
        ShowMapOverlay = section.Switch("ShowMapOverlay", true,
            "Draw modular fortified base icons, tier pips, structural integrity, and repair reserve indicators on the tactical map.");
    }
}

internal sealed class ModularBaseUnit : ExtensionUnit
{
    public override string UnitId => "modular-bases";

    public override Type[] PatchTypes => new[]
    {
        typeof(ModularBaseEncyclopediaPatch),
        typeof(ModularBasePrefabPatch),
        typeof(ModularBaseAfloatPatch),
        typeof(ModularBaseDespawnPatch),
        typeof(ModularBaseRepairContributionPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var baseSettings = new ModularBaseSettings(ctx.Settings("ModularBases"));
        ModularBaseService service = ctx.AddComponent<ModularBaseService>();
        service.Configure(baseSettings);
        ctx.AddRunner(service, TickMask.Frame, NetRole.Any, resetOrder: 22);
        ctx.AddService(service);
        ctx.BindPort(ModularBaseState.PortSlot, service);

        ctx.AddSceneService<ModularBaseMapLayer>(resetOrder: 40);
    }
}
