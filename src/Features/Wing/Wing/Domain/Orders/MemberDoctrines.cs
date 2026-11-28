using BoscaliSummer.Features.Wing.Domain.Ai;
namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal sealed class MemberDoctrines
    {
        public const int Max = 8;

        private struct Slot
        {
            public uint Id;
            public bool HasBase;
            public WingDoctrine Base;
            public byte Mask;
            public WingDoctrine Over;
        }

        private readonly Slot[] slots = new Slot[Max];

        public static bool PerAircraft(DoctrineAxis axis) =>
            axis == DoctrineAxis.Targets || axis == DoctrineAxis.Reach || axis == DoctrineAxis.Weapons || axis == DoctrineAxis.Radar;

        public WingDoctrine Resolve(uint id, WingDoctrine element)
        {
            int i = Find(id);
            if (i < 0) return element;
            WingDoctrine d = slots[i].HasBase ? slots[i].Base : element;
            byte mask = slots[i].Mask;
            for (int a = (int)DoctrineAxis.Targets; a <= (int)DoctrineAxis.Radar; a++)
                if ((mask & (1 << a)) != 0) d = d.With((DoctrineAxis)a, slots[i].Over.Get((DoctrineAxis)a));
            return d;
        }

        public bool Has(uint id, DoctrineAxis axis)
        {
            int i = Find(id);
            return i >= 0 && (slots[i].HasBase || (slots[i].Mask & (1 << (int)axis)) != 0);
        }

        public bool SetOverride(uint id, DoctrineAxis axis, byte value)
        {
            if (!PerAircraft(axis)) return false;
            int i = Claim(id);
            if (i < 0) return false;
            slots[i].Over = slots[i].Over.With(axis, value);
            slots[i].Mask |= (byte)(1 << (int)axis);
            return true;
        }

        public bool SetBase(uint id, WingDoctrine d)
        {
            int i = Claim(id);
            if (i < 0) return false;
            slots[i].HasBase = true;
            slots[i].Base = d;
            slots[i].Mask = 0;
            return true;
        }

        public bool Has(uint id) => Find(id) >= 0;

        public bool Forget(uint id)
        {
            int i = Find(id);
            if (i < 0) return false;
            slots[i] = default(Slot);
            return true;
        }

        public void Clear()
        {
            for (int i = 0; i < slots.Length; i++) slots[i] = default(Slot);
        }

        private int Find(uint id)
        {
            if (id == 0u) return -1;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i].Id == id) return i;
            return -1;
        }

        private int Claim(uint id)
        {
            if (id == 0u) return -1;
            int i = Find(id);
            if (i >= 0) return i;
            for (i = 0; i < slots.Length; i++)
                if (slots[i].Id == 0u)
                {
                    slots[i].Id = id;
                    return i;
                }
            return -1;
        }
    }
}
