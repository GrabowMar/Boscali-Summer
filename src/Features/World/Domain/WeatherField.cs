using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal struct WeatherPoint
{
    public float RainRate;
    public float LowCover;
    public float SkyCover;
    public float ClassSampled;
    public float Convective;
    public float NativeDeck, NativeDeckTop;
    public float RainBase, RainTop;
    public float RainCover;
    public float DeckTop;
    public float MidCover, MidBase, MidTop, HighCover, HighBase, HighTop;
    public float BackgroundCover;
    public float ClusterCover;
    public float CellCover;
    public float CellShape;
    public float CloudBase;
    public float BaseVariation;
    public float LowTop;
    public float CloudTop;
    public float VisibilityKm;
    public float WindX;
    public float WindZ;
    public float WindUp;
    public float Gust;
    public float Turbulence;
    public float LightningRate;
    public float CoreDepth;
    public float ConvectiveShare;
    public bool Hail;
    public float Qnh;
    public float Temperature;
    public float Dewpoint;

    public float WindSpeed => (float)Math.Sqrt(WindX * WindX + WindZ * WindZ);
}

/// <summary>
/// Answers what the weather is at any map position for one weather key and time: rain, cloud base and cover, wind, gusts,
/// turbulence, lightning, hail, visibility and temperature.
/// </summary>
internal sealed class WeatherField
{
    public const float MaxRainRate = 150f;
    public const float PatchScale = 14000f;
    public const float BaseWindSpeed = 7f;

    private readonly CellCache<CumulusGroup> cumulusCache;
    private readonly CellCache<StormCell> stormCache;

    public WeatherField(int cumulusSlots = 8192, int stormSlots = 8192)
    {
        cumulusCache = new CellCache<CumulusGroup>(cumulusSlots);
        stormCache = new CellCache<StormCell>(stormSlots);
    }

    public void ReleaseCache()
    {
        cumulusCache.Release();
        stormCache.Release();
        cumulusNear.Reset();
        stormNear.Reset();
        haveLattice = false;
    }
    private BaseHeightField baseField;
    private readonly StormLattice.Neighbourhood stormNear = new StormLattice.Neighbourhood();
    private readonly CumulusLattice.Neighbourhood cumulusNear = new CumulusLattice.Neighbourhood();
    private readonly Superstructure[] superstructures = new Superstructure[Superstructures.MaxCount];
    private readonly StormCell[] setStorms = new StormCell[Superstructures.MaxStorms];
    private readonly StormCell[] oceanCoreScratch = new StormCell[12];
    private readonly float[] oceanCoreDist2 = new float[12];
    private readonly float[] oceanCoreStrength = new float[12];

    private SkyParams constantRow;
    private bool tapeIsConstant;
    private NoiseXform noiseXform;
    private MarkerSet tapeMarkers = MarkerSet.Empty;

    public WeatherKey Key { get; private set; }
    public float Time { get; private set; }
    public float HalfX { get; private set; }
    public float HalfZ { get; private set; }
    public float HourOfDay { get; private set; }
    public WeatherTape TapeSource { get; private set; }
    public bool Moving { get; private set; }
    public TapeSampler Tape { get; private set; }
    public TapeFrame Frame => frame;
    public LatticeSource Lattice => latticeSource;

    private TapeFrame frame;
    private LatticeSource latticeSource;
    private bool haveLattice;
    private float diurnal;
    private float climateShift, climateHaze = 1f;
    private bool climateStorms = true;
    private float prevailingX, prevailingZ;

    public int SuperstructureCount { get; private set; }
    public int SetStormCount { get; private set; }
    public float HazeScale { get; private set; } = 1f;
    public float PrevailingHeading { get; private set; }
    public bool IsBuilt => Key != null;

    public SkyParams RowAt(float x, float z) => tapeIsConstant ? constantRow : Tape.At(frame.S(x, z));
    public Superstructure SuperstructureAt(int index) => superstructures[index];
    // The storm cells the set pieces are made of, in tape metres like the lattice's own.
    public StormCell SetStormAt(int index) => setStorms[index];

