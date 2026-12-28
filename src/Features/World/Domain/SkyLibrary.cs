using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

[Flags]
internal enum Role : ushort
{
    None = 0, Ridge = 1, HighPress = 2, PreWarm = 4, WarmBody = 8, WarmSector = 16, ColdLine = 32,
    Clearing = 64, PostFrontal = 128, Build = 256, Cell = 512, Decay = 1024, Marine = 2048,
}

internal readonly struct JitterRow
{
    public JitterRow(float baseFrac, float cover, int rungs, float depth = 0f) { BaseFrac = baseFrac; Cover = cover; Rungs = rungs; Depth = depth; }
    public readonly float BaseFrac, Cover, Depth;
    public readonly int Rungs;

    public static readonly JitterRow Cumulus = new JitterRow(0.20f, 0.08f, 1, 0.35f);
    public static readonly JitterRow Stratocumulus = new JitterRow(0.12f, 0.05f, 1, 0.25f);
    public static readonly JitterRow Stratus = new JitterRow(0.08f, 0.02f, 0, 0.25f);
    public static readonly JitterRow ThinLayers = new JitterRow(0.14f, 0.08f, 1);
}

internal sealed class SkyDef
{
    public int Index;
    public string Name;
    public WeatherRegimeType Class;
    public Role Roles;
    public float OpeningWeight = 1f;
    public bool Patchy;
    public bool HasLow, HasMid, HasHigh, Embedded;
    public GenusRow Genus;
    public LayerArchetype MidArchetype, HighArchetype;
    public JitterRow LowJitter;
    public SkyParams Nominal;
    // The storm structure the template raises when the console pins it (Superstructures sets), Ahead metres in front of the camera.
    public byte Sets;
    public float Ahead;
    public int Number => Index + 1;
}

/// <summary>
/// Fluent recipe for one named sky: low, middle and high cloud, rain, storm cells and set pieces, built into the template
/// that the sky list holds.
/// </summary>
internal sealed class SkyBuilder
{
    private readonly string name;
    private readonly WeatherRegimeType cls;
    private LowGenus? genus;
    private float lowBase, cumulus, sheet, midBaseOverride, midCover, highCover, streets = 0f;
    private LayerKind? mid, high;
    private float rain, rainBase = -1f, convective, severity = -1f, weight = 1f;
    private bool patchy, embedded;
    private Role roles;
    private byte sets;
    private float ahead;

    internal SkyBuilder(string name, WeatherRegimeType cls) { this.name = name; this.cls = cls; }

    public SkyBuilder Low(LowGenus g, float baseM, float cumulus = 0f, float sheet = 0f)
    { genus = g; lowBase = baseM; this.cumulus = cumulus; this.sheet = sheet; return this; }
    public SkyBuilder Mid(LayerKind kind, float cover, float baseM = 0f) { mid = kind; midCover = cover; midBaseOverride = baseM; return this; }
    public SkyBuilder High(LayerKind kind, float cover) { high = kind; highCover = cover; return this; }
    public SkyBuilder Rain(float mmPerHour, float rainBaseM) { rain = mmPerHour; rainBase = rainBaseM; return this; }
    public SkyBuilder Cells(float convective, float severity = -1f) { this.convective = convective; this.severity = severity; return this; }
    public SkyBuilder Streets(float value) { streets = value; return this; }
    public SkyBuilder Weight(float value) { weight = value; return this; }
    public SkyBuilder Patchy() { patchy = true; return this; }
    public SkyBuilder Embedded() { embedded = true; return this; }
    public SkyBuilder Roles(params Role[] values) { foreach (Role r in values) roles |= r; return this; }
    public SkyBuilder SetPiece(byte structures, float aheadM) { sets = structures; ahead = aheadM; return this; }

