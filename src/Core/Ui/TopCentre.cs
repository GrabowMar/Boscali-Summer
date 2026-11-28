using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.Ui
{
    internal static class TopCentre
    {
        public const float Width = 312f, MaxWidth = 400f, Gap = 12f;

        public const float LineTop = 144f, LineHeight = 40f, CardHeight = 66f;

        public const float Pad = 10f, RowTop = 8f, RowHeight = 28f, WordGap = 12f, CallGap = 16f;

        public const float ExternalLift = 100f;

        public static float Lift;

        public static bool CardUp;

        public static bool LineUp;

        public const float Stroke = HudStroke.Standard, Arm = 6f;
        public const float NamePt = HudType.Emphasis, DetailPt = HudType.Body, LabelPt = HudType.Label, ValuePt = HudType.Value;

        public const float EnterS = 0.18f, ExitS = 0.12f, TypeS = 0.03f, OnsetS = 1f, BlinkHz = 2f, UrgentHz = 3f;

        public static bool Lit(float t, float hz) => t < 0f || t * hz % 1f < 0.62f;

        public static float BoxWidth(float contentW) => System.Math.Min(MaxWidth, contentW + Pad * 2f);

        public static float MiddleRoom(float boxW, float kindW, float callW) =>
            boxW - Pad * 2f - kindW - WordGap - (callW > 0f ? CallGap + callW : 0f);

        public static float LaneShift(float screenW, float screenH, float width, float top, float height, float boardLeft, float boardTop, float boardRight, float boardBottom)
        {
            if (!(screenH > 0f)) return 0f;
            float k = 1080f / screenH;
            return Shift(screenW * k, width, top, height, boardLeft * k, boardTop * k, boardRight * k, boardBottom * k);
        }

        public static float Shift(float screenW, float width, float top, float height, float boardLeft, float boardTop, float boardRight, float boardBottom)
        {
            float left = (screenW - width) * 0.5f, right = left + width;
            if (!(boardRight > boardLeft && boardBottom > boardTop)) return 0f;
            if (right <= boardLeft - Gap || left >= boardRight + Gap || top + height <= boardTop - Gap || top >= boardBottom + Gap) return 0f;
            float toLeft = boardLeft - Gap - right, toRight = boardRight + Gap - left;
            bool leftFits = left + toLeft >= 0f, rightFits = right + toRight <= screenW;
            if (leftFits && rightFits) return -toLeft < toRight ? toLeft : toRight;
            if (leftFits) return toLeft;
            if (rightFits) return toRight;
            return System.Math.Max(toLeft, -left);
        }
    }
}
