using System;
using static BoscaliSummer.Core.Math.Scalar;
using BoscaliSummer.Features.Cockpit.Domain.Scope;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum BootMode : byte { None, Full, Resync }

internal enum BootGroup : byte
{
    Rim, Brow, Left, Board, Arcs,

    BoardShell, BoardPage, BoardWing, LeftCue, LeftComms, BrowCaption,
}

internal enum BootTone : byte { Ok, Info, Warn, Bad }

internal sealed class BootLine
{
    public string Tag, Detail, Result, Head;
    public BootTone Tone;
    public float StartS, ResolveS;
}

internal struct BootInputs
{
    public bool Hmd;

    public bool HasNet, Online;

    public bool HasRadar, RadarOn;

    public int Stations;
    public bool HasSafety, Safe;

    public bool HasFuel, Bingo;
    public float Fuel;

    public string Field;
    public float FieldM;
    public bool Metric;

    public CmStation[] Cm;
    public int CmCount;
}

internal static class VisorBoot
{
    public const float FullS = 3.4f, ResyncS = 1.0f;

    public const float ListStartS = 0.3f, ListEndS = 1.8f, TypeS = 0.15f, ResolveAfterS = 0.45f, MaxStepS = 0.2f;

    public const float CollapseS = 2.6f, OnlineFadeS = 0.3f;
    public const int MaxLines = 7, Cols = 30, TagWidth = 6, NameMax = 14;

    public const float SnapS = 0.18f;

    public static float Progress(BootLine[] lines, int count, float t)
    {
        if (count <= 0) return 1f;
        float done = 0f;
        for (int k = 0; k < count; k++) done += Clamp01((t - lines[k].StartS) / (lines[k].ResolveS - lines[k].StartS));
        return done / count;
    }

    public static float Duration(BootMode mode) => mode == BootMode.Full ? FullS : mode == BootMode.Resync ? ResyncS : 0f;

    public static BootMode ModeFor(bool seenBefore) => seenBefore ? BootMode.Resync : BootMode.Full;

    private static void Window(BootMode mode, BootGroup group, out float start, out float length)
    {
        if (mode == BootMode.Resync)
        {
            switch (group)
            {
                case BootGroup.Rim: start = 0f; length = 0.35f; return;
                case BootGroup.Brow: start = 0.15f; length = 0.2f; return;
                case BootGroup.BrowCaption: start = 0.33f; length = 0.25f; return;
                case BootGroup.Left: start = 0.23f; length = 0.2f; return;
                case BootGroup.LeftCue: start = 0.27f; length = 0.2f; return;
                case BootGroup.LeftComms: start = 0.31f; length = 0.2f; return;
                case BootGroup.Board: start = 0.31f; length = 0.2f; return;
                case BootGroup.BoardShell: start = 0.35f; length = 0.2f; return;
                case BootGroup.BoardPage: start = 0.39f; length = 0.2f; return;
                case BootGroup.BoardWing: start = 0.43f; length = 0.2f; return;
                default: start = 0.4f; length = 0.45f; return;
            }
        }

        switch (group)
        {
            case BootGroup.Rim: start = 0.05f; length = 0.6f; return;
            case BootGroup.Brow: start = 1.2f; length = 0.5f; return;
            case BootGroup.BrowCaption: start = 1.7f; length = 0.5f; return;
            case BootGroup.Left: start = 1.3f; length = 0.4f; return;
            case BootGroup.LeftCue: start = 1.4f; length = 0.4f; return;
            case BootGroup.LeftComms: start = 1.5f; length = 0.4f; return;
            case BootGroup.Board: start = 1.42f; length = 0.4f; return;
            case BootGroup.BoardShell: start = 1.52f; length = 0.4f; return;
            case BootGroup.BoardPage: start = 1.62f; length = 0.4f; return;
            case BootGroup.BoardWing: start = 1.72f; length = 0.4f; return;
            default: start = 1.55f; length = 0.7f; return;
        }
    }

    public static float Reveal(BootMode mode, BootGroup group, float t)
    {
        if (mode == BootMode.None) return 1f;
        Window(mode, group, out float start, out float length);
        return Clamp01((t - start) / length);
    }

