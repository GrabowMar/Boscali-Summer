using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

internal enum BreathSound
{
    Inhale0, Inhale1, Inhale2, Exhale0, Exhale1, Exhale2, PressureInhale, SuitInflate, SuitVent,
    Keh0, Keh1, Keh2, Keh3, Keh4, Gasp0, Gasp1, Recovery, Heart
}

internal enum HitSound { None, Ping, Thud }

internal static class FoleyMath
{
    public const float WarheadBlast = 10f;

    public static HitSound Hit(float pierce, float blast) =>
        blast >= WarheadBlast ? HitSound.Thud : pierce > 0f ? HitSound.Ping : HitSound.None;

    public static float PingVolume(float pierce) => .22f + .3f * System.Math.Max(0f, System.Math.Min(1f, pierce / 40f));
}

internal struct StrainCreak
{
    public const float MinLoadG = 4f;
    public const float CooldownSeconds = 3f;
    private float level, cooldown;

    public bool Step(float g, float dt)
    {
        cooldown -= dt;
        if (!(System.Math.Abs(g - level) >= 1.5f)) return false;
        bool loaded = System.Math.Max(g, level) >= MinLoadG;
        level = g;
        if (!loaded || cooldown > 0f) return false;
        cooldown = CooldownSeconds;
        return true;
    }
}

[Flags]
internal enum PilotCue
{
    None = 0, Inhale = 1, Exhale = 2, Grunt = 4, LostConsciousness = 8, RegainedConsciousness = 16,
    GSuitInflate = 32, GSuitVent = 64, Heartbeat = 128
}

internal struct PilotVitalsSample
{
    public float G;
    public bool HasVanilla;
    public float BloodPressure, Stamina;
    public bool Conscious;
    public int Threats, Hits;
    public bool Blast, Critical;
    /// <summary>0 unhurt, 1 dead.</summary>
    public float Injury;
}

/// <summary>
/// Pure model of the pilot's body: paces breathing, straining, stress, G-suit and pulse from G, hits and threats, following
/// the game's G-LOC values when it has them.
/// </summary>
internal sealed class PilotPhysiology
{
    public const float RestRate = 12f, MaxRate = 30f, InhaleShare = .4f;
    public const float AgsmHold = 2.6f, AgsmKeh = .35f, AgsmInhale = .45f;
    public const float PanicSeconds = 6f;
    private const float PumpRate = .28f, DrainPerG = .04f, StaminaRecovery = .18f;

    public float BloodPressure { get; private set; } = 1f;
    public float Stamina { get; private set; } = 1f;
    public bool Conscious { get; private set; } = true;
    public float LoadG { get; private set; } = 1f;
    public float Stress01 { get; private set; }
    public float Exertion01 { get; private set; }
    public bool Straining { get; private set; }
    public float ChestLift01 { get; private set; }
    public float SegmentSeconds { get; private set; } = 2f;
    public float Greyout01 => Scalar.Clamp01((.6f - BloodPressure) / .4f);
    public bool Ragged => Straining && Stamina < .25f;
    public float BreathsPerMinute => RestRate + (MaxRate - RestRate) * Exertion01;
    public float HeartRate => 110f + 50f * System.Math.Max(Greyout01, Stress01);
    public float Pulse01 { get; private set; }
    /// <summary>Concussion: jumps with a wound or a near blast and clears within seconds, slower for a badly hurt pilot.</summary>
    public float Daze01 { get; private set; }
    /// <summary>How far the field of view has narrowed: severe stress, concussion, or lasting injury.</summary>
    public float Tunnel01 { get; private set; }
    /// <summary>The pressure wave of the present heartbeat, in step with the heart sound.</summary>
    public float Beat01 { get; private set; }

    private float phase, agsm, recovery, heart, blackout, panic, injury;
    private bool suit, examined;

