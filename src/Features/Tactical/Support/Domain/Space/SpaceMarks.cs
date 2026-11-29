using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    // Map overlay geometry: theatre uv -> world X/Z (the inverse of GeoSpace.U/V, unclamped), sub-satellite
    // points, ground tracks and footprint rings.
    internal static class SpaceMarks
    {
        public const int TrackSamples = 80;
        public const float TrackLead = 0.19f;           // the track starts this share of a period in the past
        private const float WrapJump = 0.3f;            // a uv jump this long between samples is the projection wrapping

        public static float X(float u, float width) => (u - 0.5f) * width;
        public static float Z(float v, float height) => (0.5f - v) * height;

        public static bool Over(float u, float v) => u >= 0f && u <= 1f && v >= 0f && v <= 1f;

        /// <summary>World sub-satellite point; true when it is over the theatre.</summary>
        public static bool SubPoint(in GeoBird bird, float now, float width, float height, out float x, out float z)
        {
            bird.Project(now, out float u, out float v);
            x = X(u, width); z = Z(v, height);
            return Over(u, v);
        }

        /// <summary>
        /// Samples TrackSamples + 1 world points over one period from TrackLead periods ago. link[i] is true when the
        /// segment (i-1, i) should be drawn: both ends over the theatre, no wrap and no relocation burn between them.
        /// Samples at index &lt;= PastSamples lie in the past.
        /// </summary>
        public static int Track(in GeoBird bird, float now, float width, float height, float[] xs, float[] zs, bool[] link)
        {
            float period = Math.Max(1f, bird.PeriodSeconds), step = period / TrackSamples, start = now - period * TrackLead;
            float pu = 0f, pv = 0f;
            bool prevOver = false;
            for (int i = 0; i <= TrackSamples; i++)
            {
                float t = start + i * step;
                bird.Project(t, out float u, out float v);
                bool over = Over(u, v);
                xs[i] = X(u, width); zs[i] = Z(v, height);
                bool sameLeg = bird.Duration <= 0f || t < bird.ArrivalAt || t - step >= bird.ArrivalAt;
                link[i] = i > 0 && over && prevOver && sameLeg && Math.Abs(u - pu) < WrapJump && Math.Abs(v - pv) < WrapJump;
                pu = u; pv = v; prevOver = over;
            }
            return TrackSamples + 1;
        }

        public static int PastSamples => (int)(TrackSamples * TrackLead);

        /// <summary>Footprint ring: xs.Length world points at Footprint * width around (x, z).</summary>
        public static float Ring(float x, float z, BirdKind kind, SatelliteBus bus, float width, float[] xs, float[] zs)
        {
            float r = GeoSpace.Footprint(kind, bus) * width;
            for (int i = 0; i < xs.Length; i++)
            {
                float a = i * (MathF.PI * 2f / xs.Length);
                xs[i] = x + MathF.Cos(a) * r; zs[i] = z + MathF.Sin(a) * r;
            }
            return r;
        }
    }
}
