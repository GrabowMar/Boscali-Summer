using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum InkFill : byte { Draw, Drop, Chip }

    internal enum InkBox : byte { Draw, Nothing, Brackets }

    internal static class PageInk
    {
        public const float DotAdvance = 0.45f, DotShift = 0.07f;

        private static bool Dark(ScopeTone t) => t == ScopeTone.Bg || t == ScopeTone.Plate;

        private static float Strength(ScopeTone t, float alpha) => alpha;

        public static InkFill Fill(float w, float h, ScopeTone tone, float alpha)
        {
            if (Dark(tone)) return InkFill.Drop;
            float a = Strength(tone, alpha);
            if (a <= 0.45f && w >= 40f && h >= 40f) return InkFill.Drop;
            return a > 0.85f && w >= 14f && h >= 12f ? InkFill.Chip : InkFill.Draw;
        }

        public static bool Poly(ScopeTone tone, float alpha) => !Dark(tone) && Strength(tone, alpha) > 0.45f;

        public static InkBox Box(float w, float h, ScopeTone tone, ScopeTone fill, float fillAlpha, bool chamfered, out float arm, out bool chip)
        {
            arm = 0f;
            chip = false;
            if (w < 14f || h < 12f) return InkBox.Draw;
            bool filled = fillAlpha > 0f, solid = filled && !Dark(fill), card = filled && !solid && w >= 60f && h >= 20f, big = w >= 120f && h >= 60f;
            bool cell = !filled && w >= 40f && w <= 120f && h >= 16f && h <= 32f && !chamfered;
            if (!(solid || card || big || cell)) return InkBox.Draw;
            chip = solid;
            if (!solid && (tone == ScopeTone.Dim || tone == ScopeTone.Faint)) return InkBox.Nothing;
            arm = big ? 10f : card ? 7f : cell ? 4f : 6f;
            return InkBox.Brackets;
        }

        public static void Text(ref ScopeTone tone, ref bool bold, ref float alpha, float size, bool digits, bool onChip, ScopeTone chipTone)
        {
            if (Dark(tone))
            {
                tone = onChip ? chipTone : ScopeTone.Hi;
                bold = true;
            }
            if ((tone == ScopeTone.Dim || tone == ScopeTone.Faint) && (bold || size > 12f || digits)) { tone = ScopeTone.Ink; alpha = 1f; }
            if (tone == ScopeTone.Amber || tone == ScopeTone.Red) bold = true;
        }

        public static bool HasDigit(ReadOnlySpan<char> s)
        {
            foreach (char c in s) if ((uint)(c - '0') <= 9u) return true;
            return false;
        }

        public static bool IsDecimal(ReadOnlySpan<char> s, int i) => s[i] == '.' && i > 0 && i + 1 < s.Length && (uint)(s[i - 1] - '0') <= 9u && (uint)(s[i + 1] - '0') <= 9u;

        public static int Decimals(ReadOnlySpan<char> s)
        {
            int n = 0;
            for (int i = 1; i + 1 < s.Length; i++) if (IsDecimal(s, i)) n++;
            return n;
        }
    }
}
