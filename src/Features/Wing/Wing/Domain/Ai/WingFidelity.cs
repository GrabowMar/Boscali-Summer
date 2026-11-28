namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal enum WingMode
    {
        Smart,
        Performance,
    }

    internal static class WingFidelity
    {
        private static bool performance;

        public static WingMode Mode { get; private set; } = WingMode.Smart;

        public static void Begin(WingMode mode)
        {
            Mode = mode;
            performance = mode == WingMode.Performance;
            WingFrameGate.Reset();
        }

        public static float IntervalScale => performance ? 2.5f : 1f;

        public static float Interval(float seconds) => seconds * IntervalScale;
    }
}
