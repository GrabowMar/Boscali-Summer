using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// Keep the stock nine-wide rows until all three are full. Larger rosters share
// the extra cells across those rows, with any remainder going to the top rows.
internal readonly struct HangarGrid
{
    private const int StockWidth = 9;
    private readonly int count, second;
    public int Rows { get; }
    public int Columns { get; }

    public HangarGrid(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        this.count = count;
        Rows = count == 0 ? 0 : Math.Min(3, 1 + (count - 1) / StockWidth);
        bool stock = count <= 3 * StockWidth;
        Columns = stock ? Math.Min(count, StockWidth) : 1 + (count - 1) / 3;
        int remaining = count - Columns;
        second = stock ? Math.Min(remaining, StockWidth) : (remaining + 1) / 2;
    }

    public int Row(int index)
    {
        if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
        return index < Columns ? 0 : index < Columns + second ? 1 : 2;
    }

    // Measure from each row's own centre, in cell strides.
    public float Offset(int index) => Row(index) switch
    {
        0 => index - (Columns - 1) * .5f,
        1 => index - Columns - (second - 1) * .5f,
        _ => index - Columns - second - (count - Columns - second - 1) * .5f,
    };
}