    internal SkyDef Build(int index)
    {
        SkyParams row = StateTable.Get(cls);
        var sky = new SkyParams
        {
            WindFactor = row.WindFactor, Turbulence = row.Turbulence, Haze = row.Haze, Qnh = row.Qnh,
            Temperature = row.Temperature, Severity = severity >= 0f ? severity : row.Severity,
            OpacityMid = 1f, OpacityHigh = 1f, Streets = streets,
            Convective = convective, StratRain = rain, SheetCover = sheet, CumulusCover = cumulus,
        };
        var def = new SkyDef { Index = index, Name = name, Class = cls, Roles = roles, OpeningWeight = weight, Patchy = patchy, Embedded = embedded, Sets = sets, Ahead = ahead };
        if (genus.HasValue)
        {
            def.HasLow = true;
            def.Genus = SkyArchetypes.Genus(genus.Value);
            SkyArchetypes.ApplyGenus(ref sky, def.Genus, lowBase);
            if (streets >= CumulusLattice.StreetThreshold)
            {
                if (def.Genus.Genus != LowGenus.Humilis) throw new InvalidOperationException("street zones are baked for Humilis only: " + name);
                sky.CapacityCover = SkyArchetypes.StreetCapacityHumilis;
            }
            def.LowJitter = DefaultJitter(def.Genus.Genus);
        }
        else
        {
            SkyArchetypes.ApplyGenus(ref sky, SkyArchetypes.Genus(LowGenus.Humilis), 2400f);
            def.Genus = SkyArchetypes.Genus(LowGenus.Humilis);
        }
        if (mid.HasValue)
        {
            def.HasMid = true;
            def.MidArchetype = SkyArchetypes.Layer(mid.Value);
            sky.Mid = def.MidArchetype.ToLayer(midCover, midBaseOverride);
            sky.OpacityMid = def.MidArchetype.Opacity;
        }
        if (high.HasValue)
        {
            def.HasHigh = true;
            def.HighArchetype = SkyArchetypes.Layer(high.Value);
            sky.High = def.HighArchetype.ToLayer(highCover);
            sky.OpacityHigh = def.HighArchetype.Opacity;
        }
        if (embedded) sky.Mid.Base = SkyArchetypes.DeckTop(sky) - 300f;
        sky.RainBase = rainBase >= 0f ? rainBase : (rain > 0.1f || convective > 0f) && def.HasLow ? sky.CloudBase : 0f;
        SkyDerived.Apply(ref sky);
        def.Nominal = sky;
        return def;
    }

    private static JitterRow DefaultJitter(LowGenus g) => g switch
    {
        LowGenus.Stratocumulus or LowGenus.ScLid or LowGenus.Fractus => JitterRow.Stratocumulus,
        LowGenus.Stratus or LowGenus.Nimbostratus => JitterRow.Stratus,
        _ => JitterRow.Cumulus,
    };
}

/// <summary>
/// The numbered list of every named sky (Mackerel sky, Squall line, Hurricane eye), with the seeded pick of an opening sky
/// and the small random variation of each.
/// </summary>
internal static class SkyLibrary
{
    public const int Count = 49;

    private static readonly SkyDef[] Defs = BuildAll();

    public static SkyDef Get(int index) => Defs[index];
    public static WeatherRegimeType ClassOf(int index) => Defs[index].Class;

    private static SkyBuilder Sky(string name, WeatherRegimeType cls) => new SkyBuilder(name, cls);