    public static float Flicker(float reveal, float t)
    {
        if (!(reveal > 0f)) return 0f;
        if (reveal >= 1f) return 1f;
        bool on = (((int)(t * 26f) + (int)(reveal * 9f)) & 1) == 0;
        return on ? 0.45f + 0.55f * reveal : 0.1f + 0.2f * reveal;
    }

    public static float SweepWidth(BootMode mode, float t)
    {
        float open = mode == BootMode.Resync ? 0.25f : 0.4f;
        return Ease(Clamp01(t / open));
    }

    public static float SweepAlpha(BootMode mode, float t)
    {
        float open = mode == BootMode.Resync ? 0.25f : 0.4f;
        return t < open ? 1f : Clamp01(1f - (t - open) / 0.2f);
    }

    public static float AlignLockS(BootMode mode) => mode == BootMode.Full ? 1.9f + 0.5f : 0.5f + 0.3f;

    public static void Align(BootMode mode, float t, out float half, out float alpha)
    {
        half = 26f; alpha = 0f;
        if (mode == BootMode.None) return;
        float start = mode == BootMode.Full ? 1.9f : 0.5f, converge = mode == BootMode.Full ? 0.5f : 0.3f;
        if (t < start) return;
        float k = Clamp01((t - start) / converge);
        half = 26f + 124f * (1f - Ease(k));
        if (k < 1f) { alpha = 0.9f; return; }
        float since = t - start - converge;
        if (mode == BootMode.Resync || since >= 0.4f) return;
        alpha = (((int)(since * 12f)) & 1) == 0 ? 0.9f : 0f;
    }

    public static float OnlineAlpha(BootMode mode, float t)
    {
        if (mode == BootMode.Full)
            return t < CollapseS ? 0f : Clamp01((FullS - t) / OnlineFadeS);
        if (mode == BootMode.Resync)
            return t < 0.2f ? 0f : Clamp01((ResyncS - t) / 0.25f);
        return 0f;
    }

    public static bool ListShown(BootMode mode, float t) => mode == BootMode.Full && t >= ListStartS && t < CollapseS;

    public static int BuildLines(in BootInputs i, BootLine[] into)
    {
        int n = 0;
        if (i.Hmd) n = Add(into, n, "HMD", "SYNC", "OK", BootTone.Ok);
        if (i.HasNet) n = Add(into, n, "NET", i.Online ? "ONLINE" : "SOLO", "OK", BootTone.Ok);
        if (i.HasRadar) n = Add(into, n, "RDR", "RADAR", i.RadarOn ? "EMIT" : "STBY", i.RadarOn ? BootTone.Warn : BootTone.Ok);
        if (i.Stations > 0 && i.HasSafety) n = Add(into, n, "STORES", i.Stations + " STN", i.Safe ? "SAFE" : "ARMED", i.Safe ? BootTone.Warn : BootTone.Ok);
        if (i.HasFuel)
        {
            int pct = (int)Math.Round(Clamp01(i.Fuel) * 100f);
            BootTone tone = i.Bingo || i.Fuel <= FuelEndurance.WarningLevel ? BootTone.Bad : i.Fuel <= FuelEndurance.CautionLevel ? BootTone.Warn : BootTone.Ok;
            n = Add(into, n, "FUEL", pct + "%", i.Bingo ? "BINGO" : tone == BootTone.Ok ? "OK" : "LOW", tone);
        }
        if (!string.IsNullOrEmpty(i.Field) && !float.IsNaN(i.FieldM) && !float.IsInfinity(i.FieldM))
        {
            n = Add(into, n, "NAV", ShortName(i.Field), Distance(i.FieldM, i.Metric), BootTone.Ok);
        }
        if (i.Cm != null && i.CmCount > 0) n = AddEw(into, n, i);
        Time(into, n);
        return n;
    }

    private static int AddEw(BootLine[] into, int n, in BootInputs i)
    {
        if (n >= MaxLines) return n;
        var words = new System.Text.StringBuilder(24);
        BootTone tone = BootTone.Ok;
        string result = "OK";
        int shown = 0;
        for (int k = 0; k < i.CmCount && shown < 2; k++)
        {
            CmStation s = i.Cm[k];
            if (s.Chargeable) continue;
            if (words.Length > 0) words.Append(' ');
            words.Append(HudCm.Word(s)).Append(' ').Append(s.Ammo);
            shown++;
            CmLevel level = HudCm.Level(s);
            if (level == CmLevel.Empty) { tone = BootTone.Bad; result = "EMPTY"; }
            else if (level == CmLevel.Low && tone != BootTone.Bad) { tone = BootTone.Warn; result = "LOW"; }
        }
        return shown == 0 ? n : Add(into, n, "EW", words.ToString(), result, tone);
    }

