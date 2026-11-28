using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class GaugeRow
    {
        public const int Slots = 4;

        public const float GlyphW = 22f, WordGap = 6f, SubGap = 8f;

        public static float Width(float label, float value, float sub) =>
            GlyphW + (float)Math.Ceiling(label) + WordGap + (float)Math.Ceiling(value) + (sub > 0f ? SubGap + (float)Math.Ceiling(sub) : 0f);

        public static int Pack(ReadOnlySpan<float> widths, Span<float> x, Span<int> row)
        {
            int rows = widths.Length == 0 ? 0 : 1;
            float at = 0f;
            for (int i = 0; i < widths.Length; i++)
            {
                if (at > 0f && at + ScopeLayout.GaugeSpace + widths[i] > ScopeLayout.WingW) { rows++; at = 0f; }
                if (at > 0f) at += ScopeLayout.GaugeSpace;
                x[i] = at;
                row[i] = rows - 1;
                at += widths[i];
            }
            return rows;
        }

        public static int Lines(ReadOnlySpan<float> widths)
        {
            Span<float> x = stackalloc float[widths.Length];
            Span<int> row = stackalloc int[widths.Length];
            return Pack(widths, x, row);
        }

        public static int Lay(float[] label, float[] value, float[] sub, int count, float[] widths, out bool subs)
        {
            int lines = 0;
            subs = true;
            for (int pass = 0; pass < 2; pass++)
            {
                subs = pass == 0;
                for (int i = 0; i < count; i++) widths[i] = Width(label[i], value[i], subs ? sub[i] : 0f);
                lines = Lines(new ReadOnlySpan<float>(widths, 0, count));
                if (lines <= 2) break;
            }
            return Math.Min(lines, 2);
        }

        public static int Merge(GaugeSpec[] page, int pageCount, GaugeSpec[] registered, int registeredCount, GaugeSpec[] into)
        {
            int n = 0;
            for (int i = 0; i < pageCount && n < Slots && n < into.Length; i++) into[n++] = page[i];
            int pageEnd = n;
            ulong taken = 0;
            while (n < Slots && n < into.Length)
            {
                int best = -1;
                for (int i = 0; i < registeredCount && i < 64; i++)
                {
                    if ((taken & (1UL << i)) != 0) continue;
                    if (best < 0 || registered[i].Rank > registered[best].Rank) best = i;
                }
                if (best < 0) break;
                taken |= 1UL << best;
                bool dup = false;
                for (int k = 0; k < pageEnd; k++) if (into[k].Id == registered[best].Id) dup = true;
                if (!dup) into[n++] = registered[best];
            }
            return n;
        }
    }
}
