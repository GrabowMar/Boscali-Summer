using System;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal struct SlotTarget
    {
        public RefState Ref;

        public float Lateral;
        public float RollFollow;
        public float FrameBankDeg;
        public int Element;
        public bool Crossing;
    }

    internal struct MemberCapability
    {
        public float MaxSpeed, MinSpeed;
    }

    internal sealed class SlotSolver
    {
        public static float SpeedMargin = 5f, CompressOmega = 2.4f, RollSwingMax = 20f;
        public static float CrossoverTriggerDeg = 60f, CrossoverSeconds = 8f, RearmLevelSeconds = 20f;
        public static float LevelTurnRate = 0.02f;
        public static float HistoryBlendStart = 0.5f, HistoryBlendFull = 1.5f;

        public static float StackRate = 15f;

        public float StackOffset;
        public float StackNow { get; private set; }

        public void ResetStack() => StackOffset = StackNow = 0f;

        public void ResetShape()
        {
            mirror = 1f;
            crossTime = -1f;
            turnAccum = 0f;
            turnDir = 0;
            levelTime = 0f;
            compress = 1f;
            compressRate = 0f;
            Array.Clear(framePrimed, 0, framePrimed.Length);
        }

        public void ResetSlot(int slot) => framePrimed[slot] = false;

        private const int N = FormationCatalog.MaxSlots;
        private float compress = 1f, compressRate;
        private readonly float[] frameBank = new float[N];
        private readonly bool[] framePrimed = new bool[N];
        private float mirror = 1f, crossTime = -1f;
        private float turnAccum, levelTime;
        private int turnDir;

        public void Solve(FormationDefinition def, float spacing, in LeaderEstimate leader, MemberCapability[] caps,
            int count, float floorY, float clearance, float dt, SlotTarget[] output, LeaderHistory history = null)
        {
            spacing = def.ClampSpacing(spacing);
            float step = StackRate * dt, stackWas = StackNow;
            StackNow += Scalar.Clamp(StackOffset - StackNow, -step, step);
            float stackRate = dt > 0f ? (StackNow - stackWas) / dt : 0f;
            count = Math.Min(count, N);
            if ((def.Modifiers & FormationModifiers.Crossover) != 0) TrackTurn(leader.TurnRate, dt);
            float sign = Crossover(def, spacing, count, dt, out float bump);
            bool crossing = crossTime >= 0f;

            float k = 1f;
            if ((def.Modifiers & FormationModifiers.TurnCompress) != 0)
            {
                float target = 1f;
                for (int i = 0; i < count; i++)
                    target = Math.Min(target, CompressTarget(SlotFor(def, i).Right * spacing * mirror, leader, caps[i]));
                k = EaseCompress(target, dt);
            }
            float speed = leader.Speed;
            float along = TurnFrame.Along(leader);
            for (int i = 0; i < count; i++)
            {
                SlotDef slot = SlotFor(def, i);
                float baseRight = slot.Right * spacing;

                float extraAft = bump * (1 + i), dip = -FormationCatalog.StackMetres * bump;
                float right = baseRight * sign * k;
                float w = TurnFrame.RollFollowWeight(TurnFrame.Reach(baseRight * k, slot.Aft * spacing,
                    slot.Up * FormationCatalog.StackMetres), slot.RollFollow);
                float bankRate = FrameBank(i, right, leader.BankDeg, dt);

                float aftM = (slot.Aft + extraAft) * spacing, upM = slot.Up * FormationCatalog.StackMetres + dip;
                float delay = TurnFrame.PathDelay(aftM, speed, out float rigidAft);
                float rigidRate = TurnFrame.RigidAftRate(aftM, speed, along);
                LeaderEstimate at;
                if (history != null && delay >= HistoryBlendFull)
                    at = history.At(delay);
                else
                {
                    at = delay == 0f ? leader : TurnFrame.Delayed(leader, delay);
                    if (history != null && delay > HistoryBlendStart)
                        at = LeaderHistory.Blend(at, history.At(delay), Scalar.SmoothStep(HistoryBlendStart, HistoryBlendFull, delay));
                }
                RefState r = TurnFrame.Evaluate(at, frameBank[i], bankRate, right, 0f, upM, w, rigidAft, rigidRate);

                if (StackNow != 0f || stackRate != 0f)
                    r = new RefState(r.Pos + Vec3.Up * StackNow, r.Vel + Vec3.Up * stackRate, r.Acc);
                if ((def.Modifiers & FormationModifiers.TerrainFlatten) != 0 && !float.IsNaN(floorY))
                    r = Flatten(r, floorY + clearance);
                output[i] = new SlotTarget
                {
                    Ref = r,
                    Lateral = right,
                    RollFollow = w,
                    FrameBankDeg = frameBank[i],
                    Element = def.Element.Length == 0 ? 0 : def.Element[Math.Min(i, def.Element.Length - 1)],
                    Crossing = crossing,
                };
            }
        }

        public static SlotDef SlotFor(FormationDefinition def, int i)
        {
            int n = def.Slots.Length;
            if (i < n) return def.Slots[i];
            SlotDef last = def.Slots[n - 1];
            int extra = i - n + 1;
            return new SlotDef(last.Right, last.Aft + extra, last.Up - extra, last.RollFollow);
        }

        private float FrameBank(int i, float right, float leaderBank, float dt)
        {
            if (!framePrimed[i])
            {
                frameBank[i] = leaderBank;
                framePrimed[i] = true;
                return 0f;
            }
            if (dt <= 0f) return 0f;
            float rate = RollSwingMax / Math.Max(1f, Math.Abs(right)) * Scalar.Rad2Deg;
            float previous = frameBank[i];
            frameBank[i] = ConstraintChain.SlewBank(previous, leaderBank, rate * dt);
            return Scalar.Wrap180(frameBank[i] - previous) / dt;
        }

        private static float CompressTarget(float right, in LeaderEstimate leader, MemberCapability cap)
        {
            float lateral = Math.Abs(right), omega = leader.TurnRate;
            if (Math.Abs(omega) <= 1e-3f || lateral <= 1f) return 1f;
            float speed = leader.Vel.Horizontal.Length;
            float arc = speed - omega * right;
            float allowed = lateral;
            if (arc > cap.MaxSpeed - SpeedMargin)
                allowed = Math.Max(0f, cap.MaxSpeed - SpeedMargin - speed) / Math.Abs(omega);
            else if (arc < cap.MinSpeed + SpeedMargin)
                allowed = Math.Max(0f, speed - cap.MinSpeed - SpeedMargin) / Math.Abs(omega);
            return Scalar.Clamp(allowed / lateral, FormationCatalog.CompressMin, 1f);
        }

        private float EaseCompress(float target, float dt)
        {
            if (dt > 0f)
            {
                float accel = CompressOmega * CompressOmega * (target - compress) - 2f * CompressOmega * compressRate;
                compressRate += accel * dt;
                compress = Scalar.Clamp(compress + compressRate * dt, FormationCatalog.CompressMin, 1f);
            }
            return compress;
        }

        private void TrackTurn(float turnRate, float dt)
        {
            if (Math.Abs(turnRate) < LevelTurnRate)
            {
                levelTime += dt;
                if (levelTime >= RearmLevelSeconds) turnAccum = 0f;
                return;
            }
            levelTime = 0f;
            int dir = Math.Sign(turnRate);
            if (dir != turnDir)
            {
                turnDir = dir;
                turnAccum = 0f;
            }
            turnAccum += Math.Abs(turnRate) * dt * Scalar.Rad2Deg;
        }

        private float Crossover(FormationDefinition def, float spacing, int count, float dt, out float bump)
        {
            bump = 0f;
            if ((def.Modifiers & FormationModifiers.Crossover) == 0) return mirror;
            if (crossTime < 0f && turnDir != 0 && turnAccum > CrossoverTriggerDeg && WideSide(def, spacing, count) == turnDir)
                crossTime = 0f;
            if (crossTime < 0f) return mirror;

            crossTime += dt;
            float x = Math.Min(1f, crossTime / CrossoverSeconds);
            if (x >= 1f)
            {
                mirror = -mirror;
                crossTime = -1f;
                return mirror;
            }
            bump = (float)Math.Sin(Math.PI * x);
            return mirror * (float)Math.Cos(Math.PI * x);
        }

        private int WideSide(FormationDefinition def, float spacing, int count)
        {
            float weight = 0f;
            for (int i = 0; i < count; i++)
            {
                float right = SlotFor(def, i).Right * spacing * mirror;
                if (Math.Abs(right) >= TurnFrame.RollFollowFar) weight += right;
            }
            return Math.Sign(weight);
        }

        private static RefState Flatten(in RefState r, float minY)
        {
            if (r.Pos.Y >= minY) return r;
            return new RefState(new Vec3(r.Pos.X, minY, r.Pos.Z),
                new Vec3(r.Vel.X, Math.Max(0f, r.Vel.Y), r.Vel.Z),
                new Vec3(r.Acc.X, Math.Max(0f, r.Acc.Y), r.Acc.Z));
        }
    }
}
