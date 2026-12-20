using System;

namespace BoscaliSummer.Features.Airframes;

/// <summary>
/// Standardized easing curves for cockpit UI motion. Pure C#, zero allocations.
/// </summary>
public static class AircraftUiEase
{
    public const float TwoPi = 6.28318530717958647692f;
    public const float Pi = 3.14159265358979323846f;
    public const float DegToRad = Pi / 180f;
    public const float RadToDeg = 180f / Pi;

    public static float Clamp01(float v) => v <= 0f ? 0f : (v >= 1f ? 1f : v);

    public static float Clamp(float v, float min, float max) => v <= min ? min : (v >= max ? max : v);

    public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    public static float InverseLerp(float a, float b, float v)
    {
        float span = b - a;
        if (MathF.Abs(span) < 1e-6f) return 0f;
        return Clamp01((v - a) / span);
    }

    public static float Wrap01(float v)
    {
        float r = v - MathF.Floor(v);
        return r < 0f ? r + 1f : r;
    }

    public static float NormalizeAngleDeg(float deg)
    {
        float r = deg % 360f;
        if (r < 0f) r += 360f;
        return r;
    }

    public static float EaseOutExpo(float t)
    {
        t = Clamp01(t);
        if (t >= 1f) return 1f;
        return 1f - MathF.Pow(2f, -10f * t);
    }

    public static float EaseInExpo(float t)
    {
        t = Clamp01(t);
        if (t <= 0f) return 0f;
        return MathF.Pow(2f, 10f * t - 10f);
    }

    public static float EaseOutCubic(float t)
    {
        t = Clamp01(t);
        float u = 1f - t;
        return 1f - u * u * u;
    }

    public static float EaseInOutCubic(float t)
    {
        t = Clamp01(t);
        if (t < 0.5f) return 4f * t * t * t;
        float u = -2f * t + 2f;
        return 1f - (u * u * u) * 0.5f;
    }

    public static float EaseOutBack(float t, float overshoot = 1.70158f)
    {
        t = Clamp01(t);
        float c3 = overshoot + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + overshoot * u * u;
    }

    public static float SmoothStep(float t)
    {
        t = Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}

/// <summary>
/// Zero-allocation 2nd-order spring-damper for needles, bars, thrust ribbons,
/// tilt-duct indicators, and smooth cockpit slides.
/// </summary>
public struct SpringDamper
{
    public float Value;
    public float Velocity;

    public SpringDamper(float initialValue)
    {
        Value = initialValue;
        Velocity = 0f;
    }

    public void Snap(float value)
    {
        Value = value;
        Velocity = 0f;
    }

    public float Step(float target, float dt, float omega = 14f, float zeta = 0.85f)
    {
        if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
            return Value;

        if (float.IsNaN(target) || float.IsInfinity(target))
            return Value;

        omega = MathF.Max(0.1f, omega);
        zeta = MathF.Max(0.05f, zeta);

        // Sub-step large dt values so underdamped springs stay rock solid on hitch frames.
        const float maxSubDt = 1f / 120f;
        float remaining = MathF.Min(dt, 0.25f);
        float omegaSq = omega * omega;
        float twoZetaOmega = 2f * zeta * omega;

        while (remaining > 0f)
        {
            float h = remaining > maxSubDt ? maxSubDt : remaining;
            float disp = Value - target;
            float accel = -omegaSq * disp - twoZetaOmega * Velocity;
            Velocity += accel * h;
            Value += Velocity * h;
            remaining -= h;
        }

        if (IsSettled(target, 0.0005f))
        {
            Value = target;
            Velocity = 0f;
        }

        return Value;
    }

    public bool IsSettled(float target, float epsilon = 0.001f) =>
        MathF.Abs(Value - target) <= epsilon && MathF.Abs(Velocity) <= epsilon * 4f;
}

/// <summary>
/// Rotating radar / threat sweep state with phosphor trail and ping echo fade math.
/// </summary>
public struct SweepRingState
{
    public float Phase01;
    public float CyclesPerSecond;

