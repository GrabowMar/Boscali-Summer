using System;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class BezelLayout
    {
        public const int BaseRows = 3;
        public const int InboundMax = 4;
        public const float PopupRowPitch = 32f, PopupPad = 8f;
        public const int PopupMaxRows = 7;

        public static float PopupHeight(int entries) =>
            PopupRowPitch * (entries <= 0 ? 1 : entries > PopupMaxRows ? PopupMaxRows : entries) + PopupPad;

        public static float PopupPlace(float rowDepth, float rowH, float popupH, float bodyH, float maxScroll, out float scroll,
            float backScroll = 0f)
        {
            scroll = 0f;
            if (rowDepth + rowH + popupH <= bodyH) return rowDepth + rowH;
            if (rowDepth - popupH >= 0f) return rowDepth - popupH;
            float need = rowDepth + rowH + popupH - bodyH;
            if (need <= maxScroll && rowH + popupH <= bodyH)
            {
                scroll = need;
                return rowDepth - need + rowH;
            }

            float back = popupH - rowDepth;
            if (back <= backScroll && popupH + rowH <= bodyH)
            {
                scroll = -back;
                return 0f;
            }
            float room = bodyH - (rowDepth + rowH) >= rowDepth ? rowDepth + rowH : rowDepth - popupH;
            return Math.Max(0f, Math.Min(room, bodyH - popupH));
        }

        public static int InboundRows(int inbound) => inbound <= 0 ? 0 : inbound > InboundMax ? InboundMax : inbound;
    }
}
