using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal sealed class NoiseXform
{
    public const int Low = 0, Mid = 1, High = 2, MidAligned = 4, HighAligned = 5, Layers = 6;
    public const float MaxOffset = 100000f;

    public static readonly NoiseXform Identity = new NoiseXform();

    private readonly float[] m = new float[Layers * 4];

    private NoiseXform()
    {
        for (int layer = 0; layer < Layers; layer++) m[layer * 4] = 1f;
        StreetSpacing = 3000f;
    }

    public NoiseXform(uint layoutSeed)
    {
        LayoutSeed = layoutSeed;
        for (int layer = 0; layer < Layers; layer++)
        {
            float angle = layer >= MidAligned ? 0f : WeatherMath.Hash01(layoutSeed, 0x70, layer) * 2f * (float)Math.PI;
            m[layer * 4] = (float)Math.Cos(angle);
            m[layer * 4 + 1] = (float)Math.Sin(angle);
            m[layer * 4 + 2] = WeatherMath.HashRange(layoutSeed, 0x71, layer, 0, 0f, MaxOffset);
            m[layer * 4 + 3] = WeatherMath.HashRange(layoutSeed, 0x72, layer, 0, 0f, MaxOffset);
        }
        StreetSpacing = WeatherMath.HashRange(layoutSeed, 0x73, 0, 0, 2500f, 4000f);
        StreetPhase = WeatherMath.Hash01(layoutSeed, 0x74) * 2f * (float)Math.PI;
    }

    public uint LayoutSeed { get; }
    public float StreetSpacing { get; }
    public float StreetPhase { get; }

    public float Cos(int layer) => m[layer * 4];
    public float Sin(int layer) => m[layer * 4 + 1];
    public float OffsetX(int layer) => m[layer * 4 + 2];
    public float OffsetZ(int layer) => m[layer * 4 + 3];

    public void Apply(float x, float z, int layer, out float nx, out float nz)
    {
        int i = layer * 4;
        nx = m[i] * x - m[i + 1] * z + m[i + 2];
        nz = m[i + 1] * x + m[i] * z + m[i + 3];
    }
}

internal readonly struct TapeFrame
{
    public const float MinWavelengthPerAmplitude = 8.1f;

    public TapeFrame(float headingDeg, float offsetMetres, float amplitude = 0f, float wavelength = 100000f, float phase = 0f,
        NoiseXform noise = null)
    {
        WeatherMath.HeadingToVector(headingDeg, out UX, out UZ);
        Offset = offsetMetres;
        Amplitude = amplitude;
        Wavelength = Math.Max(wavelength, MinWavelengthPerAmplitude * amplitude);
        Phase = phase;
        this.noise = noise;
    }

    public readonly float UX, UZ, Offset, Amplitude, Wavelength, Phase;
    private readonly NoiseXform noise;

    public NoiseXform Noise => noise ?? NoiseXform.Identity;

    public void ToTape(float x, float z, out float qx, out float qz)
    {
        qx = x + UX * Offset;
        qz = z + UZ * Offset;
    }

    public void FromTape(float qx, float qz, out float x, out float z)
    {
        x = qx - UX * Offset;
        z = qz - UZ * Offset;
    }

    public float STape(float qx, float qz) => qx * UX + qz * UZ + Meander(-qx * UZ + qz * UX);
    public void NoiseXZ(float x, float z, int layer, out float nx, out float nz) => Noise.Apply(x, z, layer, out nx, out nz);

    public float Meander(float across)
    {
        if (Amplitude == 0f) return 0f;
        float f = 2f * (float)Math.PI * across / Wavelength + Phase;
        return Amplitude * ((float)Math.Sin(f) + 0.35f * (float)Math.Sin(2.1f * f)) / 1.35f;
    }

    public float MeanderSlope(float across)
    {
        if (Amplitude == 0f) return 0f;
        float f = 2f * (float)Math.PI * across / Wavelength + Phase;
        return Amplitude * (float)(2.0 * Math.PI / Wavelength) * ((float)Math.Cos(f) + 0.735f * (float)Math.Cos(2.1f * f)) / 1.35f;
    }

    public float Across(float x, float z) => -x * UZ + z * UX;
    public float S(float x, float z) => x * UX + z * UZ + Offset + Meander(-x * UZ + z * UX);
}

/// <summary>
/// The weather tape as a table of sky rows at even spacing along the wind, ready for sampling and for upload to the cloud
/// shader, with the height span of the middle and high cloud.
/// </summary>
internal sealed class BakedTape
{
    public const int FullTexels = 4096;
    public const float SpanMetres = 3000000f;

    private readonly float[] scratch = new float[SkyColumns.Count];
    private readonly byte[] genus;
    private readonly float texelMetres;