    public SweepRingState(float cyclesPerSecond, float initialPhase01 = 0f)
    {
        CyclesPerSecond = cyclesPerSecond;
        Phase01 = AircraftUiEase.Wrap01(initialPhase01);
    }

    public float SweepAngleRad => Phase01 * AircraftUiEase.TwoPi;
    public float SweepAngleDeg => Phase01 * 360f;

    public void Reset(float phase01 = 0f)
    {
        Phase01 = AircraftUiEase.Wrap01(phase01);
    }

    public float Step(float dt)
    {
        if (dt > 0f)
            Phase01 = AircraftUiEase.Wrap01(Phase01 + CyclesPerSecond * dt);
        return Phase01;
    }

    /// <summary>
    /// Normalized phosphor trail intensity [0..1] for an angle trailing behind the sweep beam.
    /// </summary>
    public float TrailAlpha(float targetAngle01, float trailSpan01 = 0.28f)
    {
        if (trailSpan01 <= 1e-4f) return 0f;
        float behind = AircraftUiEase.Wrap01(Phase01 - targetAngle01);
        if (behind > trailSpan01) return 0f;
        float t = 1f - behind / trailSpan01;
        return t * t;
    }

    /// <summary>
    /// Echo brightness [0..1] for a radar contact pinged when the sweep beam crossed its bearing.
    /// </summary>
    public float EchoAlpha(float targetAngle01, float decaySpan01 = 0.72f)
    {
        if (decaySpan01 <= 1e-4f) return 0f;
        float behind = AircraftUiEase.Wrap01(Phase01 - targetAngle01);
        if (behind > decaySpan01) return 0f;
        float n = behind / decaySpan01;
        float expFade = MathF.Exp(-3.4f * n);
        float edge = behind < 0.02f ? AircraftUiEase.SmoothStep(behind / 0.02f) : 1f;
        return AircraftUiEase.Clamp01(expFade * (0.25f + 0.75f * edge));
    }
}

public enum PageTransitionKind
{
    None,
    SlideLeft,
    SlideRight,
    HorizontalIris,
    VerticalWipe
}

/// <summary>
/// Cockpit MFD page transition envelope with clip, alpha, and edge-beam coordinates.
/// </summary>
public struct PageTransitionState
{
    public PageTransitionKind Kind;
    public float Progress01;
    public float Duration;
    public int FromPage;
    public int ToPage;
    public bool Active;

    public void Trigger(PageTransitionKind kind, int fromPage, int toPage, float duration = 0.28f)
    {
        if (kind == PageTransitionKind.None || duration <= 0.001f)
        {
            Kind = PageTransitionKind.None;
            FromPage = toPage;
            ToPage = toPage;
            Duration = 0f;
            Progress01 = 1f;
            Active = false;
            return;
        }

        Kind = kind;
        FromPage = fromPage;
        ToPage = toPage;
        Duration = duration;
        Progress01 = 0f;
        Active = true;
    }

    public bool Step(float dt)
    {
        if (!Active) return false;
        if (dt <= 0f) return true;
        if (Duration <= 0.001f)
        {
            Complete();
            return false;
        }

        Progress01 += dt / Duration;
        if (Progress01 >= 1f)
        {
            Complete();
            return false;
        }
        return true;
    }

    public void Complete()
    {
        Progress01 = 1f;
        FromPage = ToPage;
        Active = false;
    }

    public float EasedProgress => AircraftUiEase.EaseOutExpo(Progress01);

    public float IncomingAlpha => Active ? AircraftUiEase.SmoothStep(AircraftUiEase.InverseLerp(0.08f, 0.72f, Progress01)) : 1f;

    public float OutgoingAlpha => Active ? 1f - AircraftUiEase.SmoothStep(AircraftUiEase.InverseLerp(0.0f, 0.55f, Progress01)) : 0f;

    /// <summary>Normalized incoming reveal extent [0..1].</summary>
    public float IncomingClip01 => Active ? AircraftUiEase.EaseInOutCubic(Progress01) : 1f;

