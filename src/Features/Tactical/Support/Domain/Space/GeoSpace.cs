using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal static class GeoSpace
    {
        public static readonly float[] Reach = { 0.14f, 0.20f, 0.10f };
        public static readonly string[] Names = { "OPTICAL", "RADAR", "KINETIC" };

        public const float DirectorMinFuel = 30f;

        public const float DirectorGap = 180f;
        private const int Grid = 16383;

        // Space remake: footprint ignores drive; bus kept so callers keep the signature.
        public static float Footprint(BirdKind bird, SatelliteBus bus) => Reach[(int)bird];

        // Bits 0-1 payload, 2-3 drive, 4-5 pad choice (0 = AUTO, 1..3 = PAD-n), 6-7 zero.
        public static byte PackLaunch(BirdKind bird, SatelliteBus bus, int pad = 0) =>
            (byte)((byte)bird | ((byte)bus << 2) | ((pad & 3) << 4));

        public static bool TryUnpackLaunch(byte packed, out BirdKind bird, out SatelliteBus bus) => TryUnpackLaunch(packed, out bird, out bus, out _);

        public static bool TryUnpackLaunch(byte packed, out BirdKind bird, out SatelliteBus bus, out int pad)
        {
            bird = (BirdKind)(packed & 3);
            bus = (SatelliteBus)((packed >> 2) & 3);
            pad = (packed >> 4) & 3;
            return (byte)bird < SpaceRules.BirdCount && bus <= SatelliteBus.Wideband && packed < 64;
        }

        public static float U(float x, float width) => Scalar.Clamp01(x / Math.Max(1000f, width) + 0.5f);
        public static float V(float z, float height) => Scalar.Clamp01(0.5f - z / Math.Max(1000f, height));

        public static int Pack(float u, float v) => (int)Math.Round(Scalar.Clamp01(u) * Grid) | ((int)Math.Round(Scalar.Clamp01(v) * Grid) << 14);

        public static bool TryUnpack(int packed, out float u, out float v)
        {
            u = v = 0f;
            if (packed < 0) return false;
            u = (packed & Grid) / (float)Grid; v = ((packed >> 14) & Grid) / (float)Grid;
            return true;
        }

        public enum Refusal : byte { None, Dead, Moving, NoMove, NoFuel, Dark = 5, Handover = 6 }

        public static Refusal Check(in GeoBird bird, bool alive, float now, float u, float v) =>
            !alive ? Refusal.Dead : PlanBurn(bird, now, u, v, out _);

        public static float BurnFuelCost(in GeoBird bird, float u, float v)
        {
            NodeChange(bird, GeoBird.ClampStation(u), GeoBird.ClampStation(v), out _, out float across);
            return 100f * GeoOrbit.NodeDeltaV(bird.Payload, Math.Abs(across)) / bird.DeltaVCapacity;
        }

        public static Refusal PlanBurn(in GeoBird bird, float now, float u, float v, out GeoBird after)
        {
            after = bird;
            if (!bird.Orbital || !SpaceRules.MissionTime(now)) return Refusal.Dead;
            if (bird.Moving(now)) return Refusal.Moving;
            if (!float.IsFinite(u) || !float.IsFinite(v)) return Refusal.NoMove;
            u = GeoBird.ClampStation(u); v = GeoBird.ClampStation(v);
            NodeChange(bird, u, v, out float along, out float across);
            float cost = 100f * GeoOrbit.NodeDeltaV(bird.Payload, Math.Abs(across)) / bird.DeltaVCapacity;
            if (cost <= 0f) return Refusal.NoMove;
            if (bird.Fuel < cost) return Refusal.NoFuel;
            float arrival = now + (12f + 54f * Math.Abs(across)) / GeoOrbit.TransferRate(bird.Bus);
            after = Transfer(bird, now, u, v, bird.EpochAt + along / bird.TrackSpeed, arrival, cost);
            return Refusal.None;
        }

        public static float RephaseFuelCost(in GeoBird bird, float shift) => 100f * GeoOrbit.PhaseDeltaV(bird.Payload, shift) / bird.DeltaVCapacity;

        public static Refusal PlanRephase(in GeoBird bird, float now, float shift, out GeoBird after)
        {
            after = bird;
            if (!bird.Orbital || !SpaceRules.MissionTime(now)) return Refusal.Dead;
            if (bird.Moving(now)) return Refusal.Moving;
            if (!float.IsFinite(shift) || Math.Abs(shift) < 1f || Math.Abs(shift) > GeoOrbit.RephaseStepSeconds) return Refusal.NoMove;
            float cost = RephaseFuelCost(bird, shift);
            if (bird.Fuel < cost) return Refusal.NoFuel;
            float arrival = now + 14f / GeoOrbit.TransferRate(bird.Bus);
            after = Transfer(bird, now, bird.ToU, bird.ToV, bird.EpochAt + shift, arrival, cost);
            return Refusal.None;
        }

        private static void NodeChange(in GeoBird bird, float u, float v, out float along, out float across) =>
            GeoOrbit.Components(bird.Payload, u - bird.ToU, (v - bird.ToV) * GeoBird.Aspect, out along, out across);

        private static GeoBird Transfer(in GeoBird bird, float now, float u, float v, float epoch, float arrival, float cost) =>
            new GeoBird(bird.ToU, bird.ToV, u, v, now, bird.Fuel - cost, bird.Bus, bird.Payload, bird.EpochAt, epoch, arrival,
                bird.OrbitRevision == int.MaxValue ? 1 : bird.OrbitRevision + 1);

        /// <summary>The linked slot that can move its track over (u, v) cheapest, or -1. <paramref name="restUntil"/> is per slot.</summary>
        public static int PickBird(SpaceState state, float now, float[] restUntil, float u, float v)
        {
            int best = -1; float bestCost = float.MaxValue;
            for (int i = 0; i < SpaceProgression.SlotCount && i < restUntil.Length; i++)
            {
                if (!state.Linked(i, now)) continue;
                BirdKind kind = state.Fleet.Sat(i).Kind;
                GeoBird g = state.SlotGeo(i);
                if (g.Moving(now) || g.Fuel <= DirectorMinFuel || now < restUntil[i] ||
                    g.NextPass(now, u, v, Footprint(kind, g.Bus), out _)) continue;
                float cost = BurnFuelCost(g, u, v);
                if (cost > 0f && cost < bestCost && cost < g.Fuel - DirectorMinFuel * 0.5f) { bestCost = cost; best = i; }
            }
            return best;
        }

        public static void Defaults(float ownU, float ownV, float foeU, float foeV, float[] u, float[] v)
        {
            float[] share = { 0.40f, 0.30f, 0.50f };
            float du = foeU - ownU, dv = foeV - ownV, len = (float)Math.Sqrt(du * du + dv * dv);
            float pu = len > 0.001f ? -dv / len : 0f, pv = len > 0.001f ? du / len : 0f;
            float[] side = { -0.08f, 0.08f, 0f };
            for (int i = 0; i < 3; i++)
            {
                u[i] = Math.Clamp(ownU + du * share[i] + pu * side[i], 0.05f, 0.95f);
                v[i] = Math.Clamp(ownV + dv * share[i] + pv * side[i], 0.05f, 0.95f);
            }
        }
    }
}
