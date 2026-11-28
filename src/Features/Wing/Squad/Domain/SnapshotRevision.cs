using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Squad.Domain
{
    internal struct SnapshotRevision
    {
        private const uint Offset = 2166136261u;
        private const uint Prime = 16777619u;

        private uint state;

        public void Add(bool value) => Mix(value ? 1u : 0u);

        public void Add(int value) => Mix(unchecked((uint)value));

        public void Add(uint value) => Mix(value);

        public void Add(string value)
        {
            int length = value?.Length ?? 0;
            Mix((uint)length);
            for (int i = 0; i < length; i++) Mix(value[i]);
        }

        public uint Value
        {
            get
            {
                uint h = Deterministic.Avalanche(state ^ Offset);
                return h == 0u ? 1u : h;
            }
        }

        private void Mix(uint value)
        {
            unchecked { state = (((state ^ Offset) ^ value) * Prime) ^ Offset; }
        }
    }
}
