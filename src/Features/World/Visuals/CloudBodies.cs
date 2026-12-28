using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// How deep in cloud a point is, for the few questions the CPU asks (does cloud hide a jet from a seeker). FlightCloud.shader draws the clouds; this is
// its twin with smooth outlines.
internal readonly struct CloudBodies
{
    private readonly byte[] noise;
    private readonly int size;
    private readonly TapeSampler tape;
    private readonly TapeFrame frame;
    private readonly SkyParams constantSky;
    private readonly float windX, windZ, fog, tropopause;
    private readonly WeatherField field;
    private readonly float[] shownHeroes;
    private readonly Func<float, float, WeatherPoint> weather;
    private readonly CloudClearanceSphere[] clearances;

    public CloudBodies(byte[] noise, int size, TapeSampler tape, TapeFrame frame, float prevailingHeading, float fog,
        WeatherField field, float[] shownHeroes, Func<float, float, WeatherPoint> weather)
    {
        this.noise = noise;
        this.size = size;
        this.tape = tape;
        this.frame = frame;
        this.fog = fog;
        this.field = field;
        this.shownHeroes = shownHeroes;
        this.weather = weather;
        clearances = CloudClearance.Current;
        constantSky = tape.IsConstant ? tape.At(0f) : default;
        tropopause = CloudHeights.Tropopause(field.Key.Climate);
        WeatherMath.HeadingToVector(prevailingHeading, out windX, out windZ);
    }

    public float Density(float x, float y, float z)
    {
        float keep = CloudClearance.Keep(clearances, x, y, z);
        if (keep <= 0.001f) return 0f;
        float eyeKeep = 1f, set = SetPieces(x, y, z, ref eyeKeep);
        float cloud = Math.Max(Low(x, y, z), MidLayer(x, y, z)) * eyeKeep;
        return keep * Math.Max(Math.Max(cloud, set), FogBank(x, y, z));
    }

    private float Low(float x, float y, float z)
    {
        frame.NoiseXZ(x, z, NoiseXform.Low, out float nx, out float nz);
        float broadR = Sample(nx / 24000f, nz / 24000f, 0.37f, 0), broadG = Sample(nx / 24000f, nz / 24000f, 0.37f, 1);
        float warpedX = x + (broadR - 0.5f) * 2800f, warpedZ = z + (broadG - 0.5f) * 2800f;
        WeatherPoint p = weather(warpedX, warpedZ);
        SkyParams row = RowAt(warpedX, warpedZ);
        float room = Math.Max(280f, p.LowTop - p.CloudBase), depth = HeapMath.Depth(row);
        float ceiling = p.CloudBase + Math.Max(CloudMaps.Shoot * depth, p.StormField > 0f ? room : 0f) + CloudMaps.BillowRise;
        float anvil = HeapMath.Anvil(p.AnvilField, y, tropopause);
        float up = y - p.CloudBase - (broadR - 0.5f) * row.BaseWobble;
        if (up <= 0f || y > ceiling) return anvil;

        float smooth = Scalar.Clamp01(row.DeckSmooth), sheetBlend = WeatherMath.Smoothstep(0.45f, 0.85f, smooth), inside = -1e4f;
        if (sheetBlend < 0.999f) inside = HeapMath.Heaps(weather, row, frame, windX, windZ, x, z, up, (broadG - 0.5f) * 4f) - 600f * sheetBlend;
        float tall = WeatherMath.Smoothstep(600f, 2200f, room - depth);
        if (tall > 0f && p.StormField > 0.40f)
            inside = Math.Max(inside, HeapMath.StormTower(p.StormField, up, room, WeatherMath.Smoothstep(0.75f, 0.92f, p.LowTop / tropopause)) - 800f * (1f - tall));
        float shape = WeatherMath.Smoothstep(0f, 150f, inside);
        if (sheetBlend > 0.001f && up < Math.Min(room, depth / 1.15f))
            shape = Math.Max(shape, sheetBlend * SlabMath.CoverMask(Scalar.Lerp(0.72f, 0.92f, smooth), Scalar.Clamp01(Math.Max(p.BackgroundCover, p.CellShape) * 1.2f)));
        return Math.Max(shape, anvil);
    }

    // The towers of a squall line and of a supercell are storms of the weather map.
    // shortcut: the shelf cloud and the rotating base under them are left out, upgrade when something flies low enough to hide there.
    private float SetPieces(float x, float y, float z, ref float eyeKeep)
    {
        float most = 0f;
        for (int i = 0; i < field.SuperstructureCount; i++)
        {
            Superstructure s = field.SuperstructureAt(i);
            if (i < shownHeroes.Length) s.Strength = shownHeroes[i];
            if (s.Kind == SuperstructureKind.StormEye)
            {
                eyeKeep = CloudShape.EyeCloudKeep(x, y, z, s.X, s.Z, s.Size, s.Strength);
                most = Math.Max(most, EyeEnvelope(s, x, y, z));
            }
            else if (s.Kind == SuperstructureKind.Lenticulars) most = Math.Max(most, LensEnvelope(s, x, y, z));
        }
        return most;
    }

    private static float EyeEnvelope(Superstructure s, float x, float y, float z)
    {
        float dx = x - s.X, dz = z - s.Z;
        float r = (float)Math.Sqrt(dx * dx + dz * dz);
        float eye = s.Size, wall = s.Extent;
        float h = Scalar.Clamp01(y / s.Top);
        float inner = eye * (1f + 0.9f * h * h);
        float crown = s.Top * 0.91f;
        float wallM = WeatherMath.Smoothstep(inner - 1500f, inner + 2750f, r) *
            (1f - WeatherMath.Smoothstep(eye + wall * 0.8f, eye + wall * 1.6f + 1500f, r)) *
            WeatherMath.Envelope(y, 300f, 900f, crown - 1500f, crown);
        float floorM = (1f - WeatherMath.Smoothstep(inner * 0.7f, inner, r)) *
            WeatherMath.Envelope(y, 500f, 700f, 1300f, 1800f) * 0.6f;
        float bands = WeatherMath.Envelope(r, eye + wall, eye + wall * 1.4f, eye + wall * 2.5f, eye + wall * 4f) *
            WeatherMath.Envelope(y, 400f, 900f, 5000f, 8500f) * 0.4f;
        return Math.Max(wallM, Math.Max(floorM, bands)) * s.Strength;
    }

    private static float LensEnvelope(Superstructure s, float x, float y, float z)
    {
        float dirX = (float)Math.Cos(s.Heading), dirZ = (float)Math.Sin(s.Heading);
        float dx = x - s.X, dz = z - s.Z;
        float along = dx * dirX + dz * dirZ, across = -dx * dirZ + dz * dirX;
        // The lenses lie across the wind, up to about twice their size each side of the train.
        float acrossM = 1f - WeatherMath.Smoothstep(s.Size * 1.6f, s.Size * 2.1f, Math.Abs(across));
        float alongM = WeatherMath.Envelope(along, -s.Size * 1.5f - 1000f, -s.Size * 1.5f + 1000f,
            s.Extent * 2f + s.Size * 1.5f - 1000f, s.Extent * 2f + s.Size * 1.5f + 1000f);
        float yM = WeatherMath.Envelope(y, s.Top - 400f, s.Top, s.Top + 1400f, s.Top + 1800f);
        return acrossM * alongM * yM * 0.7f * s.Strength;
    }

    public float FogBank(float x, float y, float z)
    {
        if (fog <= 0f || y <= -30f || y >= 330f) return 0f;
        frame.NoiseXZ(x, z, NoiseXform.High, out float nx, out float nz);
        SmoothNoise.Vec2(nx / 14000f + 0.23f, nz / 14000f + 0.61f, SmoothNoise.SaltMeso, out float broad, out float bend);
        SmoothNoise.Vec2(nx / 4200f + broad - 0.5f, nz / 4200f + bend - 0.5f, SmoothNoise.SaltBend, out float drift, out _);
        float h = (y + 30f) / 360f;
        return fog * 0.55f * Scalar.Clamp01(4f * h * (1f - h) * 1.3f) * WeatherMath.Smoothstep(0.32f, 0.62f, 0.62f * broad + 0.38f * drift);
    }

    public float Slab2D(in SkyLayer row, float x, float y, float z, int layer = 0) => Slab2D(row, x, y, z, layer, out _, out _);

    internal float Slab2D(in SkyLayer row, float x, float y, float z, int layer, out float patternValue, out float patchField)
    {
        patternValue = 0.52f; patchField = 0.5f;
        float cover = row.Cover;
        if (cover <= 0.005f) return 0f;

        frame.NoiseXZ(x, z, layer == 0 ? NoiseXform.Mid : NoiseXform.High, out float lnx, out float lnz);
        SmoothNoise.Vec2(lnx / SlabMath.MesoWarpTile + 0.37f, lnz / SlabMath.MesoWarpTile + 0.19f, SmoothNoise.SaltMeso, out float mwx, out float mwz);
        lnx += (mwx - 0.5f) * SlabMath.MesoWarpAmp; lnz += (mwz - 0.5f) * SlabMath.MesoWarpAmp;
        float lowR = Sample(lnx / 27000f + 0.27f, lnz / 27000f + 0.27f, 0.71f, 0);
        float lowG = Sample(lnx / 27000f + 0.27f, lnz / 27000f + 0.27f, 0.71f, 1);

        float mkR = Sample(lnx / SlabMath.PatchTile + 0.63f, lnz / SlabMath.PatchTile + 0.19f, 0.37f, 0);
        float mkG = Sample(lnx / SlabMath.PatchTile + 0.63f, lnz / SlabMath.PatchTile + 0.19f, 0.37f, 1);
        float sizeMask = SlabMath.SizeMask(mkG);
        float patchMask = SlabMath.PatchMask(mkR);
        SlabMath.Weights(row, out float wc, out float wr, out float ws, out float wv);
        Ladder.Split(row.PeriodRung, out float r0, out float w);
        float pat0 = 0f, pat1 = 0f;
        if (w < 0.98f) pat0 = SlabPattern(row, layer, x, y, z, Ladder.PeriodMetres(r0), lowR, lowG, sizeMask, patchMask, wc, wr, ws);
        if (w > 0.02f) pat1 = SlabPattern(row, layer, x, y, z, Ladder.PeriodMetres(r0 + 1f), lowR, lowG, sizeMask, patchMask, wc, wr, ws);
        float pattern = Ladder.Mix(pat0, pat1, w, 0.52f);
        patternValue = pattern; patchField = mkR;

        float rank = SlabMath.Rank(pattern, SlabMath.PatternSigma(wc, wr, ws) * SlabMath.RankSoft);
        float body = Scalar.Lerp(rank, 0.7f + 0.3f * rank, wv);

        float c = Scalar.Clamp01(cover * SlabMath.Trim(cover, ws, wv) * (0.55f + 0.9f * Scalar.Clamp01(0.5f + (lowG - 0.52f) * 3.16f)) *
            SlabMath.PatchFactor(SlabMath.PatchMask(mkR), SlabMath.Patchiness(cover, wv)));

        float depth = Scalar.Clamp01((rank - (1f - c)) / Math.Max(c, 0.05f));
        float interior = Scalar.Lerp(SlabMath.Interior(depth), body, wv);
        return SlabMath.SlabCoverMask(body, c, row.Softness) * Scalar.Lerp(1f, interior, SlabMath.DetailDrive(row.Detail, wv));
    }

    internal void CellBend(float pnx, float pnz, float cs, float tileMul, out float bendX, out float bendY)
    {
        SmoothNoise.Vec2(pnx / (cs * tileMul) + 0.57f, pnz / (cs * tileMul) + 0.57f, SmoothNoise.SaltBend, out float a, out float b);
        bendX = a - 0.5f; bendY = b - 0.5f;
    }

    private float SlabPattern(in SkyLayer row, int layer, float x, float y, float z, float scale, float lowR, float lowG, float sizeMask, float patchMask,
        float wc, float wr, float ws)
    {
        if (wc + wr + ws <= 0f) return 0.52f;
        float warpGain = SlabMath.WarpGain * (1f - SlabMath.StreakWarpCut * ws / (wc + wr + ws));
        float warpX = (lowR - 0.5f) * scale * warpGain, warpZ = (lowG - 0.5f) * scale * warpGain;
        float px = x + warpX, pz = z + warpZ;
        float along = px * windX + pz * windZ, across = -px * windZ + pz * windX;

        frame.NoiseXZ(px, pz, layer == 0 ? NoiseXform.Mid : NoiseXform.High, out float pnx, out float pnz);
        frame.NoiseXZ(along, across, layer == 0 ? NoiseXform.MidAligned : NoiseXform.HighAligned, out float anx, out float anz);
        float streak = 0.52f, cells = 0.52f, bendX = 0f, bendY = 0f;
        if (ws > 0f)
        {
            float saBase = anx, scBase = anz;
            if (row.Curl > 0.01f)
            {
                SmoothNoise.Vec2(pnx / (scale * 3.1f) + 0.61f, pnz / (scale * 3.1f) + 0.61f, SmoothNoise.SaltCurl, out float curlA, out float curlB);
                saBase += (curlA - 0.5f) * scale * SlabMath.CurlGain * row.Curl;
                scBase += (curlB - 0.5f) * scale * SlabMath.CurlGain * row.Curl;
            }
            SmoothNoise.Vec2(pnx / (scale * SlabMath.MeanderTile) + 0.29f, pnz / (scale * SlabMath.MeanderTile) + 0.83f, SmoothNoise.SaltMeander, out float meanderAlong, out float meander);
            scBase += (meander - 0.5f) * scale * SlabMath.Meander;
            Ladder.Split(Ladder.AspectRung(row.Aspect), out float ar0, out float aw);
            float st0 = 0f, st1 = 0f;
            if (aw < 0.98f) st0 = StreakAtAspect(saBase, scBase, meanderAlong, scale, Ladder.AspectAt(ar0));
            if (aw > 0.02f) st1 = StreakAtAspect(saBase, scBase, meanderAlong, scale, Ladder.AspectAt(ar0 + 1f));
            streak = Ladder.Mix(st0, st1, aw, 0.52f);
        }
        if (wc + wr > 0f)
        {
            float cs = scale * 0.45f;
            CellBend(pnx, pnz, cs, SlabMath.BendTile, out bendX, out bendY);
            cells = CellField(pnx + bendX * cs * SlabMath.BendGain, pnz + bendY * cs * SlabMath.BendGain, scale, sizeMask);
        }
        float ripples = cells;
        if (wr > 0f)
        {
            Ladder.Split(Ladder.RippleRung(row.RippleWavelength), out float rr0, out float rw);
            float rp0 = 0f, rp1 = 0f;
            if (rw < 0.98f) rp0 = RippleAtWave(pnx, pnz, along, across, warpX, warpZ, bendX, bendY, scale, Ladder.RippleWaveAt(rr0), sizeMask, patchMask, cells);
            if (rw > 0.02f) rp1 = RippleAtWave(pnx, pnz, along, across, warpX, warpZ, bendX, bendY, scale, Ladder.RippleWaveAt(rr0 + 1f), sizeMask, patchMask, cells);
            ripples = Ladder.Mix(rp0, rp1, rw, cells);
        }
        return (wc * cells + wr * ripples + ws * streak) / (wc + wr + ws);
    }

    private static float StreakAtAspect(float saBase, float scBase, float meanderAlong, float scale, float aspect)
    {
        float span = scale * aspect;
        float sa = saBase + (meanderAlong - 0.5f) * span * SlabMath.MeanderAlong;
        float sc = scBase;
        SmoothNoise.Vec2(sa / (span * SlabMath.StreakWidthAlong) + 0.13f, sc / (scale * SlabMath.StreakWidthAcross) + 0.71f, SmoothNoise.SaltStreakWidth, out float widthField, out _);
        SmoothNoise.Vec2(sa / (span * SlabMath.StreakAlongA) + 0.37f, sc / (scale * SlabMath.StreakAcrossA) + 0.81f, SmoothNoise.SaltStreakA, out float nA, out _);
        float rax = sa * SlabMath.CosStreakB + sc * SlabMath.SinStreakB, rcz = sc * SlabMath.CosStreakB - sa * SlabMath.SinStreakB;
        SmoothNoise.Vec2(rax / (span * SlabMath.StreakAlongB) + 0.53f, rcz / (scale * SlabMath.StreakAcrossB) + 0.29f, SmoothNoise.SaltStreakB, out float nB, out _);
        SmoothNoise.Vec2(sa / (span * SlabMath.SegAlong) + 0.77f, sc / (scale * SlabMath.SegAcross) + 0.23f, SmoothNoise.SaltStreakSeg, out float seg, out _);
        return SlabMath.StreakPattern(nA, nB, WeatherMath.Smoothstep(0.2f, 0.8f, widthField), seg, 1f, 1f);
    }

    private static float RippleAtWave(float pnx, float pnz, float along, float across, float warpX, float warpZ,
        float bendX, float bendY, float scale, float lambda, float sizeMask, float patchMask, float cells)
    {
        SmoothNoise.Vec2(pnx / (lambda * SlabMath.RowLowTile) + 0.41f, pnz / (lambda * SlabMath.RowLowTile) + 0.17f, SmoothNoise.SaltRows, out float rowA, out float rowB);
        float rows1 = 0.55f + 0.45f * (float)Math.Sin((across / lambda + SlabMath.RowCycles * (rowA - 0.5f)) * 2f * Math.PI + warpX / scale * 3f + bendX * SlabMath.RowBend1);
        float across2 = across * 0.9563f + along * 0.2924f;
        float rows2 = 0.55f + 0.45f * (float)Math.Sin((across2 / (lambda * 1.43f) + SlabMath.RowCycles * (rowB - 0.5f)) * 2f * Math.PI + warpZ / scale * 3f + bendY * SlabMath.RowBend2 + 1.7f);
        float rows = Scalar.Lerp(rows1, rows2, SlabMath.RowMixBase + SlabMath.RowMixSize * sizeMask);
        float rowKeep = Scalar.Clamp01(0.7f + bendY * 3.5f) * Scalar.Lerp(SlabMath.RowGateLo, 1f, patchMask);
        return cells * Scalar.Lerp(1f, rows / 0.55f, 0.8f * rowKeep);
    }

    internal static float CellField(float qx, float qz, float scale, float sizeMask)
    {
        float l1 = scale * SlabMath.CellFine;
        float r3x = qx * SlabMath.Cos71 + qz * SlabMath.Sin71, r3z = qz * SlabMath.Cos71 - qx * SlabMath.Sin71;
        SmoothNoise.Vec2(r3x / (l1 * SlabMath.CellCoarse) + 0.11f, r3z / (l1 * SlabMath.CellCoarse) + 0.43f, SmoothNoise.SaltCellC, out float n3, out float n3b);
        float r2x = qx * SlabMath.Cos37 + qz * SlabMath.Sin37, r2z = qz * SlabMath.Cos37 - qx * SlabMath.Sin37;
        r2x += (n3 - 0.5f) * l1 * SlabMath.CellMid * SlabMath.CellWarpMid; r2z += (n3b - 0.5f) * l1 * SlabMath.CellMid * SlabMath.CellWarpMid;
        SmoothNoise.Vec2(r2x / (l1 * SlabMath.CellMid) + 0.53f, r2z / (l1 * SlabMath.CellMid) + 0.19f, SmoothNoise.SaltCellB, out float n2, out float n2b);
        float r1x = qx * SlabMath.Cos19 + qz * SlabMath.Sin19, r1z = qz * SlabMath.Cos19 - qx * SlabMath.Sin19;
        r1x += ((n2 - 0.5f) + (n3 - 0.5f)) * l1 * SlabMath.CellWarpFine; r1z += ((n2b - 0.5f) + (n3b - 0.5f)) * l1 * SlabMath.CellWarpFine;
        SmoothNoise.Vec2(r1x / l1 + 0.31f, r1z / l1 + 0.77f, SmoothNoise.SaltCellA, out float n1, out _);
        SmoothNoise.Vec2(qx / (l1 * SlabMath.CellSizeTile) + 0.7f, qz / (l1 * SlabMath.CellSizeTile) + 0.2f, SmoothNoise.SaltCellSize, out float sizeField, out _);
        return SlabMath.CellPattern(n1, n2, n3, SlabMath.CellSizeBlend(sizeField, sizeMask), 1f, 1f, 1f);
    }

    private SkyParams RowAt(float x, float z) => tape.IsConstant ? constantSky : tape.At(frame.S(x, z));

    public float MidLayer(float x, float y, float z)
    {
        SkyLayer row = RowAt(x, z).Mid;
        if (row.Cover <= 0.005f) return 0f;
        float h = (y - row.Base) / Math.Max(1f, row.Thick);
        if (h <= 0f || h >= 1f) return 0f;
        return Slab2D(row, x, y, z) * SlabMath.Profile(h) * row.Strength;
    }

    public static WeatherPoint SampleMap(byte[] structure, byte[] profiles, int mapSize, float u, float v)
    {
        float x = Math.Max(0f, Math.Min(mapSize - 1f, u * mapSize - 0.5f));
        float z = Math.Max(0f, Math.Min(mapSize - 1f, v * mapSize - 0.5f));
        int x0 = (int)x, z0 = (int)z, x1 = Math.Min(x0 + 1, mapSize - 1), z1 = Math.Min(z0 + 1, mapSize - 1);
        int a = (z0 * mapSize + x0) * 4, b = (z0 * mapSize + x1) * 4;
        int c = (z1 * mapSize + x0) * 4, d = (z1 * mapSize + x1) * 4;
        float tx = x - x0, tz = z - z0;
        float lowTop = MapChannel(structure, a, b, c, d, 3, tx, tz) * CloudMaps.VolumeTop;
        float cloudBase = Word(profiles, a, b, c, d, 2, 1, tx, tz) * CloudMaps.BaseRange;
        return new WeatherPoint
        {
            BackgroundCover = MapChannel(structure, a, b, c, d, 0, tx, tz),
            CellShape = MapChannel(structure, a, b, c, d, 2, tx, tz),
            StormField = MapChannel(profiles, a, b, c, d, 0, tx, tz),
            AnvilField = MapChannel(structure, a, b, c, d, 1, tx, tz),
            LowTop = lowTop,
            CloudTop = Math.Max(lowTop, cloudBase),
            CloudBase = cloudBase,
            RainRate = MapChannel(profiles, a, b, c, d, 3, tx, tz) * 100f,
        };
    }

    private static float Word(byte[] bytes, int a, int b, int c, int d, int high, int low, float x, float z) =>
        (MapChannel(bytes, a, b, c, d, high, x, z) * 65280f + MapChannel(bytes, a, b, c, d, low, x, z) * 255f) / 65535f;

    private static float MapChannel(byte[] bytes, int a, int b, int c, int d, int channel, float x, float z) =>
        Scalar.Lerp(Scalar.Lerp(bytes[a + channel], bytes[b + channel], x),
            Scalar.Lerp(bytes[c + channel], bytes[d + channel], x), z) / 255f;

    public static WeatherPoint BlendMaps(WeatherPoint a, WeatherPoint b, float weight) => new WeatherPoint
    {
        BackgroundCover = Scalar.Lerp(a.BackgroundCover, b.BackgroundCover, weight),
        CellShape = Scalar.Lerp(a.CellShape, b.CellShape, weight),
        StormField = Scalar.Lerp(a.StormField, b.StormField, weight),
        AnvilField = Scalar.Lerp(a.AnvilField, b.AnvilField, weight),
        LowTop = Scalar.Lerp(a.LowTop, b.LowTop, weight),
        CloudTop = Scalar.Lerp(a.CloudTop, b.CloudTop, weight),
        CloudBase = Scalar.Lerp(a.CloudBase, b.CloudBase, weight),
        RainRate = Scalar.Lerp(a.RainRate, b.RainRate, weight),
    };

    public static void MapWeights(float x, float z, float nearHalf, float farHalf, out float nearWeight, out float farFade)
    {
        float nearEdge = 0.5f - Math.Max(Math.Abs(x), Math.Abs(z)) / (nearHalf * 2f);
        float farEdge = 0.5f - Math.Max(Math.Abs(x), Math.Abs(z)) / (farHalf * 2f);
        nearWeight = WeatherMath.Smoothstep(0f, 0.04f, nearEdge);
        farFade = WeatherMath.Smoothstep(0f, 0.08f, farEdge);
    }

    private float Sample(float u, float v, float w, int channel)
    {
        float fx = u * size - 0.5f, fy = v * size - 0.5f, fz = w * size - 0.5f;
        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy), z0 = (int)Math.Floor(fz);
        float tx = fx - x0, ty = fy - y0, tz = fz - z0;
        float c000 = C(x0, y0, z0, channel), c100 = C(x0 + 1, y0, z0, channel);
        float c010 = C(x0, y0 + 1, z0, channel), c110 = C(x0 + 1, y0 + 1, z0, channel);
        float c001 = C(x0, y0, z0 + 1, channel), c101 = C(x0 + 1, y0, z0 + 1, channel);
        float c011 = C(x0, y0 + 1, z0 + 1, channel), c111 = C(x0 + 1, y0 + 1, z0 + 1, channel);
        float x00 = c000 + (c100 - c000) * tx, x10 = c010 + (c110 - c010) * tx;
        float x01 = c001 + (c101 - c001) * tx, x11 = c011 + (c111 - c011) * tx;
        float y0v = x00 + (x10 - x00) * ty, y1v = x01 + (x11 - x01) * ty;
        return (y0v + (y1v - y0v) * tz) / 255f;
    }

    private float C(int x, int y, int z, int channel)
    {
        int m = size - 1;
        return noise[(((z & m) * size + (y & m)) * size + (x & m)) * 4 + channel];
    }
}
