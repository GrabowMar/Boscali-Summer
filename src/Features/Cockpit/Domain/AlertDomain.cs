using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Scope;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum AlertKind : byte { PullUp, Missile, Fire, EngineOut, Locked, Bingo }

internal struct AlertInputs
{
    public int Missiles;
    public string Seeker;
    public float MissileTtiS;

    public bool PullUp;
    public float GroundS;
    public bool Fire;
    public int Engines, EnginesOut;

    public bool Locked;
    public string LockName;

    public bool Bingo;

    public int Raised =>
        (Missiles > 0 ? 1 << (int)AlertKind.Missile : 0) | (PullUp ? 1 << (int)AlertKind.PullUp : 0) | (Fire ? 1 << (int)AlertKind.Fire : 0) |
        (EnginesOut > 0 ? 1 << (int)AlertKind.EngineOut : 0) | (Locked ? 1 << (int)AlertKind.Locked : 0) | (Bingo ? 1 << (int)AlertKind.Bingo : 0);
}

internal sealed class AlertBoard
{
    public const int Count = 6;
    public const float HoldS = 0.8f, SpotlightS = 4f, RearmS = 5f;

    public const float GearDownSinkMps = 10f;

    private readonly float[] since = new float[Count], seen = new float[Count];
    private int active;

    public AlertBoard() => Reset();

    public void Reset()
    {
        for (int k = 0; k < Count; k++) since[k] = seen[k] = float.NegativeInfinity;
        active = 0;
    }

    public bool IsUp(AlertKind kind) => (active >> (int)kind & 1) != 0;

    public float Since(AlertKind kind) => since[(int)kind];

    public static bool IsWarning(AlertKind kind) => kind <= AlertKind.EngineOut;

    public static bool PullUp(TerrainCue cue, float climbMps, bool gearDown) => cue == TerrainCue.PullUp && (!gearDown || -climbMps >= GearDownSinkMps);

    public void Update(int raised, float now)
    {
        for (int k = 0; k < Count; k++)
        {
            int bit = 1 << k;
            if ((raised & bit) != 0)
            {
                if ((active & bit) == 0 && now - seen[k] > RearmS) since[k] = now;
                seen[k] = now;
                active |= bit;
            }
            else if ((active & bit) != 0 && now - seen[k] > HoldS) active &= ~bit;
        }
    }

    public bool Banner(float now, out AlertKind kind)
    {
        for (int k = 0; k < Count; k++)
        {
            kind = (AlertKind)k;
            if ((active >> k & 1) != 0 && (IsWarning(kind) || now - since[k] < SpotlightS)) return true;
        }
        kind = default;
        return false;
    }
}

internal static class AlertText
{
    private static readonly string[] Words = { "PULL UP", "MISSILE", "FIRE", "ENGINE OUT", "LOCKED", "BINGO FUEL" };

    public static string Word(AlertKind kind) => Words[(int)kind];

    public const float CountdownS = 10f;

    public static float Countdown(AlertKind kind, in AlertInputs a)
    {
        float s = kind == AlertKind.Missile ? a.MissileTtiS : kind == AlertKind.PullUp ? a.GroundS : float.NaN;
        return float.IsNaN(s) || float.IsInfinity(s) ? float.NaN : Math.Max(0f, Math.Min(1f, s / CountdownS));
    }

    public static bool Lit(AlertKind kind, float age, float ttiS)
    {
        if (age < TopCentre.OnsetS) return TopCentre.Lit(age, TopCentre.UrgentHz);
        if (kind != AlertKind.Missile) return true;
        return TopCentre.Lit(age, ttiS < 3f ? TopCentre.UrgentHz : TopCentre.BlinkHz);
    }

    public static ThreatCue MissileCall(string seeker, float ttiS)
    {
        ThreatSeeker s = ThreatMath.ClassOf(seeker);
        if (s == ThreatSeeker.Ir) return ThreatCue.Flare;
        if (s != ThreatSeeker.Radar) return ThreatCue.Inbound;
        return !float.IsNaN(ttiS) && ttiS <= ThreatMath.ChaffNowS ? ThreatCue.Chaff : ThreatCue.Beam;
    }

