using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class BallisticShell
    {
        internal static bool Is(MissileDefinition definition)
        {
            if (definition == null || definition.unitPrefab == null) return false;
            GameObject prefab = definition.unitPrefab;
            return prefab.GetComponentInChildren<BallisticMissileGuidance>(true) != null
                || prefab.GetComponentInChildren<InertialSeekerShell>(true) != null
                || prefab.GetComponentInChildren<OpticalSeekerShell>(true) != null
                || prefab.GetComponentInChildren<OpticalSeekerBomb>(true) != null;
        }
    }
}
