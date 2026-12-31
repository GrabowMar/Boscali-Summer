using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal enum LightningKind : byte
{
    CloudToGround = 0,
    CloudToCloud = 1,
    SheetFlash = 2,
}

/// <summary>
/// Instantaneous physical pulse state of a lightning strike: stepped leader progress, return-stroke brilliance,
/// atmospheric halo glow, ionized afterglow shift, cloud sheet brightness, and transient world flash strength.
/// </summary>
internal readonly struct LightningPulse
{
    public readonly float CoreGain;
    public readonly float HaloGain;
    public readonly float Reveal01;
    public readonly float SheetGain;
    public readonly float WorldFlashGain;
    public readonly float WidthScale;
    public readonly float Afterglow01;

    public LightningPulse(float coreGain, float haloGain, float reveal01, float sheetGain,
        float worldFlashGain, float widthScale, float afterglow01)
    {
        CoreGain = coreGain;
        HaloGain = haloGain;
        Reveal01 = reveal01;
        SheetGain = sheetGain;
        WorldFlashGain = worldFlashGain;
        WidthScale = widthScale;
        Afterglow01 = afterglow01;
    }
}

/// <summary>
/// One pre-computed straight segment of a forked lightning bolt in metres relative to the strike origin (X, 0, Z),
/// cached once at strike birth so rendering never re-runs fractal midpoint displacement per frame.
/// </summary>
internal struct LightningSegment
{
    public float Ax, Ay, Az;
    public float Bx, By, Bz;
    public float WidthScale;
    public float BrightScale;
    public float RevealStart;
    public float RevealEnd;
    public byte Depth; // 0 = primary trunk, 1 = primary fork, 2 = secondary sub-fork
}

/// <summary>
/// Pure game-free lightning physics and deterministic fractal bolt generator:
/// stepped leader extension, multi-pulse dart-leader restrikes, ionized violet afterglow,
/// tilted CG bolts, horizontal/diagonal CC anvil crawlers, transient directional world flash,
/// and cloud-layer / horizon sheet lightning light synthesis.
/// </summary>
internal static class LightningBoltMath
{
    public const float BoltLifetimeSeconds = 0.85f;
    public const float SheetLifetimeSeconds = 0.65f;
    public const float MaxWorldFlashRangeM = 26000f;
    public const float MaxHorizonSheetRangeM = 115000f;
    public const int MaxSegmentsPerBolt = 112;

    /// <summary>
    /// Classifies a deterministic <see cref="LightningEvent"/> into Cloud-to-Ground, Cloud-to-Cloud crawler,
    /// or pure in-cloud SheetFlash based on geometry and visual tier.
    /// </summary>
    public static LightningKind Classify(in LightningEvent strike, byte lightningTier)
    {
        if (strike.BottomY < strike.Base) return LightningKind.CloudToGround;
        if (lightningTier >= 2 && WeatherMath.Hash01(strike.Seed, 71, 5) < 0.58f)
            return LightningKind.CloudToCloud;
        return LightningKind.SheetFlash;
    }

    /// <summary>Maximum active lifetime of a strike of the given kind.</summary>
    public static float LifetimeOf(LightningKind kind) =>
        kind == LightningKind.SheetFlash ? SheetLifetimeSeconds : BoltLifetimeSeconds;

