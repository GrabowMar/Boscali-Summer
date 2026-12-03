using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private bool baitAnnounced;
        private bool baitOrbiting;
        private GlobalPosition chaffAt;
        private Missile baitThreat;
        private float baitBreakStarted, baitBreakSide;

        private void PlanBait(GlobalPosition pos)
        {
            if (!baitAnnounced || !FastMath.InRange(pos, chaffAt, MaldxRules.ChaffSpacing))
            {
                if (!baitAnnounced) MaldxService.Launched(missile, launcher);
                baitAnnounced = true;
                chaffAt = pos;
                MaldxService.Seed(missile, pos);
            }
            if (missile.timeSinceSpawn >= MaldxRules.SpoofDelay)
                missile.RCS = MaldxRules.SpoofSignature(launcher != null ? launcher.RCS : 0f);
            bool evading = baitThreat != null && !baitThreat.disabled && baitThreat.targetID == missile.persistentID;
            missile.SetThrottle(MaldxRules.Throttle(missile.speed, evading));
            if (evading)
            {
                Vector3 escape = MaldxRules.EvasiveDirection(pos - baitThreat.GlobalPosition(),
                    missile.transform.forward, baitBreakSide, Time.timeSinceLevelLoad - baitBreakStarted);
                GlobalPosition jink = pos + escape * MaldxRules.EvasionLookahead;
                jink.y = Mathf.Max(jink.y, pos.y - missile.radarAlt + MaldxRules.MinClearance);
                missile.SetAimpoint(jink, Vector3.zero);
                return;
            }

            Vector3 flown = pos - launchPos;
            float travelled = new Vector2(flown.x, flown.z).magnitude;
            Vector3 dir = bearing;
            GlobalPosition point;
            Unit lure = BaitLure();
            Vector3 toLure = Vector3.zero;
            GlobalPosition lurePos = default;
            if (lure != null)
            {
                lurePos = missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(lure, out GlobalPosition known)
                    ? known : lure.GlobalPosition();
                toLure = lurePos - pos;
                toLure.y = 0f;
            }
            float orbitRange = baitOrbiting ? MaldxRules.OrbitEnter + DecoyRoute.Lookahead * 0.25f : MaldxRules.OrbitEnter;
            baitOrbiting = lure != null && toLure.sqrMagnitude <= orbitRange * orbitRange;
            if (baitOrbiting)
            {
                Vector2 off = MaldxRules.OrbitOffset(new Vector2(-toLure.x, -toLure.z), MaldxRules.OrbitRadius, MaldxRules.OrbitLeadDeg);
                point = lurePos + new Vector3(off.x, 0f, off.y);
            }
            else
            {
                if (lure != null && toLure.sqrMagnitude > 1f) dir = toLure.normalized;
                Vector3 right = new Vector3(dir.z, 0f, -dir.x);
                point = pos + dir * DecoyRoute.Lookahead + right * DecoyRoute.Lateral(travelled, seed);
            }
            point.y = MaldxRules.CruiseAltitude(launchPos.y, pos.y - missile.radarAlt);
            missile.SetAimpoint(point, Vector3.zero);
        }

        private Unit BaitLure()
        {
            Unit lure = DroneOrders.StrikeTarget(launcher);
            if (lure == null && launcher is Aircraft ai && ai.Player == null && GameAccess.AiPilotCombatAvailable &&
                ai.pilots != null && ai.pilots.Length > 0 && ai.pilots[0] != null &&
                ai.pilots[0].currentState is AIPilotCombatModes combat)
                lure = GameAccess.GetAiCurrentTarget(combat);
            if (lure == null || lure.disabled) lure = target;
            return lure != null && !lure.disabled && lure != missile && lure.NetworkHQ != missile.NetworkHQ ? lure : null;
        }

        private void CountDrawn()
        {
            ThreatScan.Inbound(missile, inbound);
            Missile closest = null;
            float rangeLimit = MaldxRules.EvasionRange;
            foreach (Missile threat in inbound)
            {
                if (!Hostile(threat, missile.NetworkHQ)) continue;
                float closing = ClosingOn(threat, out float distance);
                if (closing <= 20f || distance >= rangeLimit) continue;
                closest = threat;
                rangeLimit = distance;
            }
            if (closest != baitThreat)
            {
                baitThreat = closest;
                if (closest != null)
                {
                    Vector3 away = missile.GlobalPosition() - closest.GlobalPosition();
                    Vector3 across = Vector3.Cross(Vector3.up, away);
                    baitBreakSide = Vector3.Dot(across, missile.transform.forward) >= 0f ? 1f : -1f;
                    baitBreakStarted = Time.timeSinceLevelLoad;
                }
            }
            ShedDecoy();
        }

        private int shedCharges = MaldxRules.ShedCharges;
        private float lastShed = -99f;

        private void ShedDecoy()
        {
            float now = Time.timeSinceLevelLoad;
            if (shedCharges <= 0 || now - lastShed < MaldxRules.ShedInterval) return;
            GlobalPosition self = missile.GlobalPosition();
            bool shed = false;
            for (int i = 0; i < inbound.Count && !shed; i++)
            {
                Missile threat = inbound[i];
                if (threat.NetworkHQ == missile.NetworkHQ) continue;
                float closing = ClosingOn(threat, out float range);
                shed = MaldxRules.ShouldShed(SeductionRule.IsRadarSeeker(threat.GetSeekerType()), range, closing, shedCharges, now - lastShed);
            }
            if (!shed) return;
            shedCharges--;
            lastShed = now;
            MaldxService.Seed(missile, self);
            for (int i = 0; i < inbound.Count; i++)
            {
                Missile threat = inbound[i];
                if (threat.NetworkHQ == missile.NetworkHQ || !SeductionRule.IsRadarSeeker(threat.GetSeekerType()) ||
                    !FastMath.InRange(threat.GlobalPosition(), self, MaldxRules.ShedRange)) continue;
                if (Random.value < MaldxRules.ShedBreak) { SeekerCapture.Drop(threat); }
            }
        }
    }
}
