using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal static class FactionIdentity
    {
        public const int Bytes = 6;

        public static uint Of(string name)
        {
            uint h = 2166136261u;
            if (name != null) for (int i = 0; i < name.Length; i++) h = unchecked((h ^ name[i]) * 16777619u);
            return h == 0u ? 1u : h;
        }

        public static void Write(ISpaceWriter w, uint faction, ushort epoch)
        {
            w.WriteByte((byte)faction); w.WriteByte((byte)(faction >> 8)); w.WriteByte((byte)(faction >> 16)); w.WriteByte((byte)(faction >> 24));
            w.WriteByte((byte)epoch); w.WriteByte((byte)(epoch >> 8));
        }

        public static bool Read(ISpaceReader r, out uint faction, out ushort epoch)
        {
            faction = 0; epoch = 0;
            if (r.Remaining < Bytes || !r.TryReadByte(out byte a) || !r.TryReadByte(out byte b) || !r.TryReadByte(out byte c) || !r.TryReadByte(out byte d) ||
                !r.TryReadByte(out byte lo) || !r.TryReadByte(out byte hi)) return false;
            faction = unchecked((uint)(a | (b << 8) | (c << 16) | (d << 24))); epoch = (ushort)(lo | (hi << 8));
            return faction != 0u && epoch != 0;
        }
    }

    internal static class LinkIdentity
    {
        public static bool Admits(uint faction, ushort epoch, uint expected, ushort adopted) =>
            expected != 0u && faction == expected && epoch != 0 && (adopted == 0 || ((epoch - adopted) & 0xFFFF) < 0x8000);
    }

    internal abstract class FactionStateData<T> where T : FactionStateData<T>
    {
        public byte Protocol;

        public uint Faction;

        public ushort Epoch;
        public int Seq;
        public float Now;

        public void WriteHeader(ISpaceWriter w)
        {
            FactionIdentity.Write(w, Faction, Epoch);
            SpaceWire.WriteVar(w, (uint)Math.Max(0, Seq));
            SpaceWire.WriteFloat(w, Now);
        }

        public bool ReadHeader(ISpaceReader r)
        {
            if (!FactionIdentity.Read(r, out uint faction, out ushort epoch) || !SpaceWire.ReadInt(r, out int seq) || !SpaceWire.ReadFloat(r, out float now) || !SpaceRules.MissionTime(now)) return false;
            Faction = faction; Epoch = epoch; Seq = seq; Now = now;
            return true;
        }

        public abstract T Clone();

        public abstract bool SameAs(T other);
    }

    internal abstract class FactionMirror<T> where T : FactionStateData<T>, new()
    {
        public T State { get; private set; } = new T();
        public bool Known { get; private set; }
        public int Seq { get; private set; }

        public int Floor { get; private set; }

        public ushort Epoch { get; private set; }

        public void Reset() { State = new T(); Known = false; Seq = 0; }

        public void ResetLink() { Reset(); Floor = 0; Epoch = 0; }

        protected abstract bool Bounds(T d);

        protected abstract T Shift(T d, float offset, float clientNow);

        public bool Apply(T d, byte protocol, float clientNow, uint faction)
        {
            if (d == null || d.Protocol != protocol || d.Seq <= 0 || !LinkIdentity.Admits(d.Faction, d.Epoch, faction, Epoch) || !SpaceRules.MissionTime(clientNow)) return false;
            if (d.Epoch == Epoch && d.Seq <= Floor) return false;
            if (!Bounds(d)) return false;
            State = Shift(d, clientNow - d.Now, clientNow); Known = true; Seq = d.Seq; Floor = d.Seq; Epoch = d.Epoch;
            return true;
        }
    }

    internal sealed class FactionSubscriptions<T> where T : FactionStateData<T>
    {
        public const int MaxSubscribers = SpaceContacts.MaxPlayers;
        public const float MinGapSeconds = 2f;

        private sealed class Sub { public int Faction; public ushort Epoch; public float NextAt; public T Last; public bool Force = true; }
        private readonly Dictionary<ulong, Sub> subs = new Dictionary<ulong, Sub>();
        private readonly List<ulong> removed = new List<ulong>();
        private int seq;

        public ushort Epoch { get; set; } = 1;

        public void Clear() { subs.Clear(); removed.Clear(); }

        public void Resync(ulong player) { if (subs.TryGetValue(player, out Sub s)) { s.Force = true; s.NextAt = 0f; } }

        public void Prune(HashSet<ulong> keep)
        {
            removed.Clear();
            foreach (var pair in subs) if (keep == null || !keep.Contains(pair.Key)) removed.Add(pair.Key);
            for (int i = 0; i < removed.Count; i++) subs.Remove(removed[i]);
            removed.Clear();
        }

        public T Next(ulong player, int faction, T current, float now, float wall)
        {
            if (player == 0 || faction == 0 || current == null || !SpaceRules.MissionTime(now) || !SpaceRules.MissionTime(wall) || seq == int.MaxValue) return null;
            if (!subs.TryGetValue(player, out Sub s))
            {
                if (subs.Count >= MaxSubscribers) return null;
                subs[player] = s = new Sub();
            }
            if (s.Faction != faction || s.Epoch != Epoch) { s.Faction = faction; s.Epoch = Epoch; s.Force = true; s.Last = null; }
            if (!s.Force && wall < s.NextAt) return null;
            if (!s.Force && s.Last != null && s.Last.SameAs(current)) return null;
            current.Faction = unchecked((uint)faction);
            current.Epoch = Epoch;
            current.Seq = ++seq;
            current.Now = now;
            s.Last = current.Clone();
            s.Force = false;
            s.NextAt = wall + MinGapSeconds;
            return current;
        }
    }

    internal abstract class NoticeTrackerBase
    {
        public const float GapSeconds = 3f;
        private float nextAt;

        protected void ResetGate() { nextAt = 0f; }

        protected bool Admit(bool found, float now, bool quiet)
        {
            if (quiet || !found || now < nextAt) return false;
            nextAt = now + GapSeconds;
            return true;
        }
    }
}