    /// <summary>
    /// Multi-phase physical lightning envelope:
    /// 1) Stepped leader races downward/across (0..0.042 s, Reveal01: 0.12 -> 1.0)
    /// 2) Blinding primary return stroke peak (0.042..0.11 s)
    /// 3) Seed-varied 1..3 crisp dart-leader restrikes with micro-flicker (0.12..0.52 s)
    /// 4) Ionized electric-violet cooling afterglow (0.45..0.85 s)
    /// </summary>
    public static LightningPulse EvaluatePulse(float age, uint seed, LightningKind kind)
    {
        float life = LifetimeOf(kind);
        if (!Scalar.IsFinite(age) || age < 0f || age > life) return default;

        if (kind == LightningKind.SheetFlash)
        {
            // Broad diffuse in-cloud discharge: rapid swell + 1-2 rippling internal flashes
            float rise = Scalar.SmoothStep(0f, 0.035f, age);
            float main = rise * (float)Math.Exp(-age / 0.13);
            float t2 = 0.13f + 0.09f * WeatherMath.Hash01(seed, 81, 3);
            float p2 = age >= t2 ? 0.72f * (float)Math.Exp(-(age - t2) / 0.12) : 0f;
            float t3 = t2 + 0.12f + 0.08f * WeatherMath.Hash01(seed, 82, 3);
            float p3 = age >= t3 ? 0.42f * (float)Math.Exp(-(age - t3) / 0.10) : 0f;
            float sheet = Scalar.Clamp01(main + p2 + p3);
            return new LightningPulse(0f, sheet * 0.65f, 1f, sheet, sheet * 0.45f, 1f, 0.4f);
        }

        const float leaderDur = 0.042f;
        if (age < leaderDur)
        {
            float u = age / leaderDur;
            // Accelerating stepped leader: stutters slightly as it forks down/across
            float stepMod = 0.85f + 0.15f * (float)Math.Sin(u * 38.0 + (seed & 15u));
            float reveal = 0.12f + 0.88f * u * u;
            float core = (0.28f + 0.32f * u) * stepMod;
            float halo = core * 0.55f;
            float sheet = 0.22f + 0.25f * u;
            return new LightningPulse(core, halo, reveal, sheet, 0.08f * u, 0.62f + 0.25f * u, 0f);
        }

        float dt = age - leaderDur;
        // Primary return stroke: razor-sharp blinding surge
        float stroke = (float)Math.Exp(-dt / 0.055);
        // High-frequency ionized arc crackle (60-90 Hz shimmer)
        float flicker = 0.90f + 0.10f * (float)Math.Sin(dt * 115.0 + (seed & 31u));

        // 1 to 3 deterministic dart-leader restrikes
        int restrikeCount = 1 + (int)(WeatherMath.Hash01(seed, 83, 5) * 2.99f);
        float tPulse = 0.085f + 0.055f * WeatherMath.Hash01(seed, 84, 5);
        float peakAmp = 0.82f;
        for (int r = 0; r < restrikeCount; r++)
        {
            if (dt >= tPulse)
            {
                float pr = dt - tPulse;
                float sharpRise = Scalar.SmoothStep(0f, 0.008f, pr);
                stroke += peakAmp * sharpRise * (float)Math.Exp(-pr / (0.048 + 0.012 * r));
            }
            tPulse += 0.095f + 0.075f * WeatherMath.Hash01(seed, 85 + r, 5);
            peakAmp *= 0.72f;
        }

        // Cooling ionized channel tail
        float tail = 0.22f * (float)Math.Exp(-dt / 0.24) * (1f - Scalar.SmoothStep(life - 0.18f, life, age));
        float coreGain = Scalar.Clamp01(stroke * flicker + tail);
        float haloGain = Scalar.Clamp01(stroke * 0.92f + tail * 1.15f);
        float sheetGain = Scalar.Clamp01(stroke * 0.95f + 0.35f * (float)Math.Exp(-dt / 0.18));
        float worldFlash = Scalar.Clamp01(stroke * (kind == LightningKind.CloudToGround ? 1.0f : 0.65f));
        float widthScale = 0.78f + 0.58f * Scalar.Clamp01(stroke);
        float afterglow = Scalar.Clamp01(Scalar.SmoothStep(0.06f, 0.42f, dt) * (1f - 0.55f * Scalar.Clamp01(stroke)));

        return new LightningPulse(coreGain, haloGain, 1f, sheetGain, worldFlash, widthScale, afterglow);
    }

