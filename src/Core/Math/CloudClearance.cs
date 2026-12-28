using System;
using System.Threading;

namespace BoscaliSummer.Core.Math;

internal readonly struct CloudClearanceSphere
{
    public readonly float X, Y, Z, Radius, Strength, Edge;
    public CloudClearanceSphere(float x, float y, float z, float radius, float strength, float edge)
    { X = x; Y = y; Z = z; Radius = radius; Strength = strength; Edge = edge; }

    public float Keep(float x, float y, float z)
    {
        if (Radius <= 0f || Strength <= 0f) return 1f;
        float dx = x - X, dy = y - Y, dz = z - Z;
        float squared = dx * dx + dy * dy + dz * dz;
        float outer = Radius + Edge, inner = System.Math.Max(0f, Radius - Edge);
        if (squared >= outer * outer) return 1f;
        float boundary = squared <= inner * inner ? 0f : Scalar.SmoothStep(inner, outer, (float)System.Math.Sqrt(squared));
        return 1f - Scalar.Clamp01(Strength) * (1f - boundary);
    }
}

/// <summary>
/// The merged list of spheres where nuclear blasts punch holes in the clouds, from SA-74 and stock detonations, read by
/// cloud drawing and cloud shadows.
/// </summary>
internal static class CloudClearance
{
    public const int MaxSpheres = 4;
    public const int Sa74Channel = 0;
    public const int VanillaChannel = 1;
    private const float DuplicateDistanceSq = 300f * 300f;

    private static readonly object Gate = new object();
    private static readonly CloudClearanceSphere[][] Channels = { Array.Empty<CloudClearanceSphere>(), Array.Empty<CloudClearanceSphere>() };
    private static readonly int[] CacheStamps = new int[2];
    private static readonly int[] GpuStamps = new int[2];
    private static CloudClearanceSphere[] current = Array.Empty<CloudClearanceSphere>();
    private static int revision;
    private static int gpuRevision;

    public static CloudClearanceSphere[] Current => Volatile.Read(ref current);
    public static int Revision => Volatile.Read(ref revision);
    public static int GpuRevision => Volatile.Read(ref gpuRevision);

    public static void Publish(CloudClearanceSphere[] spheres, int stamp) => PublishChannel(Sa74Channel, spheres, stamp, stamp);

    public static void PublishChannel(int channel, CloudClearanceSphere[] spheres, int cacheStamp, int gpuStamp)
    {
        if ((uint)channel >= (uint)Channels.Length) return;
        lock (Gate)
        {
            Channels[channel] = spheres ?? Array.Empty<CloudClearanceSphere>();
            CacheStamps[channel] = cacheStamp;
            GpuStamps[channel] = gpuStamp;
            RebuildLocked();
        }
    }

    public static void PublishChannel(
        int channel,
        System.Collections.Generic.IReadOnlyList<CloudClearanceSphere> spheres,
        int cacheStamp,
        int gpuStamp)
    {
        if ((uint)channel >= (uint)Channels.Length) return;
        int count = spheres != null ? spheres.Count : 0;
        CloudClearanceSphere[] copy;
        if (count <= 0)
        {
            copy = Array.Empty<CloudClearanceSphere>();
        }
        else
        {
            int capped = count < MaxSpheres ? count : MaxSpheres;
            copy = new CloudClearanceSphere[capped];
            for (int i = 0; i < capped; i++) copy[i] = spheres[i];
        }
        PublishChannel(channel, copy, cacheStamp, gpuStamp);
    }

    public static void ClearAll()
    {
        lock (Gate)
        {
            Channels[0] = Array.Empty<CloudClearanceSphere>();
            Channels[1] = Array.Empty<CloudClearanceSphere>();
            CacheStamps[0] = CacheStamps[1] = 0;
            GpuStamps[0] = GpuStamps[1] = 0;
            Volatile.Write(ref current, Array.Empty<CloudClearanceSphere>());
            Volatile.Write(ref revision, 0);
            Volatile.Write(ref gpuRevision, 0);
        }
    }

