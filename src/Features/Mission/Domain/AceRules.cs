using System;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum AceMood : byte { Hunt, Strike, Stalk, Feint }

internal struct AceTuning
{
    public int Lives;

    public float PhantomRange;

    public float BlinkHullLoss, BlinkWindow, BlinkCooldown;

    public float BlinkMin, BlinkMax;
    public float MoodMin, MoodMax, StalkMin, StalkMax;
    public float DamageScale;
    public float RepairPerSecond, RepairDelay;

    public static AceTuning Default => new AceTuning
    {
        Lives = 3,
        PhantomRange = 3000f,
        BlinkHullLoss = 0.15f,
        BlinkWindow = 2f,
        BlinkCooldown = 20f,
        BlinkMin = 2000f,
        BlinkMax = 4000f,
        MoodMin = 10f,
        MoodMax = 30f,
        StalkMin = 8f,
        StalkMax = 12f,
        DamageScale = 0.35f,
        RepairPerSecond = 0.01f,
        RepairDelay = 6f,
    };
}

internal struct AceSense
{
    public float Now, TargetDistance, HullLostInWindow, SinceHit;
    public bool HasTarget, MissileInbound;
}

internal sealed class AceRules
{
    private const float FeintSeconds = 3f;
    private const float StrikeRange = 2500f;

    private bool started;
    private float moodFor;
    private float blinkReadyAt = float.NegativeInfinity;

    public AceTuning Tuning { get; }
    public int Lives { get; private set; }
    public AceMood Mood { get; private set; }

    public float MoodSince { get; private set; }

    /// <summary>Current escalation phase: 0 = Spectral, 1 = Unstable, 2 = Critical.</summary>
    public int Phase
    {
        get
        {
            if (Tuning.Lives <= 1) return 0;
            if (Lives <= 1) return 2;
            int lost = Tuning.Lives - Lives;
            return lost < 0 ? 0 : lost > 2 ? 2 : lost;
        }
    }

    public float EffectiveBlinkCooldown =>
        Tuning.BlinkCooldown * (Phase == 0 ? 1f : Phase == 1 ? 0.85f : 0.72f);

    public float MoodDurationScale =>
        Phase == 0 ? 1f : Phase == 1 ? 0.80f : 0.68f;

    public AceRules(AceTuning t)
    {
        if (t.Lives < 1) t.Lives = 1;
        Tuning = t;
        Lives = t.Lives;
    }

    public AceMood Tick(AceSense s, float roll01) => Tick(s, roll01, HashRoll(roll01));

    public AceMood Tick(AceSense s, float choiceRoll01, float durationRoll01)
    {
        if (!started)
        {
            started = true;
            Enter(AceMood.Hunt, s.Now, durationRoll01);
        }
        if (!s.HasTarget)
        {
            if (Mood != AceMood.Hunt) Enter(AceMood.Hunt, s.Now, durationRoll01);
            return Mood;
        }
        if (s.MissileInbound && Mood != AceMood.Feint)
        {
            Enter(AceMood.Feint, s.Now, durationRoll01);
            return Mood;
        }
        if (s.Now - MoodSince < moodFor) return Mood;

        switch (Mood)
        {
            case AceMood.Hunt:
                Enter(s.TargetDistance < StrikeRange ? AceMood.Strike : choiceRoll01 > 0.5f ? AceMood.Stalk : AceMood.Hunt, s.Now, durationRoll01);
                break;
            case AceMood.Strike:
                Enter(choiceRoll01 > 0.6f ? AceMood.Stalk : AceMood.Hunt, s.Now, durationRoll01);
                break;
            default:
                Enter(AceMood.Hunt, s.Now, durationRoll01);
                break;
        }
        return Mood;
    }

    private static float HashRoll(float roll01)
    {
        float x = roll01 * 7.13f + 0.41f;
        return x - (float)Math.Floor(x);
    }

    private void Enter(AceMood mood, float now, float durationRoll01)
    {
        float d = durationRoll01 < 0f ? 0f : durationRoll01 > 1f ? 1f : durationRoll01;
        Mood = mood;
        MoodSince = now;
        switch (mood)
        {
            case AceMood.Feint: moodFor = FeintSeconds; break;
            case AceMood.Stalk: moodFor = (Tuning.StalkMin + d * (Tuning.StalkMax - Tuning.StalkMin)) * MoodDurationScale; break;
            default: moodFor = (Tuning.MoodMin + d * (Tuning.MoodMax - Tuning.MoodMin)) * MoodDurationScale; break;
        }
    }

    public bool TryConsumeBlink(float now)
    {
        if (now < blinkReadyAt) return false;
        blinkReadyAt = now + EffectiveBlinkCooldown;
        return true;
    }

    public bool WantsBlink(AceSense s) => s.HullLostInWindow >= Tuning.BlinkHullLoss && TryConsumeBlink(s.Now);

    public bool AbsorbLethal()
    {
        if (Lives <= 1) return false;
        Lives--;
        return true;
    }

    public static bool PhantomVeers(float launchDistance, float range) => launchDistance > range;

    public float RepairNow(AceSense s, float dt) => s.SinceHit >= Tuning.RepairDelay ? Tuning.RepairPerSecond * dt : 0f;

    public string LivesLine() =>
        "FALLEN ACE \u00b7 LIVES " + Lives + "/" + Tuning.Lives;
}
