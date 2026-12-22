using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>
/// The road a battle group's leader has just driven, with the distance covered at every point. Followers steer
/// along it at their own distance behind the leader, so a column keeps to the road and to bridges.
/// </summary>
internal sealed class ColumnTrail
{
    public const float SpacingM = 20f;
    public const int Capacity = 64; // about 1.3 km of road
    private const float JumpM = 150f;

    private readonly WarPoint[] points = new WarPoint[Capacity];
    private readonly float[] driven = new float[Capacity];
    private int newest;
    private int count;

    /// <summary>Metres driven up to <see cref="Lead"/>.</summary>
    public float LeadM { get; private set; }

    /// <summary>Where the leader is now.</summary>
    public WarPoint Lead { get; private set; }

    public bool IsEmpty => count == 0;

    public void Clear()
    {
        count = 0;
        LeadM = 0f;
        Lead = default;
    }

    public void Record(float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return;
        var at = new WarPoint(x, z);
        // A jump is a different road, not a long step.
        if (count > 0 && Distance(points[newest], at) > JumpM) Clear();
        if (count == 0) Push(at, 0f);
        float step = Distance(points[newest], at);
        Lead = at;
        LeadM = driven[newest] + step;
        if (step >= SpacingM) Push(at, LeadM);
    }

    /// <summary>Another vehicle takes the lead: keep the road behind it, drop what the old leader drove beyond it.</summary>
    public void HandOver(float x, float z)
    {
        if (!TryProject(x, z, out float along, out float off) || off > JumpM)
        {
            Clear();
        }
        else
        {
            while (count > 0 && driven[newest] > along)
            {
                newest = Back(1);
                count--;
            }
        }
        Record(x, z);
    }

    /// <summary>Nearest place on the trail: metres driven there, and how far off the trail the point lies.</summary>
    public bool TryProject(float x, float z, out float alongM, out float offM)
    {
        alongM = LeadM;
        offM = float.PositiveInfinity;
        if (count == 0) return false;

        WarPoint a = Lead;
        float drivenA = LeadM;
        float best = DistanceSq(a, x, z);
        for (int i = 0; i < count; i++)
        {
            int at = Back(i);
            WarPoint b = points[at];
            float dx = b.X - a.X;
            float dz = b.Z - a.Z;
            float lengthSq = dx * dx + dz * dz;
            float t = lengthSq > 1e-4f ? Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / lengthSq, 0f, 1f) : 0f;
            float sq = DistanceSq(new WarPoint(a.X + dx * t, a.Z + dz * t), x, z);
            if (sq < best)
            {
                best = sq;
                alongM = drivenA + (driven[at] - drivenA) * t;
            }
            a = b;
            drivenA = driven[at];
        }
        offM = MathF.Sqrt(best);
        return true;
    }

    /// <summary>Point on the trail after <paramref name="alongM"/> metres, clamped to its two ends.</summary>
    public WarPoint At(float alongM)
    {
        WarPoint a = Lead;
        float drivenA = LeadM;
        if (alongM >= drivenA) return a;
        for (int i = 0; i < count; i++)
        {
            int at = Back(i);
            WarPoint b = points[at];
            if (alongM >= driven[at])
            {
                float span = drivenA - driven[at];
                float t = span > 1e-3f ? (drivenA - alongM) / span : 0f;
                return new WarPoint(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
            }
            a = b;
            drivenA = driven[at];
        }
        return a;
    }

    private void Push(WarPoint at, float metres)
    {
        newest = count == 0 ? 0 : (newest + 1) % Capacity;
        points[newest] = at;
        driven[newest] = metres;
        if (count < Capacity) count++;
    }

    private int Back(int steps) => (newest - steps + Capacity) % Capacity;

    private static float Distance(WarPoint a, WarPoint b) => MathF.Sqrt(DistanceSq(a, b.X, b.Z));

    private static float DistanceSq(WarPoint a, float x, float z)
    {
        float dx = a.X - x;
        float dz = a.Z - z;
        return dx * dx + dz * dz;
    }
}
