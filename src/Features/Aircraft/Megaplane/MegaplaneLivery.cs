using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    /// <summary>
    /// Swaps exterior and LOD1 materials between BDF naval grey-blue (default) and PALA splinter
    /// camouflage when spawned for Primeva / PALA forces.
    /// </summary>
    internal sealed class MegaplaneLivery : MonoBehaviour
    {
        private static readonly string[] LiveryBaseNames =
        {
            "BS_Megaplane_Skin",
            "BS_Megaplane_AntiGlare",
            "BS_Megaplane_ChineEdge",
            "BS_Megaplane_ChineLower",
            "BS_Megaplane_ChineTop",
            "BS_Megaplane_Deice",
            "BS_Megaplane_FairingPaint",
            "BS_Megaplane_GraphiteControl",
            "BS_Megaplane_LiveryNavy",
            "BS_Megaplane_SparPanel",
            "BS_Megaplane_NoseComposite",
            "BS_Megaplane_Radome"
        };

        private static readonly Dictionary<string, Material> PalaByBase = new Dictionary<string, Material>(StringComparer.Ordinal);
        private static bool cacheBuilt;

        private readonly List<(Renderer renderer, Material[] bdf, Material[] pala)> entries =
            new List<(Renderer, Material[], Material[])>();

        private Aircraft aircraft;
        private bool appliedFaction;
        private bool currentPala;
        private float waitTimer;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            EnsureCache();
        }

        private void Start()
        {
            CollectRenderers();
            if (TryResolveFaction(out bool isPala))
            {
                ApplyFaction(isPala);
                appliedFaction = true;
                enabled = false;
            }
        }

        private void Update()
        {
            if (appliedFaction) { enabled = false; return; }
            waitTimer += Time.deltaTime;
            if (TryResolveFaction(out bool isPala))
            {
                ApplyFaction(isPala);
                appliedFaction = true;
                enabled = false;
            }
            else if (waitTimer > 3f)
            {
                enabled = false;
            }
        }

        internal void ApplyFaction(bool pala)
        {
            if (entries.Count == 0) CollectRenderers();
            currentPala = pala;
            for (int i = 0; i < entries.Count; i++)
            {
                (Renderer r, Material[] bdf, Material[] palaMats) = entries[i];
                if (r == null) continue;
                r.sharedMaterials = pala ? palaMats : bdf;
            }
        }

        internal bool IsPala => currentPala;

        private bool TryResolveFaction(out bool isPala)
        {
            isPala = false;
            if (aircraft == null) return false;
            if (aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null)
            {
                string fname = aircraft.NetworkHQ.faction.factionName;
                if (!string.IsNullOrEmpty(fname))
                {
                    isPala = fname.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             fname.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0;
                    return true;
                }
            }
            string lk = aircraft.LiveryKey.ToString();
            if (!string.IsNullOrEmpty(lk) && lk.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isPala = true;
                return true;
            }
            return false;
        }

        private void CollectRenderers()
        {
            entries.Clear();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                Material[] shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;
                bool hasSwappable = false;
                var bdf = new Material[shared.Length];
                var pala = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    Material m = shared[i];
                    bdf[i] = m;
                    pala[i] = m;
                    if (m == null) continue;
                    string key = m.name;
                    int instIdx = key.IndexOf(" (Instance)", StringComparison.Ordinal);
                    if (instIdx > 0) key = key.Substring(0, instIdx);
                    if (PalaByBase.TryGetValue(key, out Material alt) && alt != null)
                    {
                        pala[i] = alt;
                        hasSwappable = true;
                    }
                }
                if (hasSwappable) entries.Add((r, bdf, pala));
            }
        }

        private static void EnsureCache()
        {
            if (cacheBuilt) return;
            cacheBuilt = true;
            foreach (string baseName in LiveryBaseNames)
            {
                Material pala = MegaplaneArt.TryMaterial(baseName + "_PALA");
                if (pala != null) PalaByBase[baseName] = pala;
            }
        }
    }
}