    public BakedTape(int texels)
    {
        if (texels < 1 || texels > FullTexels) throw new ArgumentOutOfRangeException(nameof(texels));
        Texels = texels;
        Data = new float[texels * SkyColumns.Count];
        genus = new byte[texels];
        texelMetres = SpanMetres / texels;
    }

    public int Texels { get; }
    public float[] Data { get; }
    public bool IsConstant => Texels == 1;
    public float TexelMetres => texelMetres;
    public float DeckAltitude { get; set; } = 1700f;
    public int Revision { get; private set; }
    public bool MidPresent { get; private set; }
    public bool HighPresent { get; private set; }
    public float MidChord0 { get; private set; }
    public float MidChord1 { get; private set; }
    public float HighChord0 { get; private set; }
    public float HighChord1 { get; private set; }
    public float MidChordRatio { get; private set; }
    public float HighChordRatio { get; private set; }

    public SkyParams Texel(int index) => SkyColumns.Read(Data, index * SkyColumns.Count);
    public void SetTexel(int index, in SkyParams sky) => SkyColumns.Write(sky, Data, index * SkyColumns.Count);

    public void SetTexel(int index, in SkyParams sky, LowGenus lowGenus)
    {
        SetTexel(index, sky);
        genus[index] = (byte)lowGenus;
    }

    public LowGenus GenusAt(int index) => (LowGenus)genus[index];

    public void SetConstant(in SkyParams sky, LowGenus lowGenus = LowGenus.Humilis)
    {
        if (Texels != 1) throw new InvalidOperationException("SetConstant needs a one-texel tape");
        SkyColumns.Write(sky, scratch, 0);
        bool same = genus[0] == (byte)lowGenus;
        for (int i = 0; same && i < scratch.Length; i++)
            if (scratch[i] != Data[i]) same = false;
        if (same) return;
        Array.Copy(scratch, Data, scratch.Length);
        genus[0] = (byte)lowGenus;
        Finish();
    }

    public void Finish()
    {
        Revision++;
        Scan(0, out bool midPresent, out float mid0, out float mid1, out float midRatio);
        Scan(1, out bool highPresent, out float high0, out float high1, out float highRatio);
        MidPresent = midPresent; MidChord0 = mid0; MidChord1 = mid1; MidChordRatio = midRatio;
        HighPresent = highPresent; HighChord0 = high0; HighChord1 = high1; HighChordRatio = highRatio;
    }

    private void Scan(int layer, out bool present, out float chord0, out float chord1, out float ratio)
    {
        present = false; chord0 = 0f; chord1 = 0f; ratio = 0f;
        float lo = float.MaxValue, hi = float.MinValue, thin = float.MaxValue;

        int column = layer == 0 ? SkyColumns.MidBaseAt : SkyColumns.HighBaseAt;
        for (int i = 0; i < Texels; i++)
        {
            int at = i * SkyColumns.Count + column;
            if (!(Data[at + 2] >= SkyLayer.PresentCover)) continue;
            present = true;
            lo = Math.Min(lo, Data[at]);
            hi = Math.Max(hi, Data[at] + Data[at + 1]);
            thin = Math.Min(thin, Data[at + 1]);
        }
        if (!present) return;
        chord0 = lo; chord1 = hi;
        ratio = thin > 0f ? (hi - lo) / thin : float.PositiveInfinity;
    }
}

internal readonly struct TapeSampler
{
    private readonly BakedTape tape;

    public TapeSampler(BakedTape tape) { this.tape = tape; }

    public static TapeSampler Constant(in SkyParams sky, LowGenus lowGenus = LowGenus.Humilis)
    {
        var baked = new BakedTape(1);
        baked.SetConstant(sky, lowGenus);
        return new TapeSampler(baked);
    }

    public LowGenus GenusAt(float s)
    {
        if (float.IsNaN(s) || tape.Texels == 1) return tape.GenusAt(0);
        int i = (int)Math.Max(0f, Math.Min(tape.Texels - 1, (float)Math.Floor(s / tape.TexelMetres)));
        return tape.GenusAt(i);
    }

    public BakedTape Tape => tape;
    public bool IsValid => tape != null;
    public bool IsConstant => tape != null && tape.IsConstant;

    public SkyParams At(float s)
    {
        Locate(s, out int at0, out int at1, out float f);
        float[] d = tape.Data;
        if (at0 == at1) return SkyColumns.Read(d, at0);
        SkyParams row = SkyColumns.ReadBlend(d, at0, at1, f);
        row.CumulusLevel = f < 0.5f ? d[at0 + SkyColumns.CumulusLevelAt] : d[at1 + SkyColumns.CumulusLevelAt];
        return row;
    }

    public void Locate(float s, out int at0, out int at1, out float f)
    {
        if (float.IsNaN(s)) s = 0f;
        int n = tape.Texels;
        if (n == 1) { at0 = at1 = 0; f = 0f; return; }
        float u = s / tape.TexelMetres - 0.5f;
        float floor = (float)Math.Floor(u);
        f = u - floor;
        float last = n - 1;
        at0 = (int)Math.Max(0f, Math.Min(last, floor)) * SkyColumns.Count;
        at1 = (int)Math.Max(0f, Math.Min(last, floor + 1f)) * SkyColumns.Count;
    }

    public float Column(int column, int at0, int at1, float f)
    {
        float[] d = tape.Data;
        float a = d[at0 + column];
        return at0 == at1 ? a : SkyColumns.L(a, d[at1 + column], f);
    }

    public float Level(int at0, int at1, float f) =>
        tape.Data[(at0 == at1 || f < 0.5f ? at0 : at1) + SkyColumns.CumulusLevelAt];
}

