using System;

namespace BoscaliSummer.Features.Progression.Presentation
{
    internal static class SkillBoardLayout
    {
        public const float Gutter = 18f;

        public const float Gap = 6f;

        public const float NodeHeight = 52f;

        public const float NodeGap = 8f;

        public const float LegendHeight = 22f;
        public const float LaneHeaderHeight = 44f;

        public static float CellWidth(float width, int lanes) =>
            lanes <= 0 ? 0f : Math.Max(0f, (width - Gutter - Gap * lanes) / lanes);

        public static float CellX(float x, float cellWidth, int lane) =>
            x + Gutter + Gap + lane * (cellWidth + Gap);

        public static float HeaderTop => LegendHeight + Gap;

        public static float NodeTop(int tier) =>
            HeaderTop + LaneHeaderHeight + Gap + tier * (NodeHeight + NodeGap);

        public static float ContentHeight(int grades) =>
            grades <= 0 ? HeaderTop + LaneHeaderHeight : NodeTop(grades - 1) + NodeHeight;
    }
}
