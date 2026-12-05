using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Cockpit.Hud.Domain;

internal enum CueSource : byte { Action, Reserve, Allocation, Score }

internal enum CueClass : byte { Sys, Wpn, Dmg, Funds, Rsv, Msn }

internal enum CueSeverity : byte { Normal, Caution, Alert }

internal static class CueWords
{
    public static string Of(CueClass c)
    {
        switch (c)
        {
            case CueClass.Wpn: return "WPN";
            case CueClass.Dmg: return "DMG";
            case CueClass.Funds: return "FUNDS";
            case CueClass.Rsv: return "RSV";
            case CueClass.Msn: return "MSN";
            default: return "SYS";
        }
    }
}

internal sealed class Cue
{
    public CueSource Source;
    public CueClass Class;
    public CueSeverity Severity;

    public string Text;

    public float Size;
    public float Arrival, Life;

    public float Start;

    public int Serial;

    public int Seed;

    public float Age(float now) => now - Start;
    public bool Alive(float now) => now - Start < Life;
}

internal sealed class CueLog
{
    public const int Capacity = 4, MaxShown = 2;
    public const float MinLife = 1.2f, DefaultSeconds = 5f, MaxSeconds = 60f;

    public const float MissSeconds = 0.6f;
    private const int Sources = 4;

    private readonly Cue[] ring = new Cue[Capacity];
    private readonly float[] missSince = { float.NaN, float.NaN, float.NaN, float.NaN };
    private int count, serial;

    public int Count => count;

    public Cue this[int i] => ring[i];

    public void Clear()
    {
        Array.Clear(ring, 0, ring.Length);
        count = 0;
        for (int i = 0; i < Sources; i++) missSince[i] = float.NaN;
    }

    public Cue Add(CueSource source, string rich, CueSeverity severity, float arrival, float seconds, CueClass? forced = null)
    {
        Tick(arrival);
        string plain = CueText.Plain(rich);
        if (plain.Length == 0) return null;
        CueClass cls = forced ?? CueText.Classify(plain, source, ref severity);
        string text = CueFit.Fit(plain, out float size);
        if (count == Capacity)
        {
            Array.Copy(ring, 1, ring, 0, Capacity - 1);
            count--;
        }
        float start = count > 0 ? CueTimeline.StartOf(arrival, ring[count - 1].Arrival, ring[count - 1].Start) : arrival;
        var cue = new Cue
        {
            Source = source, Class = cls, Severity = severity, Text = text, Size = size,
            Arrival = arrival, Start = start, Life = CueTimeline.LifeOf(seconds), Serial = ++serial,
            Seed = unchecked((int)Deterministic.HashString(text))
        };
        ring[count++] = cue;
        return cue;
    }

    public void Tick(float now)
    {
        if (count > 0 && now + 0.5f < ring[count - 1].Arrival) Clear();
    }

    public int LiveCount(CueSource source, float now)
    {
        int n = 0;
        for (int i = 0; i < count; i++) if (ring[i].Source == source && ring[i].Alive(now)) n++;
        return n;
    }

    public static bool Shows(BoardDeclutter level, Cue cue) => level != BoardDeclutter.Minimal || cue.Severity != CueSeverity.Normal;

    public int Select(float now, BoardDeclutter level, int chargeMask, Cue[] into)
    {
        int n = 0;
        for (int i = count - 1; i >= 0 && n < into.Length && n < MaxShown; i--)
        {
            Cue c = ring[i];
            if (c.Alive(now) && (chargeMask >> (int)c.Source & 1) != 0 && Shows(level, c)) into[n++] = c;
        }
        return n;
    }

    public static int Signature(float now, BoardDeclutter level, int chargeMask, Cue[] shown, int count)
    {
        unchecked
        {
            int h = 17 + (int)level * 7 + chargeMask * 131;
            for (int i = 0; i < count; i++)
            {
                h = h * 31 + shown[i].Serial;
                h = h * 31 + CueTimeline.Stage(now - shown[i].Start, shown[i].Life);
                h = h * 31 + CueTimeline.SlideStage(now - shown[i].Arrival);
            }
            return h;
        }
    }

    public bool Healthy(CueSource source, float now, bool nativeShowing)
    {
        int s = (int)source;
        if (!nativeShowing || LiveCount(source, now) > 0) { missSince[s] = float.NaN; return true; }
        if (float.IsNaN(missSince[s])) missSince[s] = now;
        return now - missSince[s] <= MissSeconds;
    }
}

internal static class CueText
{
    public static string Plain(string rich) => TextClean.Plain(rich).ToUpperInvariant();

