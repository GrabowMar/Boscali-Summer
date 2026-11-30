using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal static class RodBlast
    {
        public static void Apply(Vector3 point, PersistentID owner, float damageScale = 1f, float radiusScale = 1f)
        {
            if (!GameAccess.IsServer()) return;
            float blastRadius = SupportEffectPolicy.RodBlastRadius * radiusScale;

            var hits = new Collider[512];
            var damaged = new HashSet<IDamageable>();
            var pushed = new HashSet<Rigidbody>();
            // Rod-hardened pads: what one blast may still take from each pad site vehicle.
            var padBudget = new Dictionary<Unit, float>();
            UplinkSpawner pads = SpaceService.Active != null ? SpaceService.Active.Spawner : null;
            int count = Physics.OverlapSphereNonAlloc(point, blastRadius, hits);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    Collider hit = hits[i];
                    if (hit == null) continue;
                    var damageable = hit.GetComponentInParent<IDamageable>();
                    Unit unit = damageable?.GetUnit();
                    if (unit != null && unit.disabled) continue;
                    var body = hit.attachedRigidbody;
                    if (damageable == null && (body == null || body.isKinematic)) continue;

                    Vector3 closest = hit is BoxCollider || hit is SphereCollider ||
                        hit is CapsuleCollider || (hit is MeshCollider mesh && mesh.convex)
                        ? hit.ClosestPoint(point) : hit.bounds.ClosestPoint(point);
                    float distance = Vector3.Distance(closest, point);
                    float damage = SupportEffectPolicy.RodDamage(distance, damageScale, radiusScale);
                    if (damage <= 0f) continue;
                    if (damageable != null && damaged.Add(damageable))
                    {
                        // shortcut: only this blast is capped; the rod missile's own native warhead hit is not, verify in the sim.
                        if (unit != null && pads != null && pads.TryPadBaseline(unit, out float baseline))
                        {
                            if (!padBudget.TryGetValue(unit, out float left)) left = UplinkSpawner.RodDamageCap(unit, float.MaxValue, baseline, floor: damageScale < 1f);
                            damage = Mathf.Min(damage, left);
                            padBudget[unit] = left - damage;
                            if (damage <= 0f) continue;
                        }
                        if (unit is Building building)
                            building.RegisterRecentExplosion(point.ToGlobalPosition(), damage / 12000f * 25000f);
                        damageable.TakeDamage(damage, damage * 0.2f, 0.9f, 1000f, damage, owner);
                    }
                    if (body != null && !body.isKinematic && pushed.Add(body))
                        body.AddExplosionForce(Mathf.Min(150000f, damage * 12f), point,
                            blastRadius, 8f, ForceMode.Impulse);
                }
            }
            finally
            {
                System.Array.Clear(hits, 0, count);
                damaged.Clear(); pushed.Clear();
            }
        }
    }
}
