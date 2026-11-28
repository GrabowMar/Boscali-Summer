using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Weather.Domain
{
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
}
