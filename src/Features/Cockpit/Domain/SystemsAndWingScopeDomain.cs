using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal struct SystemsScope
{
    public DamageState Damage;
    public FuelState Fuel;
    public ArmsState Arms;
    public CmStation[] Cm;
    public int CmCount;

    public float HeadingDeg;

    public bool HasWind;
    public float WindFromDeg, WindMps;

    public float GustMps, Turb01, TempC;

    public float TodH, Cover, CloudBaseM, Rain01;

    public bool HasCloud, InCloud;

    public float ClockS;
    public AvUnits Units;

    public float G, GLimit;

    public float Heat;
    public bool AcesInbound;
}

internal enum SystemsHeadline : byte { Nominal, Structure, Joker, FuelLeak, EngineOut, Bingo, Fire }

internal static class SystemsMath
{

    public static ScopeTone ToneOf(LampState state) => state == LampState.Warning ? ScopeTone.Red : state == LampState.Caution ? ScopeTone.Amber : ScopeTone.Ink;

    public static int Percent(float level01) => (int)Math.Round(Math.Max(0f, Math.Min(1f, level01)) * 100f, MidpointRounding.AwayFromZero);

    public static SystemsHeadline Headline(in DamageState d, in FuelState f)
    {
        if ((d.Flags & DamageFlags.Fire) != 0) return SystemsHeadline.Fire;
        if (f.Valid && f.Bingo) return SystemsHeadline.Bingo;
        if (d.EnginesOut > 0) return SystemsHeadline.EngineOut;
        if ((d.Flags & DamageFlags.FuelLeak) != 0) return SystemsHeadline.FuelLeak;
        if (f.Valid && f.Joker) return SystemsHeadline.Joker;
        if (d.DetachedRatio >= HudDamage.StructureCaution) return SystemsHeadline.Structure;
        return SystemsHeadline.Nominal;
    }

    public static ScopeTone HeadlineTone(SystemsHeadline h, in DamageState d) =>
        h == SystemsHeadline.Fire || h == SystemsHeadline.Bingo || h == SystemsHeadline.EngineOut ? ScopeTone.Red
        : h == SystemsHeadline.Nominal ? ScopeTone.Dim
        : h == SystemsHeadline.Structure && d.DetachedRatio >= HudDamage.StructureWarning ? ScopeTone.Red
        : ScopeTone.Amber;

    private static readonly string[] EngineOut = { "ENG OUT", "ENG 1 OUT", "ENG 2 OUT", "ENG 3 OUT", "ENG 4 OUT" };

    public static string HeadlineText(SystemsHeadline h, in DamageState d)
    {
        switch (h)
        {
            case SystemsHeadline.Fire: return "FIRE";
            case SystemsHeadline.Bingo: return "BINGO";
            case SystemsHeadline.EngineOut: return d.Engines > 1 && d.EnginesOut < d.Engines && d.EnginesOut < EngineOut.Length ? EngineOut[d.EnginesOut] : EngineOut[0];
            case SystemsHeadline.FuelLeak: return "FUEL LEAK";
            case SystemsHeadline.Joker: return "JOKER";
            case SystemsHeadline.Structure: return "STR " + (100 - Percent(d.DetachedRatio)) + "%";
            default: return "NOMINAL";
        }
    }

    public static byte SideOf(float lateralM, float centreBand) =>
        (byte)(lateralM < -centreBand ? ZoneSide.Left : lateralM > centreBand ? ZoneSide.Right : ZoneSide.Centre);

    public const float GaugeLiveG = 2.5f, GaugeHoldSeconds = 3f;

    public static bool GaugeLive(float g, float now, ref float lastAt)
    {
        if (Math.Abs(g) >= GaugeLiveG) lastAt = now;
        return now - lastAt <= GaugeHoldSeconds;
    }

    public static int WindFromDegrees(float deg)
    {
        int d = (int)Math.Round(((deg % 360f) + 360f) % 360f, MidpointRounding.AwayFromZero) % 360;
        return d == 0 ? 360 : d;
    }
}

