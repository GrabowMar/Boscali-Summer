namespace BoscaliSummer.Core.Ui
{
    internal enum HudZone { Log, Comms, Cue, Notice, Route, TargetCam, Map, Lane, Callout, BoardTop, BoardSpine, Feeds, Centre }

    internal readonly struct ZoneRect
    {
        public readonly float X, Y, W, H;
        public ZoneRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
        public float Right => X + W;
        public float Bottom => Y + H;
        public bool Overlaps(in ZoneRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    }

    internal static class HudZones
    {
        public const float Margin = 12f, Gutter = 16f, RefHeight = 1080f, FullWidth = 1920f;
        private const float NarrowMin = 281f;

        public const float WideLog = 562f, CommsHeight = 154f;

        public const float StackW = 381f, StackTopH = 172f, StackSpineTop = 197f, SpineBottom = 666f;
        private const float CentreW = 740f;

        private enum Side { Left, Centre, Right }

        private static void Base(HudZone z, out Side side, out float x, out float y, out float w, out float h)
        {
            switch (z)
            {
                case HudZone.Log: side = Side.Left; x = 12; y = 12; w = 562; h = 101; break;
                case HudZone.Comms: side = Side.Left; x = 12; y = 129; w = 562; h = CommsHeight; break;
                case HudZone.Cue: side = Side.Left; x = 12; y = 299; w = 281; h = 96; break;
                case HudZone.Notice: side = Side.Left; x = 12; y = 411; w = 562; h = 16; break;
                case HudZone.Route: side = Side.Left; x = 12; y = 443; w = 281; h = 133; break;
                case HudZone.TargetCam: side = Side.Right; x = 1370; y = 889; w = 264; h = 167; break;
                case HudZone.Map: side = Side.Left; x = 12; y = 808; w = 281; h = 260; break;
                case HudZone.Lane: side = Side.Centre; x = 960f - TopCentre.Width * 0.5f; y = TopCentre.LineTop; w = TopCentre.Width; h = TopCentre.CardHeight; break;
                case HudZone.Callout: side = Side.Centre; x = 890; y = 641; w = 140; h = 38; break;
                case HudZone.BoardTop: side = Side.Right; x = 1105; y = 12; w = 803; h = 82; break;
                case HudZone.BoardSpine: side = Side.Right; x = 1534; y = 107; w = 374; h = SpineBottom - 107; break;
                case HudZone.Feeds: side = Side.Right; x = 1644; y = 714; w = 264; h = 342; break;
                default: side = Side.Centre; x = 960f - CentreW * 0.5f; y = 324; w = CentreW; h = 432; break;
            }
        }

        public static ZoneRect Ref(HudZone zone, float refW)
        {
            Base(zone, out Side side, out float x, out float y, out float w, out float h);
            if (side == Side.Right) x = refW - (FullWidth - x);
            else if (side == Side.Centre) x = refW * 0.5f + (x - 960f);
            if (zone == HudZone.Log || zone == HudZone.Comms || zone == HudZone.Notice)
            {
                float laneLeft = refW * 0.5f - TopCentre.Width * 0.5f;
                w = System.Math.Max(NarrowMin, System.Math.Min(WideLog, laneLeft - Gutter - Margin));
            }
            if (!Narrow(refW)) return new ZoneRect(x, y, w, h);

            float centreW = System.Math.Max(0f, System.Math.Min(CentreW, refW - 2f * (Margin + StackW + Gutter))), centreLeft = refW * 0.5f - centreW * 0.5f;
            switch (zone)
            {
                case HudZone.BoardTop: return new ZoneRect(refW - Margin - StackW, Margin, StackW, StackTopH);
                case HudZone.BoardSpine: return new ZoneRect(refW - Margin - StackW, StackSpineTop, StackW, SpineBottom - StackSpineTop);
                case HudZone.Centre: return new ZoneRect(centreLeft, y, centreW, h);
                case HudZone.Notice: return new ZoneRect(x, y, System.Math.Min(w, centreLeft - Gutter - Margin), h);
            }
            return new ZoneRect(x, y, w, h);
        }

        public static ZoneRect Of(HudZone zone, float canvasW, float canvasH)
        {
            if (canvasH <= 0f) return default;
            float k = canvasH / RefHeight;
            ZoneRect r = Ref(zone, canvasW / k);
            return new ZoneRect(r.X * k, r.Y * k, r.W * k, r.H * k);
        }

        public static float ColumnWidth(float refW) => Ref(HudZone.Comms, refW).W;

        public static bool Narrow(float refW) => refW < FullWidth - 0.5f;

        public static float CommsTop(float logBottom) => System.Math.Max(129f, logBottom + Gutter);

        public static float CueTop(float commsBottom) => System.Math.Max(299f, commsBottom + Gutter);

        public static float NoticeTop(float cueBottom) => System.Math.Max(411f, cueBottom + Gutter);

        public static bool NoticeFits(float noticeTop, bool routeShown)
        {
            Base(HudZone.Notice, out _, out _, out _, out _, out float h);
            Base(HudZone.Route, out _, out _, out float routeTop, out _, out _);
            return !routeShown || noticeTop + h + Gutter <= routeTop;
        }
    }
}
