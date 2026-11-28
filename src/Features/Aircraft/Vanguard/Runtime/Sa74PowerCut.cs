using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class Sa74PowerCut
    {
        private static readonly List<Renderer> renderers = new List<Renderer>();
        private static readonly List<Light> lamps = new List<Light>();
        private static float next = float.NegativeInfinity;
        private static bool listed;

        internal static void Tick()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 2f;
            if (!listed) List();
            for (int i = 0; i < renderers.Count; i++) if (renderers[i] != null && renderers[i].enabled) renderers[i].enabled = false;
            for (int i = 0; i < lamps.Count; i++) if (lamps[i] != null && lamps[i].enabled) lamps[i].enabled = false;
        }

        internal static void Reset()
        {
            renderers.Clear();
            lamps.Clear();
            listed = false;
            next = float.NegativeInfinity;
        }

        private static void List()
        {
            listed = true;
            foreach (BuildingLights b in Object.FindObjectsOfType<BuildingLights>())
            {
                if (b.renderers is Renderer[] r) renderers.AddRange(r);
                if (b.lights is Light[] l) lamps.AddRange(l);
            }
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                if (a.runwayLights is Renderer[] r) renderers.AddRange(r);
        }
    }
}
