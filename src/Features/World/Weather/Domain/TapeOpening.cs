using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct OpeningPlan
    {
        public OpeningPlan(float offset, float t1Minutes, float tmMinutes, bool front)
        { Offset = offset; T1Minutes = t1Minutes; TmMinutes = tmMinutes; Front = front; }
        public readonly float Offset, T1Minutes, TmMinutes;
        public readonly bool Front;
    }

    internal static class TapeOpening
    {
        public static float T1High(float dpreMetres, float speed) => Math.Max(15f, Math.Min(35f, 75f - dpreMetres / Math.Max(1f, speed) / 60f));

        public static OpeningPlan Solve(WeatherTape tape, WeatherKey key, bool placeFront)
        {
            TapeInputs inputs = tape.Inputs;
            uint salt = unchecked((uint)Deterministic.Hash((int)inputs.Seed, inputs.LayoutSalt, inputs.MissionClass, 0x0FE1));
            float u1 = WeatherMath.Hash01(salt, 1), u2 = WeatherMath.Hash01(salt, 2);
            if (inputs.SkyPin < SkyLibrary.Count) return new OpeningPlan(u1 * 250000f, 0f, 0f, false);
            if (inputs.Story < WeatherStories.Count && !(placeFront && tape.OpensWithFront && tape.HasFront)) return new OpeningPlan(u1 * 100000f, 0f, 0f, false);
            if (placeFront && tape.OpensWithFront && tape.HasFront)
            {
                float v = Math.Max(1f, key.SystemSpeed);
                TapeFront f = tape.Fronts[0];
                bool cold = f.SMain == f.SLead;
                float t1 = cold ? Scalar.Lerp(30f, 60f, u1) : Scalar.Lerp(15f, T1High(f.Dpre, v), u1);
                float tm = cold ? t1 : t1 + f.Dpre / v / 60f;
                float centre = tape.Frame(key.HeadingDeg, 0f).Meander(0f);
                return new OpeningPlan(f.SLead - centre - v * 60f * t1, t1, tm, true);
            }

            float endRamp = tape.Keyframes.Length > 1 ? tape.Keyframes[1].Width : 0f;
            float room = Math.Max(0f, WeatherTape.OpeningRunMinMetres - tape.MeanderAmplitude - 0.5f * endRamp);
            return new OpeningPlan(u2 * room, 0f, 0f, false);
        }
    }
}
