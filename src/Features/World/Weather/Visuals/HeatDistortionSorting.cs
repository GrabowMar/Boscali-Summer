using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class HeatDistortionSorting
    {
        private const string MaterialName = "HeatDistortion";
        private const int BeforeDeckQueue = 2957;

        private static readonly float[] LadderSeconds = { 0f, 4f, 12f, 30f, 60f };
        private const float RescanSeconds = 120f;
        private const float FoundRescanSeconds = 600f;
        private const int MaxMaterials = 16;

        private readonly Dictionary<Material, int> originals = new Dictionary<Material, int>();
        private float nextScan;
        private int ladderStep;
        private float ladderStart = -1f;
        private int sceneHandle = int.MinValue;

        public void Update(float now)
        {
            int handle = SceneManager.GetActiveScene().handle;
            if (handle != sceneHandle)
            {
                sceneHandle = handle;
                ladderStep = 0;
                ladderStart = now;
                nextScan = now;
            }
            if (now < nextScan || originals.Count >= MaxMaterials) return;
            bool ladderDone = ladderStep >= LadderSeconds.Length - 1;
            nextScan = !ladderDone
                ? ladderStart + LadderSeconds[++ladderStep]
                : now + RescanSeconds;

            Material[] all = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < all.Length && originals.Count < MaxMaterials; i++)
            {
                Material material = all[i];
                if (material == null || material.name != MaterialName || originals.ContainsKey(material)) continue;
                originals[material] = material.renderQueue;
                material.renderQueue = BeforeDeckQueue;
            }

            // A scene with no heat-haze material after the full ladder stays without one until the scene changes.
            if (ladderDone) nextScan = originals.Count > 0 ? now + FoundRescanSeconds : float.MaxValue;
        }

        public void Restore()
        {
            foreach (KeyValuePair<Material, int> entry in originals)
                if (entry.Key != null) entry.Key.renderQueue = entry.Value;
            originals.Clear();
            nextScan = 0f;
            sceneHandle = int.MinValue;
        }
    }
}
