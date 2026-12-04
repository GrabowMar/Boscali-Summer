using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private const float DecoyLateralSpacing = 700f;
        private const float DecoyRankSpacing = 350f;
        private const float DecoyTrailSpacing = 250f;
        private const float DecoyTerrainClearance = 200f;
        private float originalRadarSignature;
        private bool copiedRadarSignature;

        private bool CoverDrone(GlobalPosition pos)
        {
            int left = RemoraArcher.Left(archerFired);
            FactionHQ faction = missile.NetworkHQ;
            if (!manta && left > 0 && faction != null)
            {
                ThreatScan.Inbound(launcher, inbound);
                Missile closest = null;
                float closestRange = RemoraArcher.DefendRange;
                foreach (Missile threat in inbound)
                {
                    if (!Hostile(threat, faction) || DroneOrders.Claimed(threat, missile) ||
                        !faction.TryGetKnownPosition(threat, out GlobalPosition known)) continue;
                    float range = FastMath.Distance(pos, known);
                    if (range > closestRange) continue;
                    closest = threat;
                    closestRange = range;
                }

                if (closest != null) return EngageDrone(pos, closest, RemoraPhase.Engage, left, gunReady: false);
            }

            EscortDrone();
            return false;
        }

        private bool RadarDecoyDrone(GlobalPosition pos)
        {
            EscortDrone();
            float radarSignature = launcher.RCS;
            if (float.IsFinite(radarSignature) && radarSignature >= 0f)
            {
                if (!copiedRadarSignature)
                {
                    originalRadarSignature = missile.RCS;
                    copiedRadarSignature = true;
                }
                missile.RCS = radarSignature;
            }

            Vector3 forward = Vector3.ProjectOnPlane(launcher.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.1f) forward = bearing;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            int rank = slot / 2;
            float side = slot % 2 == 0 ? 1f : -1f;
            GlobalPosition station = launcher.GlobalPosition()
                + right * (side * (DecoyLateralSpacing + rank * DecoyRankSpacing))
                - forward * ((rank + 1) * DecoyTrailSpacing);
            station.y = Mathf.Max(station.y, pos.y - missile.radarAlt + DecoyTerrainClearance);
            FlyDroneStation(pos, station, forward);
            return true;
        }

        internal void RestoreDroneRadarSignature()
        {
            if (!copiedRadarSignature) return;
            copiedRadarSignature = false;
            if (missile != null) missile.RCS = originalRadarSignature;
        }
    }
}
