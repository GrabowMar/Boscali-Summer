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

internal static class WingBoardMath
{
    public const float TetherFarM = 120f;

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
}
