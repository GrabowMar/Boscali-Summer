using System;
using System.Numerics;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Flight;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal struct RejoinOutput
    {
        public RefState Ref;

        public float Sigma;
        public bool FallingBehind, FallingBehindStarted, FallingBehindCleared;
        public float InterceptSeconds;
    }

    internal sealed class RejoinPlanner
    {
        public static float LaneStep = 30f, LaneClearance = 5f, LaneCapture = 10f, LaneRelease = 100f, PreSlotLow = 20f;
        public static float SigmaNear = 1f, SigmaFar = 2f, SigmaTauDown = 0.7f, SigmaTauUp = 2.5f;
        public static float InSlotFraction = 0.3f, AdvancedSigma = 0.95f, StaggerDeadlockSeconds = 30f;
        public static float BehindEnterSeconds = 120f, BehindExitSeconds = 60f, BehindPersistSeconds = 10f;
        public static float InterceptHorizon = 1000f;

        private float sigmaPre, sigmaSlot, waited;
        private bool primed, behind, above, onLane;
        private Persistence behindTimer;

        public float LaneStepM = LaneStep;

        public void Reset()
        {
            primed = behind = above = onLane = false;
            sigmaPre = sigmaSlot = waited = 0f;
            behindTimer = default;
        }

        public RejoinOutput Step(in AircraftState s, in SlotTarget slot, in LeaderEstimate leader, int lane,
            float spacing, float availableSpeed, bool staggerClear, float dt, float stack = 0f)
        {
            RefState target = slot.Ref;
            var pre = new RefState(target.Pos - leader.Track * spacing - Vec3.Up * PreSlotLow, target.Vel, target.Acc);

            float intercept = FormationIntercept.InterceptSeconds(Flat(target.Pos - s.Pos), Flat(target.Vel),
                availableSpeed, InterceptHorizon);
            bool wasBehind = behind;
            if (!behind) behind = behindTimer.Update(intercept > BehindEnterSeconds, BehindPersistSeconds, dt);
            else if (intercept < BehindExitSeconds)
            {
                behind = false;
                behindTimer = default;
            }

            float baseY = leader.Pos.Y + stack;
            if (!above && s.Pos.Y > baseY + LaneStepM) above = true;
            else if (above && s.Pos.Y < baseY - LaneStepM) above = false;
            float laneDepth = (above ? -1f : 1f) * LaneStepM * lane;

            float offLane = Math.Abs(s.Pos.Y - (baseY - laneDepth));
            if (offLane < LaneCapture) onLane = true;
            else if (offLane > LaneRelease) onLane = false;

            float dSlot = (target.Pos - s.Pos).Length;
            float d = Math.Min(LaneAwareDistance(s.Pos, pre.Pos, baseY - laneDepth), dSlot);
            float rawPre = behind ? 0f : 1f - Scalar.SmoothStep(SigmaNear, SigmaFar, d / Math.Max(1f, spacing));
            bool inSlot = dSlot < InSlotFraction * spacing;
            if (staggerClear) waited = 0f;
            else if (!inSlot && sigmaPre >= AdvancedSigma) waited += dt;
            bool advancing = staggerClear || inSlot || sigmaSlot > AdvancedSigma || waited >= StaggerDeadlockSeconds;
            float rawSlot = advancing ? rawPre : 0f;

            if (!primed)
            {
                sigmaPre = rawPre;
                sigmaSlot = rawSlot;
                primed = true;
            }
            sigmaPre = Filter(sigmaPre, rawPre, dt);
            sigmaSlot = Filter(sigmaSlot, rawSlot, dt);

            // Once the slot is captured the outer rendezvous has no weight.
            RefState reference = target;
            if (sigmaSlot < 0.99999f)
            {
                RefState approach = pre;
                if (sigmaPre < 0.99999f)
                {
                    RefState rendezvous = behind ? target : Rendezvous(s, pre, leader, baseY - laneDepth, availableSpeed, onLane);
                    approach = Blend(rendezvous, pre, sigmaPre);
                }
                reference = Blend(approach, target, sigmaSlot);
            }

            return new RejoinOutput
            {
                Ref = reference,
                Sigma = sigmaPre * sigmaSlot,
                FallingBehind = behind,
                FallingBehindStarted = behind && !wasBehind,
                FallingBehindCleared = wasBehind && !behind,
                InterceptSeconds = intercept,
            };
        }

        private static RefState Rendezvous(in AircraftState s, in RefState pre, in LeaderEstimate leader, float laneY,
            float availableSpeed, bool onLane)
        {
            FormationIntercept.Plan plan = FormationIntercept.Solve(Flat(pre.Pos - s.Pos), Flat(leader.Vel),
                Flat(pre.Pos - leader.Pos), Flat(pre.Vel), s.Speed, availableSpeed, leader.TurnRate);
            var cutoff = new RefState(
                new Vec3(s.Pos.X + plan.Gap.X, laneY, s.Pos.Z + plan.Gap.Y),
                new Vec3(plan.ArrivalVelocity.X, 0f, plan.ArrivalVelocity.Y), Vec3.Zero);

            Vec3 across = Vec3.Cross(Vec3.Up, leader.Track);
            Vec3 gap = (pre.Pos - s.Pos).Horizontal;
            float length = gap.Length;
            float ahead = length > 1f ? Scalar.Clamp01(Vec3.Dot(gap, leader.Track) / length) : 1f;
            RefState faded = Blend(pre, cutoff, ahead);
            Vec3 pos = pre.Pos + across * Vec3.Dot(faded.Pos - pre.Pos, across);
            pos = new Vec3(pos.X, cutoff.Pos.Y, pos.Z);

            float memberSide = Vec3.Dot(s.Pos - leader.Pos, across), refSide = Vec3.Dot(pos - leader.Pos, across);
            float hold = onLane ? 0f : Scalar.SmoothStep(LaneCapture, 2f * LaneCapture, Math.Abs(s.Pos.Y - cutoff.Pos.Y));
            pos += across * ((memberSide - refSide) * hold);
            return new RefState(pos, new Vec3(faded.Vel.X, leader.Vel.Y, faded.Vel.Z), new Vec3(faded.Acc.X, 0f, faded.Acc.Z));
        }

        private static float LaneAwareDistance(Vec3 member, Vec3 pre, float laneY)
        {
            float low = Math.Min(laneY, pre.Y), high = Math.Max(laneY, pre.Y);
            float outside = member.Y < low ? low - member.Y : member.Y > high ? member.Y - high : 0f;
            float horizontal = (pre - member).Horizontal.Length;
            return (float)Math.Sqrt(horizontal * horizontal + outside * outside);
        }

        private static float Filter(float current, float target, float dt)
        {
            if (dt <= 0f) return current;
            float tau = target < current ? SigmaTauDown : SigmaTauUp;
            return current + (target - current) * (1f - (float)Math.Exp(-dt / tau));
        }

        private static RefState Blend(in RefState a, in RefState b, float t) =>
            new RefState(Vec3.Lerp(a.Pos, b.Pos, t), Vec3.Lerp(a.Vel, b.Vel, t), Vec3.Lerp(a.Acc, b.Acc, t));

        private static Vector2 Flat(Vec3 v) => new Vector2(v.X, v.Z);
    }
}
