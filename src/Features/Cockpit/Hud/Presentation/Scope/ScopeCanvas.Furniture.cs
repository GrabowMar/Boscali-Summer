using System;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal sealed partial class ScopeCanvas
    {
        public void CaptionShelf(float x, float y, float w, string caption, string flag = null) => Shelf(x, y, w, caption, flag, Dim, 1f);

        public void FadingShelf(float x, float y, float w, string caption, ScopeTone tone, float alpha) => Shelf(x, y, w, caption, null, tone, alpha);

        public const float RuleDy = 14f;

        private void Shelf(float x, float y, float w, string caption, string flag, ScopeTone tone, float alpha)
        {
            if (!Furniture) return;
            float cy = y + 6f;
            ShelfWord(caption, x, cy, ScopeAlign.Left, tone, alpha, true);
            if (!string.IsNullOrEmpty(flag)) ShelfWord(flag, x + w, cy, ScopeAlign.Right, tone, alpha, false);
            Line(x, y + RuleDy, x + w, y + RuleDy, tone, alpha);
        }

        private void ShelfWord(string s, float x, float cy, ScopeAlign align, ScopeTone tone, float alpha, bool bold)
        {
            Text(s, x, cy, tone, 12f, align, bold, alpha);
        }

        public void PageShelf(float x, float y, float w, ReadOnlySpan<char> title, ReadOnlySpan<char> headline, ScopeTone tone, float size, bool bold, float alpha)
        {
            float cy = y + 6f;
            if (!Furniture)
            {
                if (!headline.IsEmpty) Text(headline, x + w, cy, tone, size, ScopeAlign.Right, bold, alpha);
                return;
            }
            if (!title.IsEmpty) Text(title, x, cy, Dim, 12f, ScopeAlign.Left, true);
            if (!headline.IsEmpty) Text(headline, x + w, cy, tone, size, ScopeAlign.Right, bold, alpha);
            Line(x, y + RuleDy, x + w, y + RuleDy, Dim);
        }

        public void Marker(float x, float cy, float size, ScopeTone tone, bool filled, float alpha = 1f)
        {
            if (filled) Fill(x, cy - size / 2f, size, size, tone, alpha);
            else Box(x, cy - size / 2f, size, size, tone, alpha);
        }

        public void Swatch(float x, float cy, float size, Rgba color, float alpha = 1f)
        {
            if (alpha <= 0f) return;
            float x0 = Edge(X(x)), y0 = Edge(Y(cy + size / 2f)), x1 = Math.Max(Edge(X(x + size)), x0 + pixel), y1 = Math.Max(Edge(Y(cy - size / 2f)), y0 + pixel);
            AvStrokes.Fill(q, x0, y0, x1 - x0, y1 - y0, alpha >= 1f ? color : color.WithAlpha(color.A * alpha));
        }

        public void ToneTick(float x, float y, ScopeTone tone, float alpha = 1f, float w = 3f, float h = 12f) => Fill(x, y, w, h, tone, alpha);

        public ScopeRect OpenTag(ReadOnlySpan<char> s, float x, float y, ScopeTone tone = Ink, float size = 12f, ScopeAlign align = ScopeAlign.Left, float pad = 3f, float alpha = 1f)
        {
            ScopeRect box = TagBox(s, x, y, size, align, pad);
            Fill(box.X, box.Y + 1f, 2f, box.H - 2f, tone, alpha);
            Text(s, box.X + box.W / 2f + 1f, box.Y + box.H / 2f + 0.5f, tone, size, ScopeAlign.Center, true, alpha);
            Line(box.X, box.Y + box.H, box.X + box.W, box.Y + box.H, tone, alpha * 0.55f);
            return box;
        }
    }
}
