using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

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

/// <summary>
/// Decides which cockpit warning gets the top centre banner (PULL UP, MISSILE, FIRE, ENGINE OUT) and when LOCKED or BINGO
/// FUEL shrinks to a chip, with hold and re-arm times.
/// </summary>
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

    public bool Chip(float now, out AlertKind kind)
    {
        for (int k = 0; k < Count; k++)
        {
            kind = (AlertKind)k;
            if ((active >> k & 1) == 0) continue;
            if (IsWarning(kind)) break;
            if (now - since[k] >= SpotlightS) return true;
        }
        kind = default;
        return false;
    }
}

/// <summary>
/// Words of the warning banner: the alert name, its detail line, the countdown bar, the flashing, and the FLARE, CHAFF or
/// BEAM call for an inbound missile.
/// </summary>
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

    public static bool Lit(AlertKind kind, float age, float ttiS) => !AlertBoard.IsWarning(kind) || !HudFlash.Window(age, ttiS) || HudFlash.On(age);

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

    private static int Up(char[] b, int n, string s)
    {
        for (int i = 0; i < s.Length && n < b.Length; i++) b[n++] = char.ToUpperInvariant(s[i]);
        return n;
    }
}

/// <summary>
/// Geometry of the ring of off-screen threat arrows round the view centre: whether a missile needs an arrow, its angle, its
/// size by time to impact, and label stacking.
/// </summary>
internal static class ThreatRing
{
    public const float WidthShare = 0.27f, HeightShare = 0.30f;

    public const float BelowRatio = 0.5f;

    public static bool Place(float x, float y, float z, float sx, float sy, float rx, float ry, float halfW, float halfH, out float angleDeg)
    {
        if (z > 0f)
        {
            float ey = sy < 0f ? ry * BelowRatio : ry;
            if (Math.Abs(sx) <= halfW && Math.Abs(sy) <= halfH && (sx / rx) * (sx / rx) + (sy / ey) * (sy / ey) <= 1f)
            {
                angleDeg = 0f;
                return false;
            }
            angleDeg = (float)(Math.Atan2(sy, sx) * 180.0 / Math.PI);
            return true;
        }
        angleDeg = x * x + y * y > 1e-6f
            ? (float)(Math.Atan2(y, x) * 180.0 / Math.PI)
            : -90f;
        return true;
    }

    public static float Reach(float angleDeg, float rx, float ry)
    {
        double a = angleDeg * Math.PI / 180.0, sn = Math.Sin(a), c = Math.Cos(a) / rx, s = sn / (sn < 0.0 ? ry * BelowRatio : ry);
        return (float)(1.0 / Math.Sqrt(c * c + s * s));
    }

    public static float Size(float ttiS) => float.IsNaN(ttiS) ? 14f : 14f + 20f * (1f - Math.Max(0f, Math.Min(1f, (ttiS - 2f) / 10f)));

    /// <summary>A label row's centre y moved clear of the rows already placed (spans x0s..x1s, centres ys): one row beyond each clash, up above the horizon and down below it.</summary>
    public static float Stack(float x0, float x1, float y, float rowH, float[] x0s, float[] x1s, float[] ys, int count)
    {
        float step = y >= 0f ? rowH : -rowH;
        // Each move passes one row for good, so count + 1 passes always settle.
        for (int pass = 0; pass <= count; pass++)
        {
            bool moved = false;
            for (int j = 0; j < count; j++)
                if (x0 < x1s[j] && x1 > x0s[j] && Math.Abs(y - ys[j]) < rowH)
                {
                    y = ys[j] + step;
                    moved = true;
                }
            if (!moved) break;
        }
        return y;
    }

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

    public static bool HomeWanted(bool joker, bool bingo, bool winchester, DamageFlags damage, int enginesOut, float detached) =>
        joker || bingo || winchester || damage != DamageFlags.None || enginesOut > 0 || detached > 0.02f;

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

    public static float BackOut(float t) => Core.Math.AvEase.EaseOutBack(t, 1f);
}

internal struct HudMessage
{
    public HudTone Tone;
    public string Text, Detail;
    public float Bar;
}

/// <summary>
/// Holds the live status lines and notices that the cockpit and other extensions post to the HUD, drops lines nobody
/// refreshes, and rotates them when no notice is waiting.
/// </summary>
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
