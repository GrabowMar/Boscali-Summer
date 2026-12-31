using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>How far each form of the forest reaches: the game's clump meshes, then baked pictures of them that still cast
/// shadows, then pictures alone out to the far edge.</summary>
internal readonly struct TreeLodBands
{
    /// <summary>A clump is drawn as its mesh while it stands taller than this on screen; smaller, its picture looks the same.</summary>
    internal const float MeshPixels = 45f;
    private const float FarFactor = 3f, FarCap = 20000f;
    /// <summary>Past <see cref="Full"/> the far forest keeps a shrinking share of its clumps, down to this, each drawn
    /// larger: the ground stays covered with far fewer cards.</summary>
    internal const float Kept = .35f;

    internal readonly float Near, Jitter, Shadow, Full, ThinFrom, Far, FarKept;

    private TreeLodBands(float near, float shadow, float far, float farKept)
    {
        Near = near;
        Jitter = near * .15f;
        Shadow = shadow;
        Full = shadow * 1.25f;
        ThinFrom = far * .65f;
        Far = far;
        FarKept = farKept;
    }

    internal static TreeLodBands For(float pixelHeight, float verticalFov, float clumpHeight, float viewRadius,
        float rangeMultiplier, float shadowDistance) =>
        For(pixelHeight, verticalFov, clumpHeight, viewRadius, rangeMultiplier, shadowDistance, MeshPixels, FarFactor, Kept);

    internal static TreeLodBands For(float pixelHeight, float verticalFov, float clumpHeight, float viewRadius,
        float rangeMultiplier, float shadowDistance, float meshPixels, float farFactor, float farKept)
    {
        float vanilla = viewRadius * rangeMultiplier;
        float pixels = Math.Max(meshPixels, 16f);
        float factor = Math.Max(farFactor, 1f);
        float kept = farKept < 0.1f ? 0.1f : farKept > 1f ? 1f : farKept;
        float near = clumpHeight * pixelHeight / (2f * (float)Math.Tan(verticalFov * Math.PI / 360.0) * pixels);
        near = Math.Min(Math.Min(Math.Max(near, 300f), 2500f), vanilla);
        float far = Math.Max(Math.Min(vanilla * factor, FarCap), vanilla);
        // The game pushes its shadows out to 12 km and more as the outside view zooms out; the buffer for the cards that
        // cast them holds what stands within the game's own tree radius.
        return new TreeLodBands(near, Math.Min(Math.Max(shadowDistance, near), vanilla), far, kept);
    }
}

/// <summary>Frame-level GPU parameters uploaded once per frame for swaying near meshes, mid cards, and custom map trees.</summary>
internal readonly struct TreeWindParams
{
    internal readonly float DirX, DirZ, SwayAmpM, PhaseTime;
    internal readonly float GustAmp01, FlutterAmp01, ShadowSway, BacklitSss01;

    internal TreeWindParams(float dirX, float dirZ, float swayAmpM, float phaseTime,
        float gustAmp01, float flutterAmp01, float shadowSway, float backlitSss01)
    {
        DirX = dirX;
        DirZ = dirZ;
        SwayAmpM = swayAmpM;
        PhaseTime = phaseTime;
        GustAmp01 = gustAmp01;
        FlutterAmp01 = flutterAmp01;
        ShadowSway = shadowSway;
        BacklitSss01 = backlitSss01;
    }
}

/// <summary>Pure math for GPU tree wind sway, traveling gust phase integration, and aircraft downwash bend radii.</summary>
internal static class TreeWindMath
{
    private const float PhaseWrap = 6283.1853f; // 1000 * 2*PI