    public static string CallWord(ThreatCue c) => c == ThreatCue.Flare ? "FLARE" : c == ThreatCue.Chaff ? "CHAFF" : c == ThreatCue.Beam ? "BEAM" : "";

    public static int Detail(char[] b, AlertKind kind, in AlertInputs a)
    {
        int n = 0;
        switch (kind)
        {
            case AlertKind.Missile:
                if (!string.IsNullOrEmpty(a.Seeker)) n = Up(b, n, a.Seeker);
                break;
            case AlertKind.PullUp:
                n = AvNumFormat.Append(b, n, "TERRAIN");
                if (Finite(a.GroundS)) { n = AvNumFormat.Write(b, Sep(b, n), Math.Max(0f, a.GroundS), 0); n = AvNumFormat.Append(b, n, "S"); }
                break;
            case AlertKind.Fire:
                n = AvNumFormat.Append(b, n, "AIRFRAME");
                break;
            case AlertKind.EngineOut:
                if (a.Engines > 1 && a.EnginesOut < a.Engines)
                {
                    n = AvNumFormat.Write(b, n, a.EnginesOut, 0);
                    n = AvNumFormat.Append(b, n, " OF ");
                    n = AvNumFormat.Write(b, n, a.Engines, 0);
                    n = AvNumFormat.Append(b, n, " ENGINES");
                }
                else n = AvNumFormat.Append(b, n, "NO THRUST");
                break;
            case AlertKind.Locked:
                if (!string.IsNullOrEmpty(a.LockName)) n = Up(b, n, a.LockName);
                break;
        }
        return n;
    }

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    private static int Sep(char[] b, int n) => n == 0 ? 0 : AvNumFormat.Append(b, n, " · ");

    private static int Up(char[] b, int n, string s)
    {
        for (int i = 0; i < s.Length && n < b.Length; i++) b[n++] = char.ToUpperInvariant(s[i]);
        return n;
    }
}

internal static class ThreatRing
{
    public const float WidthShare = 0.27f, HeightShare = 0.30f;

    public const float BelowRatio = 0.5f;

    public static bool Place(float x, float y, float z, float sx, float sy, float rx, float ry, float halfW, float halfH, out float angleDeg)
    {
        angleDeg = -90f;
        if (z > 0f)
        {
            float ey = sy < 0f ? ry * BelowRatio : ry;
            if (Math.Abs(sx) <= halfW && Math.Abs(sy) <= halfH && (sx / rx) * (sx / rx) + (sy / ey) * (sy / ey) <= 1f) return false;
            angleDeg = (float)(Math.Atan2(sy, sx) * 180.0 / Math.PI);
            return true;
        }
        if (x * x + y * y > 1e-6f) angleDeg = (float)(Math.Atan2(y, x) * 180.0 / Math.PI);
        return true;
    }

    public static float Reach(float angleDeg, float rx, float ry)
    {
        double a = angleDeg * Math.PI / 180.0, sn = Math.Sin(a), c = Math.Cos(a) / rx, s = sn / (sn < 0.0 ? ry * BelowRatio : ry);
        return (float)(1.0 / Math.Sqrt(c * c + s * s));
    }

    public static float Size(float ttiS) => float.IsNaN(ttiS) ? 14f : 14f + 20f * (1f - Math.Max(0f, Math.Min(1f, (ttiS - 2f) / 10f)));

    public const float EdgeS = 6f, EdgeMax = 0.70f;

    public static float EdgeAlpha(float ttiS) => !(ttiS < EdgeS) ? 0f : EdgeMax * (0.25f + 0.75f * (1f - Math.Max(0f, ttiS) / EdgeS));

