using System;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Ops
{
    /// <summary>Snapshot of the four Air-Launched ASAT (ASAT-79 Apogee) launch gates against the best tracked hostile satellite.</summary>
    internal readonly struct AsatAirCue
    {
        public readonly bool HasTarget, AltOk, SpeedOk, PitchOk, RangeOk;
        public readonly int TargetSlot;
        public readonly string TargetName;
        public readonly float RangeKm, BearingDeg, AltM, SpeedMps, PitchDeg;

        public bool InEnvelope => HasTarget && AltOk && SpeedOk && PitchOk && RangeOk;

        public AsatAirCue(bool hasTarget, int targetSlot, string targetName,
            bool altOk, bool speedOk, bool pitchOk, bool rangeOk,
            float rangeKm, float bearingDeg, float altM, float speedMps, float pitchDeg)
        {
            HasTarget = hasTarget;
            TargetSlot = targetSlot;
            TargetName = targetName ?? "HOSTILE SAT";
            AltOk = altOk;
            SpeedOk = speedOk;
            PitchOk = pitchOk;
            RangeOk = rangeOk;
            RangeKm = rangeKm;
            BearingDeg = bearingDeg;
            AltM = altM;
            SpeedMps = speedMps;
            PitchDeg = pitchDeg;
        }

        public string FormatHudLine()
        {
            if (!HasTarget) return "ASAT-79 APOGEE · NO HOSTILE SATELLITE TRACK";
            string gates = (AltOk ? "[ALT OK]" : "[ALT >8.5KM]") + " " +
                           (SpeedOk ? "[SPD OK]" : "[M1.0+]") + " " +
                           (PitchOk ? "[CLIMB " + Math.Round(PitchDeg) + "DEG]" : "[PITCH 20-75DEG]") + " " +
                           "[RNG " + RangeKm.ToString("0.0") + "KM BRG " + ((int)Math.Round(BearingDeg) % 360).ToString("D3") + "]";
            string tail = InEnvelope ? "WEAPONS FREE" : (!RangeOk ? "CLOSING CORRIDOR" : "MANEUVER TO ENVELOPE");
            return "ASAT-79 vs " + TargetName + " · " + gates + " · " + tail;
        }
    }

    /// <summary>Pure launch-envelope physics & bearing evaluation for fighter-carried ASAT-79 Apogee missiles.</summary>
    internal static class AsatAirEnvelope
    {
        public const float MinAltitudeM = 8500f;
        public const float MinSpeedMps = 330f;
        public const float MinPitchDeg = 20f;
        public const float MaxPitchDeg = 75f;
        public const float MaxRangeM = 55000f;
        public const float AirAsatFlightSeconds = 35f;

        public static AsatAirCue Evaluate(float altM, float speedMps, float pitchDeg,
            float aircraftX, float aircraftZ, OpsStateData ops, float now,
            float theaterWidthM, float theaterHeightM, int preferredTrackId = 0)
        {
            bool altOk = altM >= MinAltitudeM;
            bool speedOk = speedMps >= MinSpeedMps;
            bool pitchOk = pitchDeg >= MinPitchDeg && pitchDeg <= MaxPitchDeg;

            if (ops == null || !ops.Active || ops.EnemyLive == 0 || theaterWidthM < 1000f || theaterHeightM < 1000f)
                return new AsatAirCue(false, -1, "", altOk, speedOk, pitchOk, false, 0f, 0f, altM, speedMps, pitchDeg);

            float au = GeoSpace.U(aircraftX, theaterWidthM);
            float av = GeoSpace.V(aircraftZ, theaterHeightM);

            int bestSlot = -1;
            float bestDist = float.MaxValue;
            float bestBearing = 0f;

            for (int s = 0; s < SpaceProgression.SlotCount; s++)
            {
                int trackId = ops.EnemyTrackIds[s];
                if (trackId == 0 || (ops.EnemyLive & (1 << s)) == 0) continue;
                GeoBird g = ops.Geo[OpsWire.SlotCount + s];
                g.Project(now, out float su, out float sv);
                float dx = (su - au) * theaterWidthM;
                float dz = (av - sv) * theaterHeightM;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                bool prefer = preferredTrackId != 0 && trackId == preferredTrackId;
                if (prefer || (bestSlot < 0 || dist < bestDist))
                {
                    bestSlot = s;
                    bestDist = dist;
                    float deg = MathF.Atan2(dx, dz) * (180f / MathF.PI);
                    if (deg < 0f) deg += 360f;
                    bestBearing = deg;
                    if (prefer) break;
                }
            }

            if (bestSlot < 0)
                return new AsatAirCue(false, -1, "", altOk, speedOk, pitchOk, false, 0f, 0f, altM, speedMps, pitchDeg);

            bool rangeOk = bestDist <= MaxRangeM;
            BirdKind kind = ops.Geo[OpsWire.SlotCount + bestSlot].Payload;
            string targetName = SpaceProgression.SatName(kind, ops.EnemyTrackIds[bestSlot]);
            return new AsatAirCue(true, bestSlot, targetName, altOk, speedOk, pitchOk, rangeOk,
                bestDist * 0.001f, bestBearing, altM, speedMps, pitchDeg);
        }
    }
}