    public void Build(WeatherKey key, float time, float halfX, float halfZ, float hourOfDay = 12f, float hazeScale = 1f, bool moving = false)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Time = time;
        HalfX = Math.Max(halfX, 1000f);
        HalfZ = Math.Max(halfZ, 1000f);
        HourOfDay = hourOfDay;
        HazeScale = Scalar.Clamp(hazeScale, 0.05f, 1f);

        WeatherTape tape = WeatherTape.For(key);
        TapeSource = tape;
        Moving = moving;
        Tape = new TapeSampler(tape.Baked);
        tapeIsConstant = false;
        if (noiseXform == null || noiseXform.LayoutSeed != key.LayoutSeed) noiseXform = new NoiseXform(key.LayoutSeed);
        float d = moving ? (float)key.OffsetAt(time) : key.Offset;
        frame = tape.Frame(key.HeadingDeg, d, noiseXform);

        ClimateProfile climate = WeatherClimate.Local;
        climateShift = climate != null ? climate.seaLevelTempC - WeatherClimate.ReferenceSeaLevelC : 0f;
        climateHaze = climate != null ? climate.hazeScale : 1f;
        climateStorms = WeatherClimate.Storms(WeatherClimate.Id(climate));
        diurnal = (climate != null ? climate.diurnalC : WeatherClimate.DefaultDiurnalC) * (float)Math.Sin((HourOfDay - 9f) / 24f * 2f * Math.PI);
        tapeMarkers = tape.Markers;
        ResetLattice();
        PrevailingHeading = key.DownwindHeading;
        WeatherMath.HeadingToVector(PrevailingHeading + 0f, out prevailingX, out prevailingZ);

