using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal enum AnchorKind : byte { Player, Aircraft, Ground }

    internal struct AnchorSample
    {
        public AnchorKind Kind;
        public Vec3 Pos, Vel;
        public float BankDeg;

        public bool Present;
        public bool Airborne;

        public bool IsPlayer;

        public Vec3 Fwd;

        public bool CanHover;
    }

    internal struct LeaderEstimate
    {
        public Vec3 Pos, Vel, Acc;

        public Vec3 Track;
        public float BankDeg, BankRateDps;

        public float TurnRate;
        public float TurnAccel;
        public bool Flying;

        public float Speed => Vel.Length;
    }

    internal sealed class LeaderEstimator
    {
        public static float AccelTau = 0.25f, PlayerAccelTau = 0.12f, JerkLimit = 40f;
        public static float BankRateLimit = 180f, PlayerBankRateLimit = 360f, MinFlyingSpeed = 25f;

        public static float TrackHoldSpeed = 5f, TrackBlendSpeed = 15f;

        private Vec3 lastVel, filtered, acc, track = Vec3.Forward;
        private float bank, turnRate;
        private bool primed;

        public LeaderEstimate Estimate;

        public void Reset() => primed = false;

        public LeaderEstimate Update(in AnchorSample s, float dt, float latency = 0f)
        {
            if (!s.Present)
            {
                primed = false;
                Estimate.Flying = false;
                return Estimate;
            }
            if (!primed)
            {
                lastVel = s.Vel;
                bank = s.BankDeg;
                filtered = Vec3.Zero;
                acc = Vec3.Zero;
                turnRate = 0f;
                primed = true;
            }
            if (dt > 0f)
            {
                Vec3 raw = (s.Vel - lastVel) / dt;
                float k = 1f - (float)Math.Exp(-dt / (s.IsPlayer ? PlayerAccelTau : AccelTau));
                filtered += (raw - filtered) * k;
                Vec3 step = filtered - acc;
                float maxStep = JerkLimit * dt, length = step.Length;
                acc += length > maxStep ? step * (maxStep / length) : step;

                float previousBank = bank;
                bank = ConstraintChain.SlewBank(bank, s.BankDeg, (s.IsPlayer ? PlayerBankRateLimit : BankRateLimit) * dt);
                Estimate.BankRateDps = Scalar.Wrap180(bank - previousBank) / dt;
                float previousRate = turnRate;
                turnRate = TurnRateOf(s.Vel, acc);
                Estimate.TurnAccel = (turnRate - previousRate) / dt;
            }
            lastVel = s.Vel;
            Vec3 horizontal = s.Vel.Horizontal, nose = s.Fwd.Horizontal;
            float speed = horizontal.Length;
            if (nose.SqrLength > 0.25f && speed < TrackBlendSpeed)
            {
                Vec3 n = nose.Normalized;
                float w = speed > 1e-3f ? Scalar.SmoothStep(TrackHoldSpeed, TrackBlendSpeed, speed) : 0f;
                Vec3 blended = w > 0f ? Vec3.Lerp(n, horizontal / speed, w) : n;
                track = blended.SqrLength > 1e-4f ? blended.Normalized : n;
            }
            else if (speed > 1f) track = horizontal.Normalized;

            float d = Math.Max(0f, dt + latency);
            Estimate.Pos = s.Pos + s.Vel * d + acc * (0.5f * d * d);
            Estimate.Vel = s.Vel + acc * d;
            Estimate.Acc = acc;
            Estimate.Track = track;
            Estimate.BankDeg = bank;
            Estimate.TurnRate = turnRate;

            Estimate.Flying = s.Kind == AnchorKind.Ground || s.Airborne && (s.CanHover || s.Vel.Length >= MinFlyingSpeed);
            return Estimate;
        }

        private static float TurnRateOf(Vec3 vel, Vec3 acc)
        {
            Vec3 horizontal = vel.Horizontal;
            float speed = horizontal.Length;
            if (speed < 1f) return 0f;
            return Vec3.Dot(acc, Vec3.Cross(Vec3.Up, horizontal / speed)) / speed;
        }
    }
}
