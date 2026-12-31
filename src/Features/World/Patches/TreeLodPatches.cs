using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.World.Runtime;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Patches;

/// <summary>Levels of detail for the game's forests (TreeLod); if anything fails, the game draws them as before.</summary>
[HarmonyPatch(typeof(TreeRenderer))]
internal static class TreeLodPatch
{
    [HarmonyPrefix]
    [HarmonyPatch(nameof(TreeRenderer.UpdatePositions))]
    private static bool UpdatePrefix(TreeRenderer __instance, CommandBuffer cmd, DetailRenderer.RendererOffsets argHelper)
    {
        try { return !TreeLod.Cull(__instance, cmd, argHelper); }
        catch (Exception e)
        {
            PatchGuard.Report("Trees.Cull", e);
            TreeLod.Disable(__instance);
            return true;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(TreeRenderer.Render))]
    private static bool RenderPrefix(TreeRenderer __instance, DetailRenderer.RendererOffsets argHelper)
    {
        try { return !TreeLod.DrawNear(__instance, argHelper); }
        catch (Exception e)
        {
            PatchGuard.Report("Trees.DrawNear", e);
            TreeLod.Disable(__instance);
            return true;
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(TreeRenderer.Render))]
    private static void RenderPostfix(TreeRenderer __instance)
    {
        try { TreeLod.Draw(__instance); }
        catch (Exception e)
        {
            PatchGuard.Report("Trees.Draw", e);
            TreeLod.Disable(__instance);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch("OnDestroy")]
    private static void DestroyPostfix(TreeRenderer __instance)
    {
        try { TreeLod.Release(__instance); }
        catch (Exception e) { PatchGuard.Report("Trees.Release", e); }
    }
}
