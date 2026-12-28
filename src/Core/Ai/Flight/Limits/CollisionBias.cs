using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Limits;

internal struct CollisionBody
{
    public Vec3 Pos, Vel;
    public float Radius;
    public int Rank;
    public bool Ignored;
    // Does not yield to body 0, the formation leader: a tanker on its service station is its own separation from the
    // receiver, and a C-75's sphere (2 x radius + 15 m, ~85 m) would push it off a station ~50 m out.
    public bool SkipsLead;
}

/// <summary>
/// Keeps wing aircraft from hitting each other: predicts the closest pass of each pair and pushes the lower-ranked one
/// aside, harder and flagged as an emergency when very close.
/// </summary>
internal sealed class CollisionBias
{
    public static float Horizon = 8f, EmergencyHorizon = 2f, BiasG = 0.5f, EmergencyG = 2f, FilterTau = 0.4f;
    public static float Margin = 15f, SafeMargin = 10f, SpacingFraction = 0.35f;

    private readonly Vec3[] raw;
    public readonly Vec3[] Bias;
    public readonly bool[] Emergency;

    public CollisionBias(int capacity)
    {
        raw = new Vec3[capacity];
        Bias = new Vec3[capacity];
        Emergency = new bool[capacity];
    }

    public static float RadiusFor(float largestRadius, float spacing) =>
        System.Math.Max(2f * largestRadius + Margin, SpacingFraction * spacing);

    public void ResetBody(int index)
    {
        Bias[index] = Vec3.Zero;
        Emergency[index] = false;
    }

    public void Update(CollisionBody[] bodies, int count, float spacing, float dt)
    {
        for (int i = 0; i < count; i++)
        {
            raw[i] = Vec3.Zero;
            Emergency[i] = false;
        }
        for (int a = 0; a < count; a++)
            for (int b = a + 1; b < count; b++)
            {
                if (bodies[a].Ignored || bodies[b].Ignored || a == 0 && bodies[b].SkipsLead) continue;
                int yielder = bodies[b].Rank >= bodies[a].Rank ? b : a, other = yielder == b ? a : b;
                Vec3 p = bodies[yielder].Pos - bodies[other].Pos, v = bodies[yielder].Vel - bodies[other].Vel;
                float vv = v.SqrLength;
                float t = vv > 1e-3f ? Scalar.Clamp(-Vec3.Dot(p, v) / vv, 0f, Horizon) : 0f;
                Vec3 miss = p + v * t;
                float distance = miss.Length;
                float largest = System.Math.Max(bodies[a].Radius, bodies[b].Radius);
                float radius = RadiusFor(largest, spacing);
                if (distance >= radius) continue;
                Vec3 away = distance > 0.5f ? miss / distance : Sideways(bodies[yielder].Vel);

                float safe = 2f * largest + SafeMargin;
                float g = BiasG * Scalar.Clamp01((radius - distance) / System.Math.Max(1f, radius - safe));
                float hard = 1.2f * (bodies[a].Radius + bodies[b].Radius);
                if (t < EmergencyHorizon && distance < hard)
                {
                    g = System.Math.Max(g, EmergencyG * (1f - distance / hard));
                    Emergency[yielder] = true;
                }
                raw[yielder] += away * (g * Scalar.G);
            }
        float k = dt > 0f ? 1f - (float)System.Math.Exp(-dt / FilterTau) : 0f;
        for (int i = 0; i < count; i++)
        {
            Vec3 target = raw[i];
            float limit = (Emergency[i] ? EmergencyG : BiasG) * Scalar.G, length = target.Length;
            if (length > limit) target *= limit / length;
            Bias[i] += (target - Bias[i]) * k;
        }
    }

    private static Vec3 Sideways(Vec3 velocity)
    {
        Vec3 side = Vec3.Cross(Vec3.Up, velocity).Normalized;
        return side.SqrLength > 0.5f ? side : Vec3.Right;
    }
}