    private static SkyDef[] BuildAll()
    {
        const WeatherRegimeType Clear = WeatherRegimeType.Clear, Fair = WeatherRegimeType.Fair, Scattered = WeatherRegimeType.Scattered,
            Broken = WeatherRegimeType.Broken, Overcast = WeatherRegimeType.Overcast, Rain = WeatherRegimeType.RainSquall, Storm = WeatherRegimeType.Storm;
        const LayerKind CiFib = LayerKind.CirrusFibratus, CiUnc = LayerKind.CirrusUncinus, CiSpi = LayerKind.CirrusSpissatus,
            Cc = LayerKind.Cirrocumulus, CsNeb = LayerKind.CirrostratusNebulosus, CsFib = LayerKind.CirrostratusFibratus,
            AcFloc = LayerKind.AcFloccus, AcUnd = LayerKind.AcUndulatus, AcStrat = LayerKind.AcStratiformis,
            AsTrans = LayerKind.AsTranslucidus, AsOp = LayerKind.AsOpacus;
        const LowGenus Hum = LowGenus.Humilis, Med = LowGenus.Mediocris, Cng = LowGenus.Congestus, Cb = LowGenus.Cumulonimbus,
            Sc = LowGenus.Stratocumulus, Scl = LowGenus.ScLid, Str = LowGenus.Stratus, Frc = LowGenus.Fractus, Ns = LowGenus.Nimbostratus;
        const Role Ridge = Role.Ridge, HighPress = Role.HighPress, PreWarm = Role.PreWarm, WarmBody = Role.WarmBody,
            WarmSector = Role.WarmSector, ColdLine = Role.ColdLine, Clearing = Role.Clearing, PostFrontal = Role.PostFrontal,
            Build = Role.Build, Cell = Role.Cell, Decay = Role.Decay, Marine = Role.Marine;

        SkyBuilder[] skies =
        {
            Sky("Blue CAVOK", Clear).High(CiFib, 0.05f).Roles(HighPress).Weight(0.1f),
            Sky("Cirrus streaks", Clear).High(CiFib, 0.30f).Roles(Ridge, PreWarm, HighPress),
            Sky("Cirrus hooks and clumps", Clear).High(CiUnc, 0.50f).Roles(PreWarm, HighPress),
            Sky("Cirrostratus veil, milky sun", Clear).High(CsNeb, 0.45f).Roles(PreWarm),
            Sky("Mackerel sky", Clear).High(Cc, 0.80f).Roles(PreWarm, HighPress),
            Sky("Lenticular wave clouds", Clear).High(CiFib, 0.10f).SetPiece(Superstructures.LenticularSet, 25000f).Weight(0f),
            Sky("High altocumulus patches", Clear).Mid(AcFloc, 0.18f).High(CiFib, 0.10f).Roles(Ridge),

            Sky("Fair-weather cumulus", Fair).Low(Hum, 1500f, cumulus: 0.15f).High(CiFib, 0.12f).Roles(Ridge, PostFrontal, HighPress),
            Sky("Cumulus and cirrus", Fair).Low(Hum, 1700f, cumulus: 0.12f).High(CiSpi, 0.30f).Roles(Ridge),
            Sky("Cloud streets", Fair).Low(Hum, 1400f, cumulus: 0.22f).Streets(0.8f).Roles(PostFrontal),
            Sky("Sparse popcorn", Fair).Low(Hum, 2000f, cumulus: 0.14f).Roles(Ridge, Build),
            Sky("Altocumulus swarm", Fair).Low(Hum, 1800f, cumulus: 0.08f).Mid(AcFloc, 0.30f).Roles(Ridge, Build),
            Sky("Humilis under cirrostratus", Fair).Low(Hum, 1500f, cumulus: 0.12f).High(CsNeb, 0.55f).Roles(PreWarm),
            Sky("Post-frontal clear-air cumulus", Fair).Low(Med, 2400f, cumulus: 0.18f).Roles(PostFrontal),

            Sky("Cumulus mediocris", Scattered).Low(Med, 1500f, cumulus: 0.35f).High(CiFib, 0.10f).Roles(Build),
            Sky("Towering cumulus with virga", Scattered).Low(Cng, 1400f, cumulus: 0.28f).Cells(0.15f).Roles(Build).Patchy(),
            Sky("Isolated cumulonimbus", Scattered).Low(Cb, 1300f, cumulus: 0.20f).High(CiSpi, 0.15f).Cells(0.25f).Roles(Cell).Patchy(),
            Sky("Altocumulus ripples over cumulus", Scattered).Low(Hum, 1700f, cumulus: 0.25f).Mid(AcUnd, 0.45f).Roles(Build, Clearing),
            Sky("Stratocumulus patches", Scattered).Low(Sc, 1300f, sheet: 0.30f).Roles(Clearing, Marine),
            Sky("Two decks", Scattered).Low(Med, 1500f, cumulus: 0.22f).Mid(AcFloc, 0.40f).High(CiFib, 0.10f).Roles(Build, Decay),
            Sky("Post-frontal showers", Scattered).Low(Cng, 1500f, cumulus: 0.30f).Cells(0.20f).Roles(PostFrontal).Patchy(),

            Sky("Sc lid with gaps", Broken).Low(Scl, 1100f, sheet: 0.55f).Roles(WarmSector, Marine),
            Sky("Altostratus with holes", Broken).Low(Hum, 1600f, cumulus: 0.10f).Mid(AsTrans, 0.65f).Roles(PreWarm),
            Sky("Three decks", Broken).Low(Sc, 1300f, sheet: 0.45f).Mid(AsTrans, 0.50f).High(CiSpi, 0.40f).Roles(PreWarm, Decay),
            Sky("Cumulus under altocumulus deck", Broken).Low(Med, 1400f, cumulus: 0.30f).Mid(AcStrat, 0.70f).Roles(Build, Decay),
            Sky("Warm-sector stratocumulus", Broken).Low(Sc, 900f, sheet: 0.60f).High(CsFib, 0.30f).Roles(WarmSector),
            Sky("Lowering altostratus", Broken).Low(Frc, 700f, sheet: 0.15f).Mid(AsTrans, 0.80f, 3200f).High(CsNeb, 0.50f).Roles(PreWarm),
            Sky("Broken congestus line", Broken).Low(Cng, 1300f, cumulus: 0.50f).High(CiSpi, 0.20f).Cells(0.30f).Roles(Cell),

            Sky("Low stratus", Overcast).Low(Str, 450f, sheet: 0.95f).Roles(WarmSector, Marine),
            Sky("Grey sheet, altostratus above", Overcast).Low(Scl, 900f, sheet: 0.85f).Mid(AsOp, 0.90f).Roles(WarmSector),
            Sky("Double deck", Overcast).Low(Sc, 1000f, sheet: 0.80f).Mid(AsOp, 0.80f).Roles(WarmSector, Decay),
            Sky("Sea of cloud, clear above", Overcast).Low(Scl, 800f, sheet: 1.0f).Roles(Marine),
            Sky("Altostratus opacus", Overcast).Mid(AsOp, 1.0f).High(CsNeb, 0.70f).Roles(PreWarm),
            Sky("Pre-frontal nimbostratus, no rain yet", Overcast).Low(Ns, 1400f, sheet: 0.95f).Mid(AsOp, 1.0f).Embedded().Roles(WarmBody),

            Sky("Steady rain", Rain).Low(Ns, 800f, sheet: 1.0f).Mid(AsOp, 1.0f).Embedded().Rain(4f, 800f).Roles(WarmBody),
            Sky("Drizzle under stratus", Rain).Low(Str, 350f, sheet: 1.0f).Rain(0.8f, 350f).Roles(WarmSector, Marine),
            Sky("Squall line", Rain).Low(Cb, 900f, cumulus: 0.50f, sheet: 0.60f).Cells(0.60f).Roles(ColdLine)
                .SetPiece(Superstructures.SquallLineSet, 35000f),
            Sky("Embedded showers in altostratus", Rain).Mid(AsOp, 1.0f).Rain(2.5f, 3300f).Roles(WarmBody),
            Sky("Warm-sector drizzle", Rain).Low(Scl, 600f, sheet: 1.0f).Rain(0.6f, 600f).Roles(WarmSector),
            Sky("Heavy steady rain", Rain).Low(Ns, 1000f, sheet: 1.0f).Mid(AsOp, 1.0f).Embedded().Rain(5f, 1000f).Roles(WarmBody),
            Sky("Showers from a congestus deck", Rain).Low(Cng, 1200f, cumulus: 0.40f, sheet: 0.65f).Cells(0.45f).Roles(Cell, Decay),

            Sky("Multicell cluster", Storm).Low(Cb, 1000f, cumulus: 0.30f, sheet: 0.30f).Mid(AcFloc, 0.30f).High(CiSpi, 0.40f).Cells(0.7f, 0.6f).Roles(Cell),
            Sky("Embedded storms in nimbostratus", Storm).Low(Ns, 700f, sheet: 1.0f).Mid(AsOp, 1.0f).Embedded().Rain(6f, 700f).Cells(0.6f, 0.7f).Roles(WarmBody),
            // Few storms but all severe (discrete supercells): a full field of cells was a dark lid that hid the set-piece from below.
            Sky("Supercell day", Storm).Low(Cb, 1100f, cumulus: 0.15f, sheet: 0.20f).High(CiSpi, 0.35f).Cells(0.25f, 1.0f).Roles(Cell)
                .SetPiece(Superstructures.SupercellSet, 35000f),
            Sky("Cold-front storm line", Storm).Low(Cb, 900f, sheet: 0.80f).Mid(AsOp, 0.80f).High(CiSpi, 0.50f).Cells(0.9f, 0.9f).Roles(ColdLine)
                .SetPiece((byte)(Superstructures.SquallLineSet | Superstructures.DistantCellSet), 35000f),
            Sky("Evening storms with anvils", Storm).Low(Cb, 1200f, cumulus: 0.30f, sheet: 0.25f).Mid(AcStrat, 0.40f).High(CiSpi, 0.70f).Cells(0.7f, 0.7f).Roles(Decay),
            Sky("Thunderstorm under a cloud lid", Storm).Low(Cb, 1000f, sheet: 0.90f).High(CiSpi, 0.50f).Cells(0.8f, 0.6f).Roles(Cell),

            // Console-only (Weight 0, no roles: the tape never picks them). Last, so every older sky keeps its number.
            Sky("Hurricane eye", Storm).Low(Cb, 900f, cumulus: 0.35f, sheet: 0.60f).High(CiSpi, 0.60f).Cells(0.8f, 0.9f)
                .SetPiece(Superstructures.StormEyeSet, 0f).Weight(0f),
            Sky("Sea fog bank", Overcast).High(CiFib, 0.15f).SetPiece(Superstructures.FogBankSet, -1f).Weight(0f),
        };
        if (skies.Length != Count) throw new InvalidOperationException("the sky library holds " + skies.Length + " skies, expected " + Count);
        var defs = new SkyDef[skies.Length];
        for (int i = 0; i < skies.Length; i++) defs[i] = skies[i].Build(i);
        return defs;
    }

