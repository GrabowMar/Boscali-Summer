namespace BoscaliSummer.Features.FireAndDestruction.Runtime
{
    internal static class FireGroundSnapPolicy
    {
        internal const float SeaMargin = 1f;

        internal static bool CanAnchor(float hitY, float requestY, float seaLevel, float maxDrop)
        {
            if (hitY <= seaLevel + SeaMargin) return false;
            float delta = hitY - requestY;
            return delta <= maxDrop && delta >= -maxDrop;
        }
    }
}