    /// <summary>Normalized outgoing remaining extent [0..1].</summary>
    public float OutgoingClip01 => Active ? 1f - AircraftUiEase.EaseInOutCubic(Progress01) : 0f;

    /// <summary>Normalized position of the transition scan beam [0..1].</summary>
    public float BeamPosition01 => Kind == PageTransitionKind.SlideRight
        ? 1f - AircraftUiEase.EaseInOutCubic(Progress01)
        : AircraftUiEase.EaseInOutCubic(Progress01);

    /// <summary>Peak intensity of the leading-edge beam [0..1].</summary>
    public float BeamAlpha => Active ? MathF.Sin(AircraftUiEase.Clamp01(Progress01) * AircraftUiEase.Pi) : 0f;
}

public enum AlertSeverity
{
    Nominal,
    Caution,
    Danger
}

/// <summary>
/// Master-caution / danger breathing glow, urgency frequency modulation, and ACK latch.
/// </summary>
public struct AlertPulseState
{
    public AlertSeverity Severity;
    public bool Acknowledged;
    public float PhaseRad;
    public float FlashTimer;

    public float FrequencyHz
    {
        get
        {
            switch (Severity)
            {
                case AlertSeverity.Danger: return Acknowledged ? 1.15f : 3.2f;
                case AlertSeverity.Caution: return Acknowledged ? 0.65f : 1.6f;
                default: return 0.35f;
            }
        }
    }

    public bool IsFlashActive => FlashTimer > 0f;

    public void SetSeverity(AlertSeverity severity)
    {
        if (severity != Severity)
        {
            if (severity > Severity)
            {
                Acknowledged = false;
                FlashTimer = severity == AlertSeverity.Danger ? 0.55f : 0.35f;
            }
            Severity = severity;
            if (severity == AlertSeverity.Nominal)
            {
                Acknowledged = false;
                FlashTimer = 0f;
            }
        }
    }

    public void Acknowledge()
    {
        if (Severity != AlertSeverity.Nominal)
            Acknowledged = true;
    }

    public void Clear()
    {
        Severity = AlertSeverity.Nominal;
        Acknowledged = false;
        FlashTimer = 0f;
    }

    public void Step(float dt)
    {
        if (dt <= 0f) return;
        PhaseRad += AircraftUiEase.TwoPi * FrequencyHz * dt;
        if (PhaseRad > AircraftUiEase.TwoPi)
            PhaseRad -= MathF.Floor(PhaseRad / AircraftUiEase.TwoPi) * AircraftUiEase.TwoPi;
        if (FlashTimer > 0f)
            FlashTimer = MathF.Max(0f, FlashTimer - dt);
    }

    /// <summary>Smooth breathing glow value [0..1].</summary>
    public float GlowAlpha
    {
        get
        {
            if (Severity == AlertSeverity.Nominal) return 0f;
            float wave = 0.5f + 0.5f * MathF.Sin(PhaseRad);
            float baseMin = Acknowledged ? 0.14f : (Severity == AlertSeverity.Danger ? 0.25f : 0.18f);
            float baseMax = Acknowledged ? 0.36f : (Severity == AlertSeverity.Danger ? 1.00f : 0.78f);
            float value = baseMin + (baseMax - baseMin) * wave;
            if (FlashTimer > 0f)
                value = MathF.Min(1f, value + 0.35f);
            return value;
        }
    }

    /// <summary>Higher-contrast border flash alpha [0..1].</summary>
    public float BorderAlpha
    {
        get
        {
            if (Severity == AlertSeverity.Nominal) return 0f;
            float g = GlowAlpha;
            return Acknowledged ? g * 0.65f : MathF.Min(1f, g * 1.15f);
        }
    }

    public float EffectiveAlpha => Severity == AlertSeverity.Nominal ? 0f : GlowAlpha;
}

/// <summary>
/// Deterministic seeded EMI / damage / jammer shimmer envelope with zero-alloc band sampling.
/// </summary>
public struct EmiGlitchState
{
    public uint Seed;
    public float Intensity;
    public float Duration;
    public float Remaining;
    public float Phase;

