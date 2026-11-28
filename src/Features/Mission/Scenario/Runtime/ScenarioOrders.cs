using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Scenario.Runtime
{
    internal sealed class ScenarioOrders
    {
        private sealed class Order { public string Mode; public string Target; public float X, Z, Radius, Height = -1f; }

        private const float Period = 0.4f, LeadRadians = 0.7f;
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> Idle = AccessTools.FieldRefAccess<AIPilotCombatModes, float>("timeWithoutTarget");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, Unit> Target = AccessTools.FieldRefAccess<AIPilotCombatModes, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, float> HeloIdle = AccessTools.FieldRefAccess<AIHeloCombatState, float>("timeWithoutTarget");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, float> HeloHeight = AccessTools.FieldRefAccess<AIHeloCombatState, float>("desiredHeight");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, Unit> HeloTarget = AccessTools.FieldRefAccess<AIHeloCombatState, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<PilotBaseState, GlobalPosition> Destination = AccessTools.FieldRefAccess<PilotBaseState, GlobalPosition>("destination");

        private readonly Dictionary<string, Order> orders = new Dictionary<string, Order>(StringComparer.Ordinal), defaults = new Dictionary<string, Order>(StringComparer.Ordinal);
        private readonly Func<string, Unit> find;
        private readonly Func<IEnumerable<string>> scripted;
        private float next;

        public ScenarioOrders(Func<string, Unit> find, Func<IEnumerable<string>> scripted)
        {
            this.find = find;
            this.scripted = scripted;
        }

        public void Clear() { orders.Clear(); defaults.Clear(); }

        public void Give(string unit, string mode, string target, float x, float z, float radius)
        {
            if (mode == "free") orders.Remove(unit);
            else orders[unit] = new Order { Mode = mode, Target = target, X = x, Z = z, Radius = radius };
        }

        public void Tick(float now)
        {
            if (now < next) return;
            next = now + Period;
            var names = new HashSet<string>(orders.Keys, StringComparer.Ordinal);
            foreach (string name in scripted()) names.Add(name);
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
                if (aircraft.NetworkHQ.GetAirbases().Any()) return;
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
            else slot = OnCircle(at, order);

            if (plane != null)
            {
                Idle(plane) = 0f;
                if (Target(plane) == null || Target(plane).disabled) Destination(plane) = slot;
            }
            else
            {
                HeloIdle(heli) = 0f;
                if (HeloTarget(heli) == null || HeloTarget(heli).disabled)
                {
                    Destination(heli) = slot;
                    HeloHeight(heli) = Mathf.Max(HeloHeight(heli), order.Height);
                }
            }
        }

        private static GlobalPosition OnCircle(GlobalPosition at, Order order)
        {
            float dx = at.x - order.X, dz = at.z - order.Z;
            float distance = Mathf.Sqrt(dx * dx + dz * dz);

            if (distance > order.Radius * 2.5f) return new GlobalPosition(order.X, at.y, order.Z);
            float angle = Mathf.Atan2(dz, dx) + LeadRadians;
            return new GlobalPosition(order.X + Mathf.Cos(angle) * order.Radius, at.y, order.Z + Mathf.Sin(angle) * order.Radius);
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
            slot = t.GlobalPosition() + (-t.forward * 250f + t.right * side * 180f);
            return true;
        }
    }
}
