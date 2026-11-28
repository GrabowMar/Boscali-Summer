using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Tasks;
namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal enum BehaviourId : byte { Rejoin, StationKeep, HoldOverhead, Trail, Defend,

        React }

    internal enum WingEventKind : byte
    {
        BehaviourChanged, FallingBehind, FallingBehindCleared, GcasActivated, CollisionEmergency, AnchorLost, Converted,

        GroundSpawned, Taxiing, HoldingShort, LiningUp, Rolling, Airborne, Rerouted, Relocated, DepartureAborted, Parked, PulledAside,
        Landed, LandingFailed, Serviced, Reserved, Bingo,

        TaskStarted, TaskCompleted, TaskCancelled, TaskFailed, WaypointReached,

        Engaged, Disengaged, Joker,

        MemberLost, Damaged, TargetDestroyed, Winchester,
    }

    internal enum TransitionReason : byte { None, Captured, LostSlot, LeaderSlow, LeaderNotFlying, LeaderLost, LeaderRecovered, Commanded, LeaderFast, FollowOn, NoWing, NoTarget, Fuel, Leash, Winchester, Outnumbered, MissileInbound, MissileClear,

        Plan, Rule, Killed, Ejected, Released, Gone,

        ManeuverDone }

    internal struct WingEvent
    {
        public float Time;
        public int Member;
        public WingEventKind Kind;
        public BehaviourId From, To;
        public TransitionReason Reason;

        public TaskKind Task;

        public byte Element;

        public uint Id;
    }

    internal sealed class WingEventRing
    {
        public const int Capacity = 256;
        private readonly WingEvent[] items = new WingEvent[Capacity];
        private int next;

        public int Count { get; private set; }
        public long Total { get; private set; }

        public WingEvent this[int index] => items[(next - Count + index + Capacity) % Capacity];

        public const int MaxSeats = 32;
        private readonly uint[] seats = new uint[MaxSeats];

        public void Seat(int seat, uint id)
        {
            if (seat >= 0 && seat < MaxSeats) seats[seat] = id;
        }

        public void Push(in WingEvent e)
        {
            items[next] = e;
            if (e.Id == 0u && e.Member >= 0 && e.Member < MaxSeats) items[next].Id = seats[e.Member];
            next = (next + 1) % Capacity;
            if (Count < Capacity) Count++;
            Total++;
        }

        public int CountOf(WingEventKind kind, int member = -1)
        {
            int n = 0;
            for (int i = 0; i < Count; i++)
            {
                WingEvent e = this[i];
                if (e.Kind == kind && (member < 0 || e.Member == member)) n++;
            }
            return n;
        }
    }
}
