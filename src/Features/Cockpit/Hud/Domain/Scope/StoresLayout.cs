using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static partial class StoresLayout
    {
        private const float Advance = 0.65f;

        public const float NumeralX = 1f, NumeralGap = 8f, MaxSize = 12f, MaxGap = 5f, MaxDy = 4f;

        public const float ArmWordX = 200f;
        public const float NameSize = HudType.Label, WordSize = 12f, WordGap = 10f, TagGap = 10f;
        public const float ArtY = 23f, ArtH = 49f, GlyphMaxW = 220f, GlyphHalf = 8f;

        public static float NumeralSize(int digits, int maxDigits)
        {
            float slash = maxDigits > 0 ? MaxGap + (1 + maxDigits) * Advance * HudType.Label * HudType.BoardBoost : 0f, room = ArmWordX - NumeralX - NumeralGap - slash;
            return Math.Max(1, digits) * Advance * HudType.Emphasis * HudType.BoardBoost <= room ? HudType.Emphasis : HudType.Value;
        }

        public const float RailX = 1f, RailGlyphHalf = 3.2f, RailGlyphLen = 14f, RailGunExtra = 1f;

        public const int RailStations = 8;

        public static float RailPitch(int stations, float width) => (float)Math.Floor(width / Math.Max(RailStations, stations));

        public static float RailGlyph(float pitch, bool twoDigitTags)
        {
            float room = (float)Math.Floor(pitch - 9f - (twoDigitTags ? 2f : 1f) * Advance * WordSize);
            return room >= 6f ? Math.Min(RailGlyphLen, room) : 0f;
        }

        public static float RailTagX(float glyph) => glyph > 0f ? 2f + glyph + 4f : 2f;

        public const float SelRuleW = 2f;

        public const int PipMax = 8;
        public const float PipPitch = 11f, PipSize = 6f, SpentPip = 4f, TgtW = 56f, PipGap = 8f, ArtGap = 10f;
    }
}
