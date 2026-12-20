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
    private readonly float ox, oz, c, s;
    private readonly Dictionary<long, float> cache = new Dictionary<long, float>(128);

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
        long key = ((long)gx << 32) ^ (uint)gz;
        if (cache.TryGetValue(key, out float cached))
        {
            if (float.IsNaN(cached)) { y = 0f; return false; }
            y = cached;
            return true;
        }

        float sx = gx * CellSizeM, sz = gz * CellSizeM;
        float wx = ox + sx * c + sz * s, wz = oz - sx * s + sz * c;
        if (GameAssets.i == null || !PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit) ||
            hit.collider == null || hit.collider.sharedMaterial != GameAssets.i.terrainMaterial || hit.collider.name == "surface" ||
            hit.normal.y < MinNormalY || hit.point.y <= Datum.LocalSeaY + 1f ||
            ForestIndex.Shared.ContainsWithin(wx, wz, TreeClearM))
        {
            cache[key] = float.NaN;
            y = 0f;
            return false;
        }

        cache[key] = hit.point.y;
        y = hit.point.y;
        return true;
    }
}
