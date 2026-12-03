using System;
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
            if (searchedThisScene || Datum.origin == null) return null;
            while (!Step(int.MaxValue)) { }
            return resolved;
        }

        internal static bool Step(int budget = MaterialsPerStep)
        {
            if (resolved != null) return true;
            if (Datum.origin == null) return false;
            if (searchedThisScene) return true;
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

                DecalSpawner[] spawners = Resources.FindObjectsOfTypeAll<DecalSpawner>();
                for (int i = 0; i < spawners.Length; i++)
                    if (spawners[i] != null)
                        Score(spawners[i].decalMaterial, ref bestScore, ref best);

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
            bestScore = 0;
            if (resolved == null) searchedThisScene = false;
        }

        private static void Score(Material candidate, ref int bestScore, ref Material best)
        {
            if (candidate == null || candidate.shader == null) return;
            string shader = candidate.shader.name;
            bool isDecalShader = candidate.FindPass("DBufferProjector") >= 0 ||
                                 shader.IndexOf("scorchmark", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 shader.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isDecalShader) return;

            string name = candidate.name;
            int score = 0;
            if (shader.IndexOf("scorchmark", StringComparison.OrdinalIgnoreCase) >= 0) score += 400;
            if (name.IndexOf("scorch", StringComparison.OrdinalIgnoreCase) >= 0) score += 200;
            if (name.IndexOf("soot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("burn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("char", StringComparison.OrdinalIgnoreCase) >= 0) score += 120;
            if (name.IndexOf("crater", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shader.IndexOf("crater", StringComparison.OrdinalIgnoreCase) >= 0) score -= 300;
            if (shader.IndexOf("shockwave", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("shockwave", StringComparison.OrdinalIgnoreCase) >= 0) score -= 300;
            if (score <= bestScore) return;
            bestScore = score;
            best = candidate;
        }
    }
}