    public static bool Coloured(string rich) => rich != null && rich.Contains("<color", StringComparison.OrdinalIgnoreCase);

    public static bool HasStem(string plain, string stem)
    {
        int at = 0;
        while ((at = plain.IndexOf(stem, at, StringComparison.Ordinal)) >= 0)
        {
            if (at == 0 || !char.IsLetterOrDigit(plain[at - 1])) return true;
            at++;
        }
        return false;
    }

    private static bool HasAny(string plain, params string[] stems)
    {
        for (int i = 0; i < stems.Length; i++) if (HasStem(plain, stems[i])) return true;
        return false;
    }

    public static bool IsArmed(string plain) =>
        plain.Contains("SAFETY LOCK DISABLED") || plain.Contains("SAFETY OFF") ||
        plain.Contains("ENGAGE AT WILL") || HasStem(plain, "ARMED");

    private static bool IsFailure(string plain)
    {
        if (plain.Contains("HOLD FIRE") || plain.Contains("CEASE FIRE")) return false;
        return HasAny(plain, "FAIL", "FIRE", "LEAK", "DAMAGE", "DESTROY", "DETACH", "LOST", "OVERHEAT", "STALL", "MALFUNCTION", "UNABLE", "JAMMED", "SEVERED", "INOPERATIVE");
    }

    private static bool IsMoney(string plain) =>
        plain.Contains('$') || HasAny(plain, "FUNDS", "COST", "CREDIT", "SCORE", "ALLOCATION", "BONUS", "REWARD", "REFUND", "SORTIE") || IsScoreLine(plain);

    private static bool IsScoreLine(string plain)
    {
        int plus = plain.LastIndexOf('+');
        if (plus < 0 || plus >= plain.Length - 1) return false;
        for (int i = plus + 1; i < plain.Length; i++)
        {
            char c = plain[i];
            if (c == ' ' && i == plus + 1) continue;
            return char.IsDigit(c);
        }
        return false;
    }

    public static CueClass Classify(string plain, CueSource source, ref CueSeverity severity)
    {
        if (source == CueSource.Reserve) return CueClass.Rsv;
        if (source == CueSource.Allocation || source == CueSource.Score) return CueClass.Funds;
        if (severity == CueSeverity.Alert || IsFailure(plain))
        {
            if (severity == CueSeverity.Normal) severity = CueSeverity.Caution;
            return CueClass.Dmg;
        }
        if (HasAny(plain, "INSUFFICIENT") && severity == CueSeverity.Normal) severity = CueSeverity.Caution;
        if (IsMoney(plain)) return CueClass.Funds;
        if (HasAny(plain, "RADAR", "JAMMER", "JAMMING", "ECM", "GEAR", "ASSIST", "AUTOPILOT", "HOVER", "LIGHTS", "HOOK", "FLAPS")) return CueClass.Sys;
        if (HasAny(plain, "WEAPON", "SAFETY", "ARMED", "DISARMED", "ARMING", "REARM", "GUN", "TURRET", "MISSILE", "BOMB", "ROCKET", "AMMO", "CHAFF", "FLARE", "FIRE"))
        {
            if (severity == CueSeverity.Normal && IsArmed(plain)) severity = CueSeverity.Caution;
            return CueClass.Wpn;
        }
        return CueClass.Sys;
    }
}

internal static class CueFit
{
    public const float MaxWidth = CueLayout.Width - CueLayout.TextInset - 2f * CueLayout.HugGap, BigSize = 16f, SmallSize = 14f, Advance = 0.65f;
    public static readonly int BigChars = (int)(MaxWidth / (Advance * BigSize)), SmallChars = (int)(MaxWidth / (Advance * SmallSize));

    public static string Fit(string plain, out float size)
    {
        if (plain.Length <= BigChars) { size = BigSize; return plain; }
        size = SmallSize;
        if (plain.Length <= SmallChars) return plain;
        int cut = SmallChars;
        while (cut > 0 && plain[cut] != ' ') cut--;
        if (cut == 0) return plain.Substring(0, SmallChars);
        return plain.Substring(0, cut).TrimEnd(' ', '-', ',', ':', ';', '(', '/');
    }
}

internal static class CueTimeline
{
    public const float ShowSeconds = 0.32f, SnapSeconds = 0.14f, FlashSeconds = 0.12f, FadeSeconds = 0.35f, SlideSeconds = 0.12f;

    public const float GroupSeconds = 0.05f, StaggerSeconds = 0.09f;

    public const float BracketRun = 46f;

