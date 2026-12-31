using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Memoized terrain ground oracle for a FOB in base space (x right, z towards the front) about a world origin and
/// heading: bare, dry, near-level terrain with no road, building or tree on it. Only static colliders are sampled,
/// so moving vehicles never alter layouts. Samples are quantized to a 2 m grid so siting searches &amp; plans skip
/// redundant raycasts.
/// </summary>
internal sealed class OpsTerrain : IOpsGround
{
    private const float MinNormalY = 0.94f, TreeClearM = 8f, CellSizeM = 2f;

    private readonly struct Sample
    {
        public readonly float GlobalY;
        public readonly bool HasSurface;
        public readonly bool Buildable;

        public Sample(float globalY, bool hasSurface, bool buildable)
        {
            GlobalY = globalY;
            HasSurface = hasSurface;
            Buildable = buildable;
        }
    }

    private readonly float ox, oz, c, s;
    private readonly Dictionary<long, Sample> cache = new Dictionary<long, Sample>(256);

    public OpsTerrain(float originX, float originZ, float headingDeg)
    {
        ox = originX;
        oz = originZ;
        float r = headingDeg * Mathf.Deg2Rad;
        c = MathF.Cos(r);
        s = MathF.Sin(r);
    }

    public bool TryHeight(float x, float z, out float y)
    {
        int gx = (int)MathF.Round(x / CellSizeM);
        int gz = (int)MathF.Round(z / CellSizeM);
        Sample sample = SampleCell(gx, gz);
        if (!sample.Buildable)
        {
            y = 0f;
            return false;
        }

        y = sample.GlobalY;
        return true;
    }

    /// <summary>
    /// Bilinearly interpolated global terrain elevation from the memoized 2 m cell grid. Accepts any valid terrain hit
    /// (including sloped edges or tree-margin points) so props sit flush on gentle slopes without 2 m stair-stepping
    /// or redundant raycasts.
    /// </summary>
    internal bool TrySurfaceHeight(float x, float z, out float y)
    {
        float fx = x / CellSizeM;
        float fz = z / CellSizeM;
        int gx0 = (int)MathF.Floor(fx);
        int gz0 = (int)MathF.Floor(fz);
        float tx = fx - gx0;
        float tz = fz - gz0;

        Sample s00 = SampleCell(gx0, gz0);
        Sample s10 = SampleCell(gx0 + 1, gz0);
        Sample s01 = SampleCell(gx0, gz0 + 1);
        Sample s11 = SampleCell(gx0 + 1, gz0 + 1);

        float w00 = (1f - tx) * (1f - tz);
        float w10 = tx * (1f - tz);
        float w01 = (1f - tx) * tz;
        float w11 = tx * tz;

        float ySum = 0f;
        float wSum = 0f;
        if (s00.HasSurface) { ySum += s00.GlobalY * w00; wSum += w00; }
        if (s10.HasSurface) { ySum += s10.GlobalY * w10; wSum += w10; }
        if (s01.HasSurface) { ySum += s01.GlobalY * w01; wSum += w01; }
        if (s11.HasSurface) { ySum += s11.GlobalY * w11; wSum += w11; }

        if (wSum > 1e-4f)
        {
            y = ySum / wSum;
            return true;
        }

        // Handle exact grid-node case where the corner with weight 1 missed terrain but a neighbor hit.
        float fallbackSum = 0f;
        int fallbackCount = 0;
        if (s00.HasSurface) { fallbackSum += s00.GlobalY; fallbackCount++; }
        if (s10.HasSurface) { fallbackSum += s10.GlobalY; fallbackCount++; }
        if (s01.HasSurface) { fallbackSum += s01.GlobalY; fallbackCount++; }
        if (s11.HasSurface) { fallbackSum += s11.GlobalY; fallbackCount++; }
        if (fallbackCount > 0)
        {
            y = fallbackSum / fallbackCount;
            return true;
        }

        y = 0f;
        return false;
    }

    /// <summary>
    /// Exact unquantized global terrain elevation at base-space <paramref name="x"/>, <paramref name="z"/> for
    /// one-time draped ground-grid vertex placement. Rejects ocean/non-terrain colliders so vertices never spike onto
    /// building roofs or water planes.
    /// </summary>
    internal bool TryExactSurfaceHeight(float x, float z, out float y)
    {
        float wx = ox + x * c + z * s;
        float wz = oz - x * s + z * c;
        if (GameAssets.i == null ||
            !PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit) ||
            !IsTerrain(hit.collider))
        {
            y = 0f;
            return false;
        }

        y = hit.point.ToGlobalPosition().y;
        return true;
    }

    private static Collider lastHit;
    private static bool lastHitIsTerrain;

    internal static void ClearCache()
    {
        lastHit = null;
        lastHitIsTerrain = false;
    }

    // Reading a collider's name builds a new string every time, and neighbouring rays nearly always hit the same tile.
    private static bool IsTerrain(Collider collider)
    {
        if (!ReferenceEquals(collider, lastHit))
        {
            lastHit = collider;
            lastHitIsTerrain = collider != null && collider.sharedMaterial == GameAssets.i.terrainMaterial && collider.name != "surface";
        }
        return lastHitIsTerrain;
    }

    private Sample SampleCell(int gx, int gz)
    {
        long key = ((long)gx << 32) ^ (uint)gz;
        if (cache.TryGetValue(key, out Sample cached)) return cached;

        float sx = gx * CellSizeM, sz = gz * CellSizeM;
        float wx = ox + sx * c + sz * s, wz = oz - sx * s + sz * c;
        if (GameAssets.i == null ||
            !PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit) ||
            !IsTerrain(hit.collider))
        {
            var miss = new Sample(0f, false, false);
            cache[key] = miss;
            return miss;
        }

        float globalY = hit.point.ToGlobalPosition().y;
        bool buildable = hit.normal.y >= MinNormalY &&
                         hit.point.y > Datum.LocalSeaY + 1f &&
                         !ForestIndex.Shared.ContainsWithin(wx, wz, TreeClearM);
        var sample = new Sample(globalY, hasSurface: true, buildable: buildable);
        cache[key] = sample;
        return sample;
    }
}