    public PilotCue Step(in PilotVitalsSample s, float dt)
    {
        if (!(dt > 0f) || dt > .25f || !Scalar.IsFinite(s.G)) return PilotCue.None;
        dt = System.Math.Min(dt, .05f);
        float g = System.Math.Abs(s.G);
        LoadG += (g - LoadG) * Scalar.Clamp01(dt / .5f);
        PilotCue cues = PilotCue.None;
        bool was = Conscious;
        if (s.HasVanilla && Scalar.IsFinite(s.BloodPressure) && Scalar.IsFinite(s.Stamina))
        {
            BloodPressure = Scalar.Clamp01(s.BloodPressure);
            Stamina = Scalar.Clamp01(s.Stamina);
            Conscious = s.Conscious;
        }
        else SimulateVanilla(g, dt);
        if (was && !Conscious) { cues |= PilotCue.LostConsciousness; agsm = 0f; Straining = false; }
        if (!was && Conscious) { cues |= PilotCue.RegainedConsciousness; recovery = 1f; phase = 0f; }

        Stress01 *= (float)System.Math.Exp(-dt / 10f);
        if (s.Threats > 0) Stress01 = System.Math.Max(Stress01, .6f);
        if (s.Hits > 0) Stress01 = System.Math.Min(1f, Stress01 + .35f * s.Hits);
        if (s.Blast) panic = PanicSeconds;
        if (panic > 0f) { panic -= dt; Stress01 = 1f; }
        else if (s.Critical) Stress01 = System.Math.Max(Stress01, .8f);
        recovery *= (float)System.Math.Exp(-dt / 6f);
        StepEyes(s, dt);
        float load = Scalar.Clamp01((LoadG - 1.5f) / 4.5f);
        Exertion01 = System.Math.Max(System.Math.Max(load, 1f - Stamina), System.Math.Max(Stress01, recovery));

        if (!suit && LoadG > 2.5f) { suit = true; cues |= PilotCue.GSuitInflate; }
        else if (suit && LoadG < 1.5f) { suit = false; cues |= PilotCue.GSuitVent; }

        Pulse01 = System.Math.Max(System.Math.Max(Greyout01, Daze01), System.Math.Max(s.Critical ? .7f : 0f, Scalar.Clamp01((Stress01 - .7f) / .3f)));
        if (Pulse01 > 0f)
        {
            heart += dt * HeartRate / 60f;
            if (heart >= 1f) { heart -= 1f; cues |= PilotCue.Heartbeat; }
        }
        else heart = 0f;
        // Two thumps, the second weaker, as the ear hears them.
        Beat01 = Pulse01 * System.Math.Min(1f, Thump(heart) + .55f * Thump(heart - .35f));

        if (!Conscious)
        {
            ChestLift01 = System.Math.Max(0f, ChestLift01 - dt);
            return cues;
        }
        bool straining = LoadG > 5f && Stamina > .02f;
        if (straining && !Straining)
        {
            agsm = AgsmHold + AgsmKeh;
            cues |= PilotCue.Inhale;
            SegmentSeconds = AgsmInhale;
        }
        else if (!straining && Straining) phase = InhaleShare;
        Straining = straining;
        cues |= Straining ? StepAgsm(dt) : StepNormal(dt);
        return cues;
    }

    private void StepEyes(in PilotVitalsSample s, float dt)
    {
        float wound = Scalar.Clamp01(s.Injury);
        if (examined && wound > injury + .001f) Daze01 += System.Math.Max(.3f, (wound - injury) * 2.5f);
        if (s.Blast) Daze01 += .35f;
        injury = wound;
        examined = true;
        Daze01 = System.Math.Min(1f, Daze01) * (float)System.Math.Exp(-dt / (6f + 14f * injury));
        if (Daze01 < .02f) Daze01 = 0f;
        float fright = Scalar.Clamp01((Stress01 - .7f) / .3f) * .5f;
        float target = System.Math.Max(System.Math.Max(fright, Daze01), injury * .45f);
        Tunnel01 = Approach(Tunnel01, target, dt * (target > Tunnel01 ? 5f : .4f));
    }

    private static float Thump(float since) => since < 0f ? 0f : (float)System.Math.Exp(-7f * since);

