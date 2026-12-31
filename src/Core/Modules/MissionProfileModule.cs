using System;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects.Immersion;
using UnityEngine;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// The always-loaded core module that installs mission selection, AI pilot, road pathfinding, map load and save-warning
/// patches, plus field repair messages and main-menu transient asset cleanup.
/// </summary>
internal sealed class MissionProfileModule : BoscaliExtension
{
    private sealed class CoreGameCacheReset : ISceneService
    {
        public void ResetForScene() => ResetCaches();
    }

    private sealed class MenuCleanupRunner : ISceneService
    {
        public void ResetForScene() => MenuReturnCleanup.RunIfAtMainMenu();
    }

    private static void ResetCaches()
    {
        RoadPathfinderPatch.ResetCache();
        MfdAirbaseFormatter.ClearCache();
        FactionSideMap.Reset();
    }

    private static bool IsAtMainMenu() =>
        NetworkSceneSingleton<LevelInfo>.i == null && GameManager.gameState == GameState.Menu;

    private static void UnloadUnusedAssets() => Resources.UnloadUnusedAssets();

    public override string Id => "mission-profile";
    public override string DisplayName => "Mission start prompt";

    public override Type[] PatchTypes =>
    [
        .. BoscaliMission.PatchTypes,
        .. AiPilotPatches.PatchTypes,
        typeof(RoadPathfinderPatch),
        typeof(MapLoadPatch),
        typeof(UnitReportKilledPatch),
        typeof(SandboxAirframe.InventoryReturn),
        typeof(NetworkCatalogue.CapturePatch),
        typeof(NetworkCatalogue.FinalizePatch),
        typeof(NetworkCatalogue.VersionPatch),
        typeof(Core.Ui.PauseSaveButtonPatch),
        typeof(Core.Ui.QuitUnsavedPatch),
        typeof(Core.Ui.RestartUnsavedPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        BoscaliMission.EnsureRegistered(ctx.Registry);
        FieldRepair.Register(ctx);
        MenuReturnCleanup.Configure(IsAtMainMenu, UnloadUnusedAssets);
        MenuReturnCleanup.Register("core.pilot-assets", PilotAssets.Release, order: 50);
        MenuReturnCleanup.Register("core.lzma-pool", LzmaDecoder.TrimPool, order: 90);
        ctx.AddRunner(new CoreGameCacheReset(), TickMask.None, resetOrder: 10);
        ctx.AddRunner(new MenuCleanupRunner(), TickMask.None, resetOrder: 1000);
        ctx.OnTeardown(() =>
        {
            MenuReturnCleanup.Unregister("core.pilot-assets");
            MenuReturnCleanup.Unregister("core.lzma-pool");
            ResetCaches();
        });
        ctx.OnShutdown(() =>
        {
            MenuReturnCleanup.Clear();
            MenuReturnCleanup.Configure(null, null);
            NetworkCatalogue.Reset();
        });
    }
}