    public static string ShortName(string name)
    {
        if (name.Length <= NameMax) return name;
        int cut = name.LastIndexOf(' ', NameMax);
        return cut >= 5 ? name.Substring(0, cut) : name.Substring(0, NameMax);
    }

    private static int Add(BootLine[] into, int n, string tag, string detail, string result, BootTone tone)
    {
        if (n >= MaxLines || n >= into.Length) return n;
        BootLine line = into[n] ??= new BootLine();
        line.Tag = tag; line.Detail = detail; line.Result = result; line.Tone = tone;
        line.Head = tag.PadRight(TagWidth) + (tag.Length >= TagWidth ? " " : "") + detail;
        return n + 1;
    }

    private static void Time(BootLine[] into, int n)
    {
        float step = n > 1 ? Math.Min(MaxStepS, (ListEndS - ListStartS - ResolveAfterS) / (n - 1)) : 0f;
        for (int k = 0; k < n; k++)
        {
            into[k].StartS = ListStartS + k * step;
            into[k].ResolveS = into[k].StartS + ResolveAfterS;
        }
    }

    public static string Distance(float metres, bool metric) =>
        metric ? (int)Math.Round(metres / 1000f) + "KM" : (int)Math.Round(metres / 1852f) + "NM";

    public static bool Resolved(BootLine line, float t) => t >= line.ResolveS;

    public static int Left(char[] buf, BootLine line, float t)
    {
        if (t < line.StartS) return 0;
        string head = line.Head;
        int typed = (int)((t - line.StartS) / TypeS * head.Length);
        if (typed < head.Length)
        {
            for (int k = 0; k < typed; k++) buf[k] = head[k];
            return typed;
        }
        int n = head.Length;
        for (int k = 0; k < n; k++) buf[k] = head[k];
        int room = Math.Max(2, Cols - head.Length - 2 - line.Result.Length);
        float run = Clamp01((t - line.StartS - TypeS) / Math.Max(0.01f, line.ResolveS - line.StartS - TypeS));
        int dots = Resolved(line, t) ? room : (int)(room * run);
        if (dots > 0)
        {
            buf[n++] = ' ';
            for (int k = 0; k < dots; k++) buf[n++] = '.';
        }
        return n;
    }

    public static char Spin(float t) => "|/-\\"[((int)(t * 14f)) & 3];

    public static bool Typed(BootLine line, float t) => t >= line.StartS + TypeS;

    public static float Ease(float k) => 1f - (1f - k) * (1f - k);
}

internal sealed class VisorBootClock
{
    private float start, hold = float.NaN;

    public BootMode Mode { get; private set; }
    public bool Active => Mode != BootMode.None;
    public bool Held => !float.IsNaN(hold);

    public float Age(float now) => float.IsNaN(hold) ? now - start : hold;

    public void Start(BootMode mode, float now) { Mode = mode; start = now; }

    public void Hold(float seconds, float now)
    {
        if (seconds < 0f) { if (!float.IsNaN(hold)) start = now - hold; hold = float.NaN; return; }
        hold = seconds;
    }

    public void Cut() { Mode = BootMode.None; hold = float.NaN; }

    public bool Step(float now, bool allowed, bool warning)
    {
        if (Mode == BootMode.None) return false;
        if (!allowed || warning) { Cut(); return false; }
        if (float.IsNaN(hold) && Age(now) >= VisorBoot.Duration(Mode)) Cut();
        return Active;
    }
}

internal enum FlashKind : byte { None, Warning, Bright }

internal struct VisorFxInput
{
    public float Dt;

    public bool Allowed;

    public float G, GLimit;

    public int HitSerial;
    public float HitWeight;

    public bool Emp;

    public bool WarnUp;

    public bool OnlineBeat;

    public float Degrade;

    public float Jam;

    public float Fallout;

    public bool ShaderOn;