        SuperstructureCount = Superstructures.Fill(superstructures, key.LayoutSeed, RowAt(0f, 0f),
            HalfX, HalfZ, PrevailingHeading, key.Sets, key.HasAnchor, key.AnchorX, key.AnchorZ, latticeSource.Tropopause);
        RaiseSetStorms();
    }

    private void RaiseSetStorms()
    {
        SetStormCount = 0;
        for (int i = 0; i < SuperstructureCount; i++)
        {
            ref readonly Superstructure s = ref superstructures[i];
            SetStormCount = Superstructures.Storms(s, Key.LayoutSeed, i, RowAt(s.X, s.Z).CloudBase, latticeSource.Tropopause, frame, setStorms, SetStormCount);
        }
    }

    public void UseFixtureTape(TapeSampler tape, TapeFrame frame)
    {
        Tape = tape;
        this.frame = frame;
        tapeIsConstant = tape.IsConstant;
        tapeMarkers = MarkerSet.Empty;
        TapeSource = null;
        if (tapeIsConstant) constantRow = tape.At(0f);
        ResetLattice();
        RaiseSetStorms();
    }

    private void ResetLattice()
    {
        var next = new LatticeSource(Key.TapeId, Key.LayoutSeed, Tape, frame, tapeMarkers, CloudHeights.Tropopause(Key.Climate),
            (Key.Sets & Superstructures.LocalStormSet) != 0);

        if (!haveLattice || !next.ResolvesLike(latticeSource))
        {
            cumulusCache.Reset();
            cumulusNear.Reset();
            stormCache.Reset();
            stormNear.Reset();
        }
        latticeSource = next;
        haveLattice = true;
        if (baseField == null || baseField.LayoutSeed != Key.LayoutSeed) baseField = new BaseHeightField(Key.LayoutSeed);
    }

    public int ActiveCellCount(float x, float z, float range)
    {
        Frame.ToTape(x, z, out float qx, out float qz);
        int total = StormLattice.CountActive(Lattice, stormCache, qx, qz, range);
        for (int i = 0; i < SetStormCount; i++)
            if (setStorms[i].Strength >= StormLattice.ActiveStrength && setStorms[i].Distance(qx, qz) <= range) total++;
        return total;
    }

    public int ActiveGroupCount(float x, float z, float range)
    {
        Frame.ToTape(x, z, out float qx, out float qz);
        return CumulusLattice.CountActive(Lattice, cumulusCache, qx, qz, range);
    }

    /// <summary>The storms of the lattice and of the set pieces, in tape metres, nearest first.</summary>
    public int NearestStorms(float globalX, float globalZ, float range, StormCell[] into)
    {
        if (!IsBuilt) return 0;
        Frame.ToTape(globalX, globalZ, out float qx, out float qz);
        int count = Lattice.NoStorms ? 0 : StormLattice.Enumerate(Lattice, qx, qz, range, into, into.Length);
        for (int i = 0; i < SetStormCount; i++)
        {
            float far = setStorms[i].Distance(qx, qz);
            if (setStorms[i].Strength < StormLattice.ActiveStrength || far > range) continue;
            int at = count;
            while (at > 0 && into[at - 1].Distance(qx, qz) > far) at--;
            if (at >= into.Length) continue;
            count = Math.Min(count + 1, into.Length);
            for (int j = count - 1; j > at; j--) into[j] = into[j - 1];
            into[at] = setStorms[i];
        }
        return count;
    }

    public int FillNearestStormCores(float globalX, float globalZ, float range,
        float[] outX, float[] outZ, float[] outRing, float[] outStrength, int maxCount)
    {
        if (!IsBuilt || maxCount <= 0 || outX == null || outZ == null || outRing == null || outStrength == null) return 0;
        int cap = Math.Min(Math.Min(maxCount, oceanCoreScratch.Length),
            Math.Min(Math.Min(outX.Length, outZ.Length), Math.Min(outRing.Length, outStrength.Length)));
        if (cap <= 0 || !Scalar.IsFinite(globalX) || !Scalar.IsFinite(globalZ) || !Scalar.IsFinite(range) || range <= 0f) return 0;
        if (Lattice.NoStorms && SetStormCount == 0) return 0;

        Frame.ToTape(globalX, globalZ, out float qx, out float qz);
        float clampedRange = Math.Min(range, StormLattice.EnumerateHalf * StormLattice.Cell);
        int rings = Math.Min(StormLattice.EnumerateHalf, (int)Math.Ceiling(clampedRange / StormLattice.Cell) + 1);
        int cx = LatticeHash.CellOf(qx, StormLattice.Cell), cz = LatticeHash.CellOf(qz, StormLattice.Cell);
        float r2 = range * range;
        int found = 0;

        for (int gz = cz - rings; gz <= cz + rings; gz++)
        for (int gx = cx - rings; gx <= cx + rings; gx++)
        {
            int n = StormLattice.Fetch(Lattice, stormCache, gx, gz, out StormCell[] items);
            for (int i = 0; i < n; i++) KeepStormCore(items[i], qx, qz, r2, cap, ref found);
        }
        for (int i = 0; i < SetStormCount; i++) KeepStormCore(setStorms[i], qx, qz, r2, cap, ref found);

        for (int i = 0; i < found; i++)
        {
            ref readonly StormCell cell = ref oceanCoreScratch[i];
            Frame.FromTape(cell.X, cell.Z, out float wx, out float wz);
            outX[i] = wx;
            outZ[i] = wz;
            outRing[i] = cell.Radius * (1f + 0.75f * WeatherMath.Smoothstep(0.4f, 1f, cell.Strength));
            outStrength[i] = oceanCoreStrength[i];
        }
        return found;
    }

    private void KeepStormCore(in StormCell c, float qx, float qz, float r2, int cap, ref int found)
    {
        if (c.Strength < StormLattice.ActiveStrength) return;
        float down = c.DowndraftLevel;
        if (down <= 0.05f) return;
        float strength = Scalar.Clamp01(down * Scalar.Clamp01(c.PeakRain / 80f));
        if (strength <= 0.02f) return;
        float dx = c.X - qx, dz = c.Z - qz;
        float d2 = dx * dx + dz * dz;
        if (d2 > r2) return;

        int at = found;
        while (at > 0 && StormCoreBefore(c, d2, oceanCoreScratch[at - 1], oceanCoreDist2[at - 1])) at--;
        if (at >= cap) return;
        for (int j = Math.Min(found, cap - 1); j > at; j--)
        {
            oceanCoreScratch[j] = oceanCoreScratch[j - 1];
            oceanCoreDist2[j] = oceanCoreDist2[j - 1];
            oceanCoreStrength[j] = oceanCoreStrength[j - 1];
        }
        oceanCoreScratch[at] = c;
        oceanCoreDist2[at] = d2;
        oceanCoreStrength[at] = strength;
        if (found < cap) found++;
    }

    private static bool StormCoreBefore(in StormCell a, float d2a, in StormCell b, float d2b)
    {
        if (d2a != d2b) return d2a < d2b;
        if (a.Gx != b.Gx) return a.Gx < b.Gx;
        if (a.Gz != b.Gz) return a.Gz < b.Gz;
        return a.K < b.K;
    }

    public WeatherPoint Sample(float x, float z)
    {
        float s = frame.S(x, z);

        SkyParams fetched = default;
        if (!tapeIsConstant) fetched = Tape.At(s);
        ref readonly SkyParams local = ref (tapeIsConstant ? ref constantRow : ref fetched);
        var point = new WeatherPoint();

        frame.ToTape(x, z, out float qx, out float qz);

        float patch = PatchAt(qx, qz);
        float areaRain = local.StratRain * 2.2f * WeatherMath.Smoothstep(0.45f, 0.8f, patch);
        float sheet = local.SheetCover;
        float coverBase = Scalar.Clamp01(sheet + (patch - 0.5f) * (0.10f + 0.55f * sheet));
        point.BackgroundCover = coverBase;

        float windSpeed = BaseWindSpeed * local.WindFactor;
        float turbulence = local.Turbulence;

        float coreRain = 0f, markerGust = 0f, veer = 0f, qnhDip = 0f;
        float slope = 0f;
        bool haveSlope = false;
        for (int i = 0; i < tapeMarkers.Count; i++)
        {
            TapeMarker marker = tapeMarkers.Items[i];
            if (Math.Abs(s - marker.S) > FrontLine.Reach * 1.5f) continue;

            if (!haveSlope) { slope = frame.MeanderSlope(frame.Across(x, z)); haveSlope = true; }
            float d = tapeMarkers.Distance(i, s, slope);
            LineEffect effect = FrontLine.Line(marker.Kind, d);
            coreRain += effect.Rain * marker.Strength;
            markerGust += effect.Gust * marker.Strength;
            veer += effect.VeerDegrees * marker.Strength;
            qnhDip += effect.QnhDip * marker.Strength;
        }
        float windX, windZ;

        if (veer == 0f) { windX = prevailingX; windZ = prevailingZ; }
        else WeatherMath.HeadingToVector(PrevailingHeading + veer, out windX, out windZ);
        windX *= windSpeed;
        windZ *= windSpeed;

        float cellRain = 0f;
        float clearCells = 1f;
        float outX = 0f, outZ = 0f, vertical = 0f;
        float lightning = 0f;
        float core = 0f;
        float towerDepth = 0f;
        bool hail = false;

        stormNear.Refresh(latticeSource, stormCache, qx, qz);

        float anvilFlare = local.Anvil > 0.05f ? CloudShape.Footprint(0.82f, local.Anvil) : 0f;
        for (int i = 0; i < stormNear.Count + SetStormCount; i++)
        {
            bool isLattice = i < stormNear.Count;
            ref StormCell cell = ref (isLattice ? ref stormNear.Items[i] : ref setStorms[i - stormNear.Count]);
            float dx = qx - cell.X, dz = qz - cell.Z;
            if (dx * dx + dz * dz >= cell.Reach * cell.Reach) continue;

            float dist = cell.Distance(qx, qz);
            cellRain += cell.RainAtDistance(dist);
            float cover = cell.CoverAtDistance(dist);
            clearCells *= 1f - cover;
            cell.WindAtOffset(dx, dz, dist, out float ox, out float oz, out float w, out float t);
            outX += ox;
            outZ += oz;
            vertical += w;
            turbulence += t;

            float strikeRate = cell.LightningRate;
            if (strikeRate != 0f) lightning += strikeRate * cell.LightningWeightAtDistance(dist);

            float depth = cell.CoreAtDistance(dist);
            if (depth > core) core = depth;
            if (cell.Hail && depth > 0.5f) hail = true;

            // Set-piece storms (Supercell/SquallLine) stay meteorological here so Heroes() draws their towers once.
            if (!isLattice) continue;
            float shape = cell.ShapeAtDistance(dist);
            if (shape > point.CellShape) point.CellShape = shape;
            float cellAnvil = Math.Max(local.Anvil, cell.Anvil);
            float flare = cellAnvil > 0.05f ? (cellAnvil == local.Anvil ? anvilFlare : CloudShape.Footprint(0.82f, cellAnvil)) : 0f;
            float column = shape > 0f ? (float)Math.Pow(shape, 0.65f) : 0f;
            float anvilReach = cell.Radius * 1.35f * flare;
            if (flare > 0f && dx * dx + dz * dz < (anvilReach + cell.Radius * 0.55f) * (anvilReach + cell.Radius * 0.55f))
            {
                float shelf = 1f - WeatherMath.Smoothstep(anvilReach, anvilReach + cell.Radius * 0.55f, dist);
                shelf *= WeatherMath.Smoothstep(0.25f, 0.45f, cellAnvil);
                shelf *= 0.82f + 0.18f * Scalar.Clamp01(shape);
                if (shelf > column) column = shelf;
            }
            float cellDepth = (cell.Top - cell.Base) * column;
            if (cellDepth > towerDepth) towerDepth = cellDepth;
        }

        CumulusLattice.Sample(latticeSource, cumulusCache, cumulusNear, qx, qz, out float clearClusters, out float groupShape, out float groupCrown);
        if (groupShape > point.CellShape) point.CellShape = groupShape;

        float rainCover = SkyMath.RainCover(local);
        float stratiform = (areaRain + coreRain) * SkyMath.Gate(rainCover);
        float rain = Math.Min(stratiform + cellRain, MaxRainRate);
        point.RainRate = rain;
        point.RainCover = rainCover;
        point.ConvectiveShare = rain > 0.01f ? Math.Min(1f, cellRain / (stratiform + cellRain)) : 0f;
        point.LowCover = Scalar.Clamp01(1f - (1f - coverBase) * clearCells * clearClusters);
        point.ClusterCover = Scalar.Clamp01(1f - clearClusters);
        point.CellCover = Scalar.Clamp01(1f - clearCells);

        float cloudBase = local.CloudBase + local.BaseVariation * baseField.At(qx, qz) -
            300f * WeatherMath.Smoothstep(0f, 15f, rain);
        point.CloudBase = Scalar.Clamp(cloudBase, 250f, 3900f);
        point.BaseVariation = local.BaseVariation;
        float stratiformCover = Scalar.Clamp01(1f - (1f - coverBase) * clearClusters);
        CloudGenus genus = CloudShape.Resolve(local);
        float deck = Scalar.Lerp(genus.PuffDepth, Math.Max(genus.PuffDepth, local.DeckDepth), genus.SheetBlend);
        deck = Math.Max(280f, deck);
        // Cap fair cumulus groups by TowerCap while letting lattice storm cells (including LocalStormSet outbreaks) reach cell.Top.
        float groupCap = CloudShape.TowerCap(point.CloudBase, genus, local.DeckDepth) - point.CloudBase;
        float cappedGroupCrown = Scalar.Lerp(Math.Min(groupCrown, groupCap), groupCrown, genus.TowerBlend);
        float crownDepth = Math.Max(towerDepth, cappedGroupCrown);
        point.LowTop = Math.Max(point.CloudBase + deck * (0.5f + 0.5f * stratiformCover), crownDepth > 0f ? point.CloudBase + crownDepth : 0f);
        point.CloudTop = point.LowTop;

        point.DeckTop = point.CloudBase + Math.Max(genus.PuffDepth, local.DeckDepth) + genus.BaseWobble * 0.5f;
        point.MidCover = local.Mid.Cover; point.MidBase = local.Mid.Base; point.MidTop = local.Mid.Top;
        point.HighCover = local.High.Cover; point.HighBase = local.High.Base; point.HighTop = local.High.Top;

        point.SkyCover = SkyMath.SkyCover(point.LowCover, point.MidCover, local.OpacityMid, point.HighCover, local.OpacityHigh);
        point.Convective = local.Convective;
        point.ClassSampled = SkyMath.ClassConditions(point.SkyCover, stratiform, local.Convective, local.Severity);
        SkySummary.NativeDeck(point.LowCover, point.CloudBase, point.LowTop, point.MidCover, local.OpacityMid, point.MidBase, point.MidTop,
            point.HighCover, local.OpacityHigh, point.HighBase, point.HighTop, out point.NativeDeck, out point.NativeDeckTop);
        SkySummary.RainLayer(cellRain, stratiform, point.LowCover, point.MidCover * local.OpacityMid, point.CloudBase, point.LowTop, point.MidBase, point.MidTop,
            out point.RainBase, out point.RainTop);

        float haze = Math.Max(local.Haze * HazeScale * climateHaze, 0.5f);

        point.WindX = windX + outX;
        point.WindZ = windZ + outZ;
        point.WindUp = vertical;
        float outflow = (float)Math.Sqrt(outX * outX + outZ * outZ);
        point.Turbulence = Scalar.Clamp01(turbulence);
        point.Gust = 0.35f * windSpeed * point.Turbulence + outflow + markerGust;
        point.LightningRate = climateStorms ? lightning : 0f;
        point.CoreDepth = Scalar.Clamp01(core);
        point.Hail = hail;

        point.Qnh = local.Qnh - qnhDip + (patch - 0.5f) * 2f;
        point.Temperature = local.Temperature + diurnal - 4f * WeatherMath.Smoothstep(0f, 15f, rain) + climateShift;
        float humid = Scalar.Clamp01(point.LowCover * 0.6f + WeatherMath.Smoothstep(0f, 5f, rain) * 0.6f);
        point.Dewpoint = point.Temperature - Scalar.Lerp(9f, 0.5f, humid);
        // Snowfall scatters about four times more light than rain of the same rate.
        float precipExtinction = 0.25f * (1f + 3f * WeatherClimate.Snow(point.Temperature));
        float extinction = 3.912f / haze + precipExtinction * (rain == 0f ? 0f : (float)Math.Pow(rain, 0.66));
        point.VisibilityKm = Scalar.Clamp(3.912f / extinction, 0.3f, 50f);
        return point;
    }

    public WeatherPoint Regional() => Sample(0f, 0f);

    public float MeanCover(int steps = 5)
    {
        float sum = 0f;
        int n = 0;
        for (int i = 0; i < steps; i++)
        {
            for (int j = 0; j < steps; j++)
            {
                float x = ((i + 0.5f) / steps * 2f - 1f) * HalfX;
                float z = ((j + 0.5f) / steps * 2f - 1f) * HalfZ;
                sum += Sample(x, z).SkyCover;
                n++;
            }
        }
        return n > 0 ? sum / n : 0f;
    }

    private float PatchAt(float qx, float qz) => WeatherMath.Fbm(Key.Seed ^ 0x5eedu, qx / PatchScale, qz / PatchScale);
}
