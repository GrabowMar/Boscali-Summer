using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal struct TickerLine
{
    public HudTone Tone;
    public string Channel, Text, Detail;

    public int Count;

    public float Age;
}

/// <summary>
/// Queue behind the HUD's single notice line: ranks notices by urgency, counts repeats, splits long text into timed pages,
/// and lets the answer to a key press jump the queue.
/// </summary>
internal sealed class NoticeTicker
{
    public const int Capacity = 6;
    public const float InfoSeconds = 6f, CautionSeconds = 8f, WarningSeconds = 20f;
    public const float QueueSeconds = 20f;
    /// <summary>How long the answer to a key stands at least: it never waits in the queue, the offer it makes would be over.</summary>
    public const float PromptSeconds = 5f;

    public const float PhaseSeconds = 3f;

    public const int PageChars = 44, WarningPageChars = 34;
    public const int MaxCount = 99;

    private struct Entry
    {
        public bool Active, Shown;
        public string Channel, Text, Detail;
        public HudTone Tone;
        public int Count;
        public long Seq;
        public float Expires, ShownAt;
    }

    private readonly Entry[] entries = new Entry[Capacity];
    private long seq;

    public static float Dwell(HudTone tone) =>
        tone == HudTone.Warning ? WarningSeconds : tone == HudTone.Caution ? CautionSeconds : InfoSeconds;

    private static float Hold(float least, HudTone tone, string text, string detail) =>
        Math.Max(least, (PageCount(text, Budget(tone)) + (string.IsNullOrEmpty(detail) ? 0 : PageCount(detail, Budget(tone)))) * PhaseSeconds);

    public static int Budget(HudTone tone) => tone == HudTone.Warning ? WarningPageChars : PageChars;

    // Among cautions a radar spike goes last: it repeats all the time (the RWR scope shows it) and would push other calls off.
    private static int Rank(string channel, HudTone tone) =>
        Same(channel, HudBus.Prompt) ? int.MaxValue : (int)tone * 2 + (tone == HudTone.Caution && Same(channel, "rwr") ? 0 : 1);

    public void Push(string channel, HudTone tone, string text, string detail, float now)
    {
        if (string.IsNullOrEmpty(text)) return;
        bool prompt = Same(channel, HudBus.Prompt);
        for (int i = 0; i < Capacity; i++)
        {
            if (!entries[i].Active || !Same(entries[i].Channel, channel)) continue;
            if (prompt) { entries[i].Active = false; break; }
            if (!Same(entries[i].Text, text)) continue;
            entries[i].Count = Math.Min(MaxCount, entries[i].Count + 1);
            entries[i].Detail = detail;
            if (tone > entries[i].Tone) entries[i].Tone = tone;
            entries[i].Seq = ++seq;
            entries[i].Expires = now + (entries[i].Shown ? Hold(Dwell(entries[i].Tone), entries[i].Tone, entries[i].Text, entries[i].Detail) : QueueSeconds);
            return;
        }

        int slot = -1;
        for (int i = 0; i < Capacity && slot < 0; i++) if (!entries[i].Active) slot = i;
        if (slot < 0)
        {
            int weakest = 0;
            for (int i = 1; i < Capacity; i++)
            {
                int over = Rank(entries[i].Channel, entries[i].Tone).CompareTo(Rank(entries[weakest].Channel, entries[weakest].Tone));
                if (over < 0 || over == 0 && entries[i].Seq < entries[weakest].Seq) weakest = i;
            }
            if (Rank(channel, tone) < Rank(entries[weakest].Channel, entries[weakest].Tone)) return;
            slot = weakest;
        }
        entries[slot] = new Entry
        {
            Active = true, Channel = channel, Text = text, Detail = detail, Tone = tone, Count = 1, Seq = ++seq,
            Shown = prompt, ShownAt = now, Expires = now + (prompt ? Hold(PromptSeconds, tone, text, detail) : QueueSeconds),
        };
    }

    public bool Peek(float now, out TickerLine line)
    {
        line = default;
        int best = -1;
        for (int i = 0; i < Capacity; i++)
        {
            if (!entries[i].Active) continue;
            if (entries[i].Expires <= now) { entries[i].Active = false; continue; }
            int over = best < 0 ? 1 : Rank(entries[i].Channel, entries[i].Tone).CompareTo(Rank(entries[best].Channel, entries[best].Tone));
            if (over > 0 || over == 0 && entries[i].Seq > entries[best].Seq) best = i;
        }
        if (best < 0) return false;
        if (!entries[best].Shown)
        {
            entries[best].Shown = true;
            entries[best].ShownAt = now;
            entries[best].Expires = now + Hold(Dwell(entries[best].Tone), entries[best].Tone, entries[best].Text, entries[best].Detail);
        }
        line = new TickerLine
        {
            Tone = entries[best].Tone, Channel = entries[best].Channel, Text = entries[best].Text,
            Detail = entries[best].Detail, Count = entries[best].Count, Age = now - entries[best].ShownAt,
        };
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < Capacity; i++) entries[i] = default;
    }

    public static string CountWord(in TickerLine line) => line.Count > 1 ? "x" + line.Count : null;

    public static int Phase(in TickerLine line)
    {
        int budget = Budget(line.Tone), pages = PageCount(line.Text, budget) + (string.IsNullOrEmpty(line.Detail) ? 0 : PageCount(line.Detail, budget));
        return pages <= 1 ? 0 : (int)(line.Age / PhaseSeconds) % pages;
    }

    public static string Words(in TickerLine line) => Words(line, Phase(line));

    public static string Words(in TickerLine line, int phase)
    {
        int budget = Budget(line.Tone), textPages = PageCount(line.Text, budget);
        if (phase < textPages) return Page(line.Text, phase, budget);
        string head = line.Text ?? "";
        int cut = head.IndexOf(" - ", StringComparison.Ordinal);
        string detail = Page(line.Detail, phase - textPages, budget);
        return cut > 0 ? head.Substring(0, cut) + " · " + detail : detail;
    }

    public static int PageCount(string s, int budget = PageChars)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= budget) return 1;
        int n = 0;
        for (int at = 0; at < s.Length; at = Next(s, Cut(s, at, budget))) n++;
        return n;
    }

    public static string Page(string s, int index, int budget = PageChars)
    {
        int n = 0;
        for (int at = 0; s != null && at < s.Length; at = Next(s, Cut(s, at, budget)), n++)
            if (n == index) return s.Substring(at, Cut(s, at, budget) - at);
        return "";
    }

    private static int Cut(string s, int at, int budget)
    {
        if (s.Length - at <= budget) return s.Length;
        int cut = at + budget, space = s.LastIndexOf(' ', cut);
        cut = space > at ? space : cut;
        while (cut - at > 2 && IsSeparator(s[cut - 1]) && s[cut - 2] == ' ') cut -= 2;
        return cut;
    }

    private static bool IsSeparator(char c) => c == '-' || c == '·';

    private static int Next(string s, int at)
    {
        at = SkipSpaces(s, at);
        if (at < s.Length && IsSeparator(s[at]) && (at + 1 == s.Length || s[at + 1] == ' ')) at = SkipSpaces(s, at + 1);
        return at;
    }

    private static int SkipSpaces(string s, int at)
    {
        while (at < s.Length && s[at] == ' ') at++;
        return at;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
}