    public bool ReducedFlashes;
}

internal static class VisorDamage
{
    public const float StructureLight = 0.60f, StructureHeavy = 0.30f;

    public static float Level(in DamageState s)
    {
        float left = 1f - Math.Min(1f, Math.Max(0f, s.DetachedRatio));
        float d = left >= StructureLight ? 0f
            : left >= StructureHeavy ? 0.4f + 0.2f * (StructureLight - left) / (StructureLight - StructureHeavy)
            : 0.8f + 0.2f * Math.Min(1f, (StructureHeavy - left) / StructureHeavy);
        if ((s.Flags & DamageFlags.Fire) != 0) d = 1f;
        else if (s.Engines > 0 && s.EnginesOut >= s.Engines) d = Math.Max(d, 0.85f);
        else if (s.EnginesOut > 0) d = Math.Max(d, 0.45f);
        return d;
    }
}

internal sealed class VisorFx
{
    public const float GStart = 5f, DimAtLimit = 0.7f, GAttackS = 0.12f, GReleaseS = 0.17f;
    public const float GlitchMinS = 0.25f, GlitchMaxS = 0.4f, FlashS = 0.3f, FlashGapS = 0.45f;
    public const float EmpOnsetS = 2.5f, EmpSlotS = 1f / 14f;
    public const float BreathPeriodS = 4f, BreathLow = 0.85f, ScanPeriodS = 6f, ScanS = 1.2f;

    public int ShiftX, ShiftY, TearBoard, TearLeft;

    public float Alpha = 1f;

    public float Flash;
    public FlashKind FlashTone;

    public float BreathMark = 1f, BreathRim = 1f, ScanAt = -1f, ScanAlpha;

    public bool ResyncDue { get { bool d = resync; resync = false; return d; } }

    public bool GlitchRunning { get; private set; }

    public bool Live { get; private set; }
    public bool WarnLevel { get; private set; }
    public bool EmpRunning { get; private set; }
    public float GLoad => gk;

    public const float DegradeMin = 0.35f;

    public const float NoiseHz = 14f, CalmFlickHz = 3f;

    public readonly float[] Tear = new float[12];

    public float Split, Fine, Roll;

    public float DropDensity, DropFloor = 1f, Flick = 1f;

    public float BarStrength, BarPos, BarGap = 0.37f, BarJitter;

    public float Seed, Clock;

    public bool Glitching;

    public bool BurstRunning { get; private set; }

    public bool Scramble;
    public int ScrambleSeed;

    public float JamLevel, JamJitterDeg;

    public float DegradeLevel;
    public bool JamUp => JamLevel > 0.15f;

    public bool Resyncing { get; private set; }

    public float DegradeForce = float.NaN;

    public float JamForce = float.NaN;

    public float BurstHold = float.NaN;

    public float GForce = float.NaN;

    public float HoldGlitch = float.NaN;

    public float HoldFlash = float.NaN;

    public int EmpForce = -1;

    public float HoldEmp = float.NaN;

    private float t, gk, gNeg, glitchStart = float.NegativeInfinity, glitchDur, glitchWeight, flashStart = float.NegativeInfinity, flashAt = float.NegativeInfinity, empStart;
    private int hitSeen = int.MinValue;
    private bool warnWas, empWas, resync, seeded;
    private bool burstOn, degradeWas, jamWas;
    private float burstStart, burstDur, burstK, nextBurst, jamK, resyncStart = float.NegativeInfinity;
    private int burstCount;

    public void Reset()
    {
        gk = gNeg = 0f;
        glitchStart = flashStart = flashAt = float.NegativeInfinity;
        GlitchRunning = EmpRunning = false;
        burstOn = degradeWas = jamWas = false;
        jamK = 0f;
        resyncStart = float.NegativeInfinity;
        Rest();
    }

    private void Rest()
    {
        ShiftX = ShiftY = TearBoard = TearLeft = 0;
        Alpha = 1f;
        Flash = 0f;
        FlashTone = FlashKind.None;
        BreathMark = BreathRim = 1f;
        ScanAt = -1f;
        ScanAlpha = 0f;
        ClearGlitch();
        JamLevel = DegradeLevel = 0f;
        BurstRunning = Resyncing = Scramble = false;
    }

