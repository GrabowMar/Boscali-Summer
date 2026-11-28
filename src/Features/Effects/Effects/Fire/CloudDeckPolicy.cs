namespace BoscaliSummer.Features.Effects.Fire
{
    internal static class CloudDeckPolicy
    {
        internal const int BehindDeckQueue = 2957;

        internal static bool IsBehindDeck(float cameraY, float plumeY, float deckY)
        {
            return (cameraY > deckY) != (plumeY > deckY);
        }
    }
}