internal sealed class TapeFixture
{
    public TapeFixture(BakedTape tape, TapeFrame frame) { Sampler = new TapeSampler(tape); Frame = frame; }
    public TapeSampler Sampler { get; }
    public TapeFrame Frame { get; }
}

internal readonly struct TapeInputs
{
    public TapeInputs(uint seed, byte story, byte skyPin, byte layoutSalt, byte missionClass, float openingBase, uint id, byte climate = 0)
    { Seed = seed; Story = story; SkyPin = skyPin; LayoutSalt = layoutSalt; MissionClass = missionClass; OpeningBase = openingBase; Id = id; Climate = WeatherClimate.Clean(climate); }

    public readonly uint Seed, Id;
    public readonly byte Story, SkyPin, LayoutSalt, MissionClass;
    public readonly byte Climate;
    public readonly float OpeningBase;

    public static TapeInputs From(WeatherKey k) => new TapeInputs(k.Seed, k.Story, k.SkyPin, k.LayoutSalt, k.MissionClass, Quantised(k.OpeningBase), k.TapeId, k.Climate);

    private static float Quantised(float openingBase) =>
        (float)(Math.Round(openingBase / WeatherKey.OpeningBaseStep, MidpointRounding.AwayFromZero) * WeatherKey.OpeningBaseStep);

    public uint LayoutSeed => Deterministic.Hash((int)Seed, LayoutSalt, 0x4C41, 0x5EED);
}

internal readonly struct TapeKeyframe
{
    public TapeKeyframe(float s, float width, in SkyParams sky, LowGenus genus, bool hasLow, int skyIndex, int segment)
    { S = s; Width = width; Sky = sky; Genus = genus; HasLow = hasLow; SkyIndex = skyIndex; Segment = segment; }

    public readonly float S, Width;
    public readonly SkyParams Sky;
    public readonly LowGenus Genus;
    public readonly bool HasLow;
    public readonly int SkyIndex, Segment;
    public float RampStart => S - 0.5f * Width;
    public float RampEnd => S + 0.5f * Width;
}

internal readonly struct TapeSegment
{
    public TapeSegment(string label, Role role, WeatherRegimeType cls, float s0, float s1, int story, int firstKeyframe)
    { Label = label; Role = role; Class = cls; S0 = s0; S1 = s1; Story = story; FirstKeyframe = firstKeyframe; }
    public readonly string Label;
    public readonly Role Role;
    public readonly WeatherRegimeType Class;
    public readonly float S0, S1;
    public readonly int Story, FirstKeyframe;
}

internal readonly struct TapeFront
{
    public TapeFront(int story, float sLead, float sMain, int marker) { Story = story; SLead = sLead; SMain = sMain; Marker = marker; }
    public readonly int Story, Marker;
    public readonly float SLead, SMain;
    public float Dpre => SMain - SLead;
}

/// <summary>
/// The seeded strip of skies, stages and fronts that drifts over the map along the wind; generates it from a weather key
/// and keeps the last few for reuse.
/// </summary>
internal sealed class WeatherTape
{
    public const float SpanMetres = BakedTape.SpanMetres;
    public const int MaxKeyframes = 256;
    public const float OpeningRunMinMetres = 250000f, TailMinMetres = 300000f;

    private BakedTape baked;
    private readonly object bakeLock = new object();

    private WeatherTape(TapeInputs inputs) { Inputs = inputs; }

    public TapeInputs Inputs { get; private set; }
    public TapeKeyframe[] Keyframes { get; private set; }
    public TapeSegment[] Segments { get; private set; }
    public TapeFront[] Fronts { get; private set; }
    public MarkerSet Markers { get; private set; }
    public float MeanderAmplitude { get; private set; }
    public float MeanderWavelength { get; private set; }
    public float MeanderPhase { get; private set; }
    public float OpeningEnd { get; private set; }
    public bool OpensWithFront { get; private set; }
    public bool HasFront => Fronts.Length > 0;
    public WeatherRegimeType OpeningClass { get; private set; }

