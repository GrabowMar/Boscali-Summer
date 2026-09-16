namespace BoscaliSummer.Features.Weather.Domain
{
    internal enum SyncDecision : byte
    {
        Buffer,

        Ignore,

        Adopt,
    }

    internal static class SyncGate
    {
        public static SyncDecision Decide(bool server, bool clientCaptured, bool dynamic, bool haveClock, double localMissionTime, uint messageSeconds)
        {
            if (server) return SyncDecision.Ignore;
            if (!clientCaptured) return SyncDecision.Buffer;
            return WeatherKeyWire.CanAdopt(dynamic, haveClock, localMissionTime, messageSeconds) ? SyncDecision.Adopt : SyncDecision.Ignore;
        }
    }

    internal sealed class PendingSync<T> where T : struct
    {
        private T held;
        private bool has;

        public bool Has => has;

        public void Hold(T message) { held = message; has = true; }

        public bool TryTake(out T message)
        {
            message = held;
            if (!has) return false;
            has = false;
            held = default;
            return true;
        }

        public void Clear() { has = false; held = default; }
    }
}