    /// <summary>
    /// Builds deterministic fractal bolt segments (trunk + primary forks + optional secondary sub-branches) into
    /// <paramref name="dest"/> once at strike birth. Coordinates are local offsets from global (strike.X, 0, strike.Z)
    /// with true global Y so floating-origin shifts only translate the origin.
    /// Returns the number of segments written and outputs the bolt's top exit and bottom impact offsets.
    /// </summary>
    public static int BuildBoltGeometry(
        in LightningEvent strike,
        LightningKind kind,
        byte lightningTier,
        LightningSegment[] dest,
        out float topOx, out float topY, out float topOz,
        out float botOx, out float botY, out float botOz)
    {
        topOx = topOz = botOx = botOz = 0f;
        topY = strike.Base;
        botY = strike.BottomY;
        if (dest == null || dest.Length == 0 || kind == LightningKind.SheetFlash || lightningTier == 0)
            return 0;

        int trunkPts = lightningTier <= 1 ? 17 : 33;
        int primaryForkCount = lightningTier <= 1 ? 0
            : lightningTier == 2 ? 2
            : 2 + Math.Min(2, (int)(WeatherMath.Hash01(strike.Seed, 29, 3) * 3f));
        int maxSubForks = lightningTier <= 2 ? 0 : lightningTier == 3 ? 2 : 4;
        int branchPts = 9;
        int subPts = 5;

        // Allocate stack/local tiny work arrays only at strike birth (happens at most ~1-2 times/sec during storms).
        // Even better: caller passes pre-sized dest; we write trunk sequentially into dest[0..trunkSegs-1]
        // and displace in-place with zero heap allocations!
        int written = 0;

        if (kind == LightningKind.CloudToGround)
        {
            float height = Math.Max(150f, strike.Base - strike.BottomY);
            // Natural slanted channel (never a stiff vertical pole!)
            float slantAngle = WeatherMath.HashRange(strike.Seed, 11, 7, 0, 0f, 6.283185f);
            float slantDist = height * WeatherMath.HashRange(strike.Seed, 12, 7, 0, 0.08f, 0.26f);
            topOx = 0f;
            topY = strike.Base + Math.Min(260f, height * 0.12f);
            topOz = 0f;
            botOx = (float)Math.Cos(slantAngle) * slantDist;
            botY = strike.BottomY;
            botOz = (float)Math.Sin(slantAngle) * slantDist;

            int trunkSegs = trunkPts - 1;
            if (trunkSegs > dest.Length) trunkSegs = dest.Length;
            float disp = Math.Min(300f, height * 0.11f);
            written = AppendFractalChain(dest, 0, trunkSegs,
                topOx, topY, topOz, botOx, botY, botOz,
                strike.Seed, disp, 0.18f, 1.0f, 0.72f, 1.0f, 0f, 1f, 0);

            int subLeft = maxSubForks;
            for (int b = 0; b < primaryForkCount; b++)
            {
                if (written + (branchPts - 1) > dest.Length) break;
                int fromSeg = Math.Min(trunkSegs - 2, 3 + (int)(WeatherMath.Hash01(strike.Seed, 30 + b, 3) * (trunkSegs * 0.62f)));
                LightningSegment host = dest[fromSeg];
                float sx = host.Bx, sy = host.By, sz = host.Bz;
                float remaining = Math.Max(80f, sy - botY);
                float drop = Math.Min(remaining * 0.92f, height * WeatherMath.HashRange(strike.Seed, 31 + b, 3, 0, 0.18f, 0.44f));
                float heading = WeatherMath.HashRange(strike.Seed, 32 + b, 3, 0, 0f, 6.283185f);
                float reach = drop * WeatherMath.HashRange(strike.Seed, 33 + b, 3, 0, 0.45f, 1.25f);
                float ex = sx + (float)Math.Cos(heading) * reach;
                float ey = sy - drop;
                float ez = sz + (float)Math.Sin(heading) * reach;

                float startW = WeatherMath.HashRange(strike.Seed, 35 + b, 3, 0, 0.36f, 0.56f);
                float rev0 = host.RevealEnd;
                float rev1 = Math.Min(1f, rev0 + 0.25f);
                uint bSeed = strike.Seed ^ unchecked((uint)(b + 1) * 2246822519u);
                int branchStart = written;
                int added = AppendFractalChain(dest, written, branchPts - 1,
                    sx, sy, sz, ex, ey, ez,
                    bSeed, drop * 0.15f, 0.20f, startW, 0.08f, 0.78f, rev0, rev1, 1);
                written += added;

                // Secondary sub-fork branching off mid-way along the primary fork (High/Ultra/Cinematic)
                if (subLeft > 0 && added >= 4 && written + (subPts - 1) <= dest.Length)
                {
                    subLeft--;
                    int subHostIdx = branchStart + 2 + (int)(WeatherMath.Hash01(bSeed, 41, 9) * (added - 3));
                    LightningSegment subHost = dest[subHostIdx];
                    float subDrop = drop * WeatherMath.HashRange(bSeed, 42, 9, 0, 0.25f, 0.48f);
                    float subHeading = heading + WeatherMath.HashRange(bSeed, 43, 9, 0, -1.1f, 1.1f);
                    float subReach = subDrop * WeatherMath.HashRange(bSeed, 44, 9, 0, 0.5f, 1.15f);
                    uint sSeed = bSeed ^ 0x9E3779B9u;
                    written += AppendFractalChain(dest, written, subPts - 1,
                        subHost.Bx, subHost.By, subHost.Bz,
                        subHost.Bx + (float)Math.Cos(subHeading) * subReach,
                        Math.Max(botY, subHost.By - subDrop),
                        subHost.Bz + (float)Math.Sin(subHeading) * subReach,
                        sSeed, subDrop * 0.16f, 0.22f, startW * 0.42f, 0.05f, 0.52f,
                        subHost.RevealEnd, Math.Min(1f, subHost.RevealEnd + 0.18f), 2);
                }
            }
            return written;
        }

        // Cloud-to-Cloud / Anvil Crawler: dramatic horizontal-diagonal jagged spider arc across cloud deck
        float span = WeatherMath.HashRange(strike.Seed, 61, 7, 0, 1500f, 3800f);
        float dirAngle = WeatherMath.HashRange(strike.Seed, 62, 7, 0, 0f, 6.283185f);
        float dx = (float)Math.Cos(dirAngle), dz = (float)Math.Sin(dirAngle);
        float baseAlt = strike.Base + Math.Max(140f, (strike.Top - strike.Base) * WeatherMath.HashRange(strike.Seed, 63, 7, 0, 0.08f, 0.42f));
        float endAlt = baseAlt + WeatherMath.HashRange(strike.Seed, 64, 7, 0, -450f, 650f);

        topOx = -dx * span * 0.45f;
        topY = baseAlt;
        topOz = -dz * span * 0.45f;
        botOx = dx * span * 0.55f;
        botY = Math.Max(strike.Base + 60f, endAlt);
        botOz = dz * span * 0.55f;

        int ccSegs = Math.Min(dest.Length, lightningTier <= 2 ? 16 : 24);
        written = AppendFractalChain(dest, 0, ccSegs,
            topOx, topY, topOz, botOx, botY, botOz,
            strike.Seed ^ 0x517CC1B7u, span * 0.11f, 0.45f, 0.85f, 0.42f, 0.90f, 0f, 1f, 0);

        int crawlerForks = Math.Min(primaryForkCount, 3);
        for (int b = 0; b < crawlerForks; b++)
        {
            if (written + (branchPts - 1) > dest.Length) break;
            int fromSeg = Math.Min(ccSegs - 2, 2 + (int)(WeatherMath.Hash01(strike.Seed, 65 + b, 7) * (ccSegs * 0.7f)));
            LightningSegment host = dest[fromSeg];
            float forkAngle = dirAngle + WeatherMath.HashRange(strike.Seed, 66 + b, 7, 0, -1.25f, 1.25f);
            float forkLen = span * WeatherMath.HashRange(strike.Seed, 67 + b, 7, 0, 0.22f, 0.48f);
            float forkDy = WeatherMath.HashRange(strike.Seed, 68 + b, 7, 0, -320f, 260f);
            uint bSeed = strike.Seed ^ unchecked((uint)(b + 7) * 2654435761u);
            written += AppendFractalChain(dest, written, branchPts - 1,
                host.Bx, host.By, host.Bz,
                host.Bx + (float)Math.Cos(forkAngle) * forkLen,
                Math.Max(strike.Base + 40f, host.By + forkDy),
                host.Bz + (float)Math.Sin(forkAngle) * forkLen,
                bSeed, forkLen * 0.14f, 0.40f, 0.42f, 0.06f, 0.65f,
                host.RevealEnd, Math.Min(1f, host.RevealEnd + 0.22f), 1);
        }

        return written;
    }