    public static int[] OpeningPool(WeatherRegimeType cls)
    {
        var pool = new List<int>();
        for (int i = 0; i < Count; i++)
            if (Defs[i].Class == cls && !Defs[i].Patchy) pool.Add(i);
        return pool.ToArray();
    }

    public static int PickOpening(WeatherRegimeType cls, uint seed)
    {
        int[] pool = OpeningPool(cls);
        float total = 0f;
        for (int i = 0; i < pool.Length; i++) total += Defs[pool[i]].OpeningWeight;
        float roll = WeatherMath.Hash01(seed, 0x0BE1, (int)cls) * total;
        for (int i = 0; i < pool.Length; i++)
        {
            roll -= Defs[pool[i]].OpeningWeight;
            if (roll < 0f) return pool[i];
        }
        return pool[pool.Length - 1];
    }

    // cloudLevel: the metres the air condenses at (CloudHeights.Level), 0 for the heights as they are written above.
    public static SkyParams Instance(int index, uint seed, float cloudLevel = 0f, byte climate = WeatherClimate.None, float jitterScale = 1f)
    {
        SkyDef def = Defs[index];
        SkyParams sky = def.Nominal;
        Jitter(def, ref sky, seed, jitterScale, 0);
        return Finish(def, sky, cloudLevel, climate);
    }

