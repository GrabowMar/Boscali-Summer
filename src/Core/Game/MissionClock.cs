namespace BoscaliSummer.Core.Game
{
    internal sealed class MissionClock
    {
        public const float MaxStep = 600f, RebaseDrop = 5f;
        private float last, frameBase;
        private int frame = -1;

        public float Read(float raw, bool valid, int frameIndex)
        {
            if (frame != frameIndex) { frame = frameIndex; frameBase = last; }
            if (!valid || float.IsNaN(raw) || float.IsInfinity(raw) || raw < 0f) return last;
            if (raw > last) last = System.Math.Min(raw, frameBase + MaxStep);
            else if (raw < last - RebaseDrop) { last = raw; frameBase = raw; }
            return last;
        }

        public void Reset() { last = 0f; frameBase = 0f; frame = -1; }
    }

    internal static class MissionClockGate
    {
        public static bool IsValid(bool haveSource, bool multiplayer, double multiplayerStartTime, float raw) =>
            haveSource && !float.IsNaN(raw) && !float.IsInfinity(raw) && raw >= 0f &&
            (!multiplayer || multiplayerStartTime > 0d);

        public static bool Converged(float held, float raw) => held + 0.001f >= raw;
    }
}
