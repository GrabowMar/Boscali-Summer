using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// Pure orbital station and Delta-V burn state for one faction's geostationary/repositionable satellite.
/// Shared by server, clients, map overlays, sky visuals, and the Live 3D Orbital Optics rig so every view agrees.
/// </summary>
internal struct OpsSatOrbitState
{
    public float StationX;
    public float StationZ;
    public float BurnFromX;
    public float BurnFromZ;
    public float BurnStart;
    public float BurnEnd;
    public float BurnCooldownUntil;
    public float DazzledUntil;

    public readonly bool IsBurning(float gameTime) => BurnEnd > BurnStart && gameTime < BurnEnd;
    public readonly bool IsDazzled(float gameTime) => DazzledUntil > gameTime;
}

/// <summary>
/// Stationary geostationary-style satellite positioning, smoothstep Delta-V reposition burns,
/// footprint coverage, deterministic Starfall offsets, and mil-spec MGRS grid formatting.
/// Pure: free of Unity/game runtime types so it is directly unit-testable.
/// </summary>
internal static class OpsOrbit
{
    public const float FootprintM = 30000f;
    public const float DazzledFootprintM = 15000f;
    public const float SlewSpeedMps = 4500f;
    public const float MinTransitS = 8f;
    public const float MaxTransitS = 24f;
    public const float NoFobTransitS = 5f;
    /// <summary>Base Operation Points (OP) cost to burn the satellite to a new station.</summary>
    public const float RepositionCost = 8f;
    public const float RepositionCooldownS = 25f;
    public const float MinHopM = 1500f;
    public const float PassiveScanIntervalS = 6f;
    public const float DazzledScanIntervalS = 12f;
    public const int PassiveRevealCap = 12;
    public const float FriendlySafeRadiusM = 1500f;
    public const float DazzleOverlapMarginM = 10000f;
    public const float TheaterEdgeMarginM = 6000f;
    public const float StarfallSpreadM = 160f;
    /// <summary>How far a rod's blast reaches, and that of each Starfall rod.</summary>
    public const float RodBlastM = 300f, StarfallBlastM = 175f;
    public const float StarfallStaggerS = 0.45f;

    /// <summary>Effective Operation Points (OP) cost for a satellite reposition burn.</summary>
    public static float EffectiveRepositionCost(float authCostFactor = 1f, float theaterCostFactor = 1f) =>
        OpsEconomy.EffectiveOpCost(RepositionCost, authCostFactor, theaterCostFactor);

    public static float ComputeTransitSeconds(float fromX, float fromZ, float toX, float toZ, bool noFob = false)
    {
        if (noFob) return NoFobTransitS;
        float dx = toX - fromX, dz = toZ - fromZ;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        return Math.Clamp(dist / SlewSpeedMps, MinTransitS, MaxTransitS);
    }

    public static void ClampToTheater(float x, float z, float spanX, float spanZ, out float cx, out float cz)
    {
        float hx = MathF.Max(0f, spanX * 0.5f - TheaterEdgeMarginM);
        float hz = MathF.Max(0f, spanZ * 0.5f - TheaterEdgeMarginM);
        cx = float.IsFinite(x) ? Math.Clamp(x, -hx, hx) : 0f;
        cz = float.IsFinite(z) ? Math.Clamp(z, -hz, hz) : 0f;
    }

    /// <summary>Evaluates the satellite's smooth ground-nadir position at <paramref name="gameTime"/>.</summary>
    public static void Evaluate(
        in OpsSatOrbitState state, float gameTime,
        out float x, out float z, out bool burning, out float progress01)
    {
        if (state.BurnEnd > state.BurnStart && gameTime < state.BurnEnd)
        {
            float t = Math.Clamp((gameTime - state.BurnStart) / (state.BurnEnd - state.BurnStart), 0f, 1f);
            float u = t * t * (3f - 2f * t);
            x = state.BurnFromX + (state.StationX - state.BurnFromX) * u;
            z = state.BurnFromZ + (state.StationZ - state.BurnFromZ) * u;
            burning = true;
            progress01 = t;
            return;
        }
        x = state.StationX;
        z = state.StationZ;
        burning = false;
        progress01 = 1f;
    }

