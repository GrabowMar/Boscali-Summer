using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class Sa74PowerCut
    {
        private static readonly List<Renderer> renderers = new List<Renderer>();
        private static readonly List<Light> lamps = new List<Light>();
        private static readonly HashSet<Renderer> cutRenderers = new HashSet<Renderer>();
        private static readonly HashSet<Light> cutLamps = new HashSet<Light>();
        private static float next = float.NegativeInfinity;
        private static bool listed;
        private static int buildingRenderers;

        internal static void Tick()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 2f;
            if (!listed) List();
            for (int i = 0; i < renderers.Count; i++)
                if (renderers[i] != null && renderers[i].enabled) { renderers[i].enabled = false; cutRenderers.Add(renderers[i]); }
            for (int i = 0; i < lamps.Count; i++)
                if (lamps[i] != null && lamps[i].enabled) { lamps[i].enabled = false; cutLamps.Add(lamps[i]); }
        }

        internal static void Reset()
        {
            // Give back only what the blackout switched off. Building lights (listed first) follow native daylight, which
            // only fires on a change, so they come back only at night; runway lights are always on natively.
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            bool night = level == null || !level.isDayLight;
            for (int i = 0; i < renderers.Count; i++)
                if (renderers[i] != null && cutRenderers.Contains(renderers[i]) && (night || i >= buildingRenderers)) renderers[i].enabled = true;
            if (night) foreach (Light l in cutLamps) if (l != null) l.enabled = true;
            buildingRenderers = 0;
            cutRenderers.Clear();
            cutLamps.Clear();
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
            buildingRenderers = renderers.Count;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                if (a.runwayLights is Renderer[] r) renderers.AddRange(r);
        }
    }
}