    private void ClearGlitch()
    {
        Array.Clear(Tear, 0, Tear.Length);
        Split = Fine = Roll = DropDensity = BarStrength = JamJitterDeg = 0f;
        DropFloor = Flick = 1f;
        Glitching = false;
    }

    public void Seek(float seconds) => t = seconds;

    public void StartGlitch(float weight)
    {
        glitchStart = t;
        glitchWeight = Clamp01(weight);
        glitchDur = GlitchMinS + (GlitchMaxS - GlitchMinS) * glitchWeight;
    }

    public void StartFlash(FlashKind kind)
    {
        if (t - flashAt < FlashGapS) return;
        flashAt = t;
        flashStart = t;
        FlashTone = kind;
    }

    public void Step(in VisorFxInput i)
    {
        if (!seeded) { hitSeen = i.HitSerial; seeded = true; }
        Live = i.Allowed;
        WarnLevel = i.WarnUp;
        if (!i.Allowed)
        {
            hitSeen = i.HitSerial;
            warnWas = i.WarnUp;
            empWas = EmpForceOn(i.Emp);
            Reset();
            return;
        }
        float dt = i.Dt > 0f && i.Dt < 0.25f ? i.Dt : 0f;
        t += dt;

        if (i.HitSerial != hitSeen)
        {
            hitSeen = i.HitSerial;
            StartGlitch(i.HitWeight);
        }
        bool warn = i.WarnUp;
        if (warn && !warnWas) StartFlash(FlashKind.Warning);
        warnWas = warn;
        if (i.OnlineBeat) StartFlash(FlashKind.Bright);
        bool emp = EmpForceOn(i.Emp);
        if (emp && !empWas) empStart = t;
        if (!emp && empWas) resync = true;
        empWas = emp;

        float g = float.IsNaN(GForce) ? i.G : GForce;
        float high = g > GStart ? Clamp01((g - GStart) / Math.Max(1f, i.GLimit - GStart)) : 0f;
        float tau = high > gk ? GAttackS : GReleaseS;
        gk += (high - gk) * (dt > 0f ? 1f - (float)Math.Exp(-dt / tau) : 0f);
        if (gk < 0.001f && high == 0f) gk = 0f;
        float low = g < 0f ? Clamp01(-g / 3f) : 0f;
        gNeg += (low - gNeg) * (dt > 0f ? 1f - (float)Math.Exp(-dt / GReleaseS) : 0f);
        if (gNeg < 0.001f && low == 0f) gNeg = 0f;
        float alpha = 1f - (1f - DimAtLimit) * gk;
        float x = 0f, y = 0f;
        if (gk > 0.02f)
        {
            float amp = 1f + 3f * gk;
            int slot = (int)(t * 24f);
            y += amp * (Hash(slot) * 2f - 1f) - 2f * gk;
            x += amp * 0.5f * (Hash(slot + 977) * 2f - 1f);
        }
        y += 3f * gNeg;

        float tear = 0f, tearLeft = 0f, hitU = 0f;
        bool hitOn = false;
        GlitchRunning = false;
        float u = float.IsNaN(HoldGlitch) ? t - glitchStart : HoldGlitch;
        if (u >= 0f && u < glitchDur)
        {
            GlitchRunning = true;
            Glitch(u, glitchDur, glitchWeight, out float jx, out tear, out tearLeft, out float ga);
            x += jx;
            alpha *= i.ReducedFlashes ? 1f : ga;
            if (i.ShaderOn) { tear = tearLeft = 0f; hitOn = true; hitU = u; }
        }

        float empSince = 0f;
        EmpRunning = false;
        if (emp)
        {
            EmpRunning = true;
            float since = float.IsNaN(HoldEmp) ? t - empStart : HoldEmp;
            float onset = Clamp01(1f - since / EmpOnsetS);
            int slot = (int)(since / EmpSlotS);
            float r = Hash(slot * 3 + 11);
            empSince = since;
            if (i.ShaderOn) { }
            else if (r < 0.1f + 0.6f * onset)
            {
                alpha *= 0.05f + 0.1f * Hash(slot + 5);
                x += (Hash(slot + 31) < 0.5f ? -1f : 1f) * (2f + 5f * onset);
            }
            else alpha *= 0.55f + 0.45f * (1f - onset);
        }

        Flash = 0f;
        float fu = float.IsNaN(HoldFlash) ? t - flashStart : HoldFlash;
        if (fu >= 0f && fu < FlashS && FlashTone != FlashKind.None) Flash = FlashProfile(fu);
        else if (!(fu >= 0f && fu < FlashS)) FlashTone = FlashKind.None;

        BreathMark = Breath(t, 0f);
        BreathRim = Breath(t, 0.37f);
        float phase = t + ScanPeriodS * 0.5f;
        float cycle = phase - (float)Math.Floor(phase / ScanPeriodS) * ScanPeriodS;
        if (cycle < ScanS) { ScanAt = cycle / ScanS; ScanAlpha = 0.55f * (float)Math.Sin(Math.PI * ScanAt); }
        else { ScanAt = -1f; ScanAlpha = 0f; }

        Clock = t;
        StepDamageAndJam(i, dt);
        if (i.ShaderOn) ComposeGlitch(i, hitOn, hitU, emp, empSince);
        else { ClearGlitch(); Scramble = false; }

        ShiftX = Round(x);
        ShiftY = Round(y);
        TearBoard = Round(tear);
        TearLeft = Round(tearLeft);
        Alpha = alpha < 0.05f ? 0.05f : alpha;
    }