    /// <summary>
    /// Computes transient directional world-flash intensity (0..1) illuminating terrain, ocean, and aircraft
    /// during nearby storm strikes. Stronger at dusk/night/under dark storm decks, zero beyond 26 km.
    /// </summary>
    public static float WorldFlashIntensity(float distanceM, float worldFlashGain, float sunHeight, bool isCloudToGround)
    {
        if (!Scalar.IsFinite(distanceM) || !Scalar.IsFinite(worldFlashGain) || worldFlashGain <= 0.01f || distanceM >= MaxWorldFlashRangeM)
            return 0f;
        float dist = Math.Max(0f, distanceM);
        float near = 1f - dist / MaxWorldFlashRangeM;
        float falloff = near * near * (0.45f + 0.55f * near);
        float nightScale = Scalar.Lerp(0.45f, 1.15f, OvercastLook.Night(sunHeight));
        float kindScale = isCloudToGround ? 1.0f : 0.65f;
        return Scalar.Clamp01(falloff * Scalar.Clamp01(worldFlashGain) * nightScale * kindScale);
    }

    /// <summary>
    /// Synthesizes a dynamic cloud/horizon sheet light entry for <c>CloudDynamicLights</c> so storm decks and
    /// distant horizon clouds light up with electric blue-violet sheet lightning up to 115 km away.
    /// </summary>
    public static bool TryBuildSheetLight(
        in LightningEvent strike,
        LightningKind kind,
        float sheetGain,
        float camX, float camY, float camZ,
        float sunHeight,
        out CloudDynamicLight light)
    {
        light = default;
        if (!Scalar.IsFinite(sheetGain) || sheetGain <= 0.02f) return false;
        float dx = strike.X - camX, dz = strike.Z - camZ;
        float horizDist = (float)Math.Sqrt(dx * dx + dz * dz);
        if (horizDist > MaxHorizonSheetRangeM) return false;

        bool distantHorizon = horizDist > 26000f;
        float nightBoost = CloudDynamicLightMath.NightBoost(sunHeight);
        float gain = Scalar.Clamp01(sheetGain) * nightBoost * (kind == LightningKind.CloudToGround ? 1.15f : 0.95f);

        // Close sheet flashes illuminate the local convective cell; distant horizon flashes spread broad anvil glow
        float radius = distantHorizon
            ? Scalar.Lerp(18000f, 28000f, Scalar.Clamp01((horizDist - 26000f) / 60000f))
            : (kind == LightningKind.CloudToGround ? 12000f : 16000f);

        float y = kind == LightningKind.CloudToGround
            ? strike.Base + Math.Min(900f, (strike.Top - strike.Base) * 0.25f)
            : strike.Y;

        float r = (distantHorizon ? 0.92f : 1.38f) * gain;
        float g = (distantHorizon ? 1.14f : 1.68f) * gain;
        float b = (distantHorizon ? 1.85f : 2.45f) * gain;

        light = new CloudDynamicLight
        {
            X = strike.X,
            Y = y,
            Z = strike.Z,
            Radius = radius,
            R = r,
            G = g,
            B = b,
            FlashWeight = Scalar.Clamp01(sheetGain),
            Tightness = 0f, // broad diffuse volumetric cloud scatter
        };
        return true;
    }