    public static SkyParams OpeningInstance(int index, uint seed, float cloudLevel, byte climate, out float scale)
    {
        SkyDef def = Defs[index];
        foreach (float s in new[] { 1f, 0.5f, 0.25f })
        {
            SkyParams candidate = Instance(index, seed, cloudLevel, climate, s);
            if (SkyMath.ClassOf(candidate) == def.Class) { scale = s; return candidate; }
        }
        scale = 0f;
        return Instance(index, seed, cloudLevel, climate, 0f);
    }

    private static float Signed(uint seed, int index, int slot) => 2f * WeatherMath.Hash01(seed, 0x5C1 + index, slot) - 1f;

    private static int RungStep(uint seed, int index, int slot, int rungs)
    {
        float u = WeatherMath.Hash01(seed, 0x5C1 + index, slot);
        return rungs <= 0 ? 0 : u < 0.25f ? -rungs : u > 0.75f ? rungs : 0;
    }

    private static void Jitter(SkyDef def, ref SkyParams sky, uint seed, float scale, int direction)
    {
        if (scale <= 0f && direction == 0) return;
        int i = def.Index;
        JitterRow low = def.LowJitter, thin = JitterRow.ThinLayers;
        float Amount(float amplitude, int slot) => direction != 0 ? direction * amplitude : Signed(seed, i, slot) * amplitude * scale;
        if (def.HasLow)
        {
            if (direction == 0)
            {
                float moved = sky.CloudBase * (1f + Signed(seed, i, 0) * low.BaseFrac * scale);
                sky.CloudBase = Scalar.Clamp(moved, def.Genus.BandMin, def.Genus.BandMax);
                sky.LobeRung = Scalar.Clamp(sky.LobeRung + RungStep(seed, i, 5, low.Rungs), 0f, Ladder.LobeRungs - 1);
                float deep = 1f + Signed(seed, i, 10) * low.Depth * scale;
                sky.PuffDepth *= deep; sky.DeckDepth *= deep;
            }
            if (sky.CumulusCover > 0f) sky.CumulusCover = Scalar.Clamp01(sky.CumulusCover + Amount(low.Cover, 1));
            if (sky.SheetCover > 0f) sky.SheetCover = Scalar.Clamp01(sky.SheetCover + Amount(low.Cover, 2));
        }
        if (def.HasMid)
        {
            sky.Mid.Cover = Scalar.Clamp01(sky.Mid.Cover + Amount(thin.Cover, 3));
            if (direction == 0)
            {
                sky.Mid.Base = Scalar.Clamp(sky.Mid.Base * (1f + Signed(seed, i, 6) * thin.BaseFrac * scale),
                    def.MidArchetype.BandMin, def.MidArchetype.BandMax);
                sky.Mid.PeriodRung = Scalar.Clamp(sky.Mid.PeriodRung + RungStep(seed, i, 8, thin.Rungs), 0f, Ladder.PeriodRungs - 1);
            }
        }
        if (def.HasHigh)
        {
            sky.High.Cover = Scalar.Clamp01(sky.High.Cover + Amount(thin.Cover, 4));
            if (direction == 0)
            {
                sky.High.Base = Scalar.Clamp(sky.High.Base * (1f + Signed(seed, i, 7) * thin.BaseFrac * scale),
                    def.HighArchetype.BandMin, def.HighArchetype.BandMax);
                sky.High.PeriodRung = Scalar.Clamp(sky.High.PeriodRung + RungStep(seed, i, 9, thin.Rungs), 0f, Ladder.PeriodRungs - 1);
            }
        }
    }

    private static SkyParams Finish(SkyDef def, SkyParams sky, float cloudLevel, byte climate)
    {
        if (cloudLevel > 0f)
        {
            float air = CloudHeights.Tropopause(climate) / CloudHeights.ReferenceTropopause;
            if (def.HasLow)
            {
                sky.CloudBase = Scalar.Clamp(sky.CloudBase * cloudLevel / CloudHeights.ReferenceLevel, def.Genus.BandMin, def.Genus.BandMax);
                if (def.Genus.Convective) sky.PuffDepth *= CloudHeights.Vigour(climate, cloudLevel);
            }
            if (def.HasMid) sky.Mid.Base *= Scalar.Lerp(1f, air, 0.5f);
            if (def.HasHigh) sky.High.Base *= air;
        }
        if (def.HasLow)
        {
            float top = SkyArchetypes.DeckTop(sky);
            if (def.Embedded) sky.Mid.Base = Scalar.Clamp(top - 300f, def.MidArchetype.BandMin, def.MidArchetype.BandMax);
            else if (def.HasMid && !def.Genus.Convective)
                sky.Mid.Base = Math.Min(def.MidArchetype.BandMax, Math.Max(sky.Mid.Base, top + 300f));
        }
        SkyDerived.Apply(ref sky);
        return sky;
    }
}

internal enum StoryKind : byte { FrontalSystem = 0, ColdFront = 1, ConvectiveDay = 2, Occluded = 3, HighPressure = 4, Monsoon = 5 }

