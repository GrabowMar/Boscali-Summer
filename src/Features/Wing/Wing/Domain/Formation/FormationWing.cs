using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal struct WingMemberInput
    {
        public AircraftState State;
        public MemberCapability Capability;
        public float Radius;

        public float NearFloorY;
        public bool HasNearFloor;

        public float OwnFloorY;
        public bool HasOwnFloor;

        public Role Role;

        public int Id;
        public bool MissingSample;

        public int Rank;

        public bool Grounded;

        public bool Away;
    }

    internal sealed class WingFrame
    {
        public int Revision;
        public LeaderEstimate Leader;
        public bool LeaderLost;
        public FormationDefinition Definition;
        public float Spacing, FloorY = float.NaN, Clearance;

        public float Stack;
        public int Count;
        public readonly SlotTarget[] Slots = new SlotTarget[FormationCatalog.MaxSlots];
        public readonly Vec3[] Bias = new Vec3[FormationCatalog.MaxSlots];
        public readonly bool[] Emergency = new bool[FormationCatalog.MaxSlots];
        public readonly bool[] Established = new bool[FormationCatalog.MaxSlots];
        public readonly bool[] StaggerClear = new bool[FormationCatalog.MaxSlots];
        public readonly float[] NearFloorY = new float[FormationCatalog.MaxSlots];
        public readonly bool[] HasNearFloor = new bool[FormationCatalog.MaxSlots];
        public readonly float[] OwnFloorY = new float[FormationCatalog.MaxSlots];
        public readonly bool[] HasOwnFloor = new bool[FormationCatalog.MaxSlots];

        public readonly RefState[] TrailRef = new RefState[FormationCatalog.MaxSlots];
        public readonly bool[] TrailValid = new bool[FormationCatalog.MaxSlots];
    }

    internal sealed class FormationWing
    {
        public static float OwnFloorMetres = 3000f;

        public static float FloorFor(WingFrame frame, int slot, float slotDistance) =>
            frame.HasOwnFloor[slot] && slotDistance > OwnFloorMetres ? frame.OwnFloorY[slot] : frame.FloorY;

        public static float EstablishedFraction = 0.3f, EstablishedSeconds = 2f;
        public static float TrailBelow = 150f, TrailStagger = 0.5f, TrailGapSpacings = 2f;
        private const int N = FormationCatalog.MaxSlots;

        public readonly LeaderEstimator Estimator = new LeaderEstimator();
        public readonly SlotSolver Solver = new SlotSolver();
        public readonly LeaderHistory History = new LeaderHistory();
        public readonly AnchorTrail Route = new AnchorTrail();
        public readonly CollisionBias Collision = new CollisionBias(1 + 2 * N);
        public readonly WingFrame Frame = new WingFrame();

        private struct Station
        {
            public int MemberId;
            public Persistence Established;
            public bool FollowingTrail;
            public float DistanceAlongTrail;
        }

        private readonly Station[] stations = new Station[N];
        private readonly MemberCapability[] caps = new MemberCapability[N];
        private readonly CollisionBody[] bodies = new CollisionBody[1 + 2 * N];

        public FormationWing(FormationDefinition definition, float spacing)
        {
            Frame.LeaderLost = true;
            SetFormation(definition, spacing);
        }

        public void ResetLeader()
        {
            Frame.LeaderLost = true;
            Estimator.Reset();
            Frame.Leader = Estimator.Estimate;
            ClearPath();
        }

        private void ClearPath()
        {
            Frame.Revision++;
            History.Clear();
            Route.Clear();
            Solver.ResetShape();
            for (int i = 0; i < Frame.Count; i++) ResetStation(i);
        }

        public void SetFormation(FormationDefinition definition, float spacing)
        {
            float clamped = definition.ClampSpacing(spacing);
            bool newShape = !ReferenceEquals(Frame.Definition, definition);
            if (!newShape && Frame.Spacing == clamped) return;
            if (newShape) Solver.ResetShape();
            Frame.Revision++;
            Frame.Definition = definition;
            Frame.Spacing = clamped;
            for (int i = 0; i < Frame.Count; i++) ResetStation(i);
        }

        private void ResetStation(int slot)
        {
            stations[slot].Established = default;
            stations[slot].FollowingTrail = false;
            Solver.ResetSlot(slot);
            Collision.ResetBody(slot + 1);
            Frame.Established[slot] = false;
            Frame.TrailValid[slot] = false;
            Frame.StaggerClear[slot] = false;
            Frame.Emergency[slot] = false;
            Frame.Bias[slot] = Vec3.Zero;
        }

        public WingFrame Update(in AnchorSample leader, bool separateBody, in AnchorSample body, WingMemberInput[] members,
            int count, CollisionBody[] others, int otherCount, float floorY, float clearance, float leaderRadius, float dt)
        {
            dt = Math.Max(0f, dt);
            count = Math.Clamp(count, 0, Math.Min(N, members?.Length ?? 0));
            Frame.FloorY = floorY;
            Frame.Clearance = clearance;
            bool hadLeader = !Frame.LeaderLost;
            if (leader.Present != hadLeader)
            {
                ClearPath();
                if (leader.Present) Estimator.Reset();
            }
            Frame.Leader = Estimator.Update(leader, dt);
            Frame.LeaderLost = !leader.Present;
            if (leader.Present)
            {
                History.Push(Frame.Leader, dt);
                Route.Push(leader.Pos);
            }

            var physicalLeader = separateBody ? body : leader;
            bodies[0] = new CollisionBody
            {
                Pos = physicalLeader.Pos, Vel = physicalLeader.Vel, Radius = leaderRadius, Ignored = !physicalLeader.Present,
            };
            for (int i = count; i < Frame.Count; i++) ResetStation(i);
            for (int i = 0; i < count; i++)
            {
                ref readonly WingMemberInput member = ref members[i];
                if (i >= Frame.Count || stations[i].MemberId != member.Id)
                {
                    ResetStation(i);
                    stations[i].MemberId = member.Id;
                }
                caps[i] = member.Capability;
                Frame.NearFloorY[i] = member.NearFloorY;
                Frame.HasNearFloor[i] = member.HasNearFloor;
                Frame.OwnFloorY[i] = member.OwnFloorY;
                Frame.HasOwnFloor[i] = member.HasOwnFloor;
                bodies[i + 1] = new CollisionBody
                {
                    Pos = member.State.Pos, Vel = member.State.Vel, Radius = member.Radius,
                    Rank = member.Rank == 0 ? i + 1 : member.Rank, Ignored = member.Grounded || member.MissingSample,
                };
            }
            Frame.Count = count;
            if (count == 0) return Frame;

            Solver.Solve(Frame.Definition, Frame.Spacing, Frame.Leader, caps, count, floorY, clearance, dt, Frame.Slots,
                leader.Present ? History : null);
            Frame.Stack = Solver.StackNow;
            int extra = Math.Clamp(otherCount, 0, Math.Min(N, others?.Length ?? 0));
            if (extra > 0) Array.Copy(others, 0, bodies, count + 1, extra);
            Collision.Update(bodies, count + 1 + extra, Frame.Spacing, dt);

            float tolerance = EstablishedFraction * Frame.Spacing;
            float trailLimit = Route.Head - TrailGapSpacings * Frame.Spacing;
            for (int i = 0; i < count; i++)
            {
                ref readonly WingMemberInput member = ref members[i];
                ref Station station = ref stations[i];
                // A failed observation leaves the seat occupied. Keep its last confirmed
                // station and trail progress so followers keep their assignments.
                if (member.MissingSample)
                {
                    Frame.Bias[i] = Vec3.Zero;
                    Frame.Emergency[i] = Frame.TrailValid[i] = false;
                    if (station.FollowingTrail)
                        trailLimit = Math.Min(trailLimit, station.DistanceAlongTrail - Frame.Spacing);
                    continue;
                }
                bool following = leader.Present && !member.Grounded && !member.Away;
                bool onStation = following && member.Role == Role.Slot &&
                    (Frame.Slots[i].Ref.Pos - member.State.Pos).SqrLength < tolerance * tolerance;
                Frame.Established[i] = station.Established.Update(onStation, EstablishedSeconds, dt);
                Frame.StaggerClear[i] = i == 0 || Frame.Established[i - 1] || members[i - 1].Role != Role.Slot ||
                    members[i - 1].Grounded || members[i - 1].Away || Side(Frame.Slots[i].Lateral) != Side(Frame.Slots[i - 1].Lateral);
                Frame.Bias[i] = Collision.Bias[i + 1];
                Frame.Emergency[i] = Collision.Emergency[i + 1];
                Frame.TrailValid[i] = false;
                if (following && member.Role == Role.Trail && trailLimit >= Route.Start)
                {
                    UpdateTrail(member, ref station, i, trailLimit, dt);
                    trailLimit = station.DistanceAlongTrail - Frame.Spacing;
                }
                else station.FollowingTrail = false;
            }
            return Frame;
        }

        private void UpdateTrail(in WingMemberInput member, ref Station station, int slot, float limit, float dt)
        {
            float previous = station.FollowingTrail && station.DistanceAlongTrail >= Route.Start
                ? station.DistanceAlongTrail : Route.Nearest(member.State.Pos);
            // Join behind the previous member, even if the nearest point lies further ahead on the path.
            previous = Math.Min(previous, limit);
            float distance = Math.Min(previous + Math.Max(0f, member.Capability.MaxSpeed) * dt, limit);
            station.DistanceAlongTrail = distance;
            station.FollowingTrail = true;

            Vec3 position = Route.PointAt(distance, out Vec3 direction);
            float side = (member.Id & 1) == 0 ? 1f : -1f;
            position += Vec3.Cross(Vec3.Up, direction) * (side * TrailStagger * Frame.Spacing);
            float height = Frame.Leader.Pos.Y - TrailBelow;
            if (!float.IsNaN(Frame.FloorY)) height = Math.Max(height, Frame.FloorY + Frame.Clearance);
            float speed = dt > 0f ? (distance - previous) / dt : 0f;
            Frame.TrailRef[slot] = new RefState(new Vec3(position.X, height, position.Z), direction * speed, Vec3.Zero);
            Frame.TrailValid[slot] = true;
        }

        private static int Side(float lateral) => lateral > 1f ? 1 : lateral < -1f ? -1 : 0;
    }
}
