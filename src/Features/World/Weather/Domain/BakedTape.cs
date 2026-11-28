using System;

namespace BoscaliSummer.Features.Weather.Domain
{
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

    internal sealed class BakedTape
    {
        public const int FullTexels = 4096;
        public const float SpanMetres = 3000000f;

        private readonly float[] scratch = new float[SkyColumns.Count];
        private readonly byte[] genus;

        public BakedTape(int texels)
        {
            if (texels < 1 || texels > FullTexels) throw new ArgumentOutOfRangeException(nameof(texels));
            Texels = texels;
            Data = new float[texels * SkyColumns.Count];
            genus = new byte[texels];
            texelMetres = SpanMetres / texels;
        }

        private readonly float texelMetres;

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
}