    public bool Active => Remaining > 0f && Intensity > 0.001f;

    public void Trigger(float intensity, float duration, uint seed = 0x5A17C3u)
    {
        Intensity = AircraftUiEase.Clamp01(intensity);
        Duration = MathF.Max(0.05f, duration);
        Remaining = Duration;
        Seed = seed == 0u ? 0x5A17C3u : seed;
        Phase = 0f;
    }

    public void Clear()
    {
        Remaining = 0f;
        Intensity = 0f;
        Phase = 0f;
    }

    public bool Step(float dt)
    {
        if (!Active) return false;
        if (dt <= 0f) return true;
        Phase += dt;
        Remaining -= dt;
        if (Remaining <= 0f)
        {
            Remaining = 0f;
            Intensity = 0f;
            return false;
        }
        return true;
    }

    /// <summary>Decay envelope [0..1] peaking at trigger and tapering with jittered snap.</summary>
    public float Envelope
    {
        get
        {
            if (!Active || Duration <= 0.001f) return 0f;
            float t = AircraftUiEase.Clamp01(Remaining / Duration);
            return Intensity * (t * t);
        }
    }

    /// <summary>Brightness flicker multiplier centered around 1.0.</summary>
    public float FlickerMultiplier
    {
        get
        {
            float env = Envelope;
            if (env <= 0.001f) return 1f;
            uint tick = (uint)(Phase * 45f);
            float n = Hash01(Seed ^ (tick * 0x9E3779B9u));
            return AircraftUiEase.Clamp(1f + (n - 0.5f) * 0.55f * env, 0.45f, 1.35f);
        }
    }

    /// <summary>
    /// Deterministically samples one horizontal tear band for zero-alloc rendering.
    /// </summary>
    public void SampleBandOffset(
        int bandIndex,
        int bandCount,
        out float y01,
        out float height01,
        out float xShiftNormalized,
        out float brightness)
    {
        float env = Envelope;
        if (env <= 0.001f || bandCount <= 0)
        {
            y01 = 0f;
            height01 = 0f;
            xShiftNormalized = 0f;
            brightness = 0f;
            return;
        }

        uint tick = (uint)(Phase * 32f);
        uint h = Seed ^ (uint)(bandIndex * 7919) ^ (tick * 2654435761u);
        float r0 = Hash01(h);
        float r1 = Hash01(h ^ 0xA3C59AC3u);
        float r2 = Hash01(h ^ 0x3C6EF372u);
        float r3 = Hash01(h ^ 0xBB67AE85u);

        y01 = r0;
        height01 = 0.015f + 0.055f * r1 * (0.4f + 0.6f * env);
        xShiftNormalized = (r2 * 2f - 1f) * 0.08f * env;
        brightness = (0.35f + 0.65f * r3) * env;
    }

    private static float Hash01(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return (x & 0x00FFFFFFu) / 16777216f;
    }
}

/// <summary>
/// Smoothed gauge value plus peak-hold marker with hold timer and linear decay.
/// </summary>
public struct GaugeMotionState
{
    public SpringDamper Spring;
    public float Target;
    public float Peak;
    public float PeakHoldTimer;
    public float PeakHoldSeconds;
    public float PeakDecayPerSecond;

    public GaugeMotionState(float initialValue01 = 0f, float peakHoldSeconds = 1.25f, float peakDecayPerSecond = 0.28f)
    {
        float v = AircraftUiEase.Clamp01(initialValue01);
        Spring = new SpringDamper(v);
        Target = v;
        Peak = v;
        PeakHoldTimer = 0f;
        PeakHoldSeconds = peakHoldSeconds;
        PeakDecayPerSecond = peakDecayPerSecond;
    }

    public float Value01 => AircraftUiEase.Clamp01(Spring.Value);
    public float Peak01 => AircraftUiEase.Clamp01(Peak);

    public void Snap(float value01)
    {
        float v = AircraftUiEase.Clamp01(value01);
        Spring.Snap(v);
        Target = v;
        Peak = v;
        PeakHoldTimer = 0f;
    }

