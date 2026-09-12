using System;
using UnityEngine;
using BoscaliSummer.Features.Trenches.Runtime;

namespace BoscaliSummer.Features.Trenches.Visuals
{
    internal static class TrenchNestVisual
    {
        private const string DugoutName = "dugout";
        private static bool reported;

        internal static bool MarksOwnPosition(string uniqueName) =>
            !string.IsNullOrEmpty(uniqueName) &&
            uniqueName.StartsWith(TrenchGarrison.Prefix, StringComparison.Ordinal);

        internal static void Strip(Unit unit)
        {
            try
            {
                if (unit == null || !MarksOwnPosition(unit.UniqueName)) return;
                Transform dugout = unit.transform.Find(DugoutName);
                if (dugout == null) return;

                Renderer[] renderers = dugout.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i] != null) renderers[i].enabled = false;

                Collider[] colliders = dugout.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < colliders.Length; i++)
                    if (colliders[i] != null) colliders[i].enabled = false;

                MonoBehaviour[] behaviours = dugout.GetComponentsInChildren<MonoBehaviour>(true);
                for (int i = 0; i < behaviours.Length; i++)
                    if (behaviours[i] != null && !(behaviours[i] is UnitPart)) behaviours[i].enabled = false;

                if (reported) return;
                reported = true;
                Debug.Log("[TrenchGarrison] Sandbag ring hidden on Boscali positions.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TrenchGarrison] Sandbag ring strip failed: " + e.Message);
            }
        }
    }
}