    public static bool ExitsSide(float angleDeg, float hw, float hh, out float ex, out float ey)
    {
        double a = angleDeg * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
        double tx = Math.Abs(c) > 1e-6 ? hw / Math.Abs(c) : double.MaxValue, ty = Math.Abs(s) > 1e-6 ? hh / Math.Abs(s) : double.MaxValue, t = Math.Min(tx, ty);
        ex = (float)(c * t);
        ey = (float)(s * t);
        return tx <= ty;
    }

    public static bool Lit(float ttiS, float now) => !(ttiS < 3f) || TopCentre.Lit(now, TopCentre.UrgentHz);
}

internal enum CalloutKind : byte { None, Missed, Decoyed, Hit, Destroyed }

internal sealed class ShotCallouts
{
    public const float PopS = 0.12f, HoldS = 1.5f, FadeS = 0.3f, LifeS = PopS + HoldS + FadeS, GuardS = 1f;

    private static readonly string[] Words = { "", "MISSED", "DECOYED", "HIT", "DESTROYED" };
    private static readonly AvIcon[] Icons = { AvIcon.None, AvIcon.Circle, AvIcon.Unlink, AvIcon.Target, AvIcon.Burst };

    public CalloutKind Kind { get; private set; }

    public string Sub { get; private set; }
    public float At { get; private set; } = float.NegativeInfinity;

    public int Streak { get; private set; }

    public int Version { get; private set; }

    public void Push(CalloutKind kind, string sub, float now)
    {
        if (kind == CalloutKind.None) return;
        bool live = Live(now);
        if (live && kind < Kind && now - At < GuardS) return;
        Streak = kind == CalloutKind.Destroyed ? (live && Kind == CalloutKind.Destroyed ? Streak + 1 : 1) : 0;
        Kind = kind;
        Sub = sub;
        At = now;
        Version++;
    }

    public bool Live(float now) => Kind != CalloutKind.None && now - At < LifeS;

    public void Clear()
    {
        Kind = CalloutKind.None;
        Streak = 0;
        Version++;
    }

    public static string Word(CalloutKind kind) => Words[(int)kind];

    public static AvIcon Icon(CalloutKind kind) => Icons[(int)kind];

    public static CalloutKind Of(ShotState state) =>
        state == ShotState.Hit ? CalloutKind.Hit : state == ShotState.Miss ? CalloutKind.Missed : state == ShotState.Defeated ? CalloutKind.Decoyed : CalloutKind.None;

    public static float Alpha(float age) => age < LifeS - FadeS ? 1f : Math.Max(0f, (LifeS - age) / FadeS);

    public static float Scale(float age) => age >= PopS ? 1f : 1.25f - 0.25f * Math.Max(0f, age) / PopS;
}

internal static class ArRules
{
    public const float ObjectiveMinM = 2000f;

    public const float SpinS = 0.35f, SpinFadeS = 0.12f, SpinStartPx = 64f, SpinGapPx = 6f;

    public const float GlitchS = 0.28f, GlitchGapS = 0.6f, GlitchJitterPx = 5f;
    public const int GlitchBars = 4;

    public static bool HomeWanted(bool joker, bool bingo, DamageFlags damage, int enginesOut, float detached) =>
        joker || bingo || damage != DamageFlags.None || enginesOut > 0 || detached > 0.02f;

    public static bool IsHit(in DamageState before, in DamageState now) =>
        (now.Flags & ~before.Flags) != 0 || now.EnginesOut > before.EnginesOut || now.DetachedRatio > before.DetachedRatio + 0.005f;

    public static bool Spin(float age, bool calm, out float close, out float angleDeg, out float alpha)
    {
        close = 1f; angleDeg = 0f; alpha = 0f;
        if (age < 0f || age > SpinS + SpinFadeS) return false;
        float e = calm ? 1f : BackOut(Math.Min(1f, age / SpinS));
        close = e;
        angleDeg = 90f * (1f - e);
        alpha = age < SpinS ? 1f : 1f - (age - SpinS) / SpinFadeS;
        return true;
    }

