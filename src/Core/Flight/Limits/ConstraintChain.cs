using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Limits
{
    internal sealed class ConstraintChain
    {
        public static float GcasTrigger = 1.5f, GcasRelease = 3f;
        public static float BankFloorDeg = 60f, BankRangeDeg = 25f;
        public static float NzSlew = 3f;
        public static float SpeedProtectFactor = 1.5f, RecoverSinkGain = 1f, RecoverSinkMax = 10f;

        public static float MinPushG = 0.5f, PushFadeFactor = 1.2f, PushFloorFactor = 1.1f;

        private bool gcas;
        private float lastBank, lastNz;
        private bool primed;

        public bool GcasActive => gcas;

        public void ApplyAccel(ref GuidanceCommand c, in AircraftState s, in LimitContext ctx, AirframeProfile p,
            ref BindingReport r)
        {
            float speed = s.Vel.Length;
            Vec3 path = speed > 1f ? s.Vel / speed : Vec3.Zero;

            float maxVy = SpeedLimitedClimb(s, p);
            if (c.VelCmd.Y > maxVy)
            {
                c.VelCmd = new Vec3(c.VelCmd.X, maxVy, c.VelCmd.Z);
                float ay = (maxVy - s.Vel.Y) / System.Math.Max(0.1f, p.TauVel);
                if (c.Accel.Y > ay) c.Accel += AcrossPath(Vec3.Up * (ay - c.Accel.Y), path);
                r.SpeedBy = ConstraintId.Envelope;
            }

            float slow = SlowWeight(s, p);
            float excess = s.Vel.Y - c.VelCmd.Y;
            if (slow > 0f && excess > 0f && speed > 1f)
            {
                float keep = slow * Scalar.G * excess / speed, along = Vec3.Dot(c.Accel, path);
                if (along < keep)
                {
                    c.Accel += path * (keep - along);
                    r.SpeedBy = ConstraintId.Envelope;
                }
            }

            float vmin = p.WingMinimumSpeed(1f), slowTop = SpeedProtectFactor * vmin;
            float push = vmin <= 0f ? 0f
                : MinPushG * Scalar.SmoothStep(vmin, PushFloorFactor * vmin, s.Eas)
                  * (1f - Scalar.SmoothStep(slowTop, System.Math.Max(1.01f, PushFadeFactor) * slowTop, s.Eas));
            Vec3 across = Vec3.Cross(Vec3.Up, path);
            if (push > 0f && across.SqrLength > 1e-4f)
            {
                Vec3 lift = Vec3.Cross(path, across.Normalized);
                float vertical = Vec3.Dot(c.Accel + Vec3.Up * Scalar.G, lift) / Scalar.G;
                if (vertical < push)
                {
                    c.Accel += lift * ((push - vertical) * Scalar.G);
                    r.BindNz(ConstraintId.Envelope, vertical, push);
                }
            }

            if (ctx.CollisionBias.SqrLength > 1e-4f)
            {
                c.Accel += ctx.CollisionBias;
                r.CollisionActive = true;
            }

            if (float.IsNaN(ctx.FloorY)) return;

            float margin = s.Pos.Y - ctx.FloorY - ctx.Clearance;
            float minVy = margin < 0f
                ? System.Math.Min(p.ClimbRateMax, -margin / 3f)
                : -AllowedSink(margin, s, p);
            if (c.VelCmd.Y >= minVy) return;
            float dv = minVy - c.VelCmd.Y;
            c.VelCmd = new Vec3(c.VelCmd.X, minVy, c.VelCmd.Z);
            c.Accel += Vec3.Up * (dv / System.Math.Max(0.1f, p.TauVel));
            r.VerticalBy = ConstraintId.Terrain;
        }

        public void ApplyAttitude(ref AttitudeCommand a, in AircraftState s, in LimitContext ctx, AirframeProfile p,
            float dt, ref BindingReport r)
        {
            float ceiling = BankFloorDeg + BankRangeDeg * Scalar.Clamp01(ctx.Aggression);
            if (!float.IsNaN(ctx.FloorY))
            {
                float height = s.Pos.Y - ctx.FloorY;
                ceiling = System.Math.Min(ceiling, Scalar.Lerp(30f, ceiling,
                    Scalar.SmoothStep(0.5f * ctx.Clearance, 2f * ctx.Clearance, height)));
            }
            if (System.Math.Abs(a.BankDeg) > ceiling)
            {
                float requested = a.BankDeg;
                float vertical = System.Math.Max(0f, a.Nz * (float)System.Math.Cos(requested * Scalar.Deg2Rad));
                a.BankDeg = System.Math.Sign(a.BankDeg) * ceiling;
                a.Nz = vertical / (float)System.Math.Cos(ceiling * Scalar.Deg2Rad);
                r.BindBank(ConstraintId.Envelope, requested, a.BankDeg);
            }

            float nzMax = System.Math.Min(p.GLimit, p.LiftLimitedG(s.Eas));
            float nzCap = nzMax;
            if (s.Eas < p.WingMinimumSpeed(System.Math.Max(1f, a.Nz)))
            {
                a.EnergyRate = System.Math.Max(a.EnergyRate, 10f);
                r.SpeedBy = ConstraintId.Envelope;
                float ratio = s.Eas / (1.2f * System.Math.Max(1f, p.StallSpeed));
                nzCap = System.Math.Min(nzCap, System.Math.Max(1f, ratio * ratio));
            }
            if (a.Nz > nzCap)
            {
                float requested = a.BankDeg;
                float vertical = System.Math.Max(0f, a.Nz * (float)System.Math.Cos(requested * Scalar.Deg2Rad));
                float bank = vertical >= nzCap ? 0f : (float)System.Math.Acos(vertical / nzCap) * Scalar.Rad2Deg;
                if (bank < System.Math.Abs(requested))
                {
                    a.BankDeg = System.Math.Sign(requested) * bank;
                    r.BindBank(ConstraintId.Envelope, requested, a.BankDeg);
                }
                r.BindNz(ConstraintId.Envelope, a.Nz, nzCap);
                a.Nz = nzCap;
            }

            UpdateGcas(s, ctx, p);
            if (gcas)
            {
                r.BindBank(ConstraintId.Gcas, a.BankDeg, 0f);
                r.BindNz(ConstraintId.Gcas, a.Nz, nzMax);
                a.BankDeg = 0f;
                a.Nz = nzMax;
                a.EnergyRate = System.Math.Max(a.EnergyRate, 50f);
                a.AirbrakeAllowed = false;
                a.Gcas = true;
                r.GcasActive = true;
            }

            if (primed && dt > 0f)
            {
                float bank = SlewBank(lastBank, a.BankDeg, p.RollRateMaxDps * dt);
                if (System.Math.Abs(Scalar.Wrap180(bank - a.BankDeg)) > 1e-4f) r.BindBank(ConstraintId.Authority, a.BankDeg, bank);
                a.BankDeg = bank;
                a.Nz = Slew.Step(lastNz, a.Nz, NzSlew, dt);
            }
            lastBank = a.BankDeg;
            lastNz = a.Nz;
            primed = true;
        }

        public static float SpeedLimitedClimb(in AircraftState s, AirframeProfile p)
        {
            float vmin = p.WingMinimumSpeed(1f), high = SpeedProtectFactor * vmin;
            if (s.Eas >= high) return float.PositiveInfinity;
            if (s.Eas >= vmin)
            {
                float f = (s.Eas - vmin) / System.Math.Max(1f, high - vmin);
                return p.ClimbRateMax * f * f;
            }
            return -System.Math.Min(RecoverSinkMax, RecoverSinkGain * (vmin - s.Eas));
        }

        public static float SlowWeight(in AircraftState s, AirframeProfile p)
        {
            float vmin = p.WingMinimumSpeed(1f);
            if (vmin <= 0f) return 0f;
            return 1f - Scalar.Clamp01((s.Eas - vmin) / System.Math.Max(1f, (SpeedProtectFactor - 1f) * vmin));
        }

        private static Vec3 AcrossPath(Vec3 a, Vec3 path) => a - path * Vec3.Dot(a, path);

        public void Track(in AircraftState s, AirframeProfile p)
        {
            lastBank = s.BankDeg;
            lastNz = p != null ? Scalar.Clamp(s.Nz, -p.NegativeGLimit, p.GLimit) : s.Nz;
            primed = true;
        }

        public static float SlewBank(float current, float target, float maxStep)
        {
            float step = Scalar.Clamp(Scalar.Wrap180(target - current), -maxStep, maxStep);
            return Scalar.Wrap180(current + step);
        }

        private static float RecoveryDelay(in AircraftState s, AirframeProfile p, out float pull)
        {
            float available = System.Math.Min(p.GLimit, p.LiftLimitedG(s.Eas));
            pull = System.Math.Max(1f, (available - 1f) * Scalar.G);
            return System.Math.Abs(s.BankDeg) / System.Math.Max(1f, p.RollRateMaxDps) + 0.5f * System.Math.Max(0f, available - 1f) / NzSlew;
        }

        private static float AllowedSink(float margin, in AircraftState s, AirframeProfile p)
        {
            float b = RecoveryDelay(s, p, out float pull) + GcasRelease;
            return pull * ((float)System.Math.Sqrt(b * b + 2f * margin / pull) - b);
        }

        private void UpdateGcas(in AircraftState s, in LimitContext ctx, AirframeProfile p)
        {
            float floor = ctx.HasNearFloor ? ctx.NearFloorY : ctx.FloorY;
            if (float.IsNaN(floor))
            {
                gcas = false;
                return;
            }
            float height = s.Pos.Y - floor;
            float sink = System.Math.Max(0f, -s.Vel.Y);
            float delay = RecoveryDelay(s, p, out float pull);
            float loss = sink * delay + sink * sink / (2f * pull);
            float remaining = sink > 0.5f ? (height - loss - 0.5f * ctx.Clearance) / sink : float.PositiveInfinity;
            if (!gcas && remaining < GcasTrigger) gcas = true;
            else if (gcas && (remaining > GcasRelease || s.Vel.Y > 5f)) gcas = false;
        }
    }
}
