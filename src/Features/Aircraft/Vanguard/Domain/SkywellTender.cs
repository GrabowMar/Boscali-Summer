using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum TenderState : byte { Stowed = 0, Deploying = 1, Tow = 2, Approach = 3, Station = 4, Service = 5, Return = 6, Stowing = 7 }

    internal static class SkywellTender
    {
        public const float DeploySeconds = 9f;
        public const float DeckSlide = 3.2f;
        public const float RollOff = 1.6f;
        public const float Under = 3.5f;
        public const float BellyClear = 1.8f;
        public const float ArmClearance = 2.5f;
        public const float FuelClearance = 3.0f;
        public const float MaxRelSpeed = 12f;
        public const float SmoothSeconds = 0.45f;
        public const float TurnDegPerSecond = 90f;
        public const float ReturnSpeed = 14f;
        public const float HotSpeed = 28f;
        public const float ReachGap = 1.5f;
        public const float TargetSmoothSeconds = 0.1f;
        public const float StationSeconds = 0.8f;
        public const float DrumRadius = 0.2f;

        public static bool Flying(TenderState s) => s >= TenderState.Tow && s <= TenderState.Return;

        public static bool Serving(TenderState s) => s >= TenderState.Approach && s <= TenderState.Service;

        public static bool Moving(TenderState s) => s == TenderState.Deploying || s == TenderState.Stowing;

        public static float Progress(TenderState s, float elapsed)
        {
            switch (s)
            {
                case TenderState.Stowed: return 0f;
                case TenderState.Deploying: return Mathf.Clamp01(elapsed / DeploySeconds);
                case TenderState.Stowing: return 1f - Mathf.Clamp01(elapsed / DeploySeconds);
                default: return 1f;
            }
        }

        private static float S(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

        public static float DeckOut(float p) => S(p / 0.25f);

        public static float RollAft(float p) => S((p - 0.20f) / 0.15f);

        public static float Attach(float p) => 1f - S((p - 0.30f) / 0.10f);

        public static float TowBlend(float p) => S((p - 0.30f) / 0.45f);

        public static float Spread(float p) => S((p - 0.45f) / 0.25f);

        public static float NacelleOut(float p) => S((p - 0.55f) / 0.25f);

        public static float Spool(float p) => S((p - 0.60f) / 0.35f);

        public const float FoldedTilt = 90f;

        public static float FlightTilt(TenderState s, float speed)
        {
            switch (s)
            {
                case TenderState.Approach: return Mathf.Clamp01(speed / MaxRelSpeed) * 60f;
                case TenderState.Station:
                case TenderState.Service: return 0f;
                case TenderState.Return: return 60f;
                default: return 75f;
            }
        }

        public static float Tilt(TenderState s, float p, float speed) => Mathf.Lerp(FoldedTilt, FlightTilt(s, speed), NacelleOut(p));

        public static float FanPower(TenderState s, float p)
        {
            float level = s == TenderState.Approach ? 1f : s == TenderState.Return ? 0.8f : s == TenderState.Station || s == TenderState.Service ? 0.85f : 0.55f;
            return Spool(p) * level;
        }

        public static float ArrivalSeconds(float distance) => Mathf.Clamp(distance / MaxRelSpeed + 2f, 2.5f, 12f);

        public static float ReturnSeconds(Vector3 from) => Mathf.Clamp(Vector3.Distance(from, SkywellZone.Tow) / ReturnSpeed + 1f, 1.5f, 12f);

        public static Vector3 HomeEstimate(Vector3 from, float seconds) => Vector3.MoveTowards(from, SkywellZone.Tow, ReturnSpeed * Mathf.Max(0f, seconds));

        public static Vector3 LowPass(Vector3 previous, Vector3 now, float dt, float tau) =>
            dt <= 0f ? previous : tau <= 1e-4f ? now : Vector3.Lerp(previous, now, 1f - Mathf.Exp(-dt / tau));

        public static void Follow(ref Vector3 pos, ref Vector3 vel, Vector3 targetFrom, Vector3 targetTo, float dt, float smooth, float maxRel)
        {
            if (dt <= 1e-5f) return;
            smooth = Mathf.Max(1e-4f, smooth);
            Vector3 targetVel = (targetTo - targetFrom) / dt;
            Vector3 e = pos - targetFrom;
            Vector3 vr = vel - targetVel;
            float omega = 2f / smooth, x = omega * dt;
            float damp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
            Vector3 change = Vector3.ClampMagnitude(e, maxRel * smooth);
            Vector3 hold = e - change;
            Vector3 temp = (vr + omega * change) * dt;
            vr = (vr - omega * temp) * damp;
            Vector3 next = hold + (change + temp) * damp;
            if (Vector3.Dot(e, next) < 0f)
            {
                next = Vector3.zero;
                vr = Vector3.zero;
            }
            pos = targetTo + next;
            vel = targetVel + vr;
        }

        public static float WorkHeight(float targetY, float bellyY, float reach, float want) =>
            Mathf.Clamp(targetY - Mathf.Min(want, 0.8f * reach), bellyY - 5f, bellyY - BellyClear);

        public static float BoxDistance(Vector3 point, Vector3 centre, Vector3 extents)
        {
            Vector3 d = point - centre;
            var outside = new Vector3(Mathf.Max(0f, Mathf.Abs(d.x) - extents.x), Mathf.Max(0f, Mathf.Abs(d.y) - extents.y), Mathf.Max(0f, Mathf.Abs(d.z) - extents.z));
            return outside.magnitude;
        }

        public static Vector3 ClampTether(Vector3 winch, Vector3 pos, float max)
        {
            Vector3 d = pos - winch;
            return d.sqrMagnitude > max * max ? winch + d.normalized * max : pos;
        }

        public static float Sag(float length, float tension) => length * Mathf.Lerp(0.045f, 0.010f, Mathf.Clamp01(tension));

        public static Vector3 SagControl(Vector3 a, Vector3 b, float sag, Vector3 up) => (a + b) * 0.5f - up * (2f * sag);

        public static Vector3 TetherControl(Vector3 a, Vector3 b, float tension, float under, Vector3 up) =>
            SagControl(a, b, Mathf.Max(Sag(Vector3.Distance(a, b), tension), under * 0.25f * Vector3.Dot(a - b, up)), up);

        public static Vector3 Bezier(Vector3 a, Vector3 control, Vector3 b, float t) =>
            (1f - t) * (1f - t) * a + 2f * (1f - t) * t * control + t * t * b;
    }

    internal static class SkywellMagazine
    {
        public const int Rounds = 6;

        public static int NextSlot(int roundsLeft) => Mathf.Clamp(Rounds - roundsLeft, 0, Rounds);

        public static bool Full(int slot, int roundsLeft) => slot >= Rounds - roundsLeft;
    }

    internal static class SkywellHandoff
    {
        public const float Lift = 0.8f, Latch = 0.4f, Lower = 0.8f, Index = 0.5f;
        public const float Total = Lift + Latch + Lower + Index;
        public const float CommitAt = Lift + Latch;

        private static float S(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

        public static float Reach(float t)
        {
            if (t < Lift) return S(t / Lift);
            if (t < Lift + Latch) return 1f;
            return 1f - S((t - Lift - Latch) / Lower);
        }

        public static bool Carrying(float t) => t < CommitAt;

        public static float IndexStep(float t) => S((t - (Total - Index)) / Index);

        public static float Boom(float t, float flowSeconds)
        {
            float held = PitPlan.FuelPlug + flowSeconds;
            return t < held ? S((t - 0.25f) / 0.65f) : 1f - S((t - held) / 0.40f);
        }
    }

    internal static class SkywellRig
    {
        public const float WingFoldDeg = 90f;

        public const float NacelleStowedTilt = SkywellTender.FoldedTilt;

        public const float FanDegPerSecond = 1200f;
        public const float MagazineStepDeg = 60f;
        public const float TeleTravel = 1.4f;
        public const float DefaultUpper = 1.5f, DefaultLower = 1.4f;
    }
}
