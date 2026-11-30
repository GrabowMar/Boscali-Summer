using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    // A pad's capacity pip: filled = in orbit, half = launching (queued row or countdown/ascent), hollow = free, grey = dark.
    internal enum PadPip : byte { Free, Launching, Orbit, Dark }

    // A satellite's link line to its home pad: solid linked, dashed in the grace, dotted in handover, none once dark.
    internal enum LinkStyle : byte { None, Solid, Dashed, Dotted }

    // Map overlay geometry: theatre uv -> world X/Z (the inverse of GeoSpace.U/V, unclamped), sub-satellite
    // points, ground tracks, footprint rings and the small pure rules the SPACE map overlay draws from.
    internal static class SpaceMarks
    {
        public const int TrackSamples = 80;
        public const float TrackLead = 0.19f;           // the track starts this share of a period in the past
        private const float WrapJump = 0.3f;            // a uv jump this long between samples is the projection wrapping

        public const float PadRingMetres = FrontRules.PadPickMetres, KeepOutMetres = SpaceProgression.PadSpacingMetres;
        public const float EnemyFuzzMetres = 2000f;      // enemy pads ride a 2 km grid cell unless exact
        public const int PerPad = SpaceProgression.MaxSatsPerPad;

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
            Circle(x, z, r, xs, zs);
            return r;
        }

        /// <summary>xs.Length world points on a circle of <paramref name="r"/> metres round (x, z).</summary>
        public static void Circle(float x, float z, float r, float[] xs, float[] zs)
        {
            for (int i = 0; i < xs.Length; i++)
            {
                float a = i * (MathF.PI * 2f / xs.Length);
                xs[i] = x + MathF.Cos(a) * r; zs[i] = z + MathF.Sin(a) * r;
            }
        }

        // ---- pads --------------------------------------------------------------------------------------------------

        /// <summary>The pip of <paramref name="slot"/> from the wire masks (dark is a subset of alive).</summary>
        public static PadPip Pip(int slot, int alive, int dark, int launching)
        {
            int bit = 1 << slot;
            return (dark & bit) != 0 ? PadPip.Dark : (alive & bit) != 0 ? PadPip.Orbit : (launching & bit) != 0 ? PadPip.Launching : PadPip.Free;
        }

        /// <summary>Places taken on <paramref name="pad"/> (in orbit, dark or launching).</summary>
        public static int Load(int pad, int occupied)
        {
            int n = 0;
            for (int i = 0; i < PerPad; i++) if ((occupied & (1 << (pad * PerPad + i))) != 0) n++;
            return n;
        }

        /// <summary>
        /// The pad ring shows while a PAD pick is armed, in S1 (no live pad, none building) and in PADS FULL (every live pad
        /// full, none building, a pad slot still unused). Masks are per pad 0..2; <paramref name="occupied"/> is per satellite slot.
        /// shortcut: assumes 3 satellites per pad and a pad cap of 3 (host SpaceSatsPerPad/SpacePadCap are not mirrored); upgrade with SatCap split on the wire.
        /// </summary>
        public static bool ShowPadRing(bool pickPad, int padsPresent, int padsLive, int padsBuilding, int occupied)
        {
            if (pickPad) return true;
            if (padsBuilding != 0) return false;
            if (padsLive == 0) return true;
            if (padsPresent == (1 << SpaceProgression.MaxPads) - 1) return false;
            for (int p = 0; p < SpaceProgression.MaxPads; p++)
                if ((padsLive & (1 << p)) != 0 && Load(p, occupied) < PerPad) return false;
            return true;
        }

        /// <summary>PAD [AUTO] as SpaceFleet.AutoPad: the live pad with most room, undamaged (<paramref name="padsUp"/>) first,
        /// lowest slot on ties; -1 when none has room.</summary>
        public static int AutoPad(int padsLive, int padsUp, int occupied)
        {
            int best = -1, bestScore = 0;
            for (int p = 0; p < SpaceProgression.MaxPads; p++)
            {
                if ((padsLive & (1 << p)) == 0) continue;
                int free = PerPad - Load(p, occupied), score = free + ((padsUp & (1 << p)) != 0 ? 10 : 0);
                if (free > 0 && score > bestScore) { bestScore = score; best = p; }
            }
            return best;
        }

        /// <summary>Build pie share 0..1: funding percent until the row builds, then the elapsed build share.</summary>
        public static float BuildShare(bool building, int percent, float buildLeft, float buildTotal) =>
            building ? Math.Clamp(1f - buildLeft / Math.Max(1f, buildTotal), 0f, 1f) : Math.Clamp(percent / 100f, 0f, 1f);

        // ---- satellites --------------------------------------------------------------------------------------------

        public static LinkStyle Link(bool dark, float darkAt, float handoverUntil, float now) =>
            dark || darkAt <= now ? LinkStyle.None : handoverUntil > now ? LinkStyle.Dotted : float.IsFinite(darkAt) ? LinkStyle.Dashed : LinkStyle.Solid;

        /// <summary>The would-be orbit of a launch draft inserted over (u, v): what the host builds on arrival.</summary>
        public static GeoBird DraftOrbit(BirdKind kind, SatelliteBus bus, float u, float v, float now) =>
            GeoOrbit.Launch(kind, bus, GeoBird.ClampStation(u), GeoBird.ClampStation(v), now);

        /// <summary>MOVE plan for the ghost: the after-orbit, its fuel share in % and seconds to arrival.</summary>
        public static GeoSpace.Refusal MovePlan(in GeoBird bird, float now, float u, float v, out GeoBird after, out float percent, out float seconds)
        {
            GeoSpace.Refusal why = GeoSpace.PlanBurn(bird, now, u, v, out after);
            percent = why == GeoSpace.Refusal.None ? GeoSpace.BurnFuelCost(bird, u, v) : 0f;
            seconds = why == GeoSpace.Refusal.None ? Math.Max(0f, after.ArrivalAt - now) : 0f;
            return why;
        }

        /// <summary>"12 % · 0:34".</summary>
        public static string MoveLabel(float percent, float seconds) =>
            Math.Max(1, (int)Math.Ceiling(percent)) + " % · " + FrontRules.Clock(seconds);

        public static string MoveRefusal(GeoSpace.Refusal why) => why switch
        {
            GeoSpace.Refusal.Moving => "MOVING",
            GeoSpace.Refusal.NoFuel => "SHORT",
            GeoSpace.Refusal.NoMove => "ON TRACK",
            GeoSpace.Refusal.Dark => "DARK",
            GeoSpace.Refusal.Handover => "HANDOVER",
            _ => "NO MOVE"
        };

        /// <summary>"NEXT PASS 0:48", "IN PASS" while the footprint already covers the aim, "NO PASS" when it never will.</summary>
        public static string PassLabel(bool has, in OrbitPass pass, float now) =>
            !has ? "NO PASS" : pass.StartAt <= now ? "IN PASS" : "NEXT PASS " + FrontRules.Clock(pass.StartAt - now);

        /// <summary>Distance from (px, py) to the segment a-b.</summary>
        public static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
            float t = len > 1e-9f ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len, 0f, 1f) : 0f;
            float x = ax + dx * t - px, y = ay + dy * t - py;
            return MathF.Sqrt(x * x + y * y);
        }
    }
}