    public BakedTape Baked { get { lock (bakeLock) return baked ??= TapeBaker.Bake(this); } }

    public int SkyIndexAt(float s)
    {
        int ramp = TapeBaker.RampAt(Keyframes, s);
        int k = ramp >= 0 ? (s < Keyframes[ramp].S ? ramp - 1 : ramp) : TapeBaker.PlateauAt(Keyframes, s);
        return Keyframes[k].SkyIndex;
    }

    public TapeFrame Frame(float headingDeg, float offsetMetres, NoiseXform noise = null) =>
        new TapeFrame(headingDeg, offsetMetres, MeanderAmplitude, MeanderWavelength, MeanderPhase, noise);

    private static readonly List<WeatherTape> Cache = new List<WeatherTape>();

    public static WeatherTape For(WeatherKey key)
    {
        lock (Cache)
        {
            for (int i = 0; i < Cache.Count; i++)
                if (Cache[i].Inputs.Id == key.TapeId)
                {
                    WeatherTape hit = Cache[i];
                    if (i == 0) return hit;
                    Cache.RemoveAt(i);
                    Cache.Insert(0, hit);
                    return hit;
                }
        }
        WeatherTape made = Generate(TapeInputs.From(key));
        lock (Cache)
        {
            for (int i = 0; i < Cache.Count; i++)
                if (Cache[i].Inputs.Id == key.TapeId) return Cache[i];
            Cache.Insert(0, made);
            if (Cache.Count > 4) Cache.RemoveAt(Cache.Count - 1);
        }
        return made;
    }

    private struct Block
    {
        public int Sky;
        public float Km;
        public int Segment;
        public bool Lead, Main;
        public MarkerKind? Marker;
        public float MarkerStrength;
    }

    private struct SegmentRow { public string Label; public Role Role; public int Story; public int FirstBlock; }

    public static WeatherTape Generate(TapeInputs inputs)
    {
        var tape = new WeatherTape(inputs);
        uint layout = inputs.LayoutSeed;
        uint root = unchecked((uint)Deterministic.Hash((int)inputs.Seed, inputs.LayoutSalt, inputs.MissionClass, 0x7A9E));
        float U(int a, int b = 0, int c = 0) => WeatherMath.Hash01(root, a, b, c);

        tape.MeanderAmplitude = WeatherMath.HashRange(layout, 0x3A1, 0, 0, 6000f, 14000f);
        tape.MeanderWavelength = Math.Max(WeatherMath.HashRange(layout, 0x3A2, 0, 0, 70000f, 130000f), TapeFrame.MinWavelengthPerAmplitude * tape.MeanderAmplitude);
        tape.MeanderPhase = WeatherMath.Hash01(layout, 0x3A3) * 2f * (float)Math.PI;

        bool pinnedSky = inputs.SkyPin < SkyLibrary.Count;
        bool pinnedStory = !pinnedSky && inputs.Story < WeatherStories.Count;
        WeatherRegimeType cls = inputs.MissionClass < WeatherKey.ClassCount ? (WeatherRegimeType)inputs.MissionClass : NoClass(inputs.Seed);

        byte climate = inputs.Climate;
        if (cls == WeatherRegimeType.Storm && !WeatherClimate.Storms(climate)) cls = WeatherRegimeType.Overcast;
        tape.OpeningClass = cls;

        var blocks = new List<Block>(128);
        var segments = new List<SegmentRow>(64);
        int openingSky = -1;

        if (pinnedSky) blocks.Add(new Block { Sky = inputs.SkyPin, Km = 3000f });
        else
        {
            if (!pinnedStory)
            {
                openingSky = SkyLibrary.PickOpening(cls, root);
                blocks.Add(new Block { Sky = openingSky, Km = 250f + 30f * U(1), Segment = 0 });
                segments.Add(new SegmentRow { Label = "OPENING", Role = Role.None, Story = -1, FirstBlock = 0 });
            }
            int story = pinnedStory ? inputs.Story
                : WeatherStories.Pick(cls == WeatherRegimeType.Clear || cls == WeatherRegimeType.Fair ? WeatherStories.FrontStories : WeatherStories.AllStories, cls, U(2), climate);
            tape.OpensWithFront = WeatherStories.Get(story).BearsFront && (pinnedStory || cls == WeatherRegimeType.Clear || cls == WeatherRegimeType.Fair);
            for (int round = 0; round < 64; round++)
            {
                float cursor = 0f;
                foreach (Block b in blocks) cursor += b.Km;
                if (cursor >= (pinnedStory ? 3000f : 3000f - TailMinMetres * 0.001f) || blocks.Count >= MaxKeyframes - 40) break;
                if (round > 0 && !pinnedStory)
                {
                    WeatherRegimeType previous = SkyLibrary.ClassOf(blocks[blocks.Count - 1].Sky);
                    story = WeatherStories.Pick(WeatherStories.AllStories, previous, U(3, round), climate);
                }
                AppendStory(blocks, segments, story, skipFirst: round == 0 && !pinnedStory && WeatherStories.Get(story).Segments[0].OpeningCandidate, round, U, root, climate);
            }
            if (!pinnedStory)
            {
                float run = 0f;
                int keep = 0;
                while (keep < blocks.Count && run < 2600f) run += blocks[keep++].Km;
                blocks.RemoveRange(keep, blocks.Count - keep);
                if (run > 2600f) { Block last = blocks[keep - 1]; last.Km -= run - 2600f; blocks[keep - 1] = last; }
                segments.RemoveAll(r => r.FirstBlock >= keep);
                AppendStory(blocks, segments, (int)StoryKind.HighPressure, false, 99, U, root, climate);
                blocks.Add(new Block { Sky = 7, Km = 60f + 60f * U(4), Segment = segments.Count - 1 });
            }
        }

        tape.Build(blocks, segments, pinnedStory, openingSky >= 0);
        return tape;
    }

