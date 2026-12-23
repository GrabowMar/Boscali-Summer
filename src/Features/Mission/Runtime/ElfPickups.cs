using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// The health and ammo the fallen leave in the snow (ChristmasRules.Drop says what). The mech collects one by walking over it;
// one left alone blinks and is gone, and all of them go with the battle. No colliders, so nothing can block or shoot them.
internal static class ElfPickups
{
    // The walkable snow reaches a little past this from the pocket's middle.
    private const float WalkRadius = 320f;

    private sealed class Pickup
    {
        internal PickupKind Kind;
        internal Transform Body, Icon;
        internal GameObject Look;
        internal float Born, GoneAt;
    }

    private static readonly List<Pickup> list = new List<Pickup>();

    internal static int Dropped { get; private set; }
    internal static int Collected { get; private set; }
    internal static int Count => list.Count;

    // Whether one of this kind lies within so many metres of a point, measured flat.
    internal static bool Near(PickupKind kind, Vector3 at, float within)
    {
        foreach (Pickup p in list)
        {
            if (p.Kind != kind || p.Body == null) continue;
            Vector3 d = p.Body.position - at;
            if (d.x * d.x + d.z * d.z <= within * within) return true;
        }
        return false;
    }

    // The counts run for one battle; Clear only takes the pickups away.
    internal static void Reset()
    {
        Clear();
        Dropped = Collected = 0;
    }

    internal static void Clear()
    {
        foreach (Pickup p in list)
            if (p.Body != null) Object.Destroy(p.Body.gameObject);
        list.Clear();
    }

    // Lays one where the mech can walk onto it: never inside a hut or a wall, never off the flat snow.
    internal static void Drop(PickupKind kind, Vector3 at, Vector3 mechAt, float now)
    {
        if (list.Count >= ChristmasRules.MaxPickups) Remove(Farthest(mechAt)); // never the one the pilot is walking to
        GameObject go = NorthPoleWorkshop.PickupCopy(kind);
        if (go == null) return;
        go.transform.position = Reachable(at, mechAt);
        Transform look = go.transform.Find("Look");
        list.Add(new Pickup
        {
            Kind = kind,
            Body = go.transform,
            Look = look.gameObject,
            Icon = look.Find("Icon"),
            Born = now,
            GoneAt = now + ChristmasRules.PickupSeconds
        });
        Dropped++;
    }

    // One frame: bob, blink and expire. Hands back a kind the mech walked onto and can use, and where it lay.
    internal static PickupKind? Frame(float now, Vector3 mechAt, bool canHeal, bool canRearm, out Vector3 takenAt)
    {
        takenAt = default;
        PickupKind? taken = null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Pickup p = list[i];
            if (p.Body == null || now >= p.GoneAt)
            {
                Remove(i);
                continue;
            }
            Vector3 d = p.Body.position - mechAt;
            if (taken == null && (p.Kind == PickupKind.Health ? canHeal : canRearm)
                && d.x * d.x + d.z * d.z <= ChristmasRules.PickupReach * ChristmasRules.PickupReach)
            {
                taken = p.Kind;
                takenAt = p.Body.position;
                Collected++;
                Remove(i);
                continue;
            }
            float left = p.GoneAt - now, age = now - p.Born;
            bool lit = left > ChristmasRules.PickupBlinkSeconds || Mathf.Repeat(left * 3f, 1f) < .6f;
            if (p.Look.activeSelf != lit) p.Look.SetActive(lit);
            p.Icon.localPosition = new Vector3(0f, NorthPoleWorkshop.PickupIconHeight + Mathf.Sin(age * 2.4f) * .25f, 0f);
            p.Icon.localRotation = Quaternion.Euler(0f, age * 70f, 0f);
        }
        return taken;
    }

    private static int Farthest(Vector3 from)
    {
        int found = 0;
        float most = -1f;
        for (int i = 0; i < list.Count; i++)
        {
            float d = list[i].Body != null ? (list[i].Body.position - from).sqrMagnitude : float.MaxValue;
            if (d <= most) continue;
            most = d;
            found = i;
        }
        return found;
    }

    private static void Remove(int i)
    {
        if (list[i].Body != null) Object.Destroy(list[i].Body.gameObject);
        list.RemoveAt(i);
    }

    // A clear spot on the snow: a point inside a wall or a hut is stepped back toward the mech until there is room.
    private static Vector3 Reachable(Vector3 at, Vector3 mechAt)
    {
        Vector3 local = NorthPole.Local(at);
        var flat = new Vector2(local.x, local.z);
        if (flat.magnitude > WalkRadius)
        {
            flat = flat.normalized * WalkRadius;
            at = NorthPole.World(new Vector3(flat.x, 0f, flat.y));
        }
        Vector3 back = mechAt - at;
        back.y = 0f;
        float far = back.magnitude;
        Vector3 step = far > .01f ? back / far * 1.5f : Vector3.zero;
        for (float gone = 0f; gone < far; gone += 1.5f, at += step)
        {
            at.y = NorthPole.GroundY(at);
            if (!Physics.CheckSphere(at + Vector3.up * 2.2f, 1.6f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) return at;
        }
        return new Vector3(mechAt.x, NorthPole.GroundY(mechAt), mechAt.z);
    }
}