    public static bool Covers(float satX, float satZ, float tx, float tz, float radiusM = FootprintM)
    {
        float dx = satX - tx, dz = satZ - tz;
        return dx * dx + dz * dz <= radiusM * radiusM;
    }

    public static float ActivePassiveRadius(in OpsSatOrbitState state, float gameTime) =>
        state.IsDazzled(gameTime) ? DazzledFootprintM : FootprintM;

    /// <summary>
    /// Picks the opening station when a satellite reaches orbit: contested zones centroid first,
    /// else enemy zone closest to friendly territory (the active front), else theater center.
    /// </summary>
    public static void InitialStation(
        byte side, IReadOnlyList<WarZoneView> zones, float spanX, float spanZ, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (zones != null && zones.Count > 0)
        {
            float sumX = 0f, sumZ = 0f;
            int contested = 0;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView zv = zones[i];
                if (zv.CandidateOwner != 0 && (zv.Owner == side || zv.CandidateOwner == side))
                {
                    sumX += zv.X;
                    sumZ += zv.Z;
                    contested++;
                }
            }
            if (contested > 0)
            {
                ClampToTheater(sumX / contested, sumZ / contested, spanX, spanZ, out x, out z);
                return;
            }

            float fSumX = 0f, fSumZ = 0f;
            int friendly = 0;
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Owner == side)
                {
                    fSumX += zones[i].X;
                    fSumZ += zones[i].Z;
                    friendly++;
                }
            }
            float fx = friendly > 0 ? fSumX / friendly : 0f;
            float fz = friendly > 0 ? fSumZ / friendly : 0f;
            float bestD2 = float.MaxValue;
            bool foundEnemy = false;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView zv = zones[i];
                if (zv.Owner == 0 || zv.Owner == side) continue;
                float dx = zv.X - fx, dz = zv.Z - fz;
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    x = zv.X;
                    z = zv.Z;
                    foundEnemy = true;
                }
            }
            if (foundEnemy)
            {
                ClampToTheater(x, z, spanX, spanZ, out x, out z);
                return;
            }
        }
        ClampToTheater(0f, 0f, spanX, spanZ, out x, out z);
    }

    /// <summary>Deterministic 3-rod Starfall sub-impact offsets (index 0..2) so host and all clients match.</summary>
    public static void StarfallOffset(int index, float seedTime, out float ox, out float oz)
    {
        if (index <= 0) { ox = 0f; oz = 0f; return; }
        float baseAngle = (seedTime * 1.37f) % (MathF.PI * 2f);
        float angle = baseAngle + (index == 1 ? 2.0943951f : 4.1887902f); // +120 deg, +240 deg
        ox = MathF.Cos(angle) * StarfallSpreadM;
        oz = MathF.Sin(angle) * StarfallSpreadM;
    }

    /// <summary>Deterministic NRO-style MGRS tactical grid coordinate (e.g. "38T KM 512 487").</summary>
    public static string FormatMgrs(float worldX, float worldZ)
    {
        int easting = Math.Clamp((int)MathF.Floor((worldX + 500000f) / 100f), 0, 99999);
        int northing = Math.Clamp((int)MathF.Floor((worldZ + 500000f) / 100f), 0, 99999);
        int sqE = (easting / 1000) % 24;
        int sqN = (northing / 1000) % 20;
        const string lettersE = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lettersN = "ABCDEFGHJKLMNPQRSTUV";
        char c1 = lettersE[sqE < 0 ? sqE + 24 : sqE];
        char c2 = lettersN[sqN < 0 ? sqN + 20 : sqN];
        int e3 = Math.Abs(easting) % 1000;
        int n3 = Math.Abs(northing) % 1000;
        return string.Format(CultureInfo.InvariantCulture, "38T {0}{1} {2:000} {3:000}", c1, c2, e3, n3);
    }
}