    public const float ResyncS = 0.45f;

    private void StepDamageAndJam(in VisorFxInput i, float dt)
    {
        float deg = float.IsNaN(DegradeForce) ? i.Degrade : DegradeForce;
        DegradeLevel = deg;
        bool on = deg >= DegradeMin;
        if (!on) { burstOn = false; degradeWas = false; }
        else
        {
            float k = Clamp01((deg - DegradeMin) / (1f - DegradeMin));
            if (!degradeWas) { degradeWas = true; nextBurst = t + 1.2f + 1.5f * Hash(burstCount * 7 + 3); }
            if (!burstOn && t >= nextBurst)
            {
                burstOn = true;
                burstStart = t;
                burstK = k;
                burstDur = (0.3f + 0.8f * k) * (0.8f + 0.4f * Hash(burstCount * 3 + 1));
                burstCount++;
            }
            if (burstOn && t >= burstStart + burstDur)
            {
                burstOn = false;
                nextBurst = t + (8f - 6.5f * k) * (0.75f + 0.5f * Hash(burstCount * 5 + 2));
            }
            if (!float.IsNaN(BurstHold)) burstK = k;
        }
        BurstRunning = on && (burstOn || !float.IsNaN(BurstHold));

        float jt = Clamp01(float.IsNaN(JamForce) ? i.Jam : JamForce);
        float tau = jt > jamK ? 0.2f : 0.5f;
        jamK += (jt - jamK) * (dt > 0f ? 1f - (float)Math.Exp(-dt / tau) : 0f);
        if (jt == 0f && jamK < 0.01f) jamK = 0f;
        if (jamK > 0.2f) jamWas = true;
        else if (jamWas && jt < 0.05f && jamK < 0.1f) { jamWas = false; resyncStart = t; }
        JamLevel = jamK;
        Resyncing = t - resyncStart < ResyncS;
    }

    private void AddBand(ref int n, float y, float h, float shift, float seam)
    {
        if (n >= 3) return;
        int o = n * 4;
        Tear[o] = y; Tear[o + 1] = h; Tear[o + 2] = shift; Tear[o + 3] = seam;
        n++;
    }

    private static float Sign(float h) => h < 0.5f ? -1f : 1f;

