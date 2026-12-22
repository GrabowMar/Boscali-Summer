using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Stock weapons resolve damage on the hit collider's own GameObject (BulletSim, DamageEffects, Missile, Laser, Explosion,
// Shockwave), so a collider on an art child of a part eats the round unless a proxy forwards it to that part.
internal static class AirframeHitboxes
{
    // The size blasts, tank fires, water and the inertia of AI aircraft go by. The game takes it from a collider on the part itself, and ours sit
    // on the art. Only the part's own count: the parts further out still hang under this one when the game asks.
    internal static void Measure(AeroPart part)
    {
        Bounds size = default;
        foreach (MeshCollider shape in part.GetComponentsInChildren<MeshCollider>(true))
        {
            if (!shape.enabled || shape.GetComponentInParent<AeroPart>(true) != part) continue;
            if (size.extents == Vector3.zero) size = shape.bounds;
            else size.Encapsulate(shape.bounds);
        }
        part.collisionExtents = Vector3.Max(size.extents, Vector3.one * .25f);
    }

    // Template time, once no refit moves art between parts any more. Makes the hit shapes AirframeInternals hung on the art solid,
    // gives each enabled solid collider with no IDamageable a SkylarkHitbox for the AeroPart above it, then splits area damage between an owner's hitboxes (one blast traces every collider in range).
    // Gear debris colliders, pilots and store colliders keep stock behaviour. Returns how many proxies it added.
    // Pass balance: false for an airframe that gives its parts their centres of mass itself.
    internal static int Wire(Aircraft aircraft, bool balance = true)
    {
        foreach (MeshFilter shape in aircraft.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!shape.name.EndsWith(AirframeInternals.Shape, StringComparison.Ordinal)) continue;
            shape.gameObject.layer = shape.GetComponentInParent<AeroPart>(true).gameObject.layer;
            MeshCollider hull = shape.gameObject.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = shape.sharedMesh;
            Object.DestroyImmediate(shape);
        }

        var keep = new HashSet<Collider>();
        foreach (LandingGear gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (gear.gearCollider != null) keep.Add(gear.gearCollider);
        foreach (Pilot pilot in aircraft.GetComponentsInChildren<Pilot>(true))
            if (pilot.pilotCollider != null) keep.Add(pilot.pilotCollider);

        var added = new Dictionary<AeroPart, List<SkylarkHitbox>>();
        int count = 0;
        foreach (Collider collider in aircraft.GetComponentsInChildren<Collider>(true))
        {
            if (collider == null || !collider.enabled || collider.isTrigger || keep.Contains(collider)
                || collider.GetComponent<IDamageable>() != null || collider.GetComponentInParent<Weapon>(true) != null) continue;
            AeroPart owner = collider.GetComponentInParent<AeroPart>(true);
            if (owner == null) continue;
            SkylarkHitbox hitbox = collider.gameObject.AddComponent<SkylarkHitbox>();
            hitbox.Owner = owner;
            if (!added.TryGetValue(owner, out List<SkylarkHitbox> list)) added[owner] = list = new List<SkylarkHitbox>();
            list.Add(hitbox);
            count++;
        }
        foreach (KeyValuePair<AeroPart, List<SkylarkHitbox>> group in added)
        {
            SkylarkDamageGroup shared = group.Key.GetComponent<SkylarkDamageGroup>();
            if (shared == null) shared = group.Key.gameObject.AddComponent<SkylarkDamageGroup>();
            float share = 1f / group.Value.Count;
            foreach (SkylarkHitbox hitbox in group.Value)
            {
                hitbox.Group = shared;
                hitbox.BlastShare = share;
            }
        }
        if (balance) Balance(aircraft);
        return count;
    }

    private const string Mark = "MassCentre";

    // Template time, last of all. Marks the middle of each part's hit shapes as its centre of mass, for the one merged body that remote copies and AI planes
    // far from the camera are. Without a mark the game balances it on the parts' pivots, and ours are hinges and joints, up to 20 m off. See MassCentrePatches.
    internal static void Balance(Aircraft aircraft)
    {
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            var scale = new GameObject();           // nothing under the inactive template holder has a physics shape, so Unity weighs copies
            scale.transform.position = part.transform.position;           // where a part without shapes balances
            foreach (Collider shape in part.GetComponentsInChildren<Collider>(true))
            {
                if (!shape.enabled || shape.isTrigger || shape.GetComponentInParent<AeroPart>(true) != part) continue;
                var copy = new GameObject();
                copy.transform.SetParent(scale.transform, false);
                copy.transform.SetPositionAndRotation(shape.transform.position, shape.transform.rotation);
                copy.transform.localScale = shape.transform.lossyScale;
                switch (shape)
                {
                    case MeshCollider from: { MeshCollider to = copy.AddComponent<MeshCollider>(); to.convex = true; to.sharedMesh = from.sharedMesh; break; }
                    case BoxCollider from: { BoxCollider to = copy.AddComponent<BoxCollider>(); to.center = from.center; to.size = from.size; break; }
                    case SphereCollider from: { SphereCollider to = copy.AddComponent<SphereCollider>(); to.center = from.center; to.radius = from.radius; break; }
                    case CapsuleCollider from: { CapsuleCollider to = copy.AddComponent<CapsuleCollider>(); to.center = from.center; to.radius = from.radius; to.height = from.height; to.direction = from.direction; break; }
                }
            }
            part.centerOfMass = new GameObject(Mark).transform;
            part.centerOfMass.SetParent(part.transform, false);
            part.centerOfMass.position = scale.AddComponent<Rigidbody>().worldCenterOfMass;
            Object.DestroyImmediate(scale);
        }
    }

    internal static bool Marked(AeroPart part) => part.centerOfMass != null && part.centerOfMass.name == Mark;

    // Where a marked part balances. A merged one has no body of its own to ask.
    internal static Vector3 Centre(AeroPart part) => part.simplePhysics ? part.centerOfMass.position : part.rb.transform.TransformPoint(part.rb.centerOfMass);
}
