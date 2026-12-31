using System;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>Finds room for the reading beside a target's ring, so that two targets close together stay readable.</summary>
internal static class ShotLabels
{
    private static readonly (int Side, int Rows)[] Places = { (1, 0), (1, -1), (1, 1), (-1, 0), (-1, -1), (-1, 1), (1, -2), (1, 2) };

    /// <summary>What the reading covers: it starts beside the ring on the side of <paramref name="hand"/>, and y is the middle of its first line.</summary>
    public static ZoneRect Of(float x, float y, float r, int hand, float w, float above, float below) =>
        new ZoneRect(hand > 0 ? x + r + 4f : x - r - 4f - w, y - above, w, above + below);

    /// <summary>The first place that touches nothing taken: beside the ring, a row up or down, then the other side. With no room at all it stays beside the ring.</summary>
    public static ZoneRect Place(ReadOnlySpan<ZoneRect> taken, float x, float y, float r, ref int hand, float w, float above, float below, float row, out float shift)
    {
        foreach ((int side, int rows) in Places)
        {
            ZoneRect at = Of(x, y + rows * row, r, hand * side, w, above, below);
            bool free = true;
            foreach (ZoneRect other in taken) free &= !at.Overlaps(other);
            if (!free) continue;
            hand *= side;
            shift = rows * row;
            return at;
        }
        shift = 0f;
        return Of(x, y, r, hand, w, above, below);
    }
}
