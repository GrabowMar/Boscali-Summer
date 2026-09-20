namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class RouteLayout
    {
        public const float W = 281f, H = 133f, RowH = 24f, RowsTop = 26f, DialTop = 20f, Dial = 109f, Gap = 12f, BarY = 123f;

        public static BoardRect Row(int i) => new BoardRect(0f, RowsTop + i * RowH, W, RowH);

        public static BoardRect DialBox() => new BoardRect(0f, DialTop, Dial, Dial);

        public static BoardRect RowBesideDial(int i) => new BoardRect(Dial + Gap, RowsTop + i * RowH, W - Dial - Gap, RowH);
    }
}