    private PilotCue StepNormal(float dt)
    {
        float period = 60f / BreathsPerMinute;
        float before = phase;
        phase += dt / period;
        PilotCue cue = PilotCue.None;
        if (phase >= 1f) { phase -= 1f; cue = PilotCue.Inhale; SegmentSeconds = period * InhaleShare; }
        else if (before < InhaleShare && phase >= InhaleShare) { cue = PilotCue.Exhale; SegmentSeconds = period * (1f - InhaleShare); }
        float target = phase < InhaleShare
            ? Scalar.SmoothStep(0f, 1f, phase / InhaleShare)
            : 1f - Scalar.SmoothStep(0f, 1f, (phase - InhaleShare) / (1f - InhaleShare));
        ChestLift01 = Approach(ChestLift01, target, dt * 4f);
        return cue;
    }

    private PilotCue StepAgsm(float dt)
    {
        float before = agsm, cycle = AgsmHold + AgsmKeh + AgsmInhale;
        agsm += dt;
        PilotCue cue = PilotCue.None;
        if (before < AgsmHold && agsm >= AgsmHold) { cue = PilotCue.Grunt; SegmentSeconds = AgsmKeh; }
        else if (before < AgsmHold + AgsmKeh && agsm >= AgsmHold + AgsmKeh) { cue = PilotCue.Inhale; SegmentSeconds = AgsmInhale; }
        if (agsm >= cycle) agsm -= cycle;
        float target = agsm < AgsmHold ? 1f
            : agsm < AgsmHold + AgsmKeh ? 1f - Scalar.SmoothStep(0f, 1f, (agsm - AgsmHold) / AgsmKeh)
            : Scalar.SmoothStep(0f, 1f, (agsm - AgsmHold - AgsmKeh) / AgsmInhale);
        ChestLift01 = Approach(ChestLift01, target, dt * 6f);
        return cue;
    }

    private void SimulateVanilla(float g, float dt)
    {
        if (!Conscious)
        {
            blackout -= dt;
            if (blackout <= 0f) { BloodPressure = .2f; Conscious = true; }
            return;
        }
        float pump = PumpRate - g * DrainPerG;
        if (BloodPressure < .55f) pump += Stamina * .25f;
        Stamina = Scalar.Clamp01(Stamina + (StaminaRecovery - g * DrainPerG) * dt);
        BloodPressure = Scalar.Clamp01(BloodPressure + pump * dt);
        if (BloodPressure < .2f) { Conscious = false; blackout = 4.5f; }
    }

    private static float Approach(float value, float target, float step) =>
        target > value ? System.Math.Min(target, value + step) : System.Math.Max(target, value - step);

    public void Reset()
    {
        BloodPressure = Stamina = LoadG = 1f;
        Conscious = true;
        Stress01 = Exertion01 = ChestLift01 = Pulse01 = phase = agsm = recovery = heart = blackout = panic = injury = 0f;
        Daze01 = Tunnel01 = Beat01 = 0f;
        SegmentSeconds = 2f;
        Straining = suit = examined = false;
    }
}

internal static class PilotPoseMath
{
    internal static float Input(float value) => float.IsFinite(value) ? System.Math.Max(-1f, System.Math.Min(1f, value)) : 0f;

    internal static float Smoothing(float dt, float rate) =>
        float.IsFinite(dt) && float.IsFinite(rate) && dt > 0f && dt <= .25f && rate > 0f ? (float)(1.0 - System.Math.Exp(-System.Math.Min(dt, .05f) * rate)) : 0f;

    internal static float BreathMetres(float lift01, bool comfort) =>
        !comfort && float.IsFinite(lift01) ? (System.Math.Max(0f, System.Math.Min(1f, lift01)) - .5f) * .006f : 0f;

    internal static float TorsoDegrees(float lateralG, bool comfort) =>
        float.IsFinite(lateralG) ? System.Math.Max(-2f, System.Math.Min(2f, -lateralG * .7f)) * (comfort ? .25f : 1f) : 0f;

    internal static bool CaptureDue(double now, double previous) =>
        !double.IsNaN(now) && !double.IsInfinity(now) && now >= previous && now - previous >= .1;
}
