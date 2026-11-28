namespace BoscaliSummer.Core.Fx
{
    internal enum FxQuality
    {
        Low,
        Medium,
        High
    }

    internal readonly struct FxScales
    {
        public float RenderTargets { get; }
        public float Particles { get; }
        public float Sway { get; }
        public float Voices { get; }

        public FxScales(float renderTargets, float particles, float sway, float voices)
        {
            RenderTargets = renderTargets;
            Particles = particles;
            Sway = sway;
            Voices = voices;
        }
    }

    internal static class FxQualityMapper
    {
        public static FxQuality Map(int qualityLevel, int levelCount)
        {
            if (levelCount <= 1) return FxQuality.High;
            if (qualityLevel <= 0) return FxQuality.Low;
            if (qualityLevel >= levelCount - 1) return FxQuality.High;
            float t = (float)qualityLevel / (levelCount - 1);
            if (t < 0.34f) return FxQuality.Low;
            if (t < 0.67f) return FxQuality.Medium;
            return FxQuality.High;
        }

        public static FxScales ScalesFor(FxQuality quality)
        {
            switch (quality)
            {
                case FxQuality.Low: return new FxScales(0.5f, 0.5f, 0.5f, 0.5f);
                case FxQuality.Medium: return new FxScales(0.75f, 0.75f, 0.75f, 0.75f);
                default: return new FxScales(1f, 1f, 1f, 1f);
            }
        }
    }
}
