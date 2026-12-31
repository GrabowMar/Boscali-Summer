using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum SwitchTransitionMode : byte
{
    None = 0,
    /// <summary>No unit to rise from: opens at the top over the new unit and steps down.</summary>
    DropIn = 1,
    /// <summary>Tilts overhead, cuts up in steps, glides across, cuts down in steps and tilts in behind the new unit.</summary>
    Satellite = 2,
    /// <summary>One smooth crane shot between two units close together.</summary>
    ShortHop = 3,
}

internal enum SwitchTransitionPhase : byte
{
    Inactive = 0,
    Ascent = 1,
    Glide = 2,
    Descent = 3,
    Complete = 4,
}

/// <summary>
/// One end of a unit switch as the camera frames it: looking along yaw and pitch at a point FocusHeight over the unit, from
/// Distance away. Pitch is positive up. The anchor is read anew each frame, so a moving unit and a moved world origin are followed.
/// </summary>
internal readonly struct SwitchView
{
    public readonly Vec3 Anchor;
    public readonly float FocusHeight, Distance, YawDeg, PitchDeg, FovDeg, Radius;

    public SwitchView(Vec3 anchor, float focusHeight, float distance, float yawDeg, float pitchDeg, float fovDeg, float radius)
    {
        Anchor = anchor;
        FocusHeight = focusHeight;
        Distance = distance;
        YawDeg = yawDeg;
        PitchDeg = pitchDeg;
        FovDeg = fovDeg;
        Radius = radius;
    }
}

/// <summary>Timings and heights of a running unit switch. Holds no world position, so a moved world origin cannot disturb it.</summary>
internal struct SwitchTransitionState
{
    public SwitchTransitionMode Mode;
    public SwitchTransitionPhase Phase;
    public float Speed, ElapsedSeconds, TotalSeconds, GlideSeconds;
    public float SourceHeight, TargetHeight, ApexHeight;
    public int Steps, Cuts;
    public bool Active;

    public readonly bool IsRunning => Active && Phase != SwitchTransitionPhase.Inactive && Phase != SwitchTransitionPhase.Complete;
}

/// <summary>Where the camera is in one frame of a unit switch, and how much of the satellite picture lies over it.</summary>
internal struct SwitchTransitionSample
{
    public SwitchTransitionPhase Phase;
    public Vec3 CameraPosition;
    public float YawDeg, PitchDeg, FovDeg;
    /// <summary>Metres from the camera to what it looks at.</summary>
    public float ViewDistance;
    /// <summary>0 behind a unit, 1 straight overhead: strength of the satellite look and its display.</summary>
    public float Overhead01;
    /// <summary>True on the one frame that shows a new step.</summary>
    public bool Cut;
    /// <summary>1 on a cut, fading out after it.</summary>
    public float Flash01;
    /// <summary>0 to 1 over the start: how far the camera has left the view the player had.</summary>
    public float LeadIn01;
    public float HudReveal01;
    /// <summary>The world origin may follow the camera. Off from the first cut up until the last cut down, so it moves once, under a cut.</summary>
    public bool OriginMayMove;
    public bool Completed;
}

/// <summary>
/// Camera path of a unit switch in the manner of a satellite handover: overhead steps are cuts between fixed heights, each
/// arriving with a short settle, so the view never flies through the kilometres between and only the glide travels.
/// </summary>
internal static class SwitchTransitionMath
{
    public const float ShortHopMaxMeters = 150f;
    public const float MinApexMeters = 500f, MinDropApexMeters = 4000f, MaxApexMeters = 26000f;
    public const float OverheadFovDeg = 50f;
    public const float MinSpeed = 0.5f, MaxSpeed = 2.5f;

    public const float TiltSeconds = 0.8f, OverheadSeconds = 0.25f, StepSeconds = 0.5f, ShortHopSeconds = 0.9f;
    private const float ApexPerDistance = 0.85f, StepRatio = 6f;
    private const float SettleShare = 0.14f, SettleRate = 5f, FlashRate = 7f;

