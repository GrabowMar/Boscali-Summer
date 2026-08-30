namespace BoscaliSummer.Core.Contracts
{
    internal static class RadioAftermath
    {
        public static bool Active { get; private set; }
        public static uint Epoch { get; private set; }
        public static uint Site { get; private set; }
        public static int Revision { get; private set; }
        public static float StartedAt { get; private set; }
        public const float PanicSeconds = 48f, SilenceSeconds = 600f;
        public static uint Drop { get; private set; }
        public static float DroppedAt { get; private set; }
        public static float SilenceUntil => StartedAt + PanicSeconds + SilenceSeconds;
        public static int EmergencyCalls { get; private set; }
        public static bool Blocking => Active || releaseActive;
        private static bool warning, releaseActive;

        public static bool Silent(float now) => Active && now >= StartedAt + PanicSeconds && now < SilenceUntil;

        public static void Advance(float now)
        {
            if (releaseActive && !Active && Finite(now) && now - DroppedAt >= 180f)
            { releaseActive = warning = false; Revision++; }
        }

        public static void Release(uint epoch, uint drop, float now, float age)
        {
            if (drop == 0 || !Finite(now) || !Finite(age) || age < 0f) return;
            if (Epoch == epoch && drop <= Drop) return;
            if (Epoch != epoch) Reset();
            Epoch = epoch; Drop = drop; DroppedAt = now - age;
            releaseActive = !Active && age < 180f;

            warning = age < 2f && (!Active || now >= SilenceUntil);
            Revision++;
        }

        public static bool TryEmergency(float now, bool ready, bool busy, out int stage)
        {
            stage = -1;
            if (!ready || busy || !Finite(now)) return false;
            if (warning)
            {
                warning = false;
                if ((!Active || now >= SilenceUntil) && now - DroppedAt < 12f) { stage = 0; EmergencyCalls++; return true; }
            }
            return false; // after impact: no voices, only static and silence
        }

        public static void Observe(uint epoch, uint site, float now, float age)
        {
            if (site == 0 || !Finite(now) || !Finite(age) || age < 0f) return;
            if (Active && Epoch == epoch && site <= Site) return;
            bool first = !Active || Epoch != epoch;
            if (Epoch != epoch) { Drop = 0; EmergencyCalls = 0; }
            Active = true; Epoch = epoch; Site = site; Revision++;
            StartedAt = now - age;
            warning = releaseActive = false;
        }


        public static void Reset()
        {
            Active = false; Epoch = Site = Drop = 0; StartedAt = DroppedAt = 0f;
            EmergencyCalls = 0; warning = releaseActive = false; Revision++;
        }

        private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
    }
}
