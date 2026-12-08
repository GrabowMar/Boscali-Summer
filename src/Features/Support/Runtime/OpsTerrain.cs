using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// The ground a FOB is laid out on, in base space (x right, z towards the front) about a world origin and heading:
/// bare, dry, near-level terrain with no road, building or tree on it. Only static colliders are sampled, so trucks
/// and aircraft never change the layout.
/// </summary>
internal sealed class OpsTerrain : IOpsGround
{
    private const float MinNormalY = 0.94f, TreeClearM = 4f;
    private readonly float ox, oz, c, s;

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
        y = 0f;
        float wx = ox + x * c + z * s, wz = oz - x * s + z * c;
        if (GameAssets.i == null || !PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit)) return false;
        Collider col = hit.collider;
        if (col == null || col.sharedMaterial != GameAssets.i.terrainMaterial || col.name == "surface") return false;
        if (hit.normal.y < MinNormalY || hit.point.y <= Datum.LocalSeaY + 1f) return false;
        if (ForestIndex.Shared.ContainsWithin(wx, wz, TreeClearM)) return false;
        y = hit.point.y;
        return true;
    }
}
