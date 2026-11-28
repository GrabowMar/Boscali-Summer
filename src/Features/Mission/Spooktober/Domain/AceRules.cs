namespace BoscaliSummer.Features.Spooktober.Domain
{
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

        public AceRules(AceTuning t)
        {
            if (t.Lives < 1) t.Lives = 1;
            Tuning = t;
            Lives = t.Lives;
        }

        public AceMood Tick(AceSense s, float roll01)
        {
            if (!started)
            {
                started = true;
                Enter(AceMood.Hunt, s.Now, roll01);
            }
            if (!s.HasTarget)
            {
                if (Mood != AceMood.Hunt) Enter(AceMood.Hunt, s.Now, roll01);
                return Mood;
            }
            if (s.MissileInbound && Mood != AceMood.Feint)
            {
                Enter(AceMood.Feint, s.Now, roll01);
                return Mood;
            }
            if (s.Now - MoodSince < moodFor) return Mood;

            switch (Mood)
            {
                case AceMood.Hunt:

                    Enter(s.TargetDistance < StrikeRange ? AceMood.Strike : roll01 > 0.5f ? AceMood.Stalk : AceMood.Hunt, s.Now, roll01);
                    break;
                case AceMood.Strike:
                    Enter(roll01 > 0.6f ? AceMood.Stalk : AceMood.Hunt, s.Now, roll01);
                    break;
                default:
                    Enter(AceMood.Hunt, s.Now, roll01);
                    break;
            }
            return Mood;
        }

        private void Enter(AceMood mood, float now, float roll01)
        {
            Mood = mood;
            MoodSince = now;
            switch (mood)
            {
                case AceMood.Feint: moodFor = FeintSeconds; break;
                case AceMood.Stalk: moodFor = Tuning.StalkMin + roll01 * (Tuning.StalkMax - Tuning.StalkMin); break;
                default: moodFor = Tuning.MoodMin + roll01 * (Tuning.MoodMax - Tuning.MoodMin); break;
            }
        }

        public bool WantsBlink(AceSense s)
        {
            if (s.HullLostInWindow < Tuning.BlinkHullLoss || s.Now < blinkReadyAt) return false;
            blinkReadyAt = s.Now + Tuning.BlinkCooldown;
            return true;
        }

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
}
