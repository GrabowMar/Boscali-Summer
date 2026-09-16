using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class SlabMath
    {
        public const float K = 5.2f;

        public static float Rank(float pattern, float sigma)
        {
            float z = Math.Max(-5f, Math.Min(5f, (pattern - 0.52f) / sigma));
            return 0.5f + 0.5f * (float)Math.Tanh(0.7978846f * (z + 0.044715f * z * z * z));
        }

        public static float PatternSigma(float cells, float ripples, float streaks)
        {
            float sum = cells + ripples + streaks;
            return sum <= 0f ? SigmaCells : Math.Max(0.02f, (cells * SigmaCells + ripples * SigmaRipples + streaks * SigmaStreaks) / sum);
        }
        public const float SigmaCells = 0.071f, SigmaRipples = 0.115f, SigmaStreaks = 0.082f;

        public const float RankSoft = 1.25f;

        public const float PatchTile = 31000f;

        public const float MesoWarpTile = 2400f, MesoWarpAmp = 900f;

        public const float WarpGain = 1.6f;

        public const float BendTile = 4f, BendGain = 1f;

        public const float StreakWarpCut = 0.7f;

        public const float MeanderTile = 3f, Meander = 0.9f, MeanderAlong = 0.15f;

        public const float CurlGain = 0.8f;

        public const float RowBend1 = 4f, RowBend2 = 3.6f;

        public const float LobeWarp = 1.6f, LobeWarpMax = 2200f, LobeSmall = 0.6f;

        public const float LobeWarpCell = 3500f, LobeWarpCell2 = 1500f, LobeWarp2 = 0.3f;

        public const float LobeKeepLo = 0.38f, LobeKeepHi = 0.56f, LobeKeepFloor = 0.40f, LobeAmpLo = 0.5f, LobeAmpHi = 1.4f, LobeKeepNorm = 1.475f;

        public const float CellFine = 0.14f, CellMid = 2.3f, CellCoarse = 5.1f, CellSizeTile = 12f, CellWarpMid = 0.8f, CellWarpFine = 1.2f, CellSd = 0.226f;

        public const float Cos19 = 0.9455186f, Sin19 = 0.3255682f, Cos37 = 0.7986355f, Sin37 = 0.6018150f, Cos71 = 0.3255682f, Sin71 = 0.9455186f;

        public static float CellPattern(float n1, float n2, float n3, float s, float f1, float f2, float f3)
        {
            float w1 = 0.2f + 0.45f * s, w2 = 0.7f, w3 = 1f - 0.7f * s;
            float norm = (float)Math.Sqrt(w1 * w1 + w2 * w2 + w3 * w3) * CellSd;
            return 0.52f + SigmaCells * (w1 * f1 * (n1 - 0.5f) + w2 * f2 * (n2 - 0.5f) + w3 * f3 * (n3 - 0.5f)) / norm;
        }

        public static float CellSizeBlend(float field, float sizeMask) => WeatherMath.Smoothstep(0.2f, 0.8f, field + (sizeMask - 0.5f) * 0.5f);

        public const float StreakAcrossA = 0.12f, StreakAlongA = 1.4f, StreakAcrossB = 0.28f, StreakAlongB = 0.8f, StreakWidthAlong = 2.5f, StreakWidthAcross = 3f,
            SegAlong = 0.9f, SegAcross = 0.8f, StreakK = 0.36f, CosStreakB = 0.9925462f, SinStreakB = 0.1218693f;

        public static float StreakPattern(float nA, float nB, float s, float m, float fA, float fB)
        {
            float wA = 0.35f + 0.65f * (1f - s), wB = 0.45f + 0.55f * s;
            float v = (wA * fA * (nA - 0.5f) + wB * fB * (nB - 0.5f)) / (float)Math.Sqrt(wA * wA + wB * wB);
            float f = 0.25f + 1.25f * WeatherMath.Smoothstep(0.25f, 0.75f, m);
            return 0.52f + StreakK * v * f;
        }

        public const float RowLowTile = 7f, RowCycles = 3f, RowMixBase = 0.25f, RowMixSize = 0.5f, RowGateLo = 0.35f;

        public static float LobeKeep(float lobe, float erosion)
            => Scalar.Lerp(LobeKeepFloor, 1f, WeatherMath.Smoothstep(LobeKeepLo, LobeKeepHi, lobe)) * Scalar.Lerp(LobeAmpLo, LobeAmpHi, WeatherMath.Smoothstep(0.3f, 0.7f, erosion)) * LobeKeepNorm;
        public const float PatchLo = 0.38f, PatchHi = 0.66f;

        public const float PatchGain = 2.17f;

        public const float CoverTrim = 1.05f;

        public static float Trim(float cover, float streaks, float veil)
            => Scalar.Lerp(CoverTrim + (StreakTrim * streaks + CellTrim * (1f - streaks - veil)) * (1f - WeatherMath.Smoothstep(0.02f, 0.3f, cover)), 1f, veil);

        public const float StreakTrim = 1.4f, CellTrim = 1.2f;
        public const float SizeLo = 0.15f, SizeHi = 0.85f;

        public static float PatchMask(float field) => WeatherMath.Smoothstep(PatchLo, PatchHi, field);

        public static float Patchiness(float cover, float veil) => (1f - WeatherMath.Smoothstep(PatchCoverLo, PatchCoverHi, cover)) * (1f - veil);

        public const float PatchCoverLo = 0.6f, PatchCoverHi = 1.0f;

        public static float Interior(float depth) => 0.2f + 0.8f * depth;

        public static float DetailDrive(float detail, float veil) => Scalar.Lerp((float)Math.Sqrt(detail), detail, veil);

        public static float PatchFactor(float mask, float patchiness) => Scalar.Lerp(1f, mask * PatchGain, patchiness);

        public static float SizeMask(float field) => WeatherMath.Smoothstep(SizeLo, SizeHi, field);

        public static float CoverMask(float body, float cover)
        {
            float open = Scalar.Clamp01((body - (1f - cover)) / Math.Max(0.18f, cover));
            return Scalar.Lerp(open, Math.Max(open, 0.55f + body * 0.45f), WeatherMath.Smoothstep(0.82f, 1f, cover));
        }

        public static float SlabCoverMask(float body, float cover, float softness)
        {
            float edge = Math.Max(0.02f, 0.5f * cover) * Scalar.Lerp(0.5f, 1.5f, softness);
            float sharp = Scalar.Clamp01((body - (1f - cover)) / edge);
            return Scalar.Lerp(sharp, CoverMask(body, cover), WeatherMath.Smoothstep(0.15f, 0.30f, cover));
        }

        public static void Weights(in SkyLayer row, out float cells, out float ripples, out float streaks, out float veil)
        {
            float sum = row.Cells + row.Ripples + row.Streaks + row.Veil;
            if (sum <= 0f) { cells = ripples = streaks = 0f; veil = 1f; return; }
            cells = row.Cells / sum; ripples = row.Ripples / sum; streaks = row.Streaks / sum; veil = row.Veil / sum;
            if (cells < 0.05f) cells = 0f;
            if (ripples < 0.05f) ripples = 0f;
            if (streaks < 0.05f) streaks = 0f;
            if (veil < 0.05f) veil = 0f;
            float kept = cells + ripples + streaks + veil;
            cells /= kept; ripples /= kept; streaks /= kept; veil /= kept;
        }

        public static float Profile(float h) => h <= 0f || h >= 1f ? 0f : Math.Min(1f, K * h * (1f - h));
    }
}
