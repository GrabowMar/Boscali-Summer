using System.Collections.Generic;
using System;
using Cysharp.Text;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum EventClass : byte { Info, Intcp, Kill, Demo, Crash, Capt, Net, Comm }

internal enum EventRole : byte { Name, Verb, Text }

internal static class EventWords
{
    public static string Of(EventClass c)
    {
        switch (c)
        {
            case EventClass.Intcp: return "INTCP";
            case EventClass.Kill: return "KILL";
            case EventClass.Demo: return "DEMO";
            case EventClass.Crash: return "CRASH";
            case EventClass.Capt: return "CAPT";
            case EventClass.Net: return "NET";
            case EventClass.Comm: return "COMM";
            default: return "INFO";
        }
    }
}

internal struct EventSpan
{
    public string Text;

    public int Rgb;
    public EventRole Role;

    public bool Own;

    public readonly bool Swatch => Role == EventRole.Name && Rgb >= 0;
}

internal sealed class EventLine
{
    public EventClass Class;
    public EventSpan[] Spans;

    public bool Truncated;

    public bool Own;

    public int Chars;
}

/// <summary>
/// Turns one rich text line of the game's kill feed or chat into coloured spans: event class, names, verbs, whether it
/// names the local player, cut to the line width.
/// </summary>
internal static class EventParser
{
    public const int MaxChars = 47;

    private const int SpeakerMax = 40;

    public static EventLine Parse(string rich, string ownPlayer = null, string ownAircraft = null, int maxChars = MaxChars)
    {
        List<EventSpan> spans = Runs(rich ?? "");
        Normalise(spans);
        var line = new EventLine { Class = EventClass.Info };
        int speaker = SpeakerLength(spans);
        if (speaker > 0)
        {
            line.Class = EventClass.Comm;
            SplitAt(spans, speaker);
            int taken = 0;
            for (int i = 0; i < spans.Count; i++)
            {
                EventSpan s = spans[i];
                s.Role = taken < speaker ? EventRole.Name : EventRole.Text;
                taken += s.Text.Length;
                spans[i] = s;
            }
        }
        else
        {
            line.Class = Verb(spans);
            bool named = false;
            foreach (EventSpan s in spans) if (s.Rgb >= 0) named = true;
            for (int i = 0; i < spans.Count; i++)
            {
                EventSpan s = spans[i];
                s.Role = s.Rgb >= 0 && !IsVerb(s.Text) ? EventRole.Name : named ? EventRole.Verb : EventRole.Text;
                spans[i] = s;
            }
        }
        OneSwatchPerName(spans);
        string a = Name(ownPlayer), b = Name(ownAircraft);
        for (int i = 0; i < spans.Count; i++)
        {
            EventSpan s = spans[i];
            if (s.Role != EventRole.Name) continue;
            string n = Name(s.Text);
            s.Own = n.Length > 0 && (n == a || n == b);
            line.Own |= s.Own;
            if (s.Own && n == a) You(spans, i, ref s, ownPlayer.Trim());
            spans[i] = s;
        }
        line.Truncated = Fit(spans, maxChars);
        line.Spans = spans.ToArray();
        line.Chars = Cells(spans);
        return line;
    }

    // Shorter than any player name and found at once.
    private static void You(List<EventSpan> spans, int i, ref EventSpan s, string name)
    {
        int at = s.Text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return;
        s.Text = s.Text.Substring(0, at) + "You" + s.Text.Substring(at + name.Length);
        if (i + 1 >= spans.Count || !spans[i + 1].Text.StartsWith(" was ", StringComparison.OrdinalIgnoreCase)) return;
        EventSpan verb = spans[i + 1];
        verb.Text = " were " + verb.Text.Substring(5);
        spans[i + 1] = verb;
    }