    // Zero-allocation midpoint displacement directly into dest[offset .. offset + segCount - 1].
    // segCount must be a power of 2 (4, 8, 16, 32) or falls back cleanly to power-of-2 subdiv + linear.
    private static int AppendFractalChain(
        LightningSegment[] dest, int offset, int segCount,
        float x0, float y0, float z0,
        float x1, float y1, float z1,
        uint seed, float displacement, float yJitterRatio,
        float startWidth, float endWidth, float brightness,
        float revStart, float revEnd, byte depth)
    {
        if (segCount <= 0 || offset + segCount > dest.Length) return 0;

        // Seed endpoints across the segment chain: store point i in dest[offset + i].A, final point in dest[offset + segCount - 1].B.
        for (int i = 0; i < segCount; i++)
        {
            float t0 = i / (float)segCount;
            float t1 = (i + 1) / (float)segCount;
            dest[offset + i] = new LightningSegment
            {
                Ax = x0 + (x1 - x0) * t0,
                Ay = y0 + (y1 - y0) * t0,
                Az = z0 + (z1 - z0) * t0,
                Bx = x0 + (x1 - x0) * t1,
                By = y0 + (y1 - y0) * t1,
                Bz = z0 + (z1 - z0) * t1,
                WidthScale = startWidth + (endWidth - startWidth) * (0.5f * (t0 + t1)),
                BrightScale = brightness * (1f - 0.15f * t0),
                RevealStart = revStart + (revEnd - revStart) * t0,
                RevealEnd = revStart + (revEnd - revStart) * t1,
                Depth = depth,
            };
        }

        // Power-of-two recursive midpoint displacement directly on segment vertices (zero heap allocations).
        int pow2 = 1;
        while ((pow2 << 1) <= segCount) pow2 <<= 1;
        if (pow2 == segCount)
        {
            float disp = displacement;
            for (int span = segCount; span > 1; span >>= 1)
            {
                int half = span >> 1;
                for (int a = 0; a < segCount; a += span)
                {
                    int mid = a + half;
                    float paX = dest[offset + a].Ax, paY = dest[offset + a].Ay, paZ = dest[offset + a].Az;
                    float pbX, pbY, pbZ;
                    if (a + span < segCount)
                    {
                        pbX = dest[offset + a + span].Ax;
                        pbY = dest[offset + a + span].Ay;
                        pbZ = dest[offset + a + span].Az;
                    }
                    else
                    {
                        pbX = dest[offset + segCount - 1].Bx;
                        pbY = dest[offset + segCount - 1].By;
                        pbZ = dest[offset + segCount - 1].Bz;
                    }
                    float mx = 0.5f * (paX + pbX) + WeatherMath.HashRange(seed, mid, span, 19, -disp, disp);
                    float my = 0.5f * (paY + pbY) + WeatherMath.HashRange(seed, mid, span, 20, -disp * yJitterRatio, disp * yJitterRatio);
                    float mz = 0.5f * (paZ + pbZ) + WeatherMath.HashRange(seed, mid, span, 21, -disp, disp);
                    dest[offset + mid].Ax = mx;
                    dest[offset + mid].Ay = my;
                    dest[offset + mid].Az = mz;
                    dest[offset + mid - 1].Bx = mx;
                    dest[offset + mid - 1].By = my;
                    dest[offset + mid - 1].Bz = mz;
                }
                disp *= 0.54f;
            }
        }
        else
        {
            // Non-power-of-two fallback: smooth two-scale jagged perturbation along interior vertices
            for (int i = 1; i < segCount; i++)
            {
                float t = i / (float)segCount;
                float env = 4f * t * (1f - t);
                float jx = WeatherMath.HashRange(seed, i, 7, 19, -displacement, displacement) * env;
                float jy = WeatherMath.HashRange(seed, i, 7, 20, -displacement * yJitterRatio, displacement * yJitterRatio) * env;
                float jz = WeatherMath.HashRange(seed, i, 7, 21, -displacement, displacement) * env;
                dest[offset + i].Ax += jx;
                dest[offset + i].Ay += jy;
                dest[offset + i].Az += jz;
                dest[offset + i - 1].Bx = dest[offset + i].Ax;
                dest[offset + i - 1].By = dest[offset + i].Ay;
                dest[offset + i - 1].Bz = dest[offset + i].Az;
            }
        }

        return segCount;
    }
}
