using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal readonly struct SpaceTaskReservation
    {
        public readonly BirdTask Task;
        public readonly int Token, Generation;
        internal readonly SpaceState Owner;

        internal SpaceTaskReservation(SpaceState owner, BirdTask task, int token, int generation)
        {
            Owner = owner;
            Task = task;
            Token = token;
            Generation = generation;
        }
    }

    internal sealed class SpaceState
    {
        private struct BirdSlot
        {
            public int Token;
            public BirdTask Task;
            public float ReservedAt, BusyUntil;
        }

        private readonly float[] health;
        private readonly bool[] down, present;
        private readonly bool[] launched = new bool[SpaceRules.BirdCount];
        private readonly BirdSlot[] birds = new BirdSlot[SpaceRules.BirdCount];
        private readonly float[] cooldownUntil = new float[SpaceRules.TaskCount];
        private readonly bool[] dead = { true, true, true };
        private readonly int[] instances = new int[SpaceRules.BirdCount];
        private readonly GeoBird[] geo = { new GeoBird(0.40f, 0.50f, 100f), new GeoBird(0.50f, 0.50f, 100f), new GeoBird(0.60f, 0.50f, 100f) };
        private readonly float[] homeU = { 0.40f, 0.50f, 0.60f }, homeV = { 0.50f, 0.50f, 0.50f };
        private float allDownAt = float.PositiveInfinity;
        private int nextToken, nextInstance;
        private bool retired;

        public SpaceState(int padSlots = 2)
        {
            if (padSlots < 0 || padSlots > 2) throw new ArgumentOutOfRangeException(nameof(padSlots));
            health = new float[padSlots];
            down = new bool[padSlots];
            present = new bool[padSlots];
        }

        public int UplinkCount
        {
            get { int n = 0; for (int i = 0; i < present.Length; i++) if (present[i]) n++; return n; }
        }
        public bool PadPresent(int i) => i >= 0 && i < present.Length && present[i];

        public void PlacePad(int i)
        {
            if (i < 0 || i >= present.Length) return;
            present[i] = true; health[i] = 1f; down[i] = false; allDownAt = float.PositiveInfinity;
        }

        public bool UplinkDown(int index) => index < 0 || index >= down.Length || !present[index] || down[index];
        public int Generation { get; private set; } = 1;
        public int LiveUplinkCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < down.Length; i++) if (present[i] && !down[i]) count++;
                return count;
            }
        }

        public float JamFactor { get; set; } = 1f;

        public float CooldownFactor
        {
            get
            {
                float jam = float.IsFinite(JamFactor) && JamFactor >= 1f && JamFactor <= 4f ? JamFactor : 1f;
                for (int i = 0; i < health.Length; i++)
                    if (present[i] && health[i] <= SpaceRules.DamagedHealth) return SpaceRules.DamagedCooldownFactor * jam;
                return jam;
            }
        }

        public bool HasBird(BirdKind bird) => (byte)bird < SpaceRules.BirdCount && !dead[(byte)bird];

        public int BirdInstance(BirdKind bird) => HasBird(bird) ? instances[(int)bird] : 0;

        public bool BirdDown(BirdKind bird) => (byte)bird < SpaceRules.BirdCount && dead[(byte)bird];

        public byte LaunchedMask
        {
            get { byte m = 0; for (int i = 0; i < launched.Length; i++) if (launched[i]) m |= (byte)(1 << i); return m; }
        }

        public bool Launch(BirdKind bird, SatelliteBus bus = SatelliteBus.Balanced, bool hasStation = false, float u = 0f, float v = 0f, float now = 0f)
        {
            if ((byte)bird >= SpaceRules.BirdCount || !dead[(byte)bird] || bus > SatelliteBus.Wideband || nextInstance == int.MaxValue ||
                !SpaceRules.MissionTime(now) || (hasStation && (!float.IsFinite(u) || !float.IsFinite(v)))) return false;
            int i = (byte)bird;
            dead[i] = false; launched[i] = true; birds[i] = default;
            instances[i] = ++nextInstance;
            geo[i] = GeoOrbit.Launch(bird, bus, hasStation ? GeoBird.ClampStation(u) : homeU[i], hasStation ? GeoBird.ClampStation(v) : homeV[i], now);
            return true;
        }

        public GeoBird Geo(BirdKind bird) => geo[(byte)bird < SpaceRules.BirdCount ? (byte)bird : 0];

        public void SetHomes(float[] u, float[] v)
        {
            for (int i = 0; i < SpaceRules.BirdCount && i < u.Length && i < v.Length; i++)
            {
                homeU[i] = u[i]; homeV[i] = v[i];
                if (!launched[i]) geo[i] = new GeoBird(u[i], v[i], 100f);
            }
        }

        public GeoSpace.Refusal Relocate(BirdKind bird, float now, float u, float v)
        {
            if (!HasBird(bird)) return GeoSpace.Refusal.Dead;
            int i = (int)bird;
            GeoSpace.Refusal why = GeoSpace.PlanBurn(geo[i], now, u, v, out GeoBird after);
            if (why == GeoSpace.Refusal.None) geo[i] = after;
            return why;
        }

        public GeoSpace.Refusal Rephase(BirdKind bird, float now, float shiftSeconds)
        {
            if (!HasBird(bird)) return GeoSpace.Refusal.Dead;
            int i = (int)bird;
            GeoSpace.Refusal why = GeoSpace.PlanRephase(geo[i], now, shiftSeconds, out GeoBird after);
            if (why == GeoSpace.Refusal.None) geo[i] = after;
            return why;
        }

        public bool Covers(BirdKind bird, float now, float u, float v) => HasBird(bird) && geo[(int)bird].Covers(now, u, v, GeoSpace.Footprint(bird, geo[(int)bird].Bus));

        public byte DownMask
        {
            get { byte m = 0; for (int i = 0; i < dead.Length; i++) if (dead[i]) m |= (byte)(1 << i); return m; }
        }

        public bool KillBird(BirdKind bird, float now)
        {
            if ((byte)bird >= SpaceRules.BirdCount || dead[(byte)bird] || !SpaceRules.MissionTime(now)) return false;
            int i = (byte)bird;
            dead[i] = true;
            birds[i] = default;
            return true;
        }

        public void SetUplink(int index, float nativeHealthFraction, bool isDown, float now)
        {
            if (index < 0 || index >= health.Length || !present[index] || !SpaceRules.MissionTime(now) ||
                !float.IsFinite(nativeHealthFraction) || nativeHealthFraction < 0f || nativeHealthFraction > 1f) return;
            bool wasAllDown = LiveUplinkCount == 0;
            health[index] = isDown ? 0f : nativeHealthFraction;
            down[index] = isDown;
            bool isAllDown = LiveUplinkCount == 0;
            if (!wasAllDown && isAllDown) allDownAt = now;
            else if (!isAllDown) allDownAt = float.PositiveInfinity;
        }

        public SpaceFamilyState Family(float now)
        {
            if (!SpaceRules.MissionTime(now)) return SpaceFamilyState.Dark;
            int live = LiveUplinkCount;
            if (live == UplinkCount) return SpaceFamilyState.Normal;
            if (live > 0 || now - allDownAt < SpaceRules.DarkGraceSeconds) return SpaceFamilyState.Degraded;
            return SpaceFamilyState.Dark;
        }

        public bool CanStart(BirdTask task, float now)
        {
            if (retired || !SpaceRules.MissionTime(now) || LiveUplinkCount == 0 ||
                !SpaceRules.TryBird(task, out BirdKind bird) || dead[(int)bird]) return false;
            BirdSlot slot = birds[(int)bird];
            return slot.Token == 0 && now >= slot.BusyUntil && now >= cooldownUntil[(int)task];
        }

        public float ReadyIn(BirdTask task, float now)
        {
            if (retired || !SpaceRules.MissionTime(now) || LiveUplinkCount == 0 || !SpaceRules.TryBird(task, out BirdKind bird) || dead[(int)bird])
                return float.PositiveInfinity;
            BirdSlot slot = birds[(int)bird];
            float wait = Math.Max(cooldownUntil[(int)task] - now, slot.BusyUntil - now);
            if (slot.Token != 0) wait = Math.Max(wait, 1f);
            return Math.Max(0f, wait);
        }

        public bool TryReserve(BirdTask task, float now, out SpaceTaskReservation reservation)
        {
            reservation = default;
            if (!CanStart(task, now) || nextToken == int.MaxValue) return false;
            SpaceRules.TryBird(task, out BirdKind bird);
            int token = ++nextToken;
            birds[(int)bird] = new BirdSlot { Token = token, Task = task, ReservedAt = now };
            reservation = new SpaceTaskReservation(this, task, token, Generation);
            return true;
        }

        public bool CanCommit(in SpaceTaskReservation reservation, float now, float taskSeconds)
        {
            if (!Owns(reservation, out int bird) || !SpaceRules.MissionTime(now) || Family(now) == SpaceFamilyState.Dark ||
                now < birds[bird].ReservedAt || !SpaceRules.MissionTime(taskSeconds)) return false;
            float busyUntil = now + taskSeconds;
            float coolingUntil = now + SpaceRules.Cooldown(reservation.Task) * CooldownFactor;
            return float.IsFinite(busyUntil) && float.IsFinite(coolingUntil);
        }

        public bool Commit(in SpaceTaskReservation reservation, float now, float taskSeconds)
        {
            if (!CanCommit(reservation, now, taskSeconds)) return false;
            SpaceRules.TryBird(reservation.Task, out BirdKind bird);
            birds[(int)bird] = new BirdSlot { BusyUntil = now + taskSeconds };
            cooldownUntil[(int)reservation.Task] = now + SpaceRules.Cooldown(reservation.Task) * CooldownFactor;
            return true;
        }

        public bool Cancel(in SpaceTaskReservation reservation)
        {
            if (!Owns(reservation, out int bird)) return false;
            birds[bird] = default;
            return true;
        }

        public void Clear()
        {
            Array.Clear(birds, 0, birds.Length);
            Array.Clear(cooldownUntil, 0, cooldownUntil.Length);
            if (Generation == int.MaxValue) retired = true;
            else Generation++;
        }

        private bool Owns(in SpaceTaskReservation reservation, out int bird)
        {
            bird = -1;
            if (retired || !ReferenceEquals(reservation.Owner, this) || reservation.Generation != Generation ||
                reservation.Token <= 0 || !SpaceRules.TryBird(reservation.Task, out BirdKind kind)) return false;
            bird = (int)kind;
            return birds[bird].Token == reservation.Token && birds[bird].Task == reservation.Task;
        }
    }
}