    private static WeatherRegimeType NoClass(uint seed)
    {
        float roll = WeatherMath.Hash01(seed, 7, 1);
        if (roll < 0.20f) return WeatherRegimeType.Clear;
        if (roll < 0.55f) return WeatherRegimeType.Fair;
        if (roll < 0.80f) return WeatherRegimeType.Scattered;
        if (roll < 0.92f) return WeatherRegimeType.Broken;
        return WeatherRegimeType.Overcast;
    }

    private static void AppendStory(List<Block> blocks, List<SegmentRow> segments, int story, bool skipFirst, int round, Func<int, int, int, float> u, uint root, byte climate)
    {
        StoryDef def = WeatherStories.Get(story);
        bool storms = WeatherClimate.Storms(climate);
        for (int j = 0; j < def.Segments.Length; j++)
        {
            if (j == 0 && skipFirst) continue;
            SegmentDef seg = def.Segments[j];
            int row = segments.Count;
            segments.Add(new SegmentRow { Label = seg.Label, Role = seg.Role, Story = story, FirstBlock = blocks.Count });
            float km = Scalar.Lerp(seg.MinKm, seg.MaxKm, u(10 + round, j, story));
            int n = seg.StepKm > 0f ? Math.Max(1, (int)Math.Round(km / seg.StepKm)) : 1;
            int previous = -1;
            for (int b = 0; b < n; b++)
            {
                int sky;
                if (seg.Progressive) sky = seg.Pool[Math.Min(seg.Pool.Length - 1, (int)((long)b * seg.Pool.Length / n))];
                else
                {
                    int at = (int)(u(20 + round, j * 8 + b, story) * seg.Pool.Length);
                    if (at >= seg.Pool.Length) at = seg.Pool.Length - 1;
                    if (seg.Pool.Length > 1 && seg.Pool[at] == previous) at = (at + 1) % seg.Pool.Length;
                    sky = seg.Pool[at];
                }
                previous = sky;

                if (!storms && SkyLibrary.ClassOf(sky - 1) == WeatherRegimeType.Storm)
                    sky = SkyLibrary.PickOpening(WeatherRegimeType.Overcast, Deterministic.Hash((int)root, 20 + round, j * 8 + b, story)) + 1;
                var block = new Block { Sky = sky - 1, Km = km / n, Segment = row };
                if (b == 0)
                {
                    block.Lead = seg.Lead; block.Main = seg.Main;
                    if (seg.Marker.HasValue)
                    {
                        MarkerKind kind = seg.Marker.Value == MarkerKind.Cold && seg.SquallAllowed && sky == 37 ? MarkerKind.Squall : seg.Marker.Value;
                        block.Marker = kind;
                        float roll = u(30 + round, j, story);
                        block.MarkerStrength = roll < 0.5f ? 1f : Scalar.Lerp(0.7f, 1f, u(31 + round, j, story));
                    }
                }
                blocks.Add(block);
            }
        }
    }