    public static float SpinRadius(float close, float boxHalf) => SpinStartPx + (boxHalf + SpinGapPx - SpinStartPx) * close;

    public static float BackOut(float t)
    {
        const float c1 = 1f, c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    public static float Jitter(float age, int seed)
    {
        if (age < 0f || age >= GlitchS) return 0f;
        return Noise(seed, (int)(age * 30f)) * GlitchJitterPx * (1f - age / GlitchS);
    }

    public static void Bar(int seed, int index, out float share, out float thickness)
    {
        share = 0.5f + 0.45f * Noise(seed, 101 + index);
        thickness = 2f + 2f * (1f + Noise(seed, 211 + index));
    }

    public static float Noise(int seed, int n)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u ^ (uint)n * 0x85EBCA77u;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return (h & 0xFFFFFF) / (float)0x7FFFFF - 1f;
        }
    }
}

internal struct TickerLine
{
    public HudTone Tone;
    public string Channel, Text, Detail;

    public int Count;

    public float Age;
}

internal sealed class NoticeTicker
{
    public const int Capacity = 6;
    public const float InfoSeconds = 6f, CautionSeconds = 8f, WarningSeconds = 20f;
    public const float QueueSeconds = 20f;

    public const float FreshSeconds = 1.2f;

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

    private static float Hold(HudTone tone, string text, string detail) =>
        Math.Max(Dwell(tone), (PageCount(text, Budget(tone)) + (string.IsNullOrEmpty(detail) ? 0 : PageCount(detail, Budget(tone)))) * PhaseSeconds);

    public static int Budget(HudTone tone) => tone == HudTone.Warning ? WarningPageChars : PageChars;

