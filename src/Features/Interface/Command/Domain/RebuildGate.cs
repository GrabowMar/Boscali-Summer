namespace BoscaliSummer.Features.Command.Domain
{
    internal sealed class RebuildGate
    {
        private readonly float interval;
        private bool built;
        private int lastRevision;
        private float lastAt;

        public RebuildGate(float minIntervalSeconds) { interval = minIntervalSeconds > 0f ? minIntervalSeconds : 0f; }

        public bool ShouldRebuild(int rawRevision, float now)
        {
            if (float.IsNaN(now)) return false;
            if (built)
            {
                if (rawRevision == lastRevision) return false;

                if (now >= lastAt && now - lastAt < interval) return false;
            }
            built = true; lastRevision = rawRevision; lastAt = now;
            return true;
        }

        public void Reset() { built = false; }
    }
}
