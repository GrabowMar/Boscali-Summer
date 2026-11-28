namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class MetOfficeLayout
    {
        public const float Width = 1144f, Title = 30f, Pad = 8f, Gap = 5f, ColGap = 8f, Footer = 30f;
        public const float Left = 720f, Right = 400f;

        public const float Row = 28f, CardChrome = 30f, CellGap = 4f;
        public const float SkyCard = 150f, WindLine = 16f;

        public const float FrontsBody = BodyHeight - SkyCard - Gap - CardChrome - WindLine - Gap;
        public const float StripTop = 2f, StripArt = 66f, StripMeta = 15f;
        public const float TileArt = 66f, TileButton = 64f;
        public const float Tile = TileArt + TileButton;
        public const float Gallery = 2f * Tile + CellGap;
        public const float StripBody = StripTop + StripArt + StripMeta;
        public const float TapeCard = CardChrome + StripBody;

        public const float BodyTop = Title + Pad;
        public const float BodyHeight = Row + Gap + Gallery;
        public const float TapeTop = BodyTop + BodyHeight + Gap;
        public const float Height = TapeTop + TapeCard + Gap + Footer;
    }
}
