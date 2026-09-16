using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal readonly struct LatticeSource
    {
        public LatticeSource(uint salt, uint layoutSeed, TapeSampler tape, TapeFrame frame, MarkerSet markers = null)
        {
            Markers = markers;
            Salt = salt;
            LayoutSeed = layoutSeed;
            Tape = tape;
            Frame = frame;

            SkyParams constant = tape.IsValid && tape.IsConstant ? tape.At(0f) : default;
            ConstantCumulusLevel = tape.IsValid && tape.IsConstant ? constant.CumulusLevel : -1f;
            ConstantConvective = tape.IsValid && tape.IsConstant ? constant.Convective : -1f;

            CandidateBound = tape.IsValid && tape.IsConstant ? SkyArchetypes.Genus(tape.GenusAt(0f)).Candidates : CumulusLattice.MaxCandidates;
            TapeRevision = tape.IsValid ? tape.Tape.Revision : 0;
        }

        public readonly int TapeRevision;

        public bool ResolvesLike(in LatticeSource other) =>
            Salt == other.Salt && LayoutSeed == other.LayoutSeed && ReferenceEquals(Markers, other.Markers) &&
            ReferenceEquals(Tape.Tape, other.Tape.Tape) && TapeRevision == other.TapeRevision &&
            SameBits(Frame.UX, other.Frame.UX) && SameBits(Frame.UZ, other.Frame.UZ) && SameBits(Frame.Amplitude, other.Frame.Amplitude) &&
            SameBits(Frame.Wavelength, other.Frame.Wavelength) && SameBits(Frame.Phase, other.Frame.Phase);

        private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        public readonly uint Salt;

        public readonly uint LayoutSeed;
        public readonly TapeSampler Tape;
        public readonly TapeFrame Frame;

        public readonly MarkerSet Markers;

        public readonly float ConstantCumulusLevel, ConstantConvective;

        public readonly int CandidateBound;

        public bool IsValid => Tape.IsValid;
    }

    internal static class LatticeHash
    {
        public static uint Hash(uint salt, int gx, int gz, int k, int slot) => HashIn(CellPrefix(salt, gx, gz), k, slot);

        public static uint CellPrefix(uint salt, int gx, int gz)
        {
            unchecked { return Round(Round(salt, (uint)gx), (uint)gz); }
        }

        public static uint HashIn(uint prefix, int k, int slot)
        {
            unchecked
            {
                uint h = Round(prefix, (uint)((k << 8) | slot));
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                return h ^ (h >> 16);
            }
        }

        private static uint Round(uint h, uint word)
        {
            unchecked
            {
                word *= 0xCC9E2D51u;
                word = (word << 15) | (word >> 17);
                word *= 0x1B873593u;
                h ^= word;
                h = (h << 13) | (h >> 19);
                return h * 5u + 0xE6546B64u;
            }
        }

        public static float Unit(uint salt, int gx, int gz, int k, int slot) => UnitIn(CellPrefix(salt, gx, gz), k, slot);

        public static float UnitIn(uint prefix, int k, int slot) => (HashIn(prefix, k, slot) >> 8) * (1f / 16777216f);

        public static float RangeIn(uint prefix, int k, int slot, float min, float max) =>
            min + (max - min) * UnitIn(prefix, k, slot);

        public static int CellOf(float q, float cell) => (int)Math.Floor(q / cell);
    }

    internal sealed class CellCache<T> where T : struct
    {
        private struct Entry { public int Gx, Gz, Stamp, Count; public T[] Items; }

        private readonly Entry[][] chunks;
        private readonly int mask, shift, chunkMask;
        private int stamp = 1;
        private const int ChunkSlots = 64;

        public CellCache(int slots = 8192)
        {
            if (slots < 2 || (slots & (slots - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(slots));
            int size = Math.Min(slots, ChunkSlots);
            for (int s = size; s > 1; s >>= 1) shift++;
            chunkMask = size - 1;
            chunks = new Entry[slots / size][];
            mask = slots - 1;
        }

        private ref Entry Writable(int slot)
        {
            Entry[] chunk = chunks[slot >> shift] ?? (chunks[slot >> shift] = new Entry[chunkMask + 1]);
            return ref chunk[slot & chunkMask];
        }

        public void Reset() => stamp++;

        public bool TryGet(int gx, int gz, out T[] items, out int count)
        {
            int slot = Slot(gx, gz);
            Entry[] chunk = chunks[slot >> shift];
            if (chunk != null)
            {
                ref Entry e = ref chunk[slot & chunkMask];
                if (e.Stamp == stamp && e.Gx == gx && e.Gz == gz) { items = e.Items; count = e.Count; return true; }
            }
            items = null;
            count = 0;
            return false;
        }

        public T[] Reserve(int gx, int gz, int capacity)
        {
            ref Entry e = ref Writable(Slot(gx, gz));
            if (e.Items == null || e.Items.Length < capacity) e.Items = new T[capacity];
            return e.Items;
        }

        public void Commit(int gx, int gz, int count)
        {
            ref Entry e = ref Writable(Slot(gx, gz));
            e.Gx = gx;
            e.Gz = gz;
            e.Count = count;
            e.Stamp = stamp;
        }

        private int Slot(int gx, int gz)
        {
            unchecked
            {
                uint h = (uint)gx * 0x9E3779B1u + (uint)gz * 0x85EBCA6Bu;
                h ^= h >> 15;
                h *= 0x2C1B3C6Du;
                h ^= h >> 13;
                return (int)(h & (uint)mask);
            }
        }
    }
}
