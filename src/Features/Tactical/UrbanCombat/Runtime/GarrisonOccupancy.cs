using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal static class GarrisonOccupancy
    {
        private static readonly Dictionary<GameObject, FactionHQ> owners = new Dictionary<GameObject, FactionHQ>();

        public static void Set(GameObject shell, FactionHQ owner)
        {
            if (shell == null) return;
            if (owner != null) owners[shell] = owner;
            else owners.Remove(shell);
        }

        public static bool IsOccupied(GameObject shell) => shell != null && owners.ContainsKey(shell);

        public static void Clear(GameObject shell, FactionHQ owner)
        {
            if (ReferenceEquals(shell, null)) return;
            if (owners.TryGetValue(shell, out FactionHQ current) && (owner == null || current == owner))
                owners.Remove(shell);
        }

        public static void Reset() => owners.Clear();
    }
}
