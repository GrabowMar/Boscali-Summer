using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed partial class SkywellVisuals
    {
        private sealed class SteerState
        {
            public readonly SkywellHold Hold = new SkywellHold();
            public Vector3 LastVel, Acc;
            public bool Primed, PrevAssist;
        }

        private static readonly Dictionary<Aircraft, SkywellSlot> Steered = new Dictionary<Aircraft, SkywellSlot>();
        private readonly Dictionary<Aircraft, SteerState> holds = new Dictionary<Aircraft, SteerState>();
        private readonly List<Aircraft> stale = new List<Aircraft>();

        private const float StallMargin = 1.1f;
        private static float nextTrace;
        internal static string HoldProbe = "none";

#pragma warning disable CS0649
        internal static Aircraft SimHoldTanker;
#pragma warning restore CS0649

        private static bool steering;

        internal static bool MayFilter(Aircraft a) => steering || Instance == null || !Steered.ContainsKey(a);

        private void FixedUpdate()
        {
            ReinforceRamps();
            Steered.Clear();
            SkywellService.CollectSlots(Steered);
            stale.Clear();
            foreach (KeyValuePair<Aircraft, SkywellSlot> pair in Steered)
                if (pair.Key == null || !pair.Key.LocalSim || !SkywellService.AiFlyable(pair.Key)) stale.Add(pair.Key);
            foreach (Aircraft a in stale) Steered.Remove(a);
            if (SimRun && SimHoldTanker != null && !SimHoldTanker.disabled && GameManager.GetLocalAircraft(out Aircraft me) && me != null && me.LocalSim && !me.disabled)
                Steered[me] = new SkywellSlot(SimHoldTanker, SkywellZone.HoldSlot);
            if (holds.Count == 0) return;
            stale.Clear();
            foreach (Aircraft a in holds.Keys)
                if (a == null || a.disabled || !Steered.ContainsKey(a)) stale.Add(a);
            foreach (Aircraft a in stale)
            {
                if (a != null && !a.disabled) a.SetFlightAssist(holds[a].PrevAssist);
                holds.Remove(a);
            }
        }

        internal static void SteerAfterPilot(Pilot pilot)
        {
            if (Steered.Count == 0 || Instance == null) return;
            Aircraft rx = pilot.aircraft;
            if (rx == null || rx.pilots == null || rx.pilots.Length == 0 || rx.pilots[0] != pilot || !Steered.TryGetValue(rx, out SkywellSlot slot)) return;
            Instance.Steer(rx, slot);
        }

        private void Steer(Aircraft rx, SkywellSlot target)
        {
            Rigidbody rb = rx.CockpitRB();
            if (rb == null) return;
            if (!holds.TryGetValue(rx, out SteerState st))
            {
                holds[rx] = st = new SteerState { PrevAssist = rx.flightAssist };
                rx.SetFlightAssist(true);
            }
            float dt = Time.fixedDeltaTime;
            Vector3 vel = rb.velocity;
            if (st.Primed) st.Acc = Vector3.Lerp(st.Acc, (vel - st.LastVel) / dt, 0.2f);
            st.LastVel = vel;
            st.Primed = true;
            Transform t = rb.transform;
            Vector3 fwd = t.forward, right = t.right, up = t.up;
            Vector3 horizon = Vector3.Cross(Vector3.up, fwd).normalized;
            var state = new SkywellHold.FlightState
            {
                Pos = rx.transform.position,
                Vel = vel,
                BankDeg = Mathf.Atan2(Vector3.Dot(Vector3.Cross(right, horizon), fwd), Vector3.Dot(right, horizon)) * Mathf.Rad2Deg,
                RollRateDeg = -t.InverseTransformDirection(rb.angularVelocity).z * Mathf.Rad2Deg,
                Nz = Vector3.Dot(st.Acc, up) / 9.81f + up.y,
                Dt = dt,
            };
            ControlInputs inputs = rx.GetInputs();
            AircraftParameters parameters = rx.definition != null ? rx.definition.aircraftParameters : null;
            float floor = parameters != null ? parameters.landingSpeed * StallMargin : 0f;
            Aircraft tanker = target.Tanker;
            Vector3 slot = target.World;
            Vector3 tankerVelocity = SkywellBoard.TankerVelocity(tanker);
            SkywellHold.Command cmd = st.Hold.Step(state, slot, tankerVelocity, inputs.throttle, floor);
            inputs.roll = cmd.Roll;
            inputs.pitch = cmd.Pitch;
            inputs.yaw = 0f;
            inputs.throttle = cmd.Throttle;
            inputs.brake = 0f;
            float rawPitch = inputs.pitch, rawRoll = inputs.roll;
            steering = true;
            try { rx.FilterInputs(); }
            finally { steering = false; }
            if (SimRun && Time.time >= nextTrace)
            {
                nextTrace = Time.time + 2f;
                Vector3 e = tanker.transform.InverseTransformDirection(slot - rx.transform.position);
                HoldProbe = $"t={Time.time:F0} {rx.unitName} err={e.ToString("F0")} floor={floor:F0} v={vel.magnitude:F0}/{tankerVelocity.magnitude:F0}>{cmd.SpeedTarget:F0} vy={vel.y:F1}/{tankerVelocity.y:F1}>{cmd.VsTarget:F1} " +
                            $"bank={state.BankDeg:F0}>{cmd.BankTarget:F0} nz={state.Nz:F2} thr={cmd.Throttle:F2} stick p={rawPitch:F2}>{inputs.pitch:F2} r={rawRoll:F2}>{inputs.roll:F2} assist={rx.flightAssist} pitch={Mathf.Asin(fwd.y) * Mathf.Rad2Deg:F1} alt={rx.radarAlt:F0}";
                BoscaliSummer.Core.Plugin.Logger?.LogInfo("[SKYWELL hold] " + HoldProbe);
            }
        }
    }
}
