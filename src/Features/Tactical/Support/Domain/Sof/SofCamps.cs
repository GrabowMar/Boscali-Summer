using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Domain.Sof
{
    internal readonly struct SofHostile
    {
        public readonly int Attacker, Slot;
        public readonly float X, Z, Since;
        public readonly bool Hunted;
        public SofHostile(int attacker, int slot, float x, float z, bool hunted, float since = 0f) { Attacker = attacker; Slot = slot; X = x; Z = z; Hunted = hunted; Since = since; }
    }

    internal static class CampRules
    {
        public const int MaxCamps = 2;
        public const float RebuildGoal = 120f, RaiseDamagedFactor = 1.5f;

        public static float RaiseFactor(AnchorHealth health) => health == AnchorHealth.Damaged ? RaiseDamagedFactor : 1f;

        public static void Homes(List<SofCampRow> camps, List<SofTeamRow> teams, int[] home)
        {
            var held = new int[camps.Count];
            for (int slot = 0; slot < home.Length; slot++) home[slot] = -1;
            for (int pass = 0; pass < 2; pass++)
                for (int slot = 0; slot < home.Length; slot++)
                    foreach (SofTeamRow t in teams)
                    {
                        if (t.Slot != slot || t.State == TeamState.Lost || (t.State == TeamState.Ready) != (pass == 0)) continue;
                        float bestD = float.MaxValue;
                        for (int c = 0; c < camps.Count; c++)
                        {
                            if (camps[c].Health == AnchorHealth.Down || held[c] >= Fronts.FrontRules.TeamsPerBase) continue;
                            float d = SofRules.Distance(t.X, t.Z, camps[c].X, camps[c].Z);
                            if (d < bestD) { bestD = d; home[slot] = c; }
                        }
                        if (home[slot] >= 0) held[home[slot]]++;
                    }
        }
    }

    internal static class SofAim
    {
        public const int Sites = 1, Buildings = 2, Network = 3, Ground = 4;

        public static int Filter(TargetKind kind, AnchorSub sub) =>
            kind == TargetKind.Ground ? Ground : kind == TargetKind.Building ? Buildings : kind == TargetKind.Relay || sub == AnchorSub.DataCenter ? Network : Sites;

        public static bool CanGo(in SofTeamRow t) =>
            t.State == TeamState.Ready && t.Ammo + 0.01f >= SofDesk.AmmoPerMission && (t.Mine || string.IsNullOrEmpty(t.Controller));

        public static int Nearest(List<SofTeamRow> teams, float x, float z)
        {
            int best = -1;
            float bestD = float.MaxValue;
            foreach (SofTeamRow t in teams)
            {
                if (!CanGo(t) || t.Carried || t.LiftWaiting) continue;
                float d = SofRules.Distance(t.X, t.Z, x, z);
                if (d < bestD || (d == bestD && t.Slot < best)) { bestD = d; best = t.Slot; }
            }
            return best;
        }
    }

    internal sealed class SofCampSet
    {
        private sealed class Slot
        {
            public AnchorHealth Health = AnchorHealth.Live;
            public float X, Z, DownSince = -1f;
            public bool HasPosition, Placed;
        }

        private readonly Slot[] slots;

        public SofCampSet(int capacity)
        {
            slots = new Slot[Math.Clamp(capacity, 0, CampRules.MaxCamps)];
            for (int i = 0; i < slots.Length; i++) slots[i] = new Slot();
        }

        public int Capacity => slots.Length;

        public int Count
        {
            get { int n = 0; for (int i = 0; i < slots.Length; i++) if (slots[i].Placed) n++; return n; }
        }

        public bool Placed(int i) => i >= 0 && i < slots.Length && slots[i].Placed;

        public void Place(int i, float x, float z)
        {
            if (i < 0 || i >= slots.Length) return;
            Slot s = slots[i];
            s.Health = AnchorHealth.Live; s.DownSince = -1f; s.X = x; s.Z = z; s.HasPosition = s.Placed = true;
        }

        public int FreeSlot()
        {
            for (int i = 0; i < slots.Length; i++) if (!slots[i].Placed || slots[i].Health == AnchorHealth.Down) return i;
            return -1;
        }

        public AnchorHealth Health(int index) => index >= 0 && index < slots.Length && slots[index].Placed ? slots[index].Health : AnchorHealth.Down;

        public int LiveCount()
        {
            int n = 0;
            for (int i = 0; i < slots.Length; i++) if (slots[i].Placed && slots[i].Health != AnchorHealth.Down) n++;
            return n;
        }

        public void Set(int index, float healthFraction, bool down, float now)
        {
            if (index < 0 || index >= slots.Length) return;
            Slot s = slots[index];
            AnchorHealth next = AnchorRules.Of(healthFraction, down);
            if (next == AnchorHealth.Down && s.Health != AnchorHealth.Down) s.DownSince = now;
            if (next != AnchorHealth.Down) s.DownSince = -1f;
            s.Health = next;
        }

        public void SetPosition(int index, float x, float z)
        {
            if (index < 0 || index >= slots.Length) return;
            slots[index].X = x; slots[index].Z = z; slots[index].HasPosition = slots[index].Placed = true;
        }

        public bool TryPosition(int index, out float x, out float z)
        {
            x = z = 0f;
            if (index < 0 || index >= slots.Length || !slots[index].HasPosition) return false;
            x = slots[index].X; z = slots[index].Z;
            return true;
        }

        public bool PastGrace(int index, float now) =>
            index >= 0 && index < slots.Length && slots[index].Health == AnchorHealth.Down && slots[index].DownSince >= 0f && now - slots[index].DownSince >= AnchorRules.GraceSeconds;

        public void Restore(int index, float x, float z)
        {
            if (index < 0 || index >= slots.Length) return;
            slots[index].Health = AnchorHealth.Live; slots[index].DownSince = -1f;
            SetPosition(index, x, z);
        }

        public bool TryBest(out int index, out float x, out float z, out AnchorHealth health)
        {
            index = -1; x = z = 0f; health = AnchorHealth.Down;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < slots.Length; i++)
                {
                    AnchorHealth want = pass == 0 ? AnchorHealth.Live : AnchorHealth.Damaged;
                    if (slots[i].Health != want || !slots[i].HasPosition) continue;
                    index = i; x = slots[i].X; z = slots[i].Z; health = want;
                    return true;
                }
            return false;
        }

        public float NearestStanding(float px, float pz, out float bx, out float bz)
        {
            float best = float.PositiveInfinity; bx = px; bz = pz;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Health == AnchorHealth.Down || !slots[i].HasPosition) continue;
                float d = SofRules.Distance(px, pz, slots[i].X, slots[i].Z);
                if (d < best) { best = d; bx = slots[i].X; bz = slots[i].Z; }
            }
            return best;
        }

        public void Clear()
        {
            for (int i = 0; i < slots.Length; i++) { slots[i].Health = AnchorHealth.Live; slots[i].DownSince = -1f; slots[i].HasPosition = slots[i].Placed = false; }
        }
    }

    internal sealed class SofTargetIds
    {
        public const int Capacity = 128;
        private readonly Dictionary<ulong, int> byKey = new Dictionary<ulong, int>();
        private readonly Dictionary<int, ulong> byId = new Dictionary<int, ulong>();
        private readonly Stack<int> free = new Stack<int>();
        private int next;

        private static ulong Pack(TargetKind kind, AnchorSub sub, uint key) => ((ulong)(byte)kind << 40) | ((ulong)(byte)sub << 32) | key;

        public int Find(TargetKind kind, AnchorSub sub, uint key) => byKey.TryGetValue(Pack(kind, sub, key), out int id) ? id : 0;

        public int GetOrAdd(TargetKind kind, AnchorSub sub, uint key)
        {
            ulong k = Pack(kind, sub, key);
            if (byKey.TryGetValue(k, out int id)) return id;
            if (byId.Count >= Capacity) return 0;
            id = free.Count > 0 ? free.Pop() : ++next;
            byId[id] = k;
            byKey[k] = id;
            return id;
        }

        public bool Release(int id)
        {
            if (!byId.TryGetValue(id, out ulong k)) return false;
            byId.Remove(id); byKey.Remove(k); free.Push(id);
            return true;
        }

        public void CopyIds(List<int> into) { into.Clear(); foreach (int id in byId.Keys) into.Add(id); }

        public void Clear() { byKey.Clear(); byId.Clear(); free.Clear(); next = 0; }
    }

    internal readonly struct SofSeed
    {
        public readonly TargetKind Kind;
        public readonly AnchorSub Sub;
        public readonly uint Key;
        public readonly float X, Z, Front;
        public readonly bool Sighted, Gone;

        public SofSeed(TargetKind kind, AnchorSub sub, uint key, float x, float z, float front, bool sighted, bool gone)
        { Kind = kind; Sub = sub; Key = key; X = x; Z = z; Front = front; Sighted = sighted; Gone = gone; }
    }

    internal readonly struct SofTarget
    {
        public readonly int Id;
        public readonly TargetKind Kind;
        public readonly AnchorSub Sub;
        public readonly uint Key;
        public readonly float X, Z, Front;

        public SofTarget(int id, TargetKind kind, AnchorSub sub, uint key, float x, float z, float front)
        { Id = id; Kind = kind; Sub = sub; Key = key; X = x; Z = z; Front = front; }
    }
}
