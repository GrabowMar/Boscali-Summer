using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    internal static class FeedCorner
    {
        public static Rect Uav;

        public const float Width = 264f, Header = 18f, Strip = 16f;

        public const float ShelfText = 0f, StateInset = 0f;

        public static float PictureBottom(float bottom) => bottom + Strip;

        public static void Frame(AvQuadBuffer b, float left, float bottom, float right, float top, Rgba ink)
        {
            float picTop = top - Header;
            AvStrokes.Line(b, left, picTop, right, picTop, HudStroke.Hairline, ink.WithAlpha(HudInk.LineMid));
        }

        public static float StripPt(float width) => HudType.Label;

        public const string CellHead = "<alpha=#CC>", CellTail = "<alpha=#FF> ";
    }
}
