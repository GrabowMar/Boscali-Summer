namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class NativeTakeover
    {
        public static bool Hide(bool boardAlive, bool painted, bool hudUp, bool batchMode, bool elementDrawn) =>
            boardAlive && painted && hudUp && !batchMode && elementDrawn;

        public const float StaleSeconds = 0.5f;

        public static bool Stale(float now, float presentedAt) => now - presentedAt > StaleSeconds;
    }
}
