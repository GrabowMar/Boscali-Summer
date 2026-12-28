using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum CueSource : byte { Action, Reserve, Allocation, Score }

internal enum CueClass : byte { Sys, Wpn, Dmg, Funds, Rsv, Msn }

internal enum CueSeverity : byte { Normal, Caution, Alert }

internal sealed class Cue
{
    public CueSource Source;
    public CueClass Class;
    public CueSeverity Severity;

    public string Text;

    public float Arrival, Life;

    public float Start;

    public int Serial;

    public float Age(float now) => now - Start;
    public bool Alive(float now) => now - Start < Life;
}

/// <summary>
/// Short list of recent game messages (action reports, reserve, funds, score) for the mod's cue lines: expiry, declutter
/// choice, and a check that falls back to the game's own text.
/// </summary>
internal sealed class CueLog
{
    public const int Capacity = 4, MaxShown = 2;
    public const float MinLife = 3f, DefaultSeconds = 3f, MaxSeconds = 8f;

    public const float MissSeconds = 0.6f;
    private const int Sources = 4;

    private readonly Cue[] ring = new Cue[Capacity];
    private readonly float[] missSince = { float.NaN, float.NaN, float.NaN, float.NaN };
    private int count, serial;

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
        // Classify on capitals; show the words as the game wrote them.
        string text = CueFit.Fit(TextClean.Plain(rich));
        if (count == Capacity)
        {
            Array.Copy(ring, 1, ring, 0, Capacity - 1);
            count--;
        }
        float start = count > 0 ? CueTimeline.StartOf(arrival, ring[count - 1].Arrival, ring[count - 1].Start) : arrival;
        var cue = new Cue
        {
            Source = source, Class = cls, Severity = severity, Text = text,
            Arrival = arrival, Start = start, Life = CueTimeline.LifeOf(seconds, text.Length), Serial = ++serial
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

    public bool Healthy(CueSource source, float now, bool nativeShowing)
    {
        int s = (int)source;
        if (!nativeShowing || LiveCount(source, now) > 0) { missSince[s] = float.NaN; return true; }
        if (float.IsNaN(missSince[s])) missSince[s] = now;
        return now - missSince[s] <= MissSeconds;
    }
}

/// <summary>
/// Sorts the game's short HUD messages by source and keyword into damage, weapon, system, funds or reserve, and raises
/// failures and armed-weapon messages to caution.
/// </summary>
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
    /// <summary>Characters one row holds; the painter sets it from the size of the words.</summary>
    public static int MaxChars = 50;

    public static string Fit(string plain)
    {
        if (plain.Length <= MaxChars) return plain;
        int cut = MaxChars;
        while (cut > 0 && plain[cut] != ' ') cut--;
        return cut == 0 ? plain.Substring(0, MaxChars) : plain.Substring(0, cut).TrimEnd(' ', '-', ',', ':', ';', '(', '/');
    }
}

internal static class CueTimeline
{
    public const float ShowSeconds = 0.32f,  FadeSeconds = 0.35f, SlideSeconds = 0.12f;

    public const float GroupSeconds = 0.05f, StaggerSeconds = 0.09f;

    public static readonly float[] Steps = { 1f, 0.55f, 0.85f, 0.3f, 0f };

    /// <summary>The game's time, or reading time (2.5 s + 0.06 s a character) when that is longer, within MinLife..MaxSeconds.</summary>
    public static float LifeOf(float seconds, int chars)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f) seconds = CueLog.DefaultSeconds;
        return Math.Min(CueLog.MaxSeconds, Math.Max(CueLog.MinLife, Math.Max(seconds, 2.5f + 0.06f * chars)));
    }

    public static float StartOf(float arrival, float previousArrival, float previousStart)
    {
        float later = previousStart + StaggerSeconds;
        return arrival - previousArrival <= GroupSeconds && later > arrival ? later : arrival;
    }

    internal static float EaseOut(float t) => AvEase.EaseOutCubic(t);

    public static float Alpha(float age, float life)
    {
        if (age < 0f || age >= life) return 0f;
        if (age < life - FadeSeconds) return 1f;
        int step = (int)((age - (life - FadeSeconds)) / (FadeSeconds / Steps.Length));
        return Steps[Math.Min(Steps.Length - 1, Math.Max(0, step))];
    }

    public static float Slide(float newerAge) => EaseOut(newerAge / SlideSeconds);

    public static int Stage(float age, float life)
    {
        if (age < 0f) return -2;
        if (age >= life) return -1;
        bool moving = age < ShowSeconds || age >= life - FadeSeconds;
        return moving ? 1 + (int)(Math.Max(0f, age) * 60f) : 0;
    }

    public static int SlideStage(float sinceArrival) => sinceArrival >= 0f && sinceArrival < SlideSeconds + 0.017f ? 1 + (int)(sinceArrival * 60f) : 0;
}
