using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Puts OPS sites where an army would: an own, quiet zone at the right depth behind the front,
/// on open flat ground clear of airfields, towns and the other sites.
/// </summary>
internal static class OpsPlacement
{
    private const float AirbaseClearM = 2500f, SiteSpacingM = 700f, MaxStepM = 2.5f, ForestWaitS = 30f;
    private const int ZonesTried = 4;
    private static readonly float[] Radii = { 1100f, 1800f, 2600f, 3500f };

    private struct Candidate
    {
        public int Index;
        public float Score, AwayX, AwayZ;
    }

    /// <summary>Picks a zone and an open spot for a new site; <paramref name="facing"/> points at the front.</summary>
    internal static bool TryPlace(
        IReadOnlyList<OpsSiteRecord> sites, byte side, WarOpsSiteKind kind, int preferredZoneId,
        out GlobalPosition pos, out Quaternion facing, out WarZoneView zone)
    {
        pos = default;
        facing = Quaternion.identity;
        zone = default;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        if (zones == null || side == 0) return false;
        // Trees have no colliders, so open ground is read from Core's forest index: wait the second or two it
        // takes to load at mission start, but not forever.
        if (!ForestIndex.SharedCurrent && Time.timeSinceLevelLoad < ForestWaitS) return false;
        // Every ground site is a three-truck camp whose tier-3 kit spans about 50 x 50 m.
        float half = kind == WarOpsSiteKind.Satellite ? 20f : 30f;

        var ranked = new List<Candidate>(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (z.Owner != side || z.CandidateOwner != 0) continue;
            float depth = float.MaxValue, ex = z.X, ez = z.Z - 1f;
            for (int j = 0; j < zones.Count; j++)
            {
                WarZoneView e = zones[j];
                if (e.Owner == 0 || e.Owner == side) continue;
                float dx = z.X - e.X, dz = z.Z - e.Z, d = MathF.Sqrt(dx * dx + dz * dz);
                if (d < depth) { depth = d; ex = e.X; ez = e.Z; }
            }
            float score = Misfit(kind, depth);
            if (z.Kind == WarZoneKind.Airbase) score += 20000f;
            if (z.Id == preferredZoneId) score -= 3000f;
            ranked.Add(new Candidate { Index = i, Score = score, AwayX = z.X - ex, AwayZ = z.Z - ez });
        }
        if (ranked.Count == 0) return false;
        ranked.Sort((a, b) => a.Score.CompareTo(b.Score));

        for (int r = 0; r < ranked.Count && r < ZonesTried; r++)
        {
            Candidate c = ranked[r];
            if (!TryFindSpot(sites, zones, zones[c.Index], c.AwayX, c.AwayZ, half, out pos)) continue;
            zone = zones[c.Index];
            facing = Facing(c);
            return true;
        }

        // shortcut: falls back to the old ring search around the best zone when no open ground qualifies; upgrade if playtests still show sites in towns.
        zone = zones[ranked[0].Index];
        facing = Facing(ranked[0]);
        return OpsService.TryFindSpawnSpot(zone.X, zone.Z, out pos, 900f, 600f);
    }

    /// <summary>Metres outside the asset's depth band behind the front; deep assets want the deepest zone.</summary>
    internal static float Misfit(WarOpsSiteKind kind, float depthM)
    {
        if (depthM == float.MaxValue) return 0f;
        float min, max;
        switch (kind)
        {
            case WarOpsSiteKind.Artillery: min = 6000f; max = 14000f; break;
            case WarOpsSiteKind.SofCamp: min = 8000f; max = 16000f; break;
            case WarOpsSiteKind.EwTruck: min = 10000f; max = 18000f; break;
            // Deep, but inside its 80 km reach of the front.
            case WarOpsSiteKind.DataCenter: min = 20000f; max = 45000f; break;
            default: return -depthM;
        }
        return depthM < min ? min - depthM : depthM > max ? depthM - max : 0f;
    }

    private static Quaternion Facing(in Candidate c)
    {
        var toFront = new Vector3(-c.AwayX, 0f, -c.AwayZ);
        return toFront.sqrMagnitude > 1f ? Quaternion.LookRotation(toFront.normalized, Vector3.up) : Quaternion.identity;
    }

    private static bool TryFindSpot(
        IReadOnlyList<OpsSiteRecord> sites, IReadOnlyList<WarZoneView> zones, in WarZoneView z,
        float awayX, float awayZ, float half, out GlobalPosition pos)
    {
        pos = default;
        float baseAngle = MathF.Atan2(awayX, awayZ);
        for (int r = 0; r < Radii.Length; r++)
        {
            for (int k = 0; k < 12; k++)
            {
                // 0, -30, +30, -60, +60 ... degrees: spots facing away from the front come first.
                float a = baseAngle + ((k + 1) / 2) * (MathF.PI / 6f) * ((k & 1) == 0 ? 1f : -1f);
                float x = z.X + MathF.Sin(a) * Radii[r], zz = z.Z + MathF.Cos(a) * Radii[r];
                if (!Clear(zones, sites, x, zz)) continue;
                if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, zz), out RaycastHit probe)) continue;
                if (!OpenGround(probe.point, half, out Vector3 ground)) continue;
                pos = ground.ToGlobalPosition();
                return true;
            }
        }
        return false;
    }

    private static bool Clear(IReadOnlyList<WarZoneView> zones, IReadOnlyList<OpsSiteRecord> sites, float x, float z)
    {
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Kind == WarZoneKind.Airbase && Within(zones[i].X, zones[i].Z, x, z, AirbaseClearM)) return false;
        if (sites == null) return true;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s != null && s.Alive && s.Kind != WarOpsSiteKind.Satellite && Within(s.X, s.Z, x, z, SiteSpacingM)) return false;
        }
        return true;
    }

    /// <summary>Bare, dry, level terrain (no roads, roofs, water or trees) with nothing standing on the footprint.</summary>
    internal static bool OpenGround(Vector3 desired, float half, out Vector3 ground)
    {
        if (!GroundPlacement.DryGround(desired, out ground)) return false;
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = ground + new Vector3((i & 1) == 0 ? -half : half, 0f, (i & 2) == 0 ? -half : half);
            if (!GroundPlacement.DryGround(corner, out Vector3 hit) || MathF.Abs(hit.y - ground.y) > MaxStepM) return false;
        }
        if (GroundPlacement.ObstructsAirfield(ground, half)) return false;
        GlobalPosition at = ground.ToGlobalPosition();
        if (ForestIndex.Shared.ContainsWithin(at.x, at.z, half * 1.5f)) return false;
        return !Physics.CheckBox(ground + Vector3.up * (MaxStepM + 5f), new Vector3(half, 3.5f, half), Quaternion.identity,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    private static bool Within(float ax, float az, float bx, float bz, float r)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz <= r * r;
    }
}