    private void Build(List<Block> blocks, List<SegmentRow> segmentRows, bool pinnedStory, bool hasRun)
    {
        int n = blocks.Count;
        uint root = unchecked((uint)Deterministic.Hash((int)Inputs.Seed, Inputs.LayoutSalt, Inputs.MissionClass, 0x7A9E));
        var skies = new SkyParams[n];

        float start = 0f;
        for (int i = 0; i < n; i++)
        {
            bool inOpening = Inputs.SkyPin < SkyLibrary.Count || (hasRun ? i == 0 : pinnedStory && start < OpeningRunMinMetres * 0.001f);
            float openingBase = inOpening ? Inputs.OpeningBase : 0f;
            uint seed = Inputs.SkyPin < SkyLibrary.Count ? unchecked(Inputs.Seed ^ (Inputs.LayoutSalt * 0x9E3779B1u)) : unchecked((uint)Deterministic.Hash((int)root, i, 0x1A5E));
            skies[i] = hasRun && i == 0 ? SkyLibrary.OpeningInstance(blocks[i].Sky, seed, openingBase, out _) : SkyLibrary.Instance(blocks[i].Sky, seed, openingBase);
            start += blocks[i].Km;
        }

        var width = new float[n + 1];
        for (int i = 1; i < n; i++)
            width[i] = RampWidth.Metres(skies[i - 1], skies[i], blocks[i].Marker.HasValue ? FrontLine.PeakRain(blocks[i].Marker.Value) : 0f);
        var at = new float[n + 1];
        for (int i = 0; i < n; i++)
        {
            float min = Math.Max(RampWidth.MinMetres, 0.5f * (width[i] + width[i + 1]));
            if (blocks[i].Marker.HasValue) min = Math.Max(min, FrontLine.MinSegmentMetres(blocks[i].Marker.Value));
            if (i + 1 < n && blocks[i + 1].Marker.HasValue) min = Math.Max(min, FrontLine.MinSegmentMetres(blocks[i + 1].Marker.Value));
            float length = Math.Max(blocks[i].Km * 1000f, min);
            if (i == 0 && hasRun) length = Math.Max(length, OpeningRunMinMetres);
            at[i + 1] = at[i] + length;
        }

        int count = 0;
        while (count < n && (count == 0 || at[count] < SpanMetres) && count < MaxKeyframes) count++;
        var frames = new TapeKeyframe[count];
        var markers = new List<TapeMarker>(16);
        var fronts = new List<TapeFront>(16);
        var segs = new List<TapeSegment>(64);
        int story = -1;
        float pendingLead = float.NaN;
        int pendingMarker = -1;
        for (int i = 0; i < count; i++)
        {
            SkyDef def = SkyLibrary.Get(blocks[i].Sky);
            frames[i] = new TapeKeyframe(i == 0 ? 0f : at[i], i == 0 ? 0f : width[i], skies[i], def.Genus.Genus, def.HasLow, blocks[i].Sky, blocks[i].Segment);
            if (blocks[i].Marker.HasValue) { markers.Add(new TapeMarker(blocks[i].Marker.Value, at[i], blocks[i].MarkerStrength, i)); pendingMarker = markers.Count - 1; }
            if (blocks[i].Lead && i > 0)
            {
                pendingLead = at[i] - 0.5f * width[i];
                story = segmentRows.Count > blocks[i].Segment ? segmentRows[blocks[i].Segment].Story : -1;
                if (!blocks[i].Main) fronts.Add(new TapeFront(story, pendingLead, float.NaN, -1));
            }
            if (blocks[i].Main)
            {
                float main = at[i] - 0.5f * width[i];
                if (blocks[i].Lead && i > 0) fronts.Add(new TapeFront(story, main, main, pendingMarker));
                else if (fronts.Count > 0 && float.IsNaN(fronts[fronts.Count - 1].SMain)) fronts[fronts.Count - 1] = new TapeFront(fronts[fronts.Count - 1].Story, fronts[fronts.Count - 1].SLead, main, -1);
            }
        }

        fronts.RemoveAll(f => float.IsNaN(f.SMain));

        for (int f = 0; f < fronts.Count; f++)
        {
            int m = -1;
            for (int k = 0; k < markers.Count && m < 0; k++) if (markers[k].S >= fronts[f].SMain) m = k;
            fronts[f] = new TapeFront(fronts[f].Story, fronts[f].SLead, fronts[f].SMain, m);
        }
        for (int r = 0; r < segmentRows.Count; r++)
        {
            int first = segmentRows[r].FirstBlock;
            if (first >= count) break;
            int last = r + 1 < segmentRows.Count ? Math.Min(count, segmentRows[r + 1].FirstBlock) : count;
            segs.Add(new TapeSegment(segmentRows[r].Label, segmentRows[r].Role, SkyLibrary.ClassOf(blocks[first].Sky), first == 0 ? 0f : at[first], last < n ? at[last] : SpanMetres,
                segmentRows[r].Story, first));
        }
        if (segs.Count == 0) segs.Add(new TapeSegment("SKY", Role.None, SkyLibrary.ClassOf(blocks[0].Sky), 0f, SpanMetres, -1, 0));
        Keyframes = frames;
        Markers = markers.Count == 0 ? MarkerSet.Empty : new MarkerSet(markers.ToArray());
        Fronts = fronts.ToArray();
        Segments = segs.ToArray();
        OpeningEnd = hasRun && count > 1 ? at[1] : 0f;
    }
}