    public static SwitchTransitionState Begin(bool canRise, float horizontalMeters, float sourceRadius, float targetRadius, float speed = 1f)
    {
        float distance = MathF.Max(horizontalMeters, 0f);
        var state = new SwitchTransitionState
        {
            Active = true,
            Speed = Scalar.Clamp(speed, MinSpeed, MaxSpeed),
            SourceHeight = OverheadHeight(sourceRadius),
            TargetHeight = OverheadHeight(targetRadius),
            Phase = SwitchTransitionPhase.Ascent,
        };
        if (canRise && distance < ShortHopMaxMeters)
        {
            state.Mode = SwitchTransitionMode.ShortHop;
            state.TotalSeconds = ShortHopSeconds;
            return state;
        }

        float low = MathF.Max(state.SourceHeight, state.TargetHeight);
        float floor = MathF.Max(canRise ? MinApexMeters : MinDropApexMeters, low * 3f);
        state.ApexHeight = MathF.Max(floor, MathF.Min(distance * ApexPerDistance, MaxApexMeters));
        state.Steps = Math.Clamp((int)MathF.Round(MathF.Log(state.ApexHeight / low) / MathF.Log(StepRatio)), 1, 3);
        if (canRise)
        {
            state.Mode = SwitchTransitionMode.Satellite;
            state.GlideSeconds = Scalar.Lerp(0.8f, 1.3f, Scalar.Clamp01(distance / 30000f));
            state.TotalSeconds = Rise(state) + state.GlideSeconds + Fall(state);
        }
        else
        {
            state.Mode = SwitchTransitionMode.DropIn;
            state.Phase = SwitchTransitionPhase.Descent;
            state.TotalSeconds = StepSeconds + Fall(state);
        }
        return state;
    }

    /// <summary>Lowest overhead height: a unit fills about a fifth of the picture.</summary>
    public static float OverheadHeight(float radius) => Scalar.Clamp(radius * 9f, 45f, 1600f);

    /// <summary>Advances by dt seconds and gives the view from where the two units are now.</summary>
    public static SwitchTransitionSample Step(ref SwitchTransitionState state, float dt, in SwitchView source, in SwitchView target)
    {
        if (state.Active) state.ElapsedSeconds += Scalar.Clamp(dt, 0f, 0.1f) * state.Speed;
        float t = state.ElapsedSeconds;
        SwitchTransitionSample sample;
        if (!state.Active || t >= state.TotalSeconds)
        {
            state.Active = false;
            sample = Framed(target, target.YawDeg, 1f, 0f);
            sample.Phase = SwitchTransitionPhase.Complete;
            sample.LeadIn01 = sample.HudReveal01 = 1f;
            sample.OriginMayMove = sample.Completed = true;
        }
        else if (state.Mode == SwitchTransitionMode.ShortHop) sample = Hop(t / ShortHopSeconds, source, target);
        else sample = Overhead(ref state, t, source, target);
        state.Phase = sample.Phase;
        return sample;
    }

    /// <summary>The longest of 1, 2, 5, 10, 20, 50... that is not over the given length.</summary>
    public static float RoundLength(float most)
    {
        float unit = MathF.Pow(10f, MathF.Floor(MathF.Log10(MathF.Max(most, 1f))));
        return most >= unit * 5f ? unit * 5f : most >= unit * 2f ? unit * 2f : unit;
    }

    private static float Rise(in SwitchTransitionState s) => TiltSeconds + OverheadSeconds + s.Steps * StepSeconds;
    private static float Fall(in SwitchTransitionState s) => s.Steps * StepSeconds + TiltSeconds;

    private static SwitchTransitionSample Overhead(ref SwitchTransitionState state, float t, in SwitchView source, in SwitchView target)
    {
        bool drop = state.Mode == SwitchTransitionMode.DropIn;
        float firstCut = TiltSeconds + OverheadSeconds;
        float glideStart = drop ? 0f : Rise(state), fallStart = state.TotalSeconds - Fall(state);
        float height, cutAge = -1f, settle = -1f;
        int cuts = 0;
        SwitchTransitionSample sample;

        if (t < glideStart)
        {
            if (t >= firstCut)
            {
                cuts = Math.Min(1 + (int)((t - firstCut) / StepSeconds), state.Steps);
                cutAge = t - firstCut - (cuts - 1) * StepSeconds;
            }
            height = Level(state.SourceHeight, state.ApexHeight, cuts, state.Steps) * Settled(settle, cutAge);
            float up = Ease(t / TiltSeconds);
            sample = Framed(source, source.YawDeg, 1f - up, height);
            sample.Phase = SwitchTransitionPhase.Ascent;
            sample.LeadIn01 = Scalar.Smooth01(t / (TiltSeconds * 0.75f));
            sample.OriginMayMove = cuts == 0;
        }
        else if (t < fallStart)
        {
            cuts = drop ? 1 : state.Steps;
            cutAge = drop ? t : t - firstCut - (cuts - 1) * StepSeconds;
            height = state.ApexHeight * Settled(drop ? 1f : settle, cutAge);
            float across = drop ? 1f : Ease((t - glideStart) / state.GlideSeconds);
            Vec3 under = Vec3.Lerp(source.Anchor + Vec3.Up * source.FocusHeight, target.Anchor + Vec3.Up * target.FocusHeight, across);
            sample = new SwitchTransitionSample
            {
                Phase = SwitchTransitionPhase.Glide,
                CameraPosition = under + Vec3.Up * height,
                YawDeg = Scalar.Wrap360(drop ? target.YawDeg : source.YawDeg),
                PitchDeg = -90f,
                FovDeg = OverheadFovDeg,
                ViewDistance = height,
                Overhead01 = 1f,
                LeadIn01 = 1f,
            };
        }
        else
        {
            settle = 1f;
            float into = t - fallStart;
            int down = Math.Min(1 + (int)(into / StepSeconds), state.Steps);
            cuts = (drop ? 1 : state.Steps) + down;
            cutAge = into - (down - 1) * StepSeconds;
            height = Level(state.TargetHeight, state.ApexHeight, state.Steps - down, state.Steps) * Settled(settle, cutAge);
            float tilt = Scalar.Clamp01((t - (state.TotalSeconds - TiltSeconds)) / TiltSeconds);
            sample = Framed(target, target.YawDeg, Ease(tilt), height);
            sample.Phase = SwitchTransitionPhase.Descent;
            sample.LeadIn01 = 1f;
            sample.HudReveal01 = Scalar.SmoothStep(0.7f, 1f, tilt);
            sample.OriginMayMove = down == state.Steps;
        }

        sample.Cut = cuts > state.Cuts;
        state.Cuts = Math.Max(cuts, state.Cuts);
        sample.Flash01 = cutAge >= 0f ? MathF.Exp(-FlashRate * cutAge) : 0f;
        return sample;
    }