internal sealed class SegmentDef
{
    public SegmentDef(string label, Role role, float minKm, float maxKm, int[] pool, float stepKm = 0f, bool progressive = false,
        MarkerKind? marker = null, bool squallAllowed = false, bool lead = false, bool main = false)
    {
        Label = label; Role = role; MinKm = minKm; MaxKm = maxKm; Pool = pool; StepKm = stepKm; Progressive = progressive;
        Marker = marker; SquallAllowed = squallAllowed; Lead = lead; Main = main;
    }

    public readonly string Label;
    public readonly Role Role;
    public readonly float MinKm, MaxKm, StepKm;
    public readonly int[] Pool;
    public readonly bool Progressive;
    public readonly MarkerKind? Marker;
    public readonly bool SquallAllowed;
    public readonly bool Lead, Main;

    public bool OpeningCandidate => Role == Role.Ridge || Role == Role.Clearing || Role == Role.HighPress;
}

internal sealed class StoryDef
{
    public StoryDef(string name, bool bearsFront, params SegmentDef[] segments) { Name = name; BearsFront = bearsFront; Segments = segments; }
    public readonly string Name;
    public readonly bool BearsFront;
    public readonly SegmentDef[] Segments;
}

/// <summary>
/// The scripts for how weather unfolds along the wind, such as Frontal system or Convective day: stage order, length and
/// skies of each, and the weighted pick of the next story.
/// </summary>
internal static class WeatherStories
{
    public const int Count = 6;

    private static readonly int[] Ridge = { 8, 9, 11, 12, 2, 7 }, Cirrus = { 2, 3 }, Veil = { 4 }, Alto = { 23, 27 }, AltoOcc = { 23, 33, 27 },
        WarmBody = { 34, 35, 40 }, WarmSector = { 26, 30, 22, 29, 39, 36 }, ColdLine = { 37, 45 }, Clearing = { 18, 19 },
        PostFrontal = { 21, 10, 14, 8 }, Fair = { 8, 9, 11, 12 }, Mediocris = { 15 }, Congestus = { 16 }, Showers = { 41, 17 },
        Cluster = { 42, 44, 47, 28 }, Decay = { 46, 20, 25 }, OccBody = { 43, 40, 35 }, OccShowers = { 41, 17 }, OccFair = { 14, 8 },
        Blue = { 1 }, Mackerel = { 5 }, Cumulus = { 8 },
        MonsoonBreak = { 28, 34, 41 }, MonsoonSquall = { 45 }, MonsoonRain = { 43, 35 };

    private static readonly StoryDef[] Stories =
    {
        new StoryDef("Frontal system", true,
            new SegmentDef("RIDGE", Role.Ridge, 40, 80, Ridge),
            new SegmentDef("CI", Role.PreWarm, 20, 25, Cirrus, lead: true),
            new SegmentDef("CS", Role.PreWarm, 20, 25, Veil),
            new SegmentDef("AS", Role.PreWarm, 25, 30, Alto, stepKm: 14, progressive: true),
            new SegmentDef("WARM BODY", Role.WarmBody, 30, 40, WarmBody, stepKm: 14, progressive: true, main: true),
            new SegmentDef("WARM SECTOR", Role.WarmSector, 40, 80, WarmSector, stepKm: 40, marker: MarkerKind.Warm),
            new SegmentDef("COLD LINE", Role.ColdLine, 20, 30, ColdLine, marker: MarkerKind.Cold),
            new SegmentDef("CLEARING", Role.Clearing, 20, 40, Clearing),
            new SegmentDef("POST-FRONT", Role.PostFrontal, 60, 120, PostFrontal, stepKm: 40)),
        new StoryDef("Cold front", true,
            new SegmentDef("RIDGE", Role.Ridge, 40, 80, Ridge),
            new SegmentDef("COLD LINE", Role.ColdLine, 20, 30, ColdLine, marker: MarkerKind.Cold, squallAllowed: true, lead: true, main: true),
            new SegmentDef("CLEARING", Role.Clearing, 20, 40, Clearing),
            new SegmentDef("POST-FRONT", Role.PostFrontal, 60, 120, PostFrontal, stepKm: 40)),
        new StoryDef("Convective day", false,
            new SegmentDef("FAIR", Role.Ridge, 30, 60, Fair),
            new SegmentDef("BUILD", Role.Build, 30, 50, Mediocris),
            new SegmentDef("BUILD", Role.Build, 25, 40, Congestus),
            new SegmentDef("CELL", Role.Cell, 25, 50, Showers),
            new SegmentDef("CELL", Role.Cell, 25, 40, Cluster),
            new SegmentDef("DECAY", Role.Decay, 40, 80, Decay)),
        new StoryDef("Occluded", true,
            new SegmentDef("CS", Role.PreWarm, 20, 25, Veil, lead: true),
            new SegmentDef("AS", Role.PreWarm, 45, 55, AltoOcc, stepKm: 17, progressive: true),
            new SegmentDef("WARM BODY", Role.WarmBody, 30, 50, OccBody, stepKm: 20, marker: MarkerKind.Occluded, main: true),
            new SegmentDef("SHOWERS", Role.Cell, 25, 40, OccShowers),
            new SegmentDef("FAIR", Role.PostFrontal, 40, 80, OccFair)),
        new StoryDef("High pressure", false,
            new SegmentDef("BLUE", Role.HighPress, 60, 120, Blue),
            new SegmentDef("CIRRUS", Role.HighPress, 60, 120, Cirrus),
            new SegmentDef("MACKEREL", Role.HighPress, 60, 120, Mackerel),
            new SegmentDef("FAIR", Role.HighPress, 60, 120, Cumulus)),
        // Told only where a map or a host asks for it (not in AllStories): bands short enough that a 100 km map holds a whole round.
        new StoryDef("Monsoon", false,
            new SegmentDef("BREAK", Role.Clearing, 40, 54, MonsoonBreak, stepKm: 24),
            new SegmentDef("SQUALL", Role.ColdLine, 18, 20, MonsoonSquall, marker: MarkerKind.Squall),
            new SegmentDef("RAIN BAND", Role.WarmBody, 22, 30, MonsoonRain, stepKm: 15)),
    };

