namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class ChipFlow
    {
        public static int Place(float[] widths, int count, float startX, float width, float gap, float[] xs, int[] lines)
        {
            float x = startX;
            int line = 0;
            for (int i = 0; i < count; i++)
            {
                float w = widths[i];
                if (x > startX && x + w > width)
                {
                    line++;
                    x = startX;
                }
                xs[i] = x;
                lines[i] = line;
                x += w + gap;
            }
            return line + 1;
        }
    }
}
