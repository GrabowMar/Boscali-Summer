using System.Collections.Generic;

namespace BoscaliSummer.Features.Progression.Runtime
{
    internal sealed class CrestBoard
    {
        public const int Capacity = 32;

        public const ulong NoOwner = 0UL;

        public readonly struct Entry
        {
            public readonly EmblemDesign Design;
            public readonly EmblemPaint Paint;

            public Entry(EmblemDesign design, EmblemPaint paint) { Design = design; Paint = paint; }
        }

        private readonly Dictionary<ulong, Entry> entries = new Dictionary<ulong, Entry>(Capacity);

        public int Count => entries.Count;

        public bool Set(ulong owner, EmblemDesign design, EmblemPaint paint)
        {
            if (owner == NoOwner) return false;
            if (paint == EmblemPaint.Off) { entries.Remove(owner); return true; }
            if (entries.Count >= Capacity && !entries.ContainsKey(owner)) return false;
            entries[owner] = new Entry(design, paint);
            return true;
        }

        public void Clear() => entries.Clear();

        public bool TryGet(ulong owner, out Entry entry) => entries.TryGetValue(owner, out entry);

        public void CopyTo(List<KeyValuePair<ulong, Entry>> destination)
        {
            destination.Clear();
            foreach (KeyValuePair<ulong, Entry> pair in entries) destination.Add(pair);
        }

        public static bool TryDecode(byte shape, byte division, byte charge, byte accent, byte field, byte second,
            byte ink, byte number, byte paint, out EmblemDesign design, out EmblemPaint mode)
        {
            design = default;
            mode = EmblemPaint.Off;
            if (shape >= EmblemDesign.Count(EmblemLayer.Shape) || division >= EmblemDesign.Count(EmblemLayer.Division) ||
                charge >= EmblemDesign.Count(EmblemLayer.Charge) || accent >= EmblemDesign.Count(EmblemLayer.Accent) ||
                field >= EmblemDesign.Count(EmblemLayer.Field) || second >= EmblemDesign.Count(EmblemLayer.Second) ||
                ink >= EmblemDesign.Count(EmblemLayer.Ink) || number >= EmblemDesign.Count(EmblemLayer.Number) ||
                paint > (byte)EmblemPaint.LowVis)
                return false;
            design = new EmblemDesign(shape, division, charge, accent, field, second, ink, number);
            mode = (EmblemPaint)paint;
            return true;
        }
    }
}
