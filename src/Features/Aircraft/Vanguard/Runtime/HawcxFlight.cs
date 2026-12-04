using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        internal static readonly HashSet<Missile> HawcxGlowing = new HashSet<Missile>();
        private static readonly Predicate<Missile> Gone = m => m == null || m.disabled;

        private bool hawcxFinal, hawcxGlow;
        private Unit hawcxDesignation;
        internal GlidePhase HawcxPhase { get; private set; }
        internal GlobalPosition HawcxAim { get; private set; }
        internal bool HawcxGlows => hawcxGlow;

        private void PlanHawcx(GlobalPosition pos, float age)
        {
            GlobalPosition aim;
            Vector3 targetVel = Vector3.zero;
            if (landingZone.HasValue) aim = landingZone.Value;
            else aim = TargetPosition(out targetVel);
            Vector3 to = aim - pos;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            GlidePlan plan = GlideProfile.Plan(age, flat.magnitude, pos.y, seed, hawcxFinal);
            HawcxEvents(plan.Phase, age, pos.y);
            if (plan.Phase != GlidePhase.Boost && !hawcxGlow && HawcxShift(aim))
            {
                aim = TargetPosition(out targetVel);
                to = aim - pos;
                flat = new Vector3(to.x, 0f, to.z);
                plan = GlideProfile.Plan(age, flat.magnitude, pos.y, seed, hawcxFinal);
                HawcxEvents(plan.Phase, age, pos.y);
            }
            HawcxPhase = plan.Phase;
            HawcxAim = aim;
            if (plan.Phase == GlidePhase.Terminal)
            {
                missile.SetAimpoint(aim, targetVel);
                return;
            }
            Vector3 dir = flat.sqrMagnitude > 1f ? flat.normalized : bearing;
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            GlobalPosition point = pos + dir * 8000f + right * plan.Lateral;
            point.y = plan.Altitude;
            missile.SetAimpoint(point, Vector3.zero);
        }

        private void HawcxEvents(GlidePhase phase, float age, float altitude)
        {
            bool glow = GlideProfile.Glow(phase, age, missile.speed, altitude, hawcxGlow);
            if (glow != hawcxGlow)
            {
                if (glow) HawcxGlowing.Add(missile);
                else HawcxGlowing.Remove(missile);
                HawcxGlowing.RemoveWhere(Gone);
            }
            hawcxGlow = glow;
            if (phase == GlidePhase.Terminal && !hawcxFinal)
            {
                hawcxFinal = true;
            }
        }

        private bool HawcxShift(GlobalPosition aim)
        {
            if (landingZone.HasValue) return false;
            Unit designated = DroneOrders.StrikeTarget(launcher);
            if (designated == hawcxDesignation) return false;
            hawcxDesignation = designated;
            if (designated == null || designated.disabled || designated == target) return false;
            if (!GlideProfile.CanNudge(FastMath.Distance(aim, designated.GlobalPosition()))) return false;
            target = designated;
            missile.SetTarget(designated);
            return true;
        }
    }
}
