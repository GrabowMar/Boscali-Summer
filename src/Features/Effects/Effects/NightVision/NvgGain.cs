using System;

namespace BoscaliSummer.Features.Effects.NightVision
{
    internal enum NvgLook { Vanilla, WhitePhosphor, Fused }

    internal struct NvgGain
    {
        public const float Attack = 14f, Release = 1.6f, BaselineRate = 0.4f;

        public const float GateMargin = 0.75f;

        public const float ColdStart = 2f;

        public float Ev, Baseline;
        public bool Gating => Baseline - Ev > GateMargin;

        public static float Metered(float mean, float peak) => mean + 0.15f * Math.Max(0f, peak - mean);

        public static float Wanted(int step, float metered, float target, float min, float max)
        {
            switch (step)
            {
                case 1: return min + (max - min) * 0.4f;
                case 2: return min + (max - min) * 0.7f;
                case 3: return max;
                default:
                    float ev = (float)Math.Log(target / Math.Max(metered, 1e-6f), 2.0);
                    return Math.Max(min, Math.Min(max, ev));
            }
        }

        public void Start(float min) { Ev = min - ColdStart; Baseline = Ev; }

        public void Step(float wanted, float dt)
        {
            Ev = wanted < Ev ? Math.Max(wanted, Ev - Attack * dt) : Math.Min(wanted, Ev + Release * dt);

            Baseline = Ev > Baseline ? Ev : Math.Max(Ev, Baseline - BaselineRate * dt);
        }

        public static float Heat01(float infrared, bool runningSurfaceUnit)
        {
            if (infrared <= 0.05f) return runningSurfaceUnit ? 0.45f : 0f;
            return Math.Min(1f, 0.35f + infrared / 6f);
        }
    }
}
