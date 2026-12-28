using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Steers a scenario's named AI aircraft and helicopters on the host: orbit a point, follow a leader or the player, or
/// circle where they are when their side has no airbase.
/// </summary>
internal sealed class ScenarioOrders
{
    private sealed class Order { public string Mode; public string Target; public float X, Z, Radius, Height = -1f; }

    private const float Period = 0.4f, LeadRadians = 0.7f;

    private readonly Dictionary<string, Order> orders = new Dictionary<string, Order>(StringComparer.Ordinal), defaults = new Dictionary<string, Order>(StringComparer.Ordinal);
    private readonly HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
    private readonly Func<string, Unit> find;
    private readonly IReadOnlyList<string> scripted;
    private float next;

    public ScenarioOrders(Func<string, Unit> find, IReadOnlyList<string> scripted)
    {
        this.find = find;
        this.scripted = scripted;
    }

    public void Clear() { orders.Clear(); defaults.Clear(); names.Clear(); }

    public void Give(string unit, string mode, string target, float x, float z, float radius)
    {
        if (mode == "free") orders.Remove(unit);
        else orders[unit] = new Order { Mode = mode, Target = target, X = x, Z = z, Radius = radius };
    }

    public void Tick(float now)
    {
        if (now < next) return;
        next = now + Period;
        names.Clear();
        foreach (string key in orders.Keys) names.Add(key);
        if (scripted != null)
        {
            for (int i = 0; i < scripted.Count; i++)
                names.Add(scripted[i]);
        }
        foreach (string name in names) Fly(name, orders.TryGetValue(name, out Order order) ? order : null);
    }

    private void Fly(string name, Order order)
    {
        if (!(find(name) is Aircraft aircraft) || aircraft.disabled || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
        Pilot pilot = aircraft.pilots[0];
        if (pilot == null || aircraft.NetworkHQ == null) return;
        AIPilotCombatModes plane = pilot.currentState as AIPilotCombatModes;
        AIHeloCombatState heli = pilot.currentState as AIHeloCombatState;
        if (plane == null && heli == null) return;

        if (order == null)
        {
            if (HasAnyAirbase(aircraft.NetworkHQ)) return;
            if (!defaults.TryGetValue(name, out order))
            {
                GlobalPosition first = aircraft.GlobalPosition();
                defaults[name] = order = new Order { Mode = "orbit", X = first.x, Z = first.z, Radius = 3000f };
            }
        }
        GlobalPosition at = aircraft.GlobalPosition();
        if (order.Height < 0f) order.Height = Mathf.Clamp(aircraft.radarAlt, 30f, 900f);
        GlobalPosition slot;
        if (order.Mode == "follow")
        {
            if (!Slot(aircraft, order, out slot))
            {
                order.Mode = "orbit"; order.X = at.x; order.Z = at.z; order.Radius = 3000f;
                return;
            }
        }
        else slot = OnCircle(at, order.X, order.Z, order.Radius);

        if (plane != null)
        {
            plane.timeWithoutTarget = 0f;
            if (plane.currentTarget == null || plane.currentTarget.disabled) plane.destination = slot;
        }
        else
        {
            heli.timeWithoutTarget = 0f;
            if (heli.currentTarget == null || heli.currentTarget.disabled)
            {
                heli.destination = slot;
                heli.desiredHeight = Mathf.Max(heli.desiredHeight, order.Height);
            }
        }
    }

    internal static GlobalPosition OnCircle(GlobalPosition at, float x, float z, float radius)
    {
        float dx = at.x - x, dz = at.z - z;
        float distance = Mathf.Sqrt(dx * dx + dz * dz);

        if (distance > radius * 2.5f) return new GlobalPosition(x, at.y, z);
        float angle = Mathf.Atan2(dz, dx) + LeadRadians;
        return new GlobalPosition(x + Mathf.Cos(angle) * radius, at.y, z + Mathf.Sin(angle) * radius);
    }

    private bool Slot(Aircraft aircraft, Order order, out GlobalPosition slot)
    {
        slot = default;
        Unit leader = null;
        if (order.Target == "player") { if (GameManager.GetLocalAircraft(out Aircraft own)) leader = own; }
        else leader = find(order.Target);
        if (leader == null || leader.disabled) return false;

        float side = (aircraft.UniqueName ?? "").GetHashCode() % 2 == 0 ? 1f : -1f;
        Transform t = leader.transform;
        slot = t.GlobalPosition() + (-t.forward * 250f + 180f * side * t.right);
        return true;
    }

    private static bool HasAnyAirbase(FactionHQ hq)
    {
        foreach (Airbase _ in hq.GetAirbases()) return true;
        return false;
    }
}