    private static List<EventSpan> Runs(string s)
    {
        var runs = new List<EventSpan>();
        var open = new List<int>();
        var text = ZString.CreateStringBuilder();
        try
        {
            int rgb = -1, i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '<')
                {
                    if (i + 1 < s.Length && s[i + 1] == '<') { text.Append('<'); i++; continue; }
                    int close = s.IndexOf('>', i + 1);
                    if (close > i + 1 && IsTag(s, i + 1, close))
                    {
                        int at = i + 1, nameEnd = at;
                        if (s[nameEnd] == '/') nameEnd++;
                        while (nameEnd < close && s[nameEnd] != '=' && s[nameEnd] != ' ') nameEnd++;
                        string name = s.Substring(at, nameEnd - at).ToLowerInvariant();
                        string value = nameEnd < close && s[nameEnd] == '=' ? s.Substring(nameEnd + 1, close - nameEnd - 1).Trim().Trim('"', '\'') : null;
                        if (name == "color" || name[0] == '#')
                        {
                            FlushRun(runs, ref text, rgb);
                            int parsed = Color(name[0] == '#' ? name : value);
                            open.Add(parsed >= 0 ? parsed : rgb);
                            rgb = open[open.Count - 1];
                        }
                        else if (name == "/color")
                        {
                            FlushRun(runs, ref text, rgb);
                            if (open.Count > 0) open.RemoveAt(open.Count - 1);
                            rgb = open.Count > 0 ? open[open.Count - 1] : -1;
                        }
                        i = close + 1;
                        continue;
                    }
                }
                text.Append(c < ' ' ? ' ' : c);
                i++;
            }
            FlushRun(runs, ref text, rgb);
            return runs;
        }
        finally
        {
            text.Dispose();
        }
    }

    private static void FlushRun(List<EventSpan> runs, ref Utf16ValueStringBuilder text, int rgb)
    {
        if (text.Length == 0) return;
        if (runs.Count > 0 && runs[runs.Count - 1].Rgb == rgb)
        {
            EventSpan last = runs[runs.Count - 1];
            last.Text += text.ToString();
            runs[runs.Count - 1] = last;
        }
        else runs.Add(new EventSpan { Text = text.ToString(), Rgb = rgb });
        text.Clear();
    }

    private static bool IsTag(string s, int from, int close)
    {
        if (close - from > 80) return false;
        char first = s[from];
        if (!(first == '/' || first == '#' || char.IsLetter(first))) return false;
        for (int i = from; i < close; i++) if (s[i] == '<') return false;
        return true;
    }

    public static int Color(string v)
    {
        if (string.IsNullOrEmpty(v)) return -1;
        if (v[0] != '#')
        {
            switch (v.ToLowerInvariant())
            {
                case "black": return 0x000000;
                case "blue": return 0x0000FF;
                case "green": return 0x008000;
                case "orange": return 0xFFA500;
                case "purple": return 0x800080;
                case "red": return 0xFF0000;
                case "white": return 0xFFFFFF;
                case "yellow": return 0xFFFF00;
                case "grey": case "gray": return 0x808080;
                default: return -1;
            }
        }
        string h = v.Substring(1);
        if (h.Length == 3 || h.Length == 4) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
        else if (h.Length == 8) h = h.Substring(0, 6);
        if (h.Length != 6) return -1;
        return int.TryParse(h, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out int rgb) ? rgb : -1;
    }

    private static void Normalise(List<EventSpan> spans)
    {
        bool space = true;
        using (var sb = ZString.CreateStringBuilder())
        {
            for (int i = 0; i < spans.Count; i++)
            {
                EventSpan s = spans[i];
                sb.Clear();
                string src = s.Text;
                for (int j = 0; j < src.Length; j++)
                {
                    char c = src[j];
                    bool white = char.IsWhiteSpace(c);
                    if (white && space) continue;
                    sb.Append(white ? ' ' : c);
                    space = white;
                }
                s.Text = sb.Length == 0 ? "" : sb.ToString();
                spans[i] = s;
            }
        }
        for (int i = spans.Count - 1; i >= 0; i--)
        {
            EventSpan s = spans[i];
            s.Text = s.Text.TrimEnd();
            if (s.Text.Length == 0) { spans.RemoveAt(i); continue; }
            spans[i] = s;
            break;
        }
        for (int i = spans.Count - 1; i >= 0; i--)
            if (spans[i].Text.Length == 0) spans.RemoveAt(i);
    }

    private static int SpeakerLength(List<EventSpan> spans)
    {
        int pos = 0, words = 1, colon = -1;
        for (int i = 0; i < spans.Count; i++)
        {
            string t = spans[i].Text;
            for (int j = 0; j < t.Length; j++)
            {
                char c = t[j];
                if (colon >= 0)
                    return c == ' ' && words <= 4 ? colon + 1 : 0;
                if (c == ':')
                {
                    if (pos < 1 || pos + 1 > SpeakerMax) return 0;
                    colon = pos;
                }
                else if (c == ' ')
                {
                    words++;
                }
                pos++;
            }
        }
        return colon >= 1 && words <= 4 ? colon + 1 : 0;
    }

    private static void SplitAt(List<EventSpan> spans, int at)
    {
        int taken = 0;
        for (int i = 0; i < spans.Count; i++)
        {
            int len = spans[i].Text.Length;
            if (at > taken && at < taken + len)
            {
                EventSpan head = spans[i], tail = spans[i];
                head.Text = spans[i].Text.Substring(0, at - taken);
                tail.Text = spans[i].Text.Substring(at - taken);
                spans[i] = head;
                spans.Insert(i + 1, tail);
                return;
            }
            taken += len;
        }
    }

    private static EventClass Verb(List<EventSpan> spans)
    {
        using (var plain = ZString.CreateStringBuilder())
        using (var all = ZString.CreateStringBuilder())
        {
            for (int i = 0; i < spans.Count; i++)
            {
                EventSpan s = spans[i];
                all.Append(s.Text);
                if (s.Rgb < 0) plain.Append(s.Text);
            }
            ReadOnlySpan<char> plainSpan = plain.AsSpan();
            bool letters = false;
            for (int i = 0; i < plainSpan.Length; i++) if (char.IsLetter(plainSpan[i])) { letters = true; break; }
            return Verb(letters ? plainSpan : all.AsSpan());
        }
    }

    private static EventClass Verb(ReadOnlySpan<char> upper)
    {
        int i = 0, n = upper.Length;
        while (i < n)
        {
            while (i < n && !char.IsLetter(upper[i])) i++;
            int j = i;
            while (j < n && char.IsLetter(upper[j])) j++;
            if (j > i)
            {
                ReadOnlySpan<char> word = upper.Slice(i, j - i);
                if (word.Equals("INTERCEPTED".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Intcp;
                if (word.Equals("DESTROYED".AsSpan(), StringComparison.OrdinalIgnoreCase) || word.Equals("KILLED".AsSpan(), StringComparison.OrdinalIgnoreCase) || word.Equals("SANK".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Kill;
                if (word.Equals("SHOT".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    if (j + 5 <= n && upper.Slice(j, 5).Equals(" DOWN".AsSpan(), StringComparison.OrdinalIgnoreCase) && (j + 5 >= n || !char.IsLetter(upper[j + 5])))
                        return EventClass.Kill;
                }
                else if (word.Equals("DEMOLISHED".AsSpan(), StringComparison.OrdinalIgnoreCase) || word.Equals("COLLAPSED".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Demo;
                else if (word.Equals("CRASHED".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Crash;
                else if (word.Equals("CAPTURED".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Capt;
                else if (word.Equals("JOINED".AsSpan(), StringComparison.OrdinalIgnoreCase) || word.Equals("LEFT".AsSpan(), StringComparison.OrdinalIgnoreCase) || word.Equals("DISCONNECTED".AsSpan(), StringComparison.OrdinalIgnoreCase)) return EventClass.Net;
            }
            i = j;
        }
        return EventClass.Info;
    }

    private static string Name(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        string n = s.Trim().ToUpperInvariant();
        if (n.StartsWith("(ALLY)", StringComparison.Ordinal)) n = n.Substring(6);
        return n.TrimEnd(':', ' ');
    }

    private static bool IsVerb(string s)
    {
        ReadOnlySpan<char> t = s.AsSpan().Trim();
        return t.Length > 0 && t.Length <= 12 && Verb(t) != EventClass.Info;
    }

    private static void OneSwatchPerName(List<EventSpan> spans)
    {
        for (int i = 0; i < spans.Count;)
        {
            int j = i + 1;
            while (j < spans.Count && !spans[j - 1].Text.EndsWith(' ') && !spans[j].Text.StartsWith(' ')) j++;
            int rgb = -1;
            for (int k = i; k < j && rgb < 0; k++)
                if (spans[k].Role == EventRole.Name && spans[k].Rgb >= 0 && HasAlnum(spans[k].Text)) rgb = spans[k].Rgb;
            for (int k = i; k < j; k++)
            {
                EventSpan s = spans[k];
                if (k == i && rgb >= 0) { s.Role = EventRole.Name; s.Rgb = rgb; }
                else if (s.Role == EventRole.Name) s.Rgb = -1;
                spans[k] = s;
            }
            i = j;
        }
    }

    private static bool HasAlnum(string s)
    {
        foreach (char c in s) if (char.IsLetterOrDigit(c)) return true;
        return false;
    }

    private static int Cells(List<EventSpan> spans)
    {
        int n = 0;
        foreach (EventSpan s in spans) n += (s.Swatch ? 1 : 0) + s.Text.Length;
        return n;
    }

    private static bool Fit(List<EventSpan> spans, int max)
    {
        if (Cells(spans) <= max) return false;
        int room = Math.Max(1, max - 2);
        while (spans.Count > 0 && Cells(spans) > room)
        {
            int last = spans.Count - 1;
            EventSpan s = spans[last];
            string t = s.Text.TrimEnd();
            int cut = t.LastIndexOf(' ');
            if (cut > 0) { s.Text = t.Substring(0, cut); spans[last] = s; }
            else if (spans.Count > 1 && Cells(spans) - t.Length - (s.Swatch ? 1 : 0) > 0) spans.RemoveAt(last);
            else
            {
                s.Text = t.Substring(0, Math.Min(t.Length, Math.Max(1, room - (s.Swatch ? 1 : 0))));
                spans[last] = s;
                break;
            }
        }
        if (spans.Count > 0)
        {
            EventSpan s = spans[spans.Count - 1];
            s.Text = s.Text.TrimEnd();
            spans[spans.Count - 1] = s;
        }
        return true;
    }
}

internal sealed class EventRow
{
    public EventLine Line;

    public string Stamp;

    public string Raw;
    public float Arrival, RemoveAt;

    public int Serial;

    public int Repeat = 1;

    public bool Alive(float now) => now < RemoveAt;

    /// <summary>When it leaves the screen: the game keeps its lines much longer than it takes to read one.</summary>
    public float Ends => Math.Min(RemoveAt, Arrival + (Line.Own || Line.Class == EventClass.Comm ? EventLog.OwnSeconds : EventLog.OtherSeconds));

    public bool Seen(float now) => now < Ends;

    public float Wipe(float now) => Math.Min(1f, Math.Max(0f, (now - Arrival) / EventLog.WipeSeconds));

    public bool Bright(float now) => now - Arrival < EventLog.BrightSeconds;

    public float Alpha(float now)
    {
        float left = Ends - now, fade = Math.Min(EventLog.FadeSeconds, (Ends - Arrival) * 0.5f);
        return left <= 0f ? 0f : left >= fade || fade <= 0f ? 1f : left / fade;
    }
}

/// <summary>
/// Keeps the recent kill feed and chat rows for the HUD event log: merges repeats, fades old rows, and applies the class
/// filter and declutter level when choosing which to show.
/// </summary>
internal sealed class EventLog
{
    public const int Capacity = 6;

    public const int ShownRows = 3;
    public const float WipeSeconds = 0.18f, BrightSeconds = 1.5f, FadeSeconds = 1f, FallbackSeconds = 12f, OwnSeconds = 12f, OtherSeconds = 8f;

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

    // Rows naming the player always show; the per-class filter only hides other people's traffic.
    public static bool Shows(BoardDeclutter level, EventRow row, int hidden = 0) =>
        (row.Line.Own || (hidden & (1 << (int)row.Line.Class)) == 0) &&
        (level != BoardDeclutter.Minimal || row.Line.Class == EventClass.Comm || (row.Line.Class == EventClass.Kill && row.Line.Own));

    public int Select(float now, BoardDeclutter level, EventRow[] into, int hidden = 0)
    {
        int total = 0;
        for (int i = 0; i < count; i++) if (ring[i].Seen(now) && Shows(level, ring[i], hidden)) total++;
        int skip = Math.Max(0, total - Math.Min(into.Length, ShownRows)), seen = 0, n = 0;
        for (int i = 0; i < count && n < into.Length; i++)
            if (ring[i].Seen(now) && Shows(level, ring[i], hidden) && seen++ >= skip) into[n++] = ring[i];
        return n;
    }

    public int Signature(float now, BoardDeclutter level, int hidden = 0)
    {
        unchecked
        {
            int h = (17 + (int)level) * 31 + hidden;
            for (int i = 0; i < count; i++)
            {
                EventRow r = ring[i];
                if (!r.Seen(now) || !Shows(level, r, hidden)) continue;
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
        long sec = s % 60;
        using (var sb = ZString.CreateStringBuilder())
        {
            if (m < 10) sb.Append('0');
            sb.Append(m);
            sb.Append(':');
            if (sec < 10) sb.Append('0');
            sb.Append(sec);
            return sb.ToString();
        }
    }
}
