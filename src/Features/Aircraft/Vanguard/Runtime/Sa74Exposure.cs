using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class Sa74Exposure
    {
        internal static int Apply(Vector3 burst, float radius, PersistentID owner)
        {
            if (!GameAccess.IsServer()) return 0;
            Vector3 eye = burst + Vector3.up * 4f;
            var exposed = new Dictionary<IDamageable, float>();
            foreach (Collider collider in Physics.OverlapSphere(eye, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore))
            {
                var part = collider.GetComponentInParent<IDamageable>();
                // Map buildings collapse with the advancing front (Sa74Destruction), not all at once in the flash.
                if (part == null || part is MapBuilding || exposed.ContainsKey(part)) continue;
                Unit unit = part.GetUnit();
                if (unit != null && (unit.disabled || !unit.IsServer)) continue;
                if (part is UnitPart candidate && (unit == null || candidate.hitPoints <= 0f)) continue;
                Vector3 target = collider.bounds.center;
                float fraction = Vector3.Distance(eye, target) / radius;
                if (fraction >= 1f) continue;
                if (Physics.Linecast(eye, target, out RaycastHit cover, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
                    && cover.collider != collider && cover.collider.GetComponentInParent<IDamageable>() != part) continue;

                float health = part is UnitPart nativePart ? Mathf.Max(1f, nativePart.hitPoints) : 100f;
                // Lethal near ground zero, except aircraft: the delivering bomber is always inside that range at impact.
                float peak = unit is Aircraft ? .78f : 1.35f;
                exposed.Add(part, Mathf.Max(1f, health * Mathf.Lerp(peak, .2f, fraction)));
            }
            int affected = 0;
            System.Exception failure = null;
            foreach (var entry in exposed)
                if (entry.Key is Component component && component != null)
                {
                    try { entry.Key.TakeDamage(0f, 0f, 1f, 0f, entry.Value, owner); affected++; }
                    catch (System.Exception error) { failure = error; }
                }
            if (failure != null) Plugin.Logger?.LogWarning("[Vanguard] SA-74N exposure skipped a damage receiver: " + failure.Message);
            return affected;
        }
    }
}
