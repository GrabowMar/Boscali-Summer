using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class TapeBounds
    {
        public const float FarHalfWidth = 254000f;

        public const float TowerAllowance = 9000f;

        public const float RainLowering = 300f, MinBase = 250f, TowerCapFactor = 1.15f;

        public static void Compute(BakedTape tape, float sCamera, float halfWidth, out float bottom, out float top)
        {
            bottom = float.MaxValue; top = float.MinValue;
            int first = (int)Math.Max(0, Math.Floor((sCamera - halfWidth) / tape.TexelMetres));
            int last = (int)Math.Min(tape.Texels - 1, Math.Ceiling((sCamera + halfWidth) / tape.TexelMetres));
            if (first > last) first = last = Math.Max(0, Math.Min(tape.Texels - 1, first));
            for (int i = first; i <= last; i++)
            {
                SkyParams row = tape.Texel(i);
                float pad = row.BaseVariation;
                float lowTop = row.CloudBase + TowerCapFactor * Math.Max(280f, Math.Max(row.PuffDepth, row.DeckDepth)) + row.BaseWobble + (row.Anvil > 0.05f ? TowerAllowance : 0f);
                bool low = row.SheetCover > 0.02f || row.CumulusCover > 0.02f || row.Convective > 0.02f || row.HorizonCover > 0.02f;
                if (low) { bottom = Math.Min(bottom, Math.Max(MinBase, row.CloudBase - pad - RainLowering)); top = Math.Max(top, lowTop + pad); }
                if (row.Mid.Present) { bottom = Math.Min(bottom, row.Mid.Base); top = Math.Max(top, row.Mid.Top); }
                if (row.High.Present) { bottom = Math.Min(bottom, row.High.Base); top = Math.Max(top, row.High.Top); }
            }
            if (bottom > top) { bottom = 0f; top = 0f; }
        }
    }
}
