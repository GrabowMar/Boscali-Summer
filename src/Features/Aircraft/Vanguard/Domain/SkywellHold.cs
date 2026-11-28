using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal sealed class SkywellHold
    {
        public struct FlightState
        {
            public Vector3 Pos, Vel;
            public float BankDeg;
            public float RollRateDeg;
            public float Nz;
            public float Dt;
        }

        public struct Command
        {
            public float Roll, Pitch, Throttle;
            public float BankTarget, VsTarget, SpeedTarget;
        }

        public const float BankGain = 0.035f, RollDamping = 0.012f, BankPerHeadingDeg = 2f;
        public const float NzFromVs = 0.02f, NzGain = 0.25f, NzIntegral = 0.1f, NzFeedforward = 1f / 7f;

        public const float SpeedGain = 0.12f, SpeedIntegral = 0.02f, BaseThrottle = 0.3f, MinTrim = 0.05f, MaxTrim = 0.95f, MaxStartTrim = 0.4f;

        public const float LateralTau = 8f, MaxLateralSpeed = 14f, MaxHeadingOffsetDeg = 25f;
        public const float VerticalTau = 8f, MaxClimbCorrection = 7f;

        public const float AlongGain = 0.08f, MaxCatchUp = 25f, MaxDropBack = 6f, Decel = 0.5f;
        public const float MaxBank = 30f, SlowBank = 15f;

        private float nzI, trim;
        private bool started;

        public Command Step(in FlightState s, Vector3 slot, Vector3 leaderVel, float startThrottle = BaseThrottle, float floorSpeed = 0f)
        {
            float speed = s.Vel.magnitude, leaderSpeed = leaderVel.magnitude;
            var leaderH = new Vector3(leaderVel.x, 0f, leaderVel.z);
            float leaderHSpeed = leaderH.magnitude;
            var velH = new Vector3(s.Vel.x, 0f, s.Vel.z);
            Vector3 trackH = leaderHSpeed > 1f ? leaderH / leaderHSpeed : velH.sqrMagnitude > 1f ? velH.normalized : Vector3.forward;
            float heading = Mathf.Atan2(velH.x, velH.z) * Mathf.Rad2Deg;
            float trackHeading = Mathf.Atan2(trackH.x, trackH.z) * Mathf.Rad2Deg;

            Vector3 err = slot - s.Pos;
            var errH = new Vector3(err.x, 0f, err.z);
            var right = new Vector3(trackH.z, 0f, -trackH.x);
            float along = Vector3.Dot(errH, trackH);
            float lateral = Vector3.Dot(errH, right);
            float tanG = leaderHSpeed > 1f ? leaderVel.y / leaderHSpeed : 0f;
            float vert = err.y - along * tanG;
            float v = Mathf.Max(speed, 60f);

            float closing = Mathf.Clamp(along * AlongGain, -MaxDropBack, MaxCatchUp);
            if (along > 0f) closing = Mathf.Min(closing, Mathf.Sqrt(2f * Decel * along));
            float wanted = Mathf.Max(leaderSpeed + closing, floorSpeed);
            float speedErr = wanted - speed;
            if (!started)
            {
                started = true;

                trim = Mathf.Clamp(startThrottle, MinTrim, MaxStartTrim);
            }
            float throttle = Mathf.Clamp01(trim + SpeedGain * speedErr);

            if (throttle > 0f && throttle < 1f) trim = Mathf.Clamp(trim + SpeedIntegral * speedErr * s.Dt, MinTrim, MaxTrim);

            float sideways = Mathf.Clamp(lateral / LateralTau, -MaxLateralSpeed, MaxLateralSpeed);
            float offset = Mathf.Clamp(Mathf.Atan2(sideways, v) * Mathf.Rad2Deg, -MaxHeadingOffsetDeg, MaxHeadingOffsetDeg);
            float headingError = Mathf.DeltaAngle(heading, trackHeading + offset);
            float bankLimit = speed < floorSpeed * 1.15f ? SlowBank : MaxBank;
            float bankTarget = Mathf.Clamp(BankPerHeadingDeg * headingError, -bankLimit, bankLimit);
            float roll = Mathf.Clamp(BankGain * Mathf.DeltaAngle(s.BankDeg, bankTarget) - RollDamping * s.RollRateDeg, -1f, 1f);

            float vsTarget = leaderVel.y + Mathf.Clamp(vert / VerticalTau, -MaxClimbCorrection, MaxClimbCorrection);
            float cosBank = Mathf.Max(0.3f, Mathf.Cos(bankTarget * Mathf.Deg2Rad));
            float nzCmd = Mathf.Clamp(1f / cosBank + NzFromVs * (vsTarget - s.Vel.y), -1f, 5f);
            float nzErr = nzCmd - s.Nz;
            nzI = Mathf.Clamp(nzI + NzIntegral * nzErr * s.Dt, -0.5f, 0.5f);
            float noseUp = Mathf.Clamp(NzFeedforward * (nzCmd - Mathf.Cos(s.BankDeg * Mathf.Deg2Rad)) + NzGain * nzErr + nzI, -1f, 1f);

            return new Command { Roll = roll, Pitch = -noseUp, Throttle = throttle, BankTarget = bankTarget, VsTarget = vsTarget, SpeedTarget = wanted };
        }
    }
}
