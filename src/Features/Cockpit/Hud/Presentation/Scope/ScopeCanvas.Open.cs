using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal sealed partial class ScopeCanvas
    {
        public bool Open { get; set; }

        private bool chipSet;
        private float chipX, chipY, chipW, chipH;
        private ScopeTone chipTone;

        private void Chip(float x, float y, float w, float h, ScopeTone tone)
        {
            chipSet = true;
            chipX = x; chipY = y; chipW = w; chipH = h;
            chipTone = tone;
        }

        private bool KeepFill(float x, float y, float w, float h, ScopeTone tone, float alpha)
        {
            if (!Open) return true;
            InkFill fill = PageInk.Fill(w, h, tone, alpha);
            if (fill == InkFill.Chip)
            {
                Chip(x, y, w, h, tone);
            }
            return fill == InkFill.Draw;
        }

        private bool KeepPoly(ScopeTone tone, float alpha) => !Open || PageInk.Poly(tone, alpha);

        private bool OpenBox(float x, float y, float w, float h, ScopeTone tone, float alpha, float lw, ScopeTone fill, float fillAlpha, bool chamfered)
        {
            if (!Open) return false;
            InkBox box = PageInk.Box(w, h, tone, fill, fillAlpha, chamfered, out float arm, out bool chip);
            if (box == InkBox.Draw) return false;
            if (chip) Chip(x, y, w, h, fill);
            if (box == InkBox.Brackets) Box(x, y, w, h, tone, alpha, Math.Max(lw, 1f));
            return true;
        }

        private void PageText(ReadOnlySpan<char> s, float x, float y, float size, ref ScopeTone tone, ref bool bold, ref float alpha)
        {
            bool onChip = chipSet && x >= chipX - 6f && x <= chipX + chipW + 6f && y >= chipY - 6f && y <= chipY + chipH + 6f;
            PageInk.Text(ref tone, ref bold, ref alpha, size, PageInk.HasDigit(s), onChip, chipTone);
        }
    }
}
