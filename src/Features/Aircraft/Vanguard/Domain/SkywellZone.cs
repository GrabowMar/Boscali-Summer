using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class SkywellZone
    {
        public static readonly Vector3 Tow = new Vector3(0f, -15f, -40f);

        public static readonly Vector3 HoldSlot = new Vector3(0f, -15f, -75f);

        public const float Radius = 120f;
        public const float MaxRelSpeed = 15f;
        public const float MaxRollDeg = 25f;
        public const float MaxTether = 150f;
        public const float TailClearance = 25f;
        public const float Above = 4f;
        public const float HoldSeconds = 1f;
        public const float HoldGraceSeconds = 0.3f;
        public const float ExitSeconds = 2f;
        public const float SlotClearance = 35f;
        public const float BreakDistance = 150f, BreakVertical = 15f, BreakSeconds = 8f;

        public const float MaxTankerSpeed = 140f;
        public const float AutoReelSpeed = 160f;
        public const float ExteriorSpeedMargin = 30f;
        public const float DeployAltitude = 300f;
        public const float StowAltitude = 150f;

        public static bool Contains(Vector3 rel, float relSpeed, float rollDeg) =>
            relSpeed < MaxRelSpeed && Mathf.Abs(rollDeg) < MaxRollDeg &&
            (rel - Tow).magnitude <= Radius && rel.z <= -TailClearance && rel.y <= Above && rel.magnitude <= MaxTether - SkywellTender.Under;

        public static Vector3 BreakSlot(int lane) =>
            Tow + new Vector3((lane & 1) == 0 ? BreakDistance : -BreakDistance, (lane & 2) == 0 ? BreakVertical : -BreakVertical, 0f);

        public static float Roll(Vector3 tankerRight, Vector3 tankerUp, Vector3 tankerFwd, Vector3 rxFwd, Vector3 rxUp)
        {
            var f = new Vector3(Vector3.Dot(rxFwd, tankerRight), Vector3.Dot(rxFwd, tankerUp), Vector3.Dot(rxFwd, tankerFwd));
            var u = new Vector3(Vector3.Dot(rxUp, tankerRight), Vector3.Dot(rxUp, tankerUp), Vector3.Dot(rxUp, tankerFwd));
            Vector3 level = Vector3.up - f * Vector3.Dot(Vector3.up, f);
            if (level.sqrMagnitude < 1e-4f) return 0f;
            return Vector3.SignedAngle(level, u, f);
        }

        public static string Director(Vector3 rel, float relSpeed, float relForward, float rollDeg)
        {
            if (rel.z > -TailClearance) return "DROP BACK  ·  AFT " + Mathf.CeilToInt(rel.z + TailClearance) + " m";
            var cue = new List<string>(4);
            if (rel.y > Above) cue.Add("DOWN " + Mathf.CeilToInt(rel.y - Above) + " m");
            Vector3 d = rel - Tow;
            float excess = d.magnitude - Radius;
            if (excess > 0f)
            {
                float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
                string metres = " " + Mathf.CeilToInt(excess) + " m";
                if (az >= ax && az >= ay) cue.Add(d.z > 0f ? "DROP BACK" + metres : "CLOSE" + metres);
                else if (ay >= ax) { if (rel.y <= Above) cue.Add(d.y < 0f ? "UP" + metres : "DOWN" + metres); }
                else cue.Add(d.x > 0f ? "LEFT" + metres : "RIGHT" + metres);
            }
            float tetherExcess = rel.magnitude - (MaxTether - SkywellTender.Under);
            if (tetherExcess > 0f && excess <= 0f) cue.Add("CLOSE " + Mathf.CeilToInt(tetherExcess) + " m");
            if (relSpeed >= MaxRelSpeed) cue.Add(relForward > 0f ? "SLOW" : "FAST");
            if (Mathf.Abs(rollDeg) >= MaxRollDeg) cue.Add("LEVEL WINGS");
            return cue.Count == 0 ? "HOLD STEADY" : string.Join("  ·  ", cue);
        }
    }

    internal struct ZoneHold
    {
        public float Since, LastIn;
        public bool Active;

        public bool Update(bool inside, float now)
        {
            if (inside)
            {
                if (!Active)
                {
                    Active = true;
                    Since = now;
                }
                LastIn = now;
            }
            else if (Active && now - LastIn > SkywellZone.HoldGraceSeconds) Active = false;
            return Active && now - Since >= SkywellZone.HoldSeconds;
        }
    }

    internal struct ZoneExit
    {
        public float OutSince;

        public void Reset() => OutSince = 0f;

        public bool Update(bool inside, float now)
        {
            if (inside)
            {
                OutSince = 0f;
                return false;
            }
            if (OutSince == 0f) OutSince = Mathf.Max(now, 1e-3f);
            return now - OutSince > SkywellZone.ExitSeconds;
        }
    }
}