    internal static TreeWindParams Evaluate(float windX, float windZ, float gustMps, float turbulence01,
        byte treeSwayTier, float prevPhase, float dt)
    {
        if (treeSwayTier == 0)
            return new TreeWindParams(1f, 0f, 0f, prevPhase, 0f, 0f, 0f, 0f);

        float wx = float.IsFinite(windX) ? windX : 0f;
        float wz = float.IsFinite(windZ) ? windZ : 0f;
        float speed = (float)Math.Sqrt((double)wx * wx + (double)wz * wz);
        float dirX = speed > 0.25f ? wx / speed : 0.8660254f;
        float dirZ = speed > 0.25f ? wz / speed : 0.5f;

        float gust = float.IsFinite(gustMps) && gustMps > 0f ? gustMps : 0f;
        float turb = float.IsFinite(turbulence01) ? Math.Max(0f, Math.Min(1f, turbulence01)) : 0f;
        float step = float.IsFinite(dt) && dt > 0f ? Math.Min(dt, 0.25f) : 0f;

        // Smoothly integrated phase never stutters when wind speed shifts.
        float rate = Math.Max(0.75f, Math.Min(2.8f, 0.78f + speed * 0.085f + gust * 0.03f));
        float phase = (float.IsFinite(prevPhase) ? prevPhase : 0f) + step * rate;
        if (phase >= PhaseWrap || phase < 0f) phase %= PhaseWrap;
        if (phase < 0f) phase += PhaseWrap;

        // Gentle baseline breeze sway even in calm weather, building smoothly in gales.
        float effectiveWind = speed + gust * 0.45f + turb * 3.5f;
        float swayAmp = Math.Max(0.22f, Math.Min(1.55f, 0.22f + effectiveWind * 0.048f));
        if (treeSwayTier == 1) swayAmp *= 0.80f;

        float gustAmp = treeSwayTier == 1 ? 0.35f : treeSwayTier == 2 ? 0.75f : treeSwayTier == 3 ? 0.92f : 1.0f;
        float flutter = treeSwayTier <= 1 ? 0f : treeSwayTier == 2 ? 0.45f : treeSwayTier == 3 ? 0.80f : 1.0f;
        float shadowSway = treeSwayTier >= 3 ? 1f : 0f;
        float backlit = treeSwayTier <= 1 ? 0f : treeSwayTier == 2 ? 0.65f : treeSwayTier == 3 ? 0.85f : 1.0f;

        return new TreeWindParams(dirX, dirZ, swayAmp, phase, gustAmp, flutter, shadowSway, backlit);
    }

    internal static bool AircraftGust(float heightAboveGroundM, float speedMps, float craftRadiusM,
        out float radiusM, out float bendM, out float turbulence01)
    {
        radiusM = bendM = turbulence01 = 0f;
        if (!float.IsFinite(heightAboveGroundM) || !float.IsFinite(speedMps) || !float.IsFinite(craftRadiusM))
            return false;
        if (heightAboveGroundM < -1f || heightAboveGroundM >= 68f) return false;

        float hFalloff = 1f - Math.Max(0f, Math.Min(1f, (heightAboveGroundM - 6f) / 62f));
        hFalloff *= hFalloff;
        if (hFalloff <= 0.02f) return false;

        float r = Math.Max(craftRadiusM, 5f);
        float slowFactor = 1f - Math.Max(0f, Math.Min(1f, (speedMps - 18f) / 38f));
        float fastFactor = Math.Max(0f, Math.Min(1f, (speedMps - 30f) / 140f));
        float drive = Math.Max(slowFactor, fastFactor * 0.88f);
        if (drive <= 0.05f) return false;

        radiusM = Math.Max(26f, Math.Min(78f, r * (3.1f + 0.8f * slowFactor)));
        bendM = (1.15f + 1.55f * drive) * hFalloff;
        turbulence01 = (0.30f + 0.35f * slowFactor) * hFalloff;
        return bendM > 0.05f;
    }
}

/// <summary>The directions the impostor atlas is baked from: a square grid over the upper half sphere (hemi-octahedron).
/// TreeImpostor.shader holds the same maps.</summary>
internal static class TreeImpostorViews
{
    internal const int Grid = 8;
    internal const int FullCell = 128;
    internal const int ReducedCell = 64;
    // Seen from above, the game's crossed planes all but vanish; a view no higher than 40° (this tangent) shows crowns.
    internal const float MaxRise = .839f;

    /// <summary>Atlas cell edge in texels: 128 (1024x1024) on Default, 64 (512x512, -8 MB/renderer) on reduced/FAST RT budgets.</summary>
    internal static int AtlasCellSize(float renderTargetScale) =>
        CloudCacheBudget.StartLevel(renderTargetScale) > 0 ? ReducedCell : FullCell;

    /// <summary>The unit direction towards the viewer for frame (column, row).</summary>
    internal static (float x, float y, float z) Direction(int column, int row)
    {
        float u = column / (Grid - 1f) * 2f - 1f, v = row / (Grid - 1f) * 2f - 1f;
        float x = (u + v) * .5f, z = (u - v) * .5f;
        float y = Math.Min(Math.Max(0f, 1f - Math.Abs(x) - Math.Abs(z)), MaxRise * (float)Math.Sqrt(x * x + z * z));
        float length = (float)Math.Sqrt(x * x + y * y + z * z);
        return (x / length, y / length, z / length);
    }

    /// <summary>Screen right and up of a view from <paramref name="d"/> towards the middle, north up when straight above.</summary>
    internal static ((float x, float y, float z) right, (float x, float y, float z) up) Basis((float x, float y, float z) d)
    {
        // right = cross(d, up) for a camera at d looking back along -d.
        (float x, float y, float z) right = (-d.z, 0f, d.x);
        float length = (float)Math.Sqrt(right.x * right.x + right.z * right.z);
        right = length < 1e-3f ? (1f, 0f, 0f) : (right.x / length, 0f, right.z / length);
        // up = cross(right, d)
        return (right, (right.y * d.z - right.z * d.y, right.z * d.x - right.x * d.z, right.x * d.y - right.y * d.x));
    }
}
