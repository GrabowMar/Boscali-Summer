using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal sealed class EventRow
    {
        public EventLine Line;

        public string Stamp;

        public string Raw;
        public float Arrival, RemoveAt;

        public int Serial;

        public int Repeat = 1;

        public bool Alive(float now) => now < RemoveAt;

        public float Wipe(float now) => Math.Min(1f, Math.Max(0f, (now - Arrival) / EventLog.WipeSeconds));

        public bool Bright(float now) => now - Arrival < EventLog.BrightSeconds;

        public float Alpha(float now)
        {
            float left = RemoveAt - now, fade = Math.Min(EventLog.FadeSeconds, (RemoveAt - Arrival) * 0.5f);
            return left <= 0f ? 0f : left >= fade || fade <= 0f ? 1f : left / fade;
        }
    }

    internal sealed class EventLog
    {
        public const int Capacity = 6;

        public const int ShownRows = 4;
        public const float WipeSeconds = 0.18f, BrightSeconds = 1.5f, FadeSeconds = 1f, FallbackSeconds = 12f;

        public const int WipeSteps = 12, FadeSteps = 10;

        public const float MissSeconds = 0.6f;

        private readonly EventRow[] ring = new EventRow[Capacity];
        private int count, serial;
        private float missSince = float.NaN;

        public EventRow this[int i] => ring[i];

        public void Clear()
        {
            Array.Clear(ring, 0, ring.Length);
            count = 0;
            missSince = float.NaN;
        }

        public EventRow Add(EventLine line, string raw, string stamp, float arrival, float removeAt)
        {
            Tick(arrival);
            if (!float.IsFinite(removeAt) || removeAt <= arrival || removeAt > arrival + 3600f) removeAt = arrival + FallbackSeconds;
            if (count > 0 && ring[count - 1].Alive(arrival) && ring[count - 1].Raw == raw)
            {
                EventRow same = ring[count - 1];
                same.Repeat++;
                same.Stamp = stamp ?? same.Stamp;
                same.Arrival = arrival - WipeSeconds;
                same.RemoveAt = Math.Max(same.RemoveAt, removeAt);
                same.Serial = ++serial;
                return same;
            }
            if (count == Capacity)
            {
                Array.Copy(ring, 1, ring, 0, Capacity - 1);
                count--;
            }
            var row = new EventRow { Line = line, Raw = raw, Stamp = stamp ?? "--:--", Arrival = arrival, RemoveAt = removeAt, Serial = ++serial };
            ring[count++] = row;
            return row;
        }

        public void Refit(int maxChars, string ownPlayer, string ownAircraft)
        {
            for (int i = 0; i < count; i++)
            {
                EventLine line = EventParser.Parse(ring[i].Raw, ownPlayer, ownAircraft, maxChars);
                if (line.Spans.Length > 0) ring[i].Line = line;
            }
        }

        public void Tick(float now)
        {
            if (count > 0 && now + 0.5f < ring[count - 1].Arrival) Clear();
        }

        public int LiveCount(float now)
        {
            int n = 0;
            for (int i = 0; i < count; i++) if (ring[i].Alive(now)) n++;
            return n;
        }

        public static bool Shows(BoardDeclutter level, EventRow row) =>
            level != BoardDeclutter.Minimal || row.Line.Class == EventClass.Comm || (row.Line.Class == EventClass.Kill && row.Line.Own);

        public int Select(float now, BoardDeclutter level, EventRow[] into)
        {
            int total = 0;
            for (int i = 0; i < count; i++) if (ring[i].Alive(now) && Shows(level, ring[i])) total++;
            int skip = Math.Max(0, total - Math.Min(into.Length, ShownRows)), seen = 0, n = 0;
            for (int i = 0; i < count && n < into.Length; i++)
                if (ring[i].Alive(now) && Shows(level, ring[i]) && seen++ >= skip) into[n++] = ring[i];
            return n;
        }

        public int Signature(float now, BoardDeclutter level)
        {
            unchecked
            {
                int h = 17 + (int)level;
                for (int i = 0; i < count; i++)
                {
                    EventRow r = ring[i];
                    if (!r.Alive(now) || !Shows(level, r)) continue;
                    h = h * 31 + r.Serial;
                    h = h * 31 + (int)(r.Wipe(now) * WipeSteps);
                    h = h * 31 + (int)(r.Alpha(now) * FadeSteps);
                    h = h * 31 + (r.Bright(now) ? 1 : 0);
                }
                return h;
            }
        }

        public bool Healthy(float now, bool nativeHasText)
        {
            if (!nativeHasText || LiveCount(now) > 0) { missSince = float.NaN; return true; }
            if (float.IsNaN(missSince)) missSince = now;
            return now - missSince <= MissSeconds;
        }

        public static string Stamp(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds < 0f) return "--:--";
            long s = (long)Math.Floor(seconds);
            long m = s / 60;
            return (m < 10 ? "0" : "") + m + ":" + (s % 60 < 10 ? "0" : "") + s % 60;
        }
    }

    internal struct EventLogPlan
    {
        public float Left, Top, Width, Height, StampX, ClassX, LineX, FirstRowY;
        public int Rows;

        public bool Furniture;

        public readonly bool Present => Rows > 0;
        public readonly float RowY(int i) => FirstRowY + EventLogLayout.Pitch * i;

        public readonly float SpineTop => FirstRowY - EventLogLayout.Pitch * 0.5f;
        public readonly float SpineBottom => RowY(Rows - 1) + EventLogLayout.Pitch * 0.5f;
    }

    internal static class EventLogLayout
    {
        public const float Advance = 7.8f, LineAdvance = 9.1f;
        public const float Pitch = 20f, Margin = 12f, TopGap = 12f, MinWidth = 280f, WidthStep = 40f, ShelfToRow = 24f, RowOffset = 8f, Indent = 12f, LeanIndent = 12f, RightPad = 8f, SpineTick = 4f;
        public const int StampChars = 6, ClassChars = 5;

        public static int LineChars(float maxWidth) => Math.Max(8, (int)((maxWidth - (Indent + (StampChars + 1 + ClassChars + 2) * Advance) - RightPad) / LineAdvance));

        public static EventLogPlan Plan(float boxLeft, float boxTop, int rows, int widestChars, BoardDeclutter level, float maxWidth)
        {
            if (rows <= 0) return default;
            bool furniture = level == BoardDeclutter.Full;
            var p = new EventLogPlan { Left = boxLeft + Margin, Top = boxTop + TopGap, Rows = Math.Min(rows, EventLog.ShownRows), Furniture = furniture };
            p.StampX = p.Left + Indent;
            p.ClassX = furniture ? p.StampX + (StampChars + 1) * Advance : p.Left + LeanIndent;
            p.LineX = p.ClassX + (ClassChars + 2) * Advance;
            float need = p.LineX - p.Left + widestChars * LineAdvance + RightPad;
            p.Width = Math.Min(maxWidth, Math.Max(MinWidth, MathF.Ceiling(need / WidthStep) * WidthStep));
            p.FirstRowY = p.Top + (furniture ? ShelfToRow : RowOffset);
            p.Height = p.FirstRowY - p.Top + Pitch * (p.Rows - 1) + RowOffset;
            return p;
        }
    }
}