    public float Step(float target01, float dt, float omega = 12f, float zeta = 0.88f)
    {
        Target = AircraftUiEase.Clamp01(float.IsNaN(target01) ? 0f : target01);
        Spring.Step(Target, dt, omega, zeta);
        float v = Value01;

        if (v >= Peak)
        {
            Peak = v;
            PeakHoldTimer = PeakHoldSeconds;
        }
        else if (dt > 0f)
        {
            if (PeakHoldTimer > 0f)
                PeakHoldTimer = MathF.Max(0f, PeakHoldTimer - dt);
            else
                Peak = MathF.Max(v, Peak - PeakDecayPerSecond * dt);
        }

        return v;
    }
}

public enum CockpitThemePreset
{
    GrozaHeavy,
    NightjarStealth,
    SkylarkEvtol,
    Sv78Tiltrotor,
    Kr37Stovl,
    GigaflyCarrier,
    Rh68Sparrowhawk
}

/// <summary>
/// Pure layout and palette-role specification for each aircraft cockpit family.
/// StyleSheetKey maps directly to shipped core-ui.bsa .avss palettes.
/// </summary>
public readonly struct CockpitThemeSpec
{
    public readonly CockpitThemePreset Preset;
    public readonly string AirframeTag;
    public readonly string StyleSheetKey;
    public readonly float HeaderHeight;
    public readonly float FooterHeight;
    public readonly float GridPad;
    public readonly float GridGap;
    public readonly float ScanlinePeriod;
    public readonly float ScanlineAlpha;
    public readonly string AccentRole;
    public readonly string PrimaryRole;
    public readonly string CautionRole;
    public readonly string DangerRole;
    public readonly float BracketLength;
    public readonly float DefaultRailFraction;
    public readonly float DefaultOmega;
    public readonly float DefaultZeta;

    public CockpitThemeSpec(
        CockpitThemePreset preset,
        string airframeTag,
        string styleSheetKey,
        float headerHeight,
        float footerHeight,
        float gridPad,
        float gridGap,
        float scanlinePeriod,
        float scanlineAlpha,
        string accentRole,
        string primaryRole,
        string cautionRole,
        string dangerRole,
        float bracketLength,
        float defaultRailFraction,
        float defaultOmega,
        float defaultZeta)
    {
        Preset = preset;
        AirframeTag = airframeTag;
        StyleSheetKey = styleSheetKey;
        HeaderHeight = headerHeight;
        FooterHeight = footerHeight;
        GridPad = gridPad;
        GridGap = gridGap;
        ScanlinePeriod = scanlinePeriod;
        ScanlineAlpha = scanlineAlpha;
        AccentRole = accentRole;
        PrimaryRole = primaryRole;
        CautionRole = cautionRole;
        DangerRole = dangerRole;
        BracketLength = bracketLength;
        DefaultRailFraction = defaultRailFraction;
        DefaultOmega = defaultOmega;
        DefaultZeta = defaultZeta;
    }
}

public static class CockpitThemeCatalog
{
    public static CockpitThemeSpec Get(CockpitThemePreset preset)
    {
        switch (preset)
        {
            case CockpitThemePreset.GrozaHeavy:
                return new CockpitThemeSpec(
                    preset, "GROZA", "amber",
                    30f, 32f, 8f, 5f,
                    5.2f, 0.085f,
                    "select", "key", "caution", "danger",
                    10f, 0.24f, 10f, 0.92f);

            case CockpitThemePreset.NightjarStealth:
                return new CockpitThemeSpec(
                    preset, "NIGHTJAR", "nightops",
                    28f, 28f, 8f, 5f,
                    6.8f, 0.055f,
                    "select", "key", "caution", "danger",
                    12f, 0.22f, 16f, 0.88f);

            case CockpitThemePreset.SkylarkEvtol:
                return new CockpitThemeSpec(
                    preset, "SKYLARK", "glass",
                    28f, 30f, 8f, 5f,
                    8.5f, 0.032f,
                    "select", "key", "caution", "danger",
                    9f, 0.26f, 15f, 0.86f);

            case CockpitThemePreset.Sv78Tiltrotor:
                return new CockpitThemeSpec(
                    preset, "SV-78", "phosphor",
                    30f, 30f, 8f, 5f,
                    4.6f, 0.072f,
                    "select", "ready", "caution", "danger",
                    11f, 0.25f, 13f, 0.88f);

            case CockpitThemePreset.Kr37Stovl:
                return new CockpitThemeSpec(
                    preset, "KR-37", "ace",
                    28f, 30f, 8f, 5f,
                    5.6f, 0.048f,
                    "select", "key", "caution", "danger",
                    10f, 0.24f, 16f, 0.82f);

            case CockpitThemePreset.GigaflyCarrier:
                return new CockpitThemeSpec(
                    preset, "GIGAFLY", "steel",
                    32f, 34f, 10f, 6f,
                    7.2f, 0.045f,
                    "select", "key", "caution", "danger",
                    14f, 0.26f, 11f, 0.94f);

            case CockpitThemePreset.Rh68Sparrowhawk:
                return new CockpitThemeSpec(
                    preset, "RH-68", "nightops",
                    28f, 28f, 8f, 5f,
                    5.0f, 0.058f,
                    "select", "key", "caution", "danger",
                    11f, 0.24f, 14f, 0.88f);

            default:
                return new CockpitThemeSpec(
                    CockpitThemePreset.Kr37Stovl, "CRAFT", "portal",
                    28f, 30f, 8f, 5f,
                    6.0f, 0.045f,
                    "select", "key", "caution", "danger",
                    10f, 0.24f, 14f, 0.88f);
        }
    }
}

/// <summary>
/// Pure top-left origin rectangle for responsive cockpit layout partitioning.
/// </summary>
public readonly struct LayoutRect
{
    public readonly float X;
    public readonly float Y;
    public readonly float W;
    public readonly float H;

    public LayoutRect(float x, float y, float w, float h)
    {
        X = x;
        Y = y;
        W = w < 0f ? 0f : w;
        H = h < 0f ? 0f : h;
    }

    public float Right => X + W;
    public float Bottom => Y + H;
    public float CenterX => X + W * 0.5f;
    public float CenterY => Y + H * 0.5f;

    public LayoutRect Inset(float pad) => Inset(pad, pad);

    public LayoutRect Inset(float padX, float padY)
    {
        float px = MathF.Min(padX, W * 0.45f);
        float py = MathF.Min(padY, H * 0.45f);
        return new LayoutRect(X + px, Y + py, W - px * 2f, H - py * 2f);
    }

    public void SplitTop(float height, float gap, out LayoutRect top, out LayoutRect rest)
    {
        float clampedH = AircraftUiEase.Clamp(height, 0f, H);
        top = new LayoutRect(X, Y, W, clampedH);
        float restY = Y + clampedH + gap;
        rest = new LayoutRect(X, restY, W, MathF.Max(0f, Bottom - restY));
    }

    public void SplitBottom(float height, float gap, out LayoutRect rest, out LayoutRect bottom)
    {
        float clampedH = AircraftUiEase.Clamp(height, 0f, H);
        float bottomY = Bottom - clampedH;
        bottom = new LayoutRect(X, bottomY, W, clampedH);
        rest = new LayoutRect(X, Y, W, MathF.Max(0f, bottomY - gap - Y));
    }

    public void SplitLeft(float width, float gap, out LayoutRect left, out LayoutRect rest)
    {
        float clampedW = AircraftUiEase.Clamp(width, 0f, W);
        left = new LayoutRect(X, Y, clampedW, H);
        float restX = X + clampedW + gap;
        rest = new LayoutRect(restX, Y, MathF.Max(0f, Right - restX), H);
    }

    public void SplitRight(float width, float gap, out LayoutRect rest, out LayoutRect right)
    {
        float clampedW = AircraftUiEase.Clamp(width, 0f, W);
        float rightX = Right - clampedW;
        right = new LayoutRect(rightX, Y, clampedW, H);
        rest = new LayoutRect(X, Y, MathF.Max(0f, rightX - gap - X), H);
    }

    public LayoutRect SplitGrid(int cols, int rows, float gapX, float gapY, int col, int row)
    {
        cols = Math.Max(1, cols);
        rows = Math.Max(1, rows);
        float cellW = MathF.Max(0f, (W - gapX * (cols - 1)) / cols);
        float cellH = MathF.Max(0f, (H - gapY * (rows - 1)) / rows);
        return new LayoutRect(X + col * (cellW + gapX), Y + row * (cellH + gapY), cellW, cellH);
    }
}

/// <summary>
/// Standardized Header / Content / optional Telemetry Rail / Footer split for any cockpit aspect ratio
/// (square MFD, wide LAD, tall portrait, curved strip) with strict &gt;= 11px type floor guarantees.
/// </summary>
public readonly struct CockpitCanvasLayout
{
    public const float TypeFloorPx = 11f;
    public const float MinReadableBarHeight = 22f;
    public const float MinReadableLineHeight = 15f;
    public const float MinRailWidth = 104f;

    public readonly LayoutRect Canvas;
    public readonly LayoutRect Inner;
    public readonly LayoutRect Header;
    public readonly LayoutRect Content;
    public readonly LayoutRect Rail;
    public readonly LayoutRect Footer;
    public readonly bool HasRail;
    public readonly float Gap;

    public CockpitCanvasLayout(
        LayoutRect canvas,
        LayoutRect inner,
        LayoutRect header,
        LayoutRect content,
        LayoutRect rail,
        LayoutRect footer,
        bool hasRail,
        float gap)
    {
        Canvas = canvas;
        Inner = inner;
        Header = header;
        Content = content;
        Rail = rail;
        Footer = footer;
        HasRail = hasRail;
        Gap = gap;
    }

    public static CockpitCanvasLayout Compute(float width, float height, in CockpitThemeSpec spec, float railFraction = -1f)
    {
        float w = MathF.Max(120f, width);
        float h = MathF.Max(96f, height);
        float pad = MathF.Min(spec.GridPad, MathF.Min(w, h) * 0.04f);
        float gap = spec.GridGap;

        var canvas = new LayoutRect(0f, 0f, w, h);
        LayoutRect inner = canvas.Inset(pad);

        // Adapt bar heights down gently for ultra-low curved strips, never below readable floor.
        float maxBarBudget = inner.H * 0.44f;
        float headerH = MathF.Max(MinReadableBarHeight, MathF.Min(spec.HeaderHeight, maxBarBudget * 0.5f));
        float footerH = MathF.Max(MinReadableBarHeight, MathF.Min(spec.FooterHeight, maxBarBudget * 0.5f));
        if (headerH + footerH + gap * 2f + 32f > inner.H)
        {
            headerH = MinReadableBarHeight;
            footerH = MinReadableBarHeight;
        }

        inner.SplitTop(headerH, gap, out LayoutRect header, out LayoutRect belowHeader);
        belowHeader.SplitBottom(footerH, gap, out LayoutRect body, out LayoutRect footer);

        float frac = railFraction >= 0f ? railFraction : spec.DefaultRailFraction;
        float aspect = w / h;

        // Tall portrait panels stack vertically (no cramped side rail); wide LADs and large squares get a side rail.
        bool wantRail = frac > 0.01f && aspect >= 0.85f && body.W * frac >= MinRailWidth && body.W - body.W * frac >= 160f;
        LayoutRect content;
        LayoutRect rail;
        if (wantRail)
        {
            float railW = MathF.Max(MinRailWidth, MathF.Min(body.W * frac, body.W * 0.36f));
            body.SplitRight(railW, gap, out content, out rail);
        }
        else
        {
            content = body;
            rail = new LayoutRect(body.Right, body.Y, 0f, body.H);
        }

        return new CockpitCanvasLayout(canvas, inner, header, content, rail, footer, wantRail, gap);
    }
}
