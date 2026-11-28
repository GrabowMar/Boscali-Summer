using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Effects.Buildings
{
    internal static class ScorchDecalMaterialResolver
    {
        private static Material resolved;
        private static bool searchedThisScene;

        private const int MaterialsPerStep = 200;
        private static Material[] scan;
        private static int scanAt, bestScore;
        private static Material best;

        internal static DiagnosticSettings Diagnostics { get; set; }

        internal static Material Resolve()
        {
            if (resolved != null) return resolved;
            if (searchedThisScene) return null;
            while (!Step(int.MaxValue)) { }
            return resolved;
        }

        internal static bool Step(int budget = MaterialsPerStep)
        {
            if (resolved != null || searchedThisScene) return true;
            if (scan == null)
            {
                scan = Resources.FindObjectsOfTypeAll<Material>();
                scanAt = bestScore = 0;
                best = null;
                return false;
            }

            try
            {
                int end = budget >= scan.Length - scanAt ? scan.Length : scanAt + budget;
                for (; scanAt < end; scanAt++)
                    Score(scan[scanAt], ref bestScore, ref best);
                if (scanAt < scan.Length) return false;

                FieldInfo field = AccessTools.Field(typeof(DecalSpawner), "decalMaterial");
                if (field != null)
                {
                    DecalSpawner[] spawners = Resources.FindObjectsOfTypeAll<DecalSpawner>();
                    for (int i = 0; i < spawners.Length; i++)
                        if (spawners[i] != null)
                            Score(field.GetValue(spawners[i]) as Material, ref bestScore, ref best);
                }

                resolved = best;
            }
            catch
            {
                searchedThisScene = true;
                scan = null;
                best = null;
                throw;
            }
            searchedThisScene = true;
            scan = null;
            best = null;
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo(resolved != null
                    ? $"Scorch decal material resolved: '{resolved.name}' " +
                      $"(shader '{resolved.shader.name}', score {bestScore})."
                    : "Scorch decal material unavailable; keeping prefab default.");
            return true;
        }

        internal static void ResetForScene()
        {
            scan = null;
            best = null;
            if (resolved == null) searchedThisScene = false;
        }

        private static void Score(Material candidate, ref int bestScore, ref Material best)
        {
            if (candidate == null || candidate.shader == null) return;
            string shader = candidate.shader.name.ToLowerInvariant();
            string name = candidate.name.ToLowerInvariant();
            int score = 0;
            if (shader.Contains("scorchmark")) score += 400;
            if (name.Contains("scorch")) score += 200;
            if (name.Contains("soot") || name.Contains("burn") || name.Contains("char")) score += 120;
            if (name.Contains("crater") || shader.Contains("crater")) score -= 300;
            if (shader.Contains("shockwave") || name.Contains("shockwave")) score -= 300;
            if (score <= bestScore) return;
            bestScore = score;
            best = candidate;
        }
    }
}
