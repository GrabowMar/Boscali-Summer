using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private Vector3 jamBearing;

        private void PlanJammer(GlobalPosition pos)
        {
            if (jamBearing == Vector3.zero)
            {
                Vector3 to = target != null && !target.disabled ? target.GlobalPosition() - pos : bearing;
                to.y = 0f;
                jamBearing = to.sqrMagnitude > 1f ? to.normalized : bearing;
                VanguardStats.Bump("maldj.launched");
            }
            GlobalPosition point = pos + jamBearing * 4000f;
            point.y = MaldjShadow.CruiseAltitude(launchPos.y);
            missile.SetThrottle(MaldjShadow.Throttle(missile.speed));
            missile.SetAimpoint(point, Vector3.zero);
        }

        private void JamNoise()
        {
            if (!missile.IsServer || !MaldjShadow.Jamming(missile.timeSinceSpawn)) return;
            FactionHQ own = missile.NetworkHQ;
            GlobalPosition self = missile.GlobalPosition();
            Vector3 forward = missile.transform.forward;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == own) continue;
                List<Radar> radars = GameAccess.GetHqRadars(hq);
                if (radars == null) continue;
                for (int i = 0; i < radars.Count; i++)
                {
                    Unit unit = radars[i] != null ? radars[i].GetAttachedUnit() : null;
                    if (unit == null || unit.disabled) continue;
                    Vector3 to = unit.GlobalPosition() - self;
                    if (!MaldjShadow.Noises(forward, to)) continue;
                    unit.Jam(new Unit.JamEventArgs { jammingUnit = missile, jamAmount = MaldjShadow.NoiseAmount });
                    VanguardStats.Bump("maldj.noise");
                }
            }
        }
    }

    internal static class MaldjField
    {
        public static readonly List<Missile> Jammers = new List<Missile>();

        public static bool Jamming(Missile jammer) =>
            jammer != null && !jammer.disabled && MaldjShadow.Jamming(jammer.timeSinceSpawn);

        public static GlobalPosition ScanPosition(Radar radar)
        {
            Transform scan = radar.GetScanPoint();
            if (scan != null) return scan.GlobalPosition();
            Unit unit = radar.GetAttachedUnit();
            return unit != null ? unit.GlobalPosition() : radar.transform.GlobalPosition();
        }

        public static ShadowState Check(GlobalPosition radar, Aircraft aircraft, out float range)
        {
            Vector3 radarToAircraft = aircraft.GlobalPosition() - radar;
            range = radarToAircraft.magnitude;
            FactionHQ side = aircraft.NetworkHQ;
            ShadowState best = ShadowState.None;
            if (side == null) return best;
            for (int i = 0; i < Jammers.Count && best != ShadowState.Shadowed; i++)
            {
                Missile jammer = Jammers[i];
                if (!Jamming(jammer) || jammer.NetworkHQ != side) continue;
                ShadowState state = MaldjShadow.Classify(jammer.transform.forward, radar - jammer.GlobalPosition(), radarToAircraft);
                if (state > best) best = state;
            }
            return best;
        }

        public static bool Hides(Radar radar, Aircraft aircraft, float dist)
        {
            ShadowState state = Check(ScanPosition(radar), aircraft, out _);
            if (state != ShadowState.None && dist <= radar.GetRadarRange())
            {
                if (state == ShadowState.Shadowed) VanguardStats.Bump("maldj.denied");
                else if (!radar.IsJammed()) VanguardStats.Bump("maldj.burnThrough");
            }
            return state == ShadowState.Shadowed;
        }

        public static bool InLobeOf(Unit owner, GlobalPosition radar)
        {
            for (int i = 0; i < Jammers.Count; i++)
            {
                Missile jammer = Jammers[i];
                if (Jamming(jammer) && jammer.owner == owner &&
                    MaldjShadow.InLobe(jammer.transform.forward, radar - jammer.GlobalPosition())) return true;
            }
            return false;
        }

        public static bool HasJamming(Unit owner)
        {
            for (int i = 0; i < Jammers.Count; i++)
                if (Jamming(Jammers[i]) && Jammers[i].owner == owner) return true;
            return false;
        }
    }
}
