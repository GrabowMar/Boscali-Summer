using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Immersion.Visuals
{
    internal static class NativeMaterialGuard
    {
        internal static bool CanBindRenderer(Aircraft aircraft, Renderer renderer)
        {
            if (aircraft == null || renderer == null) return false;
            List<UnitPart> parts = aircraft.partLookup;
            if (parts == null || parts.Count == 0) return false;
            bool hasLivePart = false;
            for (int i = 0; i < parts.Count; i++)
            {
                UnitPart part = parts[i];
                if (part == null) continue;
                hasLivePart = true;
                DamageMaterial damage = part.damageMaterial;
                if (damage == null) continue;
                List<Renderer> controlled = damage.renderers;
                if (controlled == null) return false;
                for (int r = 0; r < controlled.Count; r++)
                    if (controlled[r] == renderer) return false;
            }
            return hasLivePart;
        }
    }
}
