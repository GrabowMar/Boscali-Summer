using System;
using System.Buffers.Binary;

namespace BoscaliSummer.Features.Maps.Domain
{
    internal static class ForestVisibilityBudget
    {
        private const int Cell = 2048;
        internal const int PositionBytes = 12;

        /// <summary>Upper bound for all the clumps the native radius cull can append at once.</summary>
        internal static int VisibleCapacity(ReadOnlySpan<byte> positions, float width, float length, float reach)
        {
            int total = positions.Length / PositionBytes;
            if (positions.Length % PositionBytes != 0 || !float.IsFinite(width) || !float.IsFinite(length) ||
                width <= 0 || length <= 0 || width > MapManifest.LargeSize || length > MapManifest.LargeSize ||
                !float.IsFinite(reach) || reach <= 0 || 2d * reach >= Math.Max(width, length)) return total;

            int columns = (int)Math.Ceiling(width / Cell), rows = (int)Math.Ceiling(length / Cell);
            int stride = columns + 1;
            var sums = new int[stride * (rows + 1)];
            for (int i = 0; i < positions.Length; i += PositionBytes)
            {
                float x = ReadFloat(positions.Slice(i, 4)), z = ReadFloat(positions.Slice(i + 8, 4));
                if (!float.IsFinite(x) || !float.IsFinite(z)) return total;
                int column = Index(x, width, columns), row = Index(z, length, rows);
                sums[(row + 1) * stride + column + 1]++;
            }

            for (int row = 1; row <= rows; row++)
            for (int column = 1; column <= columns; column++)
            {
                int i = row * stride + column;
                sums[i] += sums[i - 1] + sums[i - stride] - sums[i - stride - 1];
            }

            // A diameter can straddle cell edges. Clamping outlying points only compresses the grid.
            int span = (int)Math.Ceiling(2d * reach / Cell) + 1;
            int spanX = Math.Min(span, columns), spanZ = Math.Min(span, rows);
            int peak = 0;
            for (int bottom = spanZ; bottom <= rows; bottom++)
            for (int right = spanX; right <= columns; right++)
            {
                int high = bottom * stride, low = (bottom - spanZ) * stride;
                int left = right - spanX;
                peak = Math.Max(peak, sums[high + right] - sums[high + left] - sums[low + right] + sums[low + left]);
            }
            return peak;
        }

        private static int Index(float point, float size, int cells) =>
            (int)Math.Clamp(Math.Floor(((double)point + size * .5) / Cell), 0, cells - 1);

        private static float ReadFloat(ReadOnlySpan<byte> bytes) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
    }
}