    public static StoryDef Get(int index) => Stories[index];
    public static string Name(int index) => Stories[index].Name;

    /// <summary>The story of this name, or none (WeatherKey.None): how a map's sidecar names its own weather.</summary>
    public static byte Find(string name)
    {
        for (int i = 0; i < Stories.Length; i++)
            if (string.Equals(Stories[i].Name, name, StringComparison.OrdinalIgnoreCase)) return (byte)i;
        return WeatherKey.None;
    }

    /// <summary>The wind (m/s) whose sea runs under the whole story, however light the mission's own wind is.</summary>
    public static float SeaWind(int story) => story == (int)StoryKind.Monsoon ? 21f : 0f;

    public static float Share(int story, WeatherRegimeType cls)
    {
        float near = 0f, total = 0f;
        foreach (SegmentDef seg in Stories[story].Segments)
        {
            float len = 0.5f * (seg.MinKm + seg.MaxKm);
            total += len;
            foreach (int sky in seg.Pool)
                if (Math.Abs((int)SkyLibrary.ClassOf(sky - 1) - (int)cls) <= 1) { near += len; break; }
        }
        return total > 0f ? near / total : 0f;
    }

    public static float Weight(int story, WeatherRegimeType cls) => 1f + 4f * Share(story, cls);

    public static int Pick(int[] candidates, WeatherRegimeType cls, float roll, byte climate = 0)
    {
        float total = 0f;
        foreach (int s in candidates) total += Weight(s, cls) * WeatherClimate.StoryBias(climate, s);
        float at = roll * total;
        int last = (int)StoryKind.HighPressure;
        foreach (int s in candidates)
        {
            float weight = Weight(s, cls) * WeatherClimate.StoryBias(climate, s);
            if (weight <= 0f) continue;
            last = s;
            at -= weight;
            if (at < 0f) return s;
        }
        return last;
    }

    public static readonly int[] FrontStories = { (int)StoryKind.FrontalSystem, (int)StoryKind.ColdFront, (int)StoryKind.Occluded };
    public static readonly int[] AllStories = { 0, 1, 2, 3, 4 };
}

internal enum MarkerKind : byte { Warm = 0, Cold = 1, Squall = 2, Occluded = 3 }

internal struct LineEffect
{
    public float Rain;
    public float Gust, VeerDegrees, QnhDip;
}

internal readonly struct TapeMarker
{
    public TapeMarker(MarkerKind kind, float s, float strength, int boundary)
    { Kind = kind; S = s; Strength = strength; Boundary = boundary; }

    public readonly MarkerKind Kind;
    public readonly float S, Strength;
    public readonly int Boundary;
}

internal static class FrontLine
{
    public const float Reach = 60000f;
    public const float QnhDipHpa = 3f;

    private static readonly float[] RainTable = { 4f, 18f, 30f, 6f }, WidthTable = { 3000f, 2400f, 3900f, 3000f },
        GustTable = { 2f, 8f, 14f, 4f }, VeerTable = { 20f, 40f, 50f, 25f }, BiasTable = { 0f, 0.6f, 0.9f, 0.4f };

    public static float PeakRain(MarkerKind kind) => RainTable[(int)kind];
    public static float Sigma(MarkerKind kind) => WidthTable[(int)kind];
    public static float PeakGust(MarkerKind kind) => GustTable[(int)kind];
    public static float PeakVeer(MarkerKind kind) => VeerTable[(int)kind];
    public static float ConvectiveBias(MarkerKind kind) => BiasTable[(int)kind];
    public static float MinSegmentMetres(MarkerKind kind) => kind == MarkerKind.Cold || kind == MarkerKind.Squall ? 20000f : 12000f;