/// <summary>
/// Drawing rules for the wing scope page: plots wingmen round you, joins them into a formation skeleton, and words and
/// colours their state (FORM, ENGAGE, WINCH, RTB).
/// </summary>
internal static class WingBoardMath
{
    public const float PlotX = 72f, PlotY = 106f, PlotR = 64f, RimM = 700f;

    public const float ClampR = PlotR - 8f;

    public const float TetherM = 30f, TetherFarM = 120f;

    public const float RosterX = 152f, RosterW = 288f, BlockTop = 48f, BlockPitch = 48f, LinePitch = 18f;
    public const int MaxRows = 3;

    public static float Scale => PlotR / RimM;

    public static void Place(float xM, float yM, out float px, out float py, out bool clamped)
    {
        float d = (float)Math.Sqrt(xM * xM + yM * yM) * Scale, k = d > ClampR ? ClampR / d : 1f;
        clamped = k < 1f;
        px = PlotX + xM * Scale * k;
        py = PlotY - yM * Scale * k;
    }

    public static void At(float xM, float yM, out float px, out float py)
    {
        px = PlotX + xM * Scale;
        py = PlotY - yM * Scale;
    }

    public static float BearingDeg(float xM, float yM) => (float)(Math.Atan2(xM, yM) * 180.0 / Math.PI);

    public static string Word(WingState s)
    {
        switch (s)
        {
            case WingState.Join: return "JOIN";
            case WingState.Engage: return "ENGAGE";
            case WingState.Defend: return "DEFEND";
            case WingState.Winch: return "WINCH";
            case WingState.Rtb: return "RTB";
            case WingState.Refit: return "REFIT";
            case WingState.Damaged: return "DAMAGED";
            case WingState.Ground: return "GND";
            case WingState.Land: return "LAND";
            default: return "FORM";
        }
    }

    public static ScopeTone ToneOf(WingState s) =>
        s == WingState.Damaged || s == WingState.Defend || s == WingState.Winch ? ScopeTone.Amber
        : s == WingState.Rtb || s == WingState.Refit || s == WingState.Ground || s == WingState.Land ? ScopeTone.Dim
        : ScopeTone.Ink;

    public static bool Hollow(WingState s) => s == WingState.Join || s == WingState.Winch;

    public static int OutCount(WingBoardMember[] m, int count)
    {
        int n = 0;
        for (int i = 0; i < count; i++) if (m[i].State == WingState.Join) n++;
        return n;
    }

    public static void Skeleton(float[] sx, float[] sy, int n, int[] parent)
    {
        for (int i = 0; i < n; i++)
        {
            float di = sx[i] * sx[i] + sy[i] * sy[i], best = di;
            parent[i] = -1;
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                float dj = sx[j] * sx[j] + sy[j] * sy[j];
                if (dj > di || (dj == di && j > i)) continue;
                float dx = sx[i] - sx[j], dy = sy[i] - sy[j], d = dx * dx + dy * dy;
                if (d < best) { best = d; parent[i] = j; }
            }
        }
    }
}

internal sealed class LabelPlacer
{
    private static readonly float[] Steps = { 0f, 17f, -17f, 34f, -34f, 51f, -51f };

    private const float Gap = 6f;
    private readonly float[] left = new float[32], right = new float[32], top = new float[32];
    private int n;

    public void Reset() => n = 0;

    public void Reserve(float x0, float x1, float y)
    {
        if (n < left.Length) { left[n] = x0; right[n] = x1; top[n] = y; n++; }
    }

    public float Place(float x0, float x1, float y)
    {
        float use = y;
        for (int s = 0; s < Steps.Length; s++)
        {
            use = y + Steps[s];
            bool hit = false;
            for (int i = 0; i < n && !hit; i++) hit = x0 < right[i] + Gap && x1 > left[i] - Gap && Math.Abs(use - top[i]) < 17f;
            if (!hit) break;
        }
        if (n < left.Length) { left[n] = x0; right[n] = x1; top[n] = use; n++; }
        return use;
    }
}