    public const float CharSeconds = 0.025f, DecodeSeconds = 0.3f;

    public static readonly float[] Steps = { 1f, 0.55f, 0.85f, 0.3f, 0f };

    public static float LifeOf(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f) seconds = CueLog.DefaultSeconds;
        return Math.Min(CueLog.MaxSeconds, Math.Max(CueLog.MinLife, seconds));
    }

    public static float StartOf(float arrival, float previousArrival, float previousStart)
    {
        float later = previousStart + StaggerSeconds;
        return arrival - previousArrival <= GroupSeconds && later > arrival ? later : arrival;
    }

    public static float FadeT(float age, float life) => Scalar.Clamp01((age - (life - FadeSeconds)) / FadeSeconds);

    internal static float EaseOut(float t) { t = 1f - Scalar.Clamp01(t); return 1f - t * t * t; }

    public static float BracketOffset(float age, float life)
    {
        if (age >= life - FadeSeconds) { float t = FadeT(age, life); return BracketRun * t * t; }
        return BracketRun * (1f - EaseOut(age / SnapSeconds));
    }

    public static int Locked(float age, int length)
    {
        if (length <= 0) return 0;
        if (age <= 0f) return 0;
        float per = Math.Min(CharSeconds, DecodeSeconds / length);
        return Math.Min(length, (int)((age + 0.002f) / per));
    }

    public static float Alpha(float age, float life)
    {
        if (age < 0f || age >= life) return 0f;
        if (age < life - FadeSeconds) return 1f;
        int step = (int)((age - (life - FadeSeconds)) / (FadeSeconds / Steps.Length));
        return Steps[Math.Min(Steps.Length - 1, Math.Max(0, step))];
    }

    public static bool Flash(float age) => age >= 0f && age < FlashSeconds;

    public static float Slide(float newerAge) => EaseOut(newerAge / SlideSeconds);

    public static int Stage(float age, float life)
    {
        if (age < 0f) return -2;
        if (age >= life) return -1;
        bool moving = age < ShowSeconds || age >= life - FadeSeconds;
        return moving ? 1 + (int)(Math.Max(0f, age) * 60f) : 0;
    }

    public static int SlideStage(float sinceArrival) => sinceArrival >= 0f && sinceArrival < SlideSeconds + 0.017f ? 1 + (int)(sinceArrival * 60f) : 0;

    public static ScopeTone Raise(ScopeTone tone)
    {
        switch (tone)
        {
            case ScopeTone.Dim:
            case ScopeTone.Faint: return ScopeTone.Ink;
            case ScopeTone.Ink: return ScopeTone.Hi;
            default: return ScopeTone.White;
        }
    }

    public static ScopeTone ToneOf(CueSeverity severity) => severity == CueSeverity.Alert ? ScopeTone.Red : severity == CueSeverity.Caution ? ScopeTone.Amber : ScopeTone.Ink;
}

internal static class CueDecode
{
    public const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public const float TickHz = 30f;

    public static int Fill(char[] into, string text, float age, int seed)
    {
        int n = Math.Min(into.Length, text.Length), locked = CueTimeline.Locked(age, text.Length), tick = (int)(Math.Max(0f, age) * TickHz);
        for (int i = 0; i < n; i++)
        {
            char c = text[i];
            into[i] = i < locked || c == ' ' ? c : Glyphs[(int)(Mix(seed, i, tick) % (uint)Glyphs.Length)];
        }
        return n;
    }

    private static uint Mix(int seed, int place, int tick)
    {
        unchecked
        {
            uint h = (uint)seed * 2654435761u + (uint)place * 40503u + (uint)tick * 2246822519u + 374761393u;
            h ^= h >> 15; h *= 2246822519u;
            h ^= h >> 13; h *= 3266489917u;
            h ^= h >> 16;
            return h;
        }
    }
}

internal static class CueLayout
{
    public const float Left = 12f, Width = 281f, Pitch = 24f, ShelfBlock = 16f;

    public const float TextInset = 12f, HugGap = 8f, Arm = 5f;

    public const float ShelfRow = 4f, MessageRow = 11f, UnderlineRow = 21f, BracketTop = 1f, BracketBottom = 21f, BareLift = 0f;

    public static float ShelfWidth(int captionChars) => (float)Math.Ceiling(TextInset + captionChars * 12f * 0.65f + 4f + 40f - 0.001f);

    public static float Offset(Cue[] shown, int place, float now)
    {
        float y = 0f;
        for (int k = 0; k < place; k++) y += Pitch * CueTimeline.Slide(now - shown[k].Arrival);
        return y;
    }
}
