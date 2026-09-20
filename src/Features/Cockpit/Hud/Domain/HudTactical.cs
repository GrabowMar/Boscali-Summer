using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal struct ThreatPicture
    {
        public int Missiles;
        public float SinceLock, SinceSpike;

        public bool HasBearing;
        public float BearingDeg, ElevationDeg;
        public bool BearingIsMissile;

        public static ThreatPicture Clear => new ThreatPicture
        {
            SinceLock = float.PositiveInfinity, SinceSpike = float.PositiveInfinity,
        };
    }

    internal static class HudThreats
    {
        public const int Count = 3;
        public const float LockHold = 2f, LockFlash = 1f, SpikeHold = 1.5f;

        public const float ContactHoldS = 6f;

        public static void Fill(in ThreatPicture t, Lamp[] lamps)
        {
            bool locked = t.SinceLock < LockHold;
            lamps[0] = new Lamp { Legend = "LOCK", Present = true, State = locked ? LampState.Warning : LampState.Dark, Flash = locked && t.SinceLock < LockFlash };
            lamps[1] = new Lamp { Legend = "SPK", Present = true, State = t.SinceSpike < SpikeHold ? LampState.Caution : LampState.Dark };
            lamps[2] = new Lamp
            {
                Legend = t.Missiles > 1 ? "MSL " + Math.Min(t.Missiles, 9) : "MSL", Present = true,
                State = t.Missiles > 0 ? LampState.Warning : LampState.Dark, Flash = t.Missiles > 0,
            };
        }

        public static bool Retained(float now, float lockAt, float spikeAt, float hold) => now - Math.Max(lockAt, spikeAt) < hold;

        public static void Clock(float x, float y, float z, out float bearingDeg, out float elevationDeg)
        {
            bearingDeg = (float)(Math.Atan2(x, z) * 180.0 / Math.PI);
            elevationDeg = (float)(Math.Atan2(y, Math.Sqrt(x * x + z * z)) * 180.0 / Math.PI);
        }
    }

    internal enum ShotState { Empty, InFlight, Hit, Miss, Defeated }

    internal static class ShotRules
    {
        public const float MinDeliveryBlast = 3f;

        public static bool IsDelivery(float blastDamage, bool jammer) => !jammer && blastDamage >= MinDeliveryBlast;

        public static bool Hit(bool hitArmor, bool useUnit) => hitArmor || useUnit;
    }

    internal sealed class ShotLedger
    {
        public const int Capacity = 8;
        public const float KeepSeconds = 60f, LostGrace = 3f;

        private readonly int[] ids = new int[Capacity];
        private readonly ShotState[] states = new ShotState[Capacity];
        private readonly bool[] bombs = new bool[Capacity], placed = new bool[Capacity], defeatedFlag = new bool[Capacity];
        private readonly string[] names = new string[Capacity];
        private readonly long[] order = new long[Capacity];
        private readonly float[] times = new float[Capacity], seen = new float[Capacity], x = new float[Capacity], y = new float[Capacity], z = new float[Capacity];
        private long next;
        public int Version { get; private set; }

        public ShotState State(int i) => states[i];
        public int Id(int i) => ids[i];
        public string Name(int i) => names[i];

        public float Time(int i) => times[i];

        public int IndexOf(int id)
        {
            for (int i = 0; i < Capacity; i++) if (states[i] != ShotState.Empty && ids[i] == id) return i;
            return -1;
        }

        public int InOrder(int[] into)
        {
            int n = 0;
            for (int i = 0; i < Capacity && n < into.Length; i++) if (states[i] != ShotState.Empty) into[n++] = i;
            for (int a = 1; a < n; a++)
                for (int b = a; b > 0 && order[into[b]] < order[into[b - 1]]; b--) { int t = into[b]; into[b] = into[b - 1]; into[b - 1] = t; }
            return n;
        }

        public bool TryPlace(int i, out float px, out float py, out float pz)
        {
            px = x[i]; py = y[i]; pz = z[i];
            return states[i] != ShotState.Empty && states[i] != ShotState.InFlight && placed[i];
        }

        public void Launch(int id, bool bomb, string name, float now)
        {
            int slot = Array.IndexOf(states, ShotState.Empty);
            if (slot < 0) slot = OldestResolved();
            if (slot < 0) return;
            ids[slot] = id; bombs[slot] = bomb; names[slot] = name; states[slot] = ShotState.InFlight; times[slot] = now; seen[slot] = now;
            order[slot] = ++next; placed[slot] = false; defeatedFlag[slot] = false;
            Version++;
        }

        public void MarkLost(int id, bool lost = true)
        {
            int i = IndexOf(id);
            if (i >= 0 && states[i] == ShotState.InFlight) defeatedFlag[i] = lost;
        }

        public void Detonate(int id, bool hit, float now, float px = float.NaN, float py = float.NaN, float pz = float.NaN)
        {
            int i = IndexOf(id);
            if (i < 0 || states[i] != ShotState.InFlight) return;
            Resolve(i, hit ? ShotState.Hit : defeatedFlag[i] ? ShotState.Defeated : ShotState.Miss, now, px, py, pz);
        }

        public void Expire(float now, Func<int, bool> flying)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (states[i] == ShotState.InFlight)
                {
                    if (flying != null && flying(ids[i])) seen[i] = now;
                    else if (now - seen[i] > LostGrace) Resolve(i, defeatedFlag[i] ? ShotState.Defeated : ShotState.Miss, now, float.NaN, float.NaN, float.NaN);
                }
                else if (states[i] != ShotState.Empty && now - times[i] > KeepSeconds) { states[i] = ShotState.Empty; Version++; }
            }
        }

        public void Clear()
        {
            Array.Clear(states, 0, Capacity);
            Version++;
        }

        private void Resolve(int i, ShotState state, float now, float px, float py, float pz)
        {
            states[i] = state;
            times[i] = now;
            placed[i] = !float.IsNaN(px);
            x[i] = px; y[i] = py; z[i] = pz;
            Version++;
        }

        private int OldestResolved()
        {
            int best = -1;
            for (int i = 0; i < Capacity; i++)
                if (states[i] != ShotState.Empty && states[i] != ShotState.InFlight && (best < 0 || times[i] < times[best])) best = i;
            return best;
        }
    }

    internal static class LampTest
    {
        public const float Step = 0.1f, Hold = 1.2f;

        public static bool Running(float t) => t >= 0f && t < Hold;

        public static bool Lit(int index, float t) => Running(t) && t > Step * index;
    }

    internal static class Attitude
    {
        public static float Bank(float rightY, float upY) => (float)(Math.Atan2(-rightY, upY) * 180.0 / Math.PI);

        public static float Slip(float vx, float vz) =>
            vx * vx + vz * vz < 400f ? 0f : (float)(Math.Atan2(vx, Math.Abs(vz)) * 180.0 / Math.PI);
    }
}