/// <summary>
/// Fills the evenly spaced sky table from the weather tape's keyframes, blending smoothly between neighbouring skies, and
/// picks a typical cloud deck height for the whole strip.
/// </summary>
internal static class TapeBaker
{
    public const float DefaultDeckAltitude = 1700f;

    public static BakedTape Bake(WeatherTape tape)
    {
        TapeKeyframe[] k = tape.Keyframes;
        var baked = new BakedTape(BakedTape.FullTexels);

        int rampFrom = 1, plateauFrom = 0;
        int coverBits = 0, capacityBits = 0;
        float level = 0f;
        bool haveLevel = false;

        int endsOf = -1;
        SkyParams endA = default, endB = default;
        for (int i = 0; i < baked.Texels; i++)
        {
            float s = (i + 0.5f) * baked.TexelMetres;
            int ramp = RampAt(k, s, ref rampFrom);
            SkyParams row;
            LowGenus genus;
            if (ramp > 0)
            {
                float t = WeatherMath.Smoothstep(k[ramp].RampStart, k[ramp].RampEnd, s);
                if (endsOf != ramp) { SkyParams.LerpEnds(k[ramp - 1].Sky, k[ramp].Sky, out endA, out endB); endsOf = ramp; }
                row = SkyParams.LerpBetween(endA, endB, t);
                genus = t < 0.5f ? k[ramp - 1].Genus : k[ramp].Genus;
            }
            else
            {
                int plateau = PlateauAt(k, s, ref plateauFrom);
                row = k[plateau].Sky;
                genus = k[plateau].Genus;
            }
            int cb = BitConverter.SingleToInt32Bits(row.CumulusCover), kb = BitConverter.SingleToInt32Bits(row.CapacityCover);
            if (!haveLevel || cb != coverBits || kb != capacityBits)
            {
                level = CumulusLevels.For(row.CumulusCover, row.CapacityCover);
                coverBits = cb; capacityBits = kb; haveLevel = true;
            }
            row.CumulusLevel = level;
            baked.SetTexel(i, row, genus);
        }
        baked.Finish();
        baked.DeckAltitude = DeckAltitude(k);
        return baked;
    }

    public static int RampAt(TapeKeyframe[] k, float s)
    {
        int from = 1;
        return RampAt(k, s, ref from);
    }

    public static int RampAt(TapeKeyframe[] k, float s, ref int from)
    {
        for (int i = from; i < k.Length; i++)
        {
            if (s < k[i].RampStart) return -1;
            if (s < k[i].RampEnd) return i;
            from = i + 1;
        }
        return -1;
    }

    public static int PlateauAt(TapeKeyframe[] k, float s)
    {
        int j = 0;
        return PlateauAt(k, s, ref j);
    }

    public static int PlateauAt(TapeKeyframe[] k, float s, ref int j)
    {
        while (j + 1 < k.Length && s >= k[j + 1].RampEnd) j++;
        return j;
    }

    public static float DeckAltitude(TapeKeyframe[] k)
    {
        var bases = new List<KeyValuePair<float, float>>();
        var depths = new List<KeyValuePair<float, float>>();
        for (int i = 0; i < k.Length; i++)
        {
            if (!k[i].HasLow) continue;
            float end = i + 1 < k.Length ? k[i + 1].S : WeatherTape.SpanMetres;
            float length = Math.Max(1f, end - k[i].S);
            bases.Add(new KeyValuePair<float, float>(k[i].Sky.CloudBase, length));
            depths.Add(new KeyValuePair<float, float>(SkyArchetypes.DeckTop(k[i].Sky) - k[i].Sky.CloudBase, length));
        }
        return bases.Count == 0 ? DefaultDeckAltitude : WeightedMedian(bases) + 0.4f * WeightedMedian(depths);
    }

    public static float WeightedMedian(List<KeyValuePair<float, float>> valueWeight)
    {
        valueWeight.Sort((a, b) => a.Key.CompareTo(b.Key));
        float total = 0f;
        foreach (var p in valueWeight) total += p.Value;
        float half = 0.5f * total, run = 0f;
        foreach (var p in valueWeight)
        {
            run += p.Value;
            if (run >= half) return p.Key;
        }
        return valueWeight[valueWeight.Count - 1].Key;
    }
}