    private void ComposeGlitch(in VisorFxInput i, bool hitOn, float hitU, bool emp, float empSince)
    {
        ClearGlitch();
        Scramble = false;
        int nb = 0, slot = (int)(Clock * NoiseHz), flickSlot = (int)(Clock * CalmFlickHz);
        bool calm = i.ReducedFlashes;
        Seed = (calm ? flickSlot * 5 : slot) % 997;
        float split = 0f, drop = 0f, floor = 1f, flick = 1f, fine = 0f, roll = 0f;

        if (hitOn)
        {
            float w = glitchWeight;
            int s = (int)(hitU * 22f);
            AddBand(ref nb, 0.08f + 0.84f * Hash(s * 3 + 1), 0.05f + 0.08f * w, Sign(Hash(s * 3 + 2)) * (10f + 18f * w), 1f);
            if (w > 0.6f) AddBand(ref nb, 0.08f + 0.84f * Hash(s * 5 + 9), 0.04f, Sign(Hash(s * 7 + 4)) * (8f + 10f * w), 1f);
            split = Math.Max(split, 2f + 2f * w);
            drop = Math.Max(drop, 0.08f + 0.12f * w);
            floor = Math.Min(floor, calm ? 0.5f : 0.35f);
        }

        bool pinned = !float.IsNaN(BurstHold) && DegradeLevel >= DegradeMin;
        if (burstOn || pinned)
        {
            float k = burstK, u = pinned ? BurstHold : Clock - burstStart, dur = pinned ? 99f : burstDur;
            float env = pinned ? 1f : 1f - Clamp01((u - dur * 0.7f) / (dur * 0.3f));
            int s = (int)(u * NoiseHz), b = burstCount;
            int bands = 1 + (Hash(s * 13 + b) < 0.35f + 0.5f * k ? 1 : 0) + (k > 0.6f && Hash(s * 17 + b) < 0.7f ? 1 : 0);
            for (int n = 0; n < bands; n++)
                AddBand(ref nb, 0.06f + 0.88f * Hash(s * 11 + n * 5 + b * 3), 0.03f + 0.07f * k * Hash(s + n + 1 + b), Sign(Hash(s * 19 + n + b)) * (4f + (5f + 22f * k) * Hash(s * 23 + n * 7 + b)) * env, 1f);
            float hv = Clamp01((DegradeLevel - 0.65f) / 0.25f);
            if (hv > 0f)
            {
                split = Math.Max(split, (1f + 1.5f * hv) * (Hash(s * 2 + b) < 0.5f ? 1f : 0f) * env);
                drop = Math.Max(drop, (0.06f + 0.24f * hv * Hash(s * 29 + b)) * env);
                floor = Math.Min(floor, calm ? 0.5f : 0.1f);
                Scramble = hv > 0.3f && u < dur * 0.7f;
                ScrambleSeed = b * 131 + s / 3;
            }
            float fl = calm ? (Hash(flickSlot * 5 + b) < 0.5f ? 0.55f : 1f) : (Hash(s * 31 + b) < 0.45f ? 0.3f + 0.35f * (1f - k) : 1f);
            flick = Math.Min(flick, 1f + (fl - 1f) * env);
        }

        if (emp)
        {
            float onset = Clamp01(1f - empSince / EmpOnsetS);
            int s = (int)(empSince * NoiseHz);
            for (int n = 0; n < 3; n++)
                AddBand(ref nb, Hash(s * 7 + n * 3 + 1), 0.04f + 0.10f * onset * Hash(s + n * 9 + 2), Sign(Hash(s * 5 + n * 13)) * (8f + (10f + 30f * onset) * Hash(s * 3 + n)), 1f);
            split = Math.Max(split, 2f + 2f * onset);
            drop = Math.Max(drop, 0.25f + 0.5f * onset);
            floor = Math.Min(floor, calm ? 0.5f : 0f);
            fine = Math.Max(fine, 0.5f);
            int es = calm ? (int)(empSince * CalmFlickHz) : (int)(empSince / EmpSlotS);
            flick = Math.Min(flick, Hash(es * 3 + 11) < 0.1f + 0.6f * onset ? (calm ? 0.55f : 0.1f) : 1f);
        }

        if (jamK > 0.03f)
        {
            float j = jamK;
            BarStrength = j;
            BarPos = Clock * 0.17f - (float)Math.Floor(Clock * 0.17f);
            BarJitter = 3f + 9f * j;
            fine = Math.Max(fine, 0.35f + 0.65f * j);

            if (Hash(slot * 3 + 1) < 0.35f) roll = Sign(Hash(slot + 9)) * (j > 0.5f ? 2f : 1f);
            float cycle = Clock / 3.1f - (float)Math.Floor(Clock / 3.1f);
            if (cycle < 0.04f) AddBand(ref nb, 0.15f + 0.7f * Hash((int)(Clock / 3.1f) * 7 + 1), 0.05f, Sign(Hash((int)(Clock / 3.1f))) * 7f * j, 1f);
            drop = Math.Max(drop, 0.03f * j);
            floor = Math.Min(floor, 0.5f);
            if (!calm && Hash(slot * 7 + 3) < 0.1f) flick = Math.Min(flick, 0.8f);
            JamJitterDeg = (Hash(slot * 31 + 1) * 2f - 1f) * 1.6f * j;
        }
        else if (!calm && !emp && !hitOn && !BurstRunning && !Resyncing && i.Fallout > 0.04f)
        {
            // Faint scanlines and scattered dim cells on the visor only. Leave the jam warning,
            // full-screen static and flight cues to actual interference.
            float exposure = Clamp01(i.Fallout);
            fine = 0.28f * exposure;
            drop = 0.014f * exposure;
            floor = 0.8f;
        }

        if (Resyncing)
        {
            float ru = Clock - resyncStart;
            int rs = (int)(ru * 10f);
            if (ru < 0.15f) AddBand(ref nb, 0.3f + 0.4f * Hash(rs + 5), 0.06f, Sign(Hash(rs + 2)) * 12f, 1f);
            split = Math.Max(split, 2f);
            flick = Math.Min(flick, calm ? (ru < 0.33f ? 0.6f : 1f) : (rs % 2 == 1 ? 0.35f : 1f));
        }

        Split = split;
        DropDensity = drop;
        DropFloor = floor;
        Flick = flick;
        Fine = fine;
        Roll = roll;
        Glitching = nb > 0 || split > 0.4f || drop > 0f || flick < 0.999f || BarStrength > 0.01f || fine > 0.01f || roll != 0f;
    }

