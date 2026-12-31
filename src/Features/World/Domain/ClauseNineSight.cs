using System;
using System.IO;

namespace BoscaliSummer.Features.World.Domain;

// Which of her places an eye can see, worked out by ray-casting in the kit (docs/design/clause-nine/tools/see_rooms.py): a grid of cells
// over the ship, and for each the set of places as a bit mask. Points are in the frame she is drawn in: x aft from the stem, y to
// starboard, z up from the keel.
internal sealed class ClauseNineSight
{
    private const int Header = 40;
    private readonly float[] from = new float[3], cell = new float[3];
    private readonly int[] cells = new int[3];
    private readonly ulong[] masks;     // the last one is for eyes that are not aboard
    private readonly ushort[] table;    // x first, then y, then z

    internal ClauseNineSight(byte[] data)
    {
        if (data == null || data.Length < Header) throw new InvalidDataException("no table of what is seen");
        for (int i = 0; i < 3; i++)
        {
            from[i] = BitConverter.ToSingle(data, i * 4);
            cell[i] = BitConverter.ToSingle(data, 12 + i * 4);
            cells[i] = BitConverter.ToInt32(data, 24 + i * 4);
        }
        int sets = BitConverter.ToInt32(data, 36), count = cells[0] * cells[1] * cells[2];
        if (sets < 1 || count < 1 || data.Length != Header + sets * 8 + count * 2) throw new InvalidDataException("the table of what is seen is cut short");
        masks = new ulong[sets];
        table = new ushort[count];
        Buffer.BlockCopy(data, Header, masks, 0, sets * 8);
        Buffer.BlockCopy(data, Header + sets * 8, table, 0, count * 2);
        foreach (ushort set in table)
            if (set >= sets) throw new InvalidDataException("the table of what is seen names a set it does not have");
    }

    internal ulong From(float x, float y, float z)
    {
        int a = Cell(0, x), b = Cell(1, y), c = Cell(2, z);
        return a < 0 || b < 0 || c < 0 ? masks[masks.Length - 1] : masks[table[(c * cells[1] + b) * cells[0] + a]];
    }

    private int Cell(int axis, float at)
    {
        float n = MathF.Floor((at - from[axis]) / cell[axis]);
        return n >= 0f && n < cells[axis] ? (int)n : -1;
    }
}
