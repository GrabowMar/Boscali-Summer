using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal readonly struct SpaceTaskReservation
    {
        public readonly BirdTask Task;
        public readonly int Token, Generation, Slot;
        internal readonly SpaceState Owner;

        internal SpaceTaskReservation(SpaceState owner, BirdTask task, int token, int generation, int slot)
        {
            Owner = owner;
            Task = task;
            Token = token;
            Generation = generation;
            Slot = slot;
        }
    }

    /// <summary>
    /// Slot facade over the faction's <see cref="SpaceFleet"/> (the only source of truth for pads and satellites).
    /// The BirdKind adapters mean "the best linked slot of that kind" so legacy callers keep compiling.
    /// </summary>
    internal sealed class SpaceState
    {
        private struct Hold
        {
            public int Token, Instance;
            public BirdTask Task;
            public float ReservedAt, BusyUntil;
        }

        private const int Slots = SpaceProgression.SlotCount;
        private readonly int padSlots;
        private readonly Hold[] reserved = new Hold[Slots];
        private readonly float[] homeU = { 0.40f, 0.50f, 0.60f }, homeV = { 0.50f, 0.50f, 0.50f };
        private byte launched;
        private int nextToken, nextInstance;
        private bool retired;

        public SpaceState(int padSlots = SpaceProgression.MaxPads)
        {
            if (padSlots < 0 || padSlots > SpaceProgression.MaxPads) throw new ArgumentOutOfRangeException(nameof(padSlots));
            this.padSlots = padSlots;
        }

        public SpaceFleet Fleet { get; } = new SpaceFleet();
        public int Generation { get; private set; } = 1;
        public float JamFactor { get; set; } = 1f;

        // ---- pads (legacy names) ----

        public int UplinkCount { get { int n = 0; for (int p = 0; p < padSlots; p++) if (Fleet.Pad(p).Placed) n++; return n; } }
        public int LiveUplinkCount { get { int n = 0; for (int p = 0; p < padSlots; p++) if (Fleet.Live(p)) n++; return n; } }
        public bool PadPresent(int pad) => pad >= 0 && pad < padSlots && Fleet.Pad(pad).Placed;
        public bool UplinkDown(int pad) => pad < 0 || pad >= padSlots || !Fleet.Live(pad);

        public float CooldownFactor
        {
            get
            {
                float jam = Jam;
                for (int p = 0; p < padSlots; p++) if (Fleet.State(p) == PadState.Damaged) return SpaceRules.DamagedCooldownFactor * jam;
                return jam;
            }
        }

        public SpaceFamilyState Family(float now)
        {
            if (!SpaceRules.MissionTime(now)) return SpaceFamilyState.Dark;
            int placed = UplinkCount, live = LiveUplinkCount;
            if (live == placed) return SpaceFamilyState.Normal;
            if (live > 0 || Fleet.GraceSlot(now) >= 0) return SpaceFamilyState.Degraded;
            return SpaceFamilyState.Dark;
        }

        // ---- slots ----

        /// <summary>In orbit, not dark and not in handover; a satellite in grace still counts.</summary>
        public bool Linked(int slot, float now) =>
            InRange(slot) && Fleet.Sat(slot).Phase == SatPhase.Orbit && !Fleet.Dark(slot, now) && !Fleet.InHandover(slot, now);

        public int PrimarySlot(BirdKind kind, float now)
        {
            int orbit = -1;
            for (int i = 0; i < Slots; i++)
            {
                FleetSat s = Fleet.Sat(i);
                if (s.Phase != SatPhase.Orbit || s.Kind != kind) continue;
                if (Linked(i, now)) return i;
                if (orbit < 0) orbit = i;
            }
            return orbit;
        }

        public int CoveringSlot(BirdKind kind, float now, float u, float v)
        {
            for (int i = 0; i < Slots; i++)
                if (Fleet.Sat(i).Kind == kind && Linked(i, now) && SlotCovers(i, now, u, v)) return i;
            return -1;
        }

        public GeoBird SlotGeo(int slot) => InRange(slot) ? Fleet.Sat(slot).Geo : default;
        public int SlotInstance(int slot) => InRange(slot) && Fleet.Sat(slot).Phase == SatPhase.Orbit ? Fleet.Sat(slot).Instance : 0;

        public int SlotOfInstance(int instance)
        {
            if (instance <= 0) return -1;
            for (int i = 0; i < Slots; i++) if (Fleet.Sat(i).Phase == SatPhase.Orbit && Fleet.Sat(i).Instance == instance) return i;
            return -1;
        }

        public ushort AliveMask { get { int m = 0; for (int i = 0; i < Slots; i++) if (Fleet.Sat(i).Phase == SatPhase.Orbit) m |= 1 << i; return (ushort)m; } }

        public ushort DarkMask(float now) { int m = 0; for (int i = 0; i < Slots; i++) if (Fleet.Sat(i).Phase == SatPhase.Orbit && Fleet.Dark(i, now)) m |= 1 << i; return (ushort)m; }

        public ushort LaunchingMask
        {
            get { int m = 0; for (int i = 0; i < Slots; i++) { SatPhase p = Fleet.Sat(i).Phase; if (p == SatPhase.Queued || p == SatPhase.Launching) m |= 1 << i; } return (ushort)m; }
        }

        /// <summary>Satellite reached orbit: track from the station (or the payload's home), a fresh instance id, LaunchedMask.</summary>
        public int Arrive(int slot, bool hasStation, float u, float v, float now)
        {
            if (!InRange(slot) || Fleet.Sat(slot).Phase != SatPhase.Orbit || nextInstance == int.MaxValue) return 0;
            FleetSat s = Fleet.Sat(slot);
            int k = (int)s.Kind;
            bool station = hasStation && float.IsFinite(u) && float.IsFinite(v);
            Fleet.SetGeo(slot, GeoOrbit.Launch(s.Kind, s.Bus, station ? GeoBird.ClampStation(u) : homeU[k], station ? GeoBird.ClampStation(v) : homeV[k], now));
            Fleet.SetInstance(slot, ++nextInstance);
            launched |= (byte)(1 << k);
            reserved[slot] = default;
            return nextInstance;
        }

        public GeoSpace.Refusal RelocateSlot(int slot, float now, float u, float v)
        {
            GeoSpace.Refusal why = Movable(slot, now, handoverMayMove: false);
            if (why != GeoSpace.Refusal.None) return why;
            why = GeoSpace.PlanBurn(Fleet.Sat(slot).Geo, now, u, v, out GeoBird after);
            if (why == GeoSpace.Refusal.None) Fleet.SetGeo(slot, after);
            return why;
        }

        public GeoSpace.Refusal RephaseSlot(int slot, float now, float shift)
        {
            GeoSpace.Refusal why = Movable(slot, now, handoverMayMove: true);
            if (why != GeoSpace.Refusal.None) return why;
            why = GeoSpace.PlanRephase(Fleet.Sat(slot).Geo, now, shift, out GeoBird after);
            if (why == GeoSpace.Refusal.None) Fleet.SetGeo(slot, after);
            return why;
        }

        /// <summary>Killed by the enemy: frees the place, passes no ARMING on.</summary>
        public bool KillSlot(int slot, float now)
        {
            if (!InRange(slot) || Fleet.Sat(slot).Phase != SatPhase.Orbit || !SpaceRules.MissionTime(now)) return false;
            Fleet.Remove(slot);
            reserved[slot] = default;
            return true;
        }

        // ---- legacy kind adapters ----

        public bool HasBird(BirdKind kind) => (byte)kind < SpaceRules.BirdCount && AnyLinked(kind, Clock);
        public int BirdInstance(BirdKind kind) => (byte)kind < SpaceRules.BirdCount ? SlotInstance(PrimarySlot(kind, Clock)) : 0;

        public GeoBird Geo(BirdKind kind)
        {
            int k = (byte)kind < SpaceRules.BirdCount ? (int)kind : 0;
            int slot = PrimarySlot((BirdKind)k, Clock);
            return slot >= 0 ? Fleet.Sat(slot).Geo : new GeoBird(homeU[k], homeV[k], 100f);
        }

        public bool Covers(BirdKind kind, float now, float u, float v) => (byte)kind < SpaceRules.BirdCount && CoveringSlot(kind, now, u, v) >= 0;

        public byte DownMask { get { byte m = 0; for (int k = 0; k < SpaceRules.BirdCount; k++) if (!AnyLinked((BirdKind)k, Clock)) m |= (byte)(1 << k); return m; } }
        public byte LaunchedMask => launched;

        public void SetHomes(float[] u, float[] v)
        {
            for (int i = 0; i < SpaceRules.BirdCount && i < u.Length && i < v.Length; i++) { homeU[i] = u[i]; homeV[i] = v[i]; }
        }

        public bool CanStart(BirdTask task, float now) => FreeSlot(task, now, false, 0f, 0f) >= 0;

        public float ReadyIn(BirdTask task, float now)
        {
            if (retired || !SpaceRules.MissionTime(now) || !SpaceRules.TryBird(task, out BirdKind kind)) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            for (int i = 0; i < Slots; i++)
            {
                FleetSat s = Fleet.Sat(i);
                if (s.Kind != kind || !Linked(i, now) || (!SpaceProgression.Payload(kind).Unlimited && s.Rounds <= 0)) continue;
                float wait = Math.Max(Math.Max(s.RechargeEnd, s.BusyUntil), reserved[i].BusyUntil) - now;
                if (reserved[i].Token != 0 && Owned(i)) wait = Math.Max(wait, 1f);
                best = Math.Min(best, Math.Max(0f, wait));
            }
            return best;
        }

        public bool TryReserve(BirdTask task, float now, out SpaceTaskReservation reservation) =>
            Reserve(task, now, FreeSlot(task, now, false, 0f, 0f), out reservation);

        /// <summary>A ready slot whose footprint covers (u, v).</summary>
        public bool TryReserve(BirdTask task, float now, float u, float v, out SpaceTaskReservation reservation) =>
            Reserve(task, now, FreeSlot(task, now, true, u, v), out reservation);

        public bool CanCommit(in SpaceTaskReservation reservation, float now, float taskSeconds) =>
            Owns(reservation) && SpaceRules.MissionTime(now) && SpaceRules.MissionTime(taskSeconds) &&
            now >= reserved[reservation.Slot].ReservedAt && Fleet.Ready(reservation.Slot, now) && float.IsFinite(now + taskSeconds);

        /// <summary>Fires the reserved satellite: busy for the task, then its own recharge (× damaged pad × jam).</summary>
        public bool Commit(in SpaceTaskReservation reservation, float now, float taskSeconds)
        {
            if (!CanCommit(reservation, now, taskSeconds) || Fleet.Fire(reservation.Slot, now, Jam) != FrontOutcome.Ok) return false;
            reserved[reservation.Slot] = new Hold { BusyUntil = now + taskSeconds, Instance = Fleet.Sat(reservation.Slot).Instance };
            return true;
        }

        public bool Cancel(in SpaceTaskReservation reservation)
        {
            if (!Owns(reservation)) return false;
            reserved[reservation.Slot] = default;
            return true;
        }

        public void Clear()
        {
            Array.Clear(reserved, 0, reserved.Length);
            if (Generation == int.MaxValue) retired = true;
            else Generation++;
        }

        // ---- internals ----

        private static bool InRange(int slot) => slot >= 0 && slot < Slots;
        private float Clock => Fleet.LastTick;
        private float Jam => float.IsFinite(JamFactor) && JamFactor >= 1f && JamFactor <= 4f ? JamFactor : 1f;

        private bool SlotCovers(int slot, float now, float u, float v)
        {
            GeoBird g = Fleet.Sat(slot).Geo;
            return g.Covers(now, u, v, GeoSpace.Footprint(Fleet.Sat(slot).Kind, g.Bus));
        }

        private bool AnyLinked(BirdKind kind, float now)
        {
            for (int i = 0; i < Slots; i++) if (Fleet.Sat(i).Kind == kind && Linked(i, now)) return true;
            return false;
        }

        // A token is live only while the satellite it was taken on is still in that slot.
        private bool Owned(int slot) => reserved[slot].Instance == Fleet.Sat(slot).Instance;

        private int FreeSlot(BirdTask task, float now, bool covering, float u, float v)
        {
            if (retired || !SpaceRules.MissionTime(now) || !SpaceRules.TryBird(task, out BirdKind kind)) return -1;
            for (int i = 0; i < Slots; i++)
            {
                if (Fleet.Sat(i).Kind != kind || !Linked(i, now) || !Fleet.Ready(i, now)) continue;
                if ((reserved[i].Token != 0 && Owned(i)) || (now < reserved[i].BusyUntil && Owned(i))) continue;
                if (!covering || SlotCovers(i, now, u, v)) return i;
            }
            return -1;
        }

        private bool Reserve(BirdTask task, float now, int slot, out SpaceTaskReservation reservation)
        {
            reservation = default;
            if (slot < 0 || nextToken == int.MaxValue) return false;
            int token = ++nextToken;
            reserved[slot] = new Hold { Token = token, Task = task, ReservedAt = now, Instance = Fleet.Sat(slot).Instance };
            reservation = new SpaceTaskReservation(this, task, token, Generation, slot);
            return true;
        }

        private bool Owns(in SpaceTaskReservation r)
        {
            if (retired || !ReferenceEquals(r.Owner, this) || r.Generation != Generation || r.Token <= 0 || !InRange(r.Slot)) return false;
            Hold held = reserved[r.Slot];
            return held.Token == r.Token && held.Task == r.Task && Owned(r.Slot) && Fleet.Sat(r.Slot).Phase == SatPhase.Orbit;
        }

        private GeoSpace.Refusal Movable(int slot, float now, bool handoverMayMove)
        {
            if (!InRange(slot) || Fleet.Sat(slot).Phase != SatPhase.Orbit || !SpaceRules.MissionTime(now)) return GeoSpace.Refusal.Dead;
            if (Fleet.Dark(slot, now)) return GeoSpace.Refusal.Dark;
            if (!handoverMayMove && Fleet.InHandover(slot, now)) return GeoSpace.Refusal.Handover;
            return GeoSpace.Refusal.None;
        }
    }
}