    private bool EmpForceOn(bool real) => EmpForce < 0 ? real : EmpForce > 0;

    public static void Glitch(float u, float dur, float weight, out float jump, out float tearBoard, out float tearLeft, out float alpha)
    {
        float w = 0.7f + 0.3f * weight;
        jump = u < 0.05f ? 9f * w : u < 0.10f ? -7f * w : weight > 0.7f && u >= 0.18f && u < 0.22f ? 6f : 0f;
        tearBoard = u >= 0.10f && u < 0.145f ? 16f * w : 0f;
        tearLeft = u >= 0.12f && u < 0.16f ? -11f * w : 0f;
        float flick = (((int)(u * 25f)) & 1) == 0 ? 1f : 0.45f;
        float calm = Clamp01((u - dur * 0.75f) / (dur * 0.25f));
        alpha = flick + (1f - flick) * calm;
    }

    public static float FlashProfile(float u) => u < 0.05f ? u / 0.05f : u < 0.12f ? 1f : Clamp01(1f - (u - 0.12f) / (FlashS - 0.12f));

    public static float Breath(float time, float phase) =>
        BreathLow + (1f - BreathLow) * (0.5f + 0.5f * (float)Math.Sin((time / BreathPeriodS + phase) * 2.0 * Math.PI));

    private static int Round(float v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    public static float Hash(int n)
    {
        unchecked
        {
            uint h = (uint)n * 2654435761u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (h & 0xFFFFu) / 65535f;
        }
    }
}

internal struct VisorSway
{
    public const float MaxUnits = 4f;

    public const float FullRate = 80f;

    public const float EaseRate = 6f;

    public const float CutDegrees = 6f;

    public const float MaxStep = 0.25f;
    private const float MinStep = 1e-4f;

    public float X, Y;

    public void Reset() { X = Y = 0f; }

    public void Step(float dt, float yawDeg, float pitchUpDeg)
    {
        if (!(dt > MinStep)) return;
        float turned = yawDeg * yawDeg + pitchUpDeg * pitchUpDeg;
        if (dt > MaxStep || !(turned <= CutDegrees * CutDegrees)) { Reset(); return; }
        float ease = 1f - MathF.Exp(-EaseRate * dt), perRate = MaxUnits / (FullRate * dt);
        X += (Clamp(-yawDeg * perRate) - X) * ease;
        Y += (Clamp(-pitchUpDeg * perRate) - Y) * ease;
    }

    private static float Clamp(float units) => units < -MaxUnits ? -MaxUnits : units > MaxUnits ? MaxUnits : units;

    public static int Pixels(float units, float pixelsPerUnit) => (int)MathF.Round(units * pixelsPerUnit, MidpointRounding.AwayFromZero);
}