    public static LineEffect Line(MarkerKind kind, float d)
    {
        var e = new LineEffect();
        float sigma = Sigma(kind);
        if (!(Math.Abs(d) < Reach)) return e;
        e.Rain = PeakRain(kind) * WeatherMath.Gauss(d, sigma);
        e.Gust = PeakGust(kind) * WeatherMath.Gauss(d, 2f * sigma);
        e.VeerDegrees = PeakVeer(kind) * WeatherMath.Gauss(d, 3f * sigma);
        e.QnhDip = QnhDipHpa * WeatherMath.Gauss(d, 15000f);
        return e;
    }

    public static float BeadShape(float dKm) =>
        WeatherMath.Smoothstep(-10f, 0f, dKm) * (1f - WeatherMath.Smoothstep(15f, 30f, dKm));

    public static float Bias(MarkerKind kind, float dMetres) => ConvectiveBias(kind) * BeadShape(dMetres * 0.001f);
}

internal sealed class MarkerSet
{
    public static readonly MarkerSet Empty = new MarkerSet(Array.Empty<TapeMarker>());

    public MarkerSet(TapeMarker[] markers) { Items = markers ?? Array.Empty<TapeMarker>(); }

    public TapeMarker[] Items { get; }
    public int Count => Items.Length;

    public float Distance(int index, float s, float slope) => (s - Items[index].S) / (float)Math.Sqrt(1f + slope * slope);

    public float BiasAt(float s, in TapeFrame frame, float x, float z)
    {
        float bias = 0f, slope = 0f;
        bool haveSlope = false;
        for (int i = 0; i < Items.Length; i++)
        {
            if (Math.Abs(s - Items[i].S) > 80000f) continue;
            if (!haveSlope) { slope = frame.MeanderSlope(frame.Across(x, z)); haveSlope = true; }
            bias += FrontLine.Bias(Items[i].Kind, Distance(i, s, slope)) * Items[i].Strength;
        }
        return bias;
    }
}

internal enum WeatherScenario { HurricaneEye, SquallAssault, MountainWave, SeaFog, FrontalPassage, ResetAll }

internal static class WeatherScenarios
{
    public static WeatherKey Apply(WeatherScenario scenario, WeatherKey basis, bool hasCamera,
        float x, float z, float forwardX, float forwardZ)
    {
        byte story = WeatherKey.None, pin = WeatherKey.None, sets = 0, local = (byte)(basis.Sets & Superstructures.LocalStormSet);
        float ahead = -1f;
        switch (scenario)
        {
            case WeatherScenario.HurricaneEye: pin = 43; sets = Superstructures.StormEyeSet; ahead = 0f; break;
            case WeatherScenario.SquallAssault: story = (byte)StoryKind.ColdFront; sets = Superstructures.SquallLineSet | Superstructures.SupercellSet; break;
            case WeatherScenario.MountainWave: pin = 7; sets = Superstructures.LenticularSet; ahead = 25000f; break;
            case WeatherScenario.SeaFog: pin = 0; sets = Superstructures.FogBankSet; break;
            case WeatherScenario.FrontalPassage: story = (byte)StoryKind.FrontalSystem; break;
            case WeatherScenario.ResetAll: // the map's own story, wave clouds or fog
                story = WeatherClimate.Story(WeatherClimate.Local);
                sets = WeatherClimate.Sets(basis.Climate, basis.Seed, basis.MissionClass);
                local = 0;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        return AnchorAhead(basis.With(story, pin, (byte)(sets | local)), ahead, hasCamera, x, z, forwardX, forwardZ).Rebased(basis.Epoch, false);
    }

    // A template pins its sky and raises its own structure ahead of the camera; any other drops a structure the last one raised.
    // The climate's own sets (an alpine map's wave clouds, a cold sea's fog) stay under every sky, and local storms stay as the user
    // or the seed set them.
    public static WeatherKey PinTemplate(byte sky, WeatherKey basis, bool hasCamera, float x, float z, float forwardX, float forwardZ)
    {
        SkyDef def = SkyLibrary.Get(sky);
        int own = WeatherClimate.Sets(basis.Climate, basis.Seed, basis.MissionClass) & ~Superstructures.LocalStormSet;
        WeatherKey keyed = basis.WithSkyPin(sky).WithSets((byte)(own | (basis.Sets & Superstructures.LocalStormSet) | def.Sets));
        return AnchorAhead(keyed, def.Sets != 0 ? def.Ahead : -1f, hasCamera, x, z, forwardX, forwardZ);
    }

    // ahead metres in front of the camera along its flat heading (0: around it); no anchor without a camera or with ahead < 0.
    private static WeatherKey AnchorAhead(WeatherKey key, float ahead, bool hasCamera, float x, float z, float forwardX, float forwardZ)
    {
        float length = (float)Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
        if (length < 0.001f) { forwardX = 0f; forwardZ = 1f; length = 1f; }
        return hasCamera && ahead >= 0f
            ? key.WithAnchor(x + forwardX / length * ahead, z + forwardZ / length * ahead)
            : key.WithoutAnchor();
    }
}
