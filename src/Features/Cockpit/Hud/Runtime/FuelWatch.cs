using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class FuelWatch
    {
        private const float FieldSeconds = 1f;

        private readonly FuelEndurance endurance = new FuelEndurance();
        private Aircraft watched;
        private float lastTime = float.NaN, nextField;
        private Airbase field, namedField;

        internal Airbase Field => field;
        private string fieldName;

        public void Read(Aircraft aircraft, BoardFrame frame)
        {
            frame.Fuel = default;
            if (aircraft == null || aircraft.disabled || aircraft.HasEjected())
            {
                Forget();
                return;
            }
            if (aircraft != watched)
            {
                Forget();
                watched = aircraft;
            }
            float now = Time.unscaledTime;
            if (now >= nextField)
            {
                nextField = now + FieldSeconds;
                field = NearestField(aircraft);
                if (field != namedField)
                {
                    namedField = field;
                    fieldName = field != null ? MfdAirbaseFormatter.Format(field).ToUpperInvariant() : null;
                }
            }
            float distance = float.NaN, relative = 0f, bearing = 0f;
            if (field != null && field.center != null)
            {
                Vector3 to = field.center.position - aircraft.transform.position, nose = aircraft.transform.forward;
                distance = to.magnitude;
                bearing = (Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg % 360f + 360f) % 360f;

                relative = (((Mathf.Atan2(to.x, to.z) - Mathf.Atan2(nose.x, nose.z)) * Mathf.Rad2Deg) % 360f + 360f) % 360f;
            }

            float game = Time.time;
            float dt = float.IsNaN(lastTime) ? 0f : Mathf.Min(game - lastTime, 1f);
            lastTime = game;
            float level = AircraftReadout.Fuel(aircraft);

            bool afterburner = (aircraft.GetInputs()?.throttle ?? 0f) >= 0.9f;
            endurance.Update(level, distance, CruiseSpeed(aircraft), dt, afterburner);

            frame.Fuel = new FuelState
            {
                Valid = true,
                Level = level,
                EnduranceS = endurance.EnduranceSeconds,
                Bingo = endurance.Bingo,
                Joker = endurance.Joker,
                Field = fieldName,
                FieldM = distance,
                FieldRelDeg = relative,
                FieldBearingDeg = bearing,
                HasNeed = endurance.HasNeed,
                Need = endurance.Need,
                Tone = FuelEndurance.Tone(level, endurance.Bingo, endurance.Joker),
            };
        }

        public void Release() => Forget();

        private void Forget()
        {
            watched = null;
            field = namedField = null;
            fieldName = null;
            lastTime = float.NaN;
            nextField = 0f;
            endurance.Reset();
        }

        private static float CruiseSpeed(Aircraft aircraft)
        {
            AircraftParameters p = aircraft.GetAircraftParameters();
            if (p == null) return 200f;
            if (p.PIDReferenceAirspeed > 20f) return p.PIDReferenceAirspeed;
            return p.maxSpeed > 20f ? 0.6f * p.maxSpeed : 200f;
        }

        private static Airbase NearestField(Aircraft aircraft)
        {
            if (aircraft.NetworkHQ == null) return null;
            var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false };
            return aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
        }
    }
}