internal static class TapeBounds
{
    public const float FarHalfWidth = 254000f;
    public const float TowerAllowance = 9000f;
    public const float RainLowering = 300f, MinBase = 250f, TowerCapFactor = 1.15f;
    // How far a vigorous column outgrows its row's top (FlightCloud.shader, boostedTop).
    public const float PlumeBoost = 720f;

    // lowTop: the highest the low clouds alone reach, which is all the 3D cache holds; the mid and high sheets are drawn without it.
    public static void Compute(BakedTape tape, float sCamera, float halfWidth, out float bottom, out float top, out float lowTop)
    {
        bottom = float.MaxValue; top = float.MinValue; lowTop = 0f;
        int first = (int)Math.Max(0, Math.Floor((sCamera - halfWidth) / tape.TexelMetres));
        int last = (int)Math.Min(tape.Texels - 1, Math.Ceiling((sCamera + halfWidth) / tape.TexelMetres));
        if (first > last) first = last = Math.Max(0, Math.Min(tape.Texels - 1, first));
        for (int i = first; i <= last; i++)
        {
            SkyParams row = tape.Texel(i);
            float pad = row.BaseVariation;
            float rowTop = pad + row.CloudBase + TowerCapFactor * Math.Max(280f, Math.Max(row.PuffDepth, row.DeckDepth)) + row.BaseWobble + (row.Anvil > 0.05f ? TowerAllowance : 0f);
            bool low = row.SheetCover > 0.02f || row.CumulusCover > 0.02f || row.Convective > 0.02f || row.HorizonCover > 0.02f;
            if (low) { bottom = Math.Min(bottom, Math.Max(MinBase, row.CloudBase - pad - RainLowering)); top = Math.Max(top, rowTop); lowTop = Math.Max(lowTop, rowTop + PlumeBoost); }
            if (row.Mid.Present) { bottom = Math.Min(bottom, row.Mid.Base); top = Math.Max(top, row.Mid.Top); }
            if (row.High.Present) { bottom = Math.Min(bottom, row.High.Base); top = Math.Max(top, row.High.Top); }
        }
        if (bottom > top) { bottom = 0f; top = 0f; }
    }
}

internal readonly struct OpeningPlan
{
    public OpeningPlan(float offset, float t1Minutes, float tmMinutes, bool front)
    { Offset = offset; T1Minutes = t1Minutes; TmMinutes = tmMinutes; Front = front; }
    public readonly float Offset, T1Minutes, TmMinutes;
    public readonly bool Front;
}

internal static class TapeOpening
{
    public static float T1High(float dpreMetres, float speed) => Math.Max(15f, Math.Min(35f, 75f - dpreMetres / Math.Max(1f, speed) / 60f));

    public static OpeningPlan Solve(WeatherTape tape, WeatherKey key, bool placeFront)
    {
        TapeInputs inputs = tape.Inputs;
        uint salt = unchecked((uint)Deterministic.Hash((int)inputs.Seed, inputs.LayoutSalt, inputs.MissionClass, 0x0FE1));
        float u1 = WeatherMath.Hash01(salt, 1), u2 = WeatherMath.Hash01(salt, 2);
        if (inputs.SkyPin < SkyLibrary.Count) return new OpeningPlan(u1 * 250000f, 0f, 0f, false);
        if (inputs.Story < WeatherStories.Count && !(placeFront && tape.OpensWithFront && tape.HasFront)) return new OpeningPlan(u1 * 100000f, 0f, 0f, false);
        if (placeFront && tape.OpensWithFront && tape.HasFront)
        {
            float v = Math.Max(1f, key.SystemSpeed);
            TapeFront f = tape.Fronts[0];
            bool cold = f.SMain == f.SLead;
            float t1 = cold ? Scalar.Lerp(30f, 60f, u1) : Scalar.Lerp(15f, T1High(f.Dpre, v), u1);
            float tm = cold ? t1 : t1 + f.Dpre / v / 60f;
            float centre = tape.Frame(key.HeadingDeg, 0f).Meander(0f);
            return new OpeningPlan(f.SLead - centre - v * 60f * t1, t1, tm, true);
        }

        float endRamp = tape.Keyframes.Length > 1 ? tape.Keyframes[1].Width : 0f;
        float room = Math.Max(0f, WeatherTape.OpeningRunMinMetres - tape.MeanderAmplitude - 0.5f * endRamp);
        return new OpeningPlan(u2 * room, 0f, 0f, false);
    }
}

internal static class TapeCuts
{
    public static WeatherKey Place(WeatherKey key) =>
        key.WithOffset(TapeOpening.Solve(WeatherTape.For(key), key, false).Offset);

    public static WeatherKey Reroll(WeatherKey key, float now) =>
        Place(key.Rebased(now).WithLayoutSalt(unchecked((byte)(key.LayoutSalt + 1))));
}
