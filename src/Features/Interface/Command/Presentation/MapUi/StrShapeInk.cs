using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class StrShapeInk
    {
        internal const float GlyphRadius = 7f, StrokeWidth = 1.5f;

        internal static bool Glyph(AvQuadBuffer b, StrShape shape, float cx, float cy, float px, Rgba ink, Rgba under)
        {
            float r = GlyphRadius * px, w = StrokeWidth * px;
            switch (shape)
            {
                case StrShape.Cross: return AvStrokes.Cross(b, cx, cy, r * 0.85f, w, ink);
                case StrShape.Diamond: return AvStrokes.Diamond(b, cx, cy, r, w, ink);
                case StrShape.DiamondSolid: return Plate(b, cx, cy, r + 1.5f * px, under) & Plate(b, cx, cy, r, ink);
                case StrShape.Hex: return StrStrokes.Hex(b, cx, cy, r * 1.3f, w, ink);
                case StrShape.Box:
                {
                    float hw = r * 1.2f, hh = r * 0.8f;
                    return AvStrokes.Line(b, cx - hw, cy - hh, cx + hw, cy - hh, w, ink) & AvStrokes.Line(b, cx + hw, cy - hh, cx + hw, cy + hh, w, ink) &
                           AvStrokes.Line(b, cx + hw, cy + hh, cx - hw, cy + hh, w, ink) & AvStrokes.Line(b, cx - hw, cy + hh, cx - hw, cy - hh, w, ink);
                }
                case StrShape.Notch:
                    return AvStrokes.Line(b, cx, cy - r, cx, cy + r * 0.6f, w * 1.6f, ink) &
                           b.Add(cx, cy + r * 0.6f, cx + r * 0.5f, cy + r * 1.3f, cx - r * 0.5f, cy + r * 1.3f, cx, cy + r * 0.6f, ink, ink, ink, ink);
                default: return true;
            }
        }

        private static bool Plate(AvQuadBuffer b, float cx, float cy, float r, Rgba c) =>
            b.Add(cx - r, cy, cx, cy + r, cx + r, cy, cx, cy - r, c, c, c, c);
    }
}