    private static void RebuildLocked()
    {
        CloudClearanceSphere[] primary = Channels[Sa74Channel];
        CloudClearanceSphere[] secondary = Channels[VanillaChannel];
        var merged = new CloudClearanceSphere[MaxSpheres];
        int count = 0;
        for (int i = 0; i < primary.Length && count < MaxSpheres; i++)
            if (primary[i].Radius > 0f && primary[i].Strength > 0f) merged[count++] = primary[i];

        // Deduplicate vanilla Shockwave captures that coincide with an SA-74 detonation.
        for (int i = 0; i < secondary.Length && count < MaxSpheres; i++)
        {
            CloudClearanceSphere s = secondary[i];
            if (s.Radius <= 0f || s.Strength <= 0f) continue;
            bool overlapsPrimary = false;
            for (int p = 0; p < primary.Length; p++)
            {
                float dx = s.X - primary[p].X, dy = s.Y - primary[p].Y, dz = s.Z - primary[p].Z;
                if (dx * dx + dy * dy + dz * dz <= DuplicateDistanceSq) { overlapsPrimary = true; break; }
            }
            if (!overlapsPrimary) merged[count++] = s;
        }

        CloudClearanceSphere[] snapshot = count == 0 ? Array.Empty<CloudClearanceSphere>() : new CloudClearanceSphere[count];
        for (int i = 0; i < count; i++) snapshot[i] = merged[i];
        int combinedCache = count == 0 ? 0 : Combine(CacheStamps[0], CacheStamps[1]);
        int combinedGpu = count == 0 ? 0 : Combine(GpuStamps[0], GpuStamps[1]);
        Volatile.Write(ref current, snapshot);
        Volatile.Write(ref revision, combinedCache);
        Volatile.Write(ref gpuRevision, combinedGpu);
    }

    private static int Combine(int a, int b)
    {
        unchecked { return (a * 397) ^ b; }
    }

    public static float Keep(CloudClearanceSphere[] spheres, float x, float y, float z)
    {
        float keep = 1f;
        if (spheres == null) return keep;
        foreach (CloudClearanceSphere sphere in spheres) keep *= sphere.Keep(x, y, z);
        return keep;
    }
}

internal static class NuclearBlastMath
{
    // 50 t yield floor matches NoAtmoFX 1.4: keeps conventional bombs with small mushroom FX out of cloud marching.
    public const float MinYieldKt = 0.05f;
    public const float DurationSeconds = 900f;

    public static float BlastScale(float yieldKt) =>
        (float)System.Math.Pow(System.Math.Max(yieldKt, MinYieldKt) * 1e6, 1.0 / 3.0);

    public static float MaxHoleRadius(float yieldKt) =>
        Scalar.Clamp(BlastScale(yieldKt) * 6.5f, 350f, 12000f);

    public static bool Evaluate(float yieldKt, float ageSeconds, out float radius, out float strength, out float edge)
    {
        radius = strength = edge = 0f;
        if (yieldKt < MinYieldKt || ageSeconds < 0f || ageSeconds >= DurationSeconds) return false;
        float maxRadius = MaxHoleRadius(yieldKt);
        float tau = System.Math.Max(1.5f, maxRadius / 450f);
        radius = maxRadius * (1f - (float)System.Math.Exp(-ageSeconds / tau));
        float half = DurationSeconds * 0.5f;
        strength = ageSeconds <= half ? 1f : 1f - Scalar.SmoothStep(half, DurationSeconds, ageSeconds);
        edge = System.Math.Max(140f, radius * 0.12f);
        return radius > 1f && strength > 0.005f;
    }

    public static float FlashGain(float yieldKt, float ageSeconds)
    {
        if (yieldKt < MinYieldKt || ageSeconds < 0f) return 0f;
        float decay = Scalar.Clamp(1.4f + BlastScale(yieldKt) * 0.002f, 1.4f, 4f);
        if (ageSeconds > decay * 5f) return 0f;
        float yieldBoost = Scalar.Clamp(0.65f + BlastScale(yieldKt) / 1400f, 0.65f, 1.4f);
        return Scalar.Clamp01((float)System.Math.Exp(-ageSeconds / decay) * yieldBoost);
    }

    public static float Radiation01(float yieldKt, float distanceMetres, float ageSeconds)
    {
        if (yieldKt < MinYieldKt || ageSeconds < 0f || distanceMetres < 0f) return 0f;
        float scale = BlastScale(yieldKt);
        float reach = Scalar.Clamp(20000f + scale * 45f, 25000f, 65000f);
        if (distanceMetres >= reach) return 0f;
        float duration = Scalar.Clamp(7f + scale * 0.007f, 7f, 14f);
        if (ageSeconds >= duration) return 0f;
        float falloff = 1f - distanceMetres / reach;
        float decay = (float)System.Math.Exp(-ageSeconds / (duration * 0.35f));
        return Scalar.Clamp01(falloff * falloff * decay * 1.4f);
    }
}