    public void Push(string channel, HudTone tone, string text, string detail, float now)
    {
        if (string.IsNullOrEmpty(text)) return;
        for (int i = 0; i < Capacity; i++)
        {
            if (!entries[i].Active) continue;
            if (!Same(entries[i].Channel, channel) || !Same(entries[i].Text, text)) continue;
            entries[i].Count = Math.Min(MaxCount, entries[i].Count + 1);
            entries[i].Detail = detail;
            if (tone > entries[i].Tone) entries[i].Tone = tone;
            entries[i].Seq = ++seq;
            entries[i].Expires = now + (entries[i].Shown ? Hold(entries[i].Tone, entries[i].Text, entries[i].Detail) : QueueSeconds);
            return;
        }

        int slot = -1;
        for (int i = 0; i < Capacity && slot < 0; i++) if (!entries[i].Active) slot = i;
        if (slot < 0)
        {
            int weakest = 0;
            for (int i = 1; i < Capacity; i++)
                if (entries[i].Tone < entries[weakest].Tone || entries[i].Tone == entries[weakest].Tone && entries[i].Seq < entries[weakest].Seq) weakest = i;
            if (tone < entries[weakest].Tone) return;
            slot = weakest;
        }
        entries[slot] = new Entry
        {
            Active = true, Channel = channel, Text = text, Detail = detail, Tone = tone, Count = 1, Seq = ++seq,
            Expires = now + QueueSeconds,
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
            if (best < 0 || entries[i].Tone > entries[best].Tone || entries[i].Tone == entries[best].Tone && entries[i].Seq > entries[best].Seq) best = i;
        }
        if (best < 0) return false;
        if (!entries[best].Shown)
        {
            entries[best].Shown = true;
            entries[best].ShownAt = now;
            entries[best].Expires = now + Hold(entries[best].Tone, entries[best].Text, entries[best].Detail);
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

    public static bool IsFresh(in TickerLine line) => line.Age < FreshSeconds;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
}

internal struct HudMessage
{
    public HudTone Tone;
    public string Text, Detail;
    public float Bar;
}

internal sealed class HudFeedStore
{
    public const int Capacity = 16;
    private const float StaleSeconds = 2.5f;
    private readonly Func<float> clock;
    private readonly List<Line> lines = new List<Line>(Capacity);
    private readonly NoticeTicker ticker = new NoticeTicker();
    private Line current;
    private float since;
    public HudFeedStore(Func<float> clock) { this.clock = clock; }
    public HudLineHandle Acquire(string owner, string channel, string key)
    {
        if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(key)) return null;
        foreach (Line line in lines)
            if (line.Owner == owner && line.Channel == channel && line.Key == key) return new HudLineHandle(line.Set, line.Release);
        if (lines.Count == Capacity)
        {
            int stale = -1;
            float now = clock();
            for (int i = 0; i < lines.Count && stale < 0; i++) if (!lines[i].Live(now)) stale = i;
            if (stale < 0) return null;
            lines[stale].Valid = false; lines.RemoveAt(stale);
        }
        var added = new Line(owner, channel, key, clock); lines.Add(added); return new HudLineHandle(added.Set, added.Release);
    }
    public void Notice(string channel, HudTone tone, string text, string detail) =>
        ticker.Push(channel, tone, Clip(text, 160), Clip(detail, 240), clock());
    public void Reset()
    { foreach (Line line in lines) line.Valid = false; lines.Clear(); current = null; ticker.Clear(); }

    public bool Ticker(out TickerLine line) => ticker.Peek(clock(), out line);

    // Fill an idle notice slot from live widgets. Keep each message steady across value
    // refreshes, rotating equal-priority widgets only after the last page of detail.
    public bool Status(ReadOnlySpan<GaugeSpec> visible, out TickerLine line)
    {
        float now = clock();
        int start = current == null ? -1 : lines.IndexOf(current);
        Line best = null;
        bool keep = false;
        for (int step = 1; step <= lines.Count; step++)
        {
            Line candidate = lines[(start + step) % lines.Count];
            if (!candidate.Live(now) || OnBoard(candidate.Channel, visible)) continue;
            if (candidate == current) keep = true;
            if (best == null || candidate.Message.Tone > best.Message.Tone) best = candidate;
        }
        line = default;
        if (best == null) { current = null; return false; }
        if (keep && best != current && current.Message.Tone == best.Message.Tone)
        {
            int budget = NoticeTicker.Budget(current.Message.Tone);
            int pages = NoticeTicker.PageCount(current.Message.Text, budget);
            if (current.Message.Detail.Length > 0) pages += NoticeTicker.PageCount(current.Message.Detail, budget);
            if (now - since < pages * NoticeTicker.PhaseSeconds) best = current;
        }
        if (best != current) { current = best; since = now; }
        line = new TickerLine
        {
            Channel = current.Channel, Tone = current.Message.Tone, Text = current.Message.Text,
            Detail = current.Message.Detail, Count = 1, Age = now - since
        };
        return true;
    }

    private static bool OnBoard(string channel, ReadOnlySpan<GaugeSpec> visible)
    {
        string id = channel == "vg.remora" ? "remora" : channel == "vg.skywell" ? "sky" : channel;
        for (int i = 0; i < visible.Length; i++)
            if (visible[i].Id == id) return true;
        return false;
    }

    private static string Clip(string value, int max) => string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : value.Substring(0, max - 1) + "…";
    private sealed class Line
    {
        public readonly string Owner, Channel, Key;
        public bool Valid = true;
        public HudMessage Message;
        private readonly Func<float> clock;
        private float refreshed;
        private bool released = true;
        public Line(string owner, string channel, string key, Func<float> clock)
        { Owner = owner; Channel = channel; Key = key; this.clock = clock; }
        public bool Live(float now) => Valid && !released && now - refreshed <= StaleSeconds && !string.IsNullOrEmpty(Message.Text);
        public void Set(HudTone tone, string text, string detail, float bar)
        {
            if (!Valid) return;
            Message = new HudMessage { Tone = tone, Text = Clip(text, 160), Detail = Clip(detail, 240),
                Bar = !float.IsFinite(bar) ? 0 : Math.Max(0, Math.Min(1, bar)) };
            refreshed = clock(); released = false;
        }
        public void Release() => released = true;
    }
}
