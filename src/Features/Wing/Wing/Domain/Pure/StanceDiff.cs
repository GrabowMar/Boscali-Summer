namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class StanceDiff
    {
        public static int Mask(byte[] live, byte[] stance)
        {
            if (live == null || stance == null || live.Length < Stance.AxisCount || stance.Length < Stance.AxisCount) return 0;
            int m = 0;
            for (int i = 0; i < Stance.AxisCount; i++) if (live[i] != stance[i]) m |= 1 << i;
            return m;
        }

        public static bool Changed(int mask, int axis) => axis >= 0 && axis < Stance.AxisCount && (mask & (1 << axis)) != 0;

        public static int Count(int mask)
        {
            int n = 0;
            for (int i = 0; i < Stance.AxisCount; i++) if ((mask & (1 << i)) != 0) n++;
            return n;
        }
    }
}