    // chase: 1 is the unit's own view, 0 straight overhead at the height. The distance runs by ratio, so the pull-back looks even.
    private static SwitchTransitionSample Framed(in SwitchView view, float yawDeg, float chase, float height)
    {
        float near = MathF.Max(view.Distance, 0.1f);
        float distance = chase >= 1f ? view.Distance : near * MathF.Pow(MathF.Max(height, 0.1f) / near, 1f - chase);
        float pitch = Scalar.Lerp(-90f, view.PitchDeg, chase);
        return new SwitchTransitionSample
        {
            CameraPosition = Eye(view.Anchor, view.FocusHeight, distance, yawDeg, pitch),
            YawDeg = Scalar.Wrap360(yawDeg),
            PitchDeg = pitch,
            FovDeg = Scalar.Lerp(OverheadFovDeg, view.FovDeg, chase),
            ViewDistance = distance,
            Overhead01 = Scalar.SmoothStep(0.4f, 1f, 1f - chase),
        };
    }

    private static SwitchTransitionSample Hop(float u, in SwitchView source, in SwitchView target)
    {
        float s = Ease(u), bell = MathF.Sin(s * MathF.PI);
        Vec3 from = Eye(source.Anchor, source.FocusHeight, source.Distance, source.YawDeg, source.PitchDeg);
        Vec3 to = Eye(target.Anchor, target.FocusHeight, target.Distance, target.YawDeg, target.PitchDeg);
        float lift = Scalar.Clamp((to - from).Length * 0.3f, 4f, 45f);
        return new SwitchTransitionSample
        {
            Phase = SwitchTransitionPhase.Descent,
            CameraPosition = Vec3.Lerp(from, to, s) + Vec3.Up * (lift * bell),
            YawDeg = Scalar.Wrap360(source.YawDeg + Scalar.Wrap180(target.YawDeg - source.YawDeg) * s),
            PitchDeg = Scalar.Lerp(source.PitchDeg, target.PitchDeg, s) - 14f * bell,
            FovDeg = Scalar.Lerp(source.FovDeg, target.FovDeg, s),
            ViewDistance = Scalar.Lerp(source.Distance, target.Distance, s),
            LeadIn01 = s,
            HudReveal01 = Scalar.SmoothStep(0.75f, 1f, u),
            OriginMayMove = true,
        };
    }

    private static Vec3 Eye(Vec3 anchor, float focusHeight, float distance, float yawDeg, float pitchDeg)
    {
        float pitch = pitchDeg * (MathF.PI / 180f);
        Vec3 ahead = Vec3.FromHeading(yawDeg, MathF.Cos(pitch)) + Vec3.Up * MathF.Sin(pitch);
        return anchor + Vec3.Up * focusHeight - ahead * distance;
    }

    // Heights grow by an equal ratio, so each step magnifies the ground by the same amount.
    private static float Level(float low, float high, int step, int steps) => low * MathF.Pow(high / low, step / (float)steps);

    // from: -1 arrives from below, 1 from above.
    private static float Settled(float from, float cutAge) => cutAge < 0f ? 1f : 1f + from * SettleShare * MathF.Exp(-SettleRate * cutAge);

    private static float Ease(float t)
    {
        t = Scalar.Clamp01(t);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }
}
