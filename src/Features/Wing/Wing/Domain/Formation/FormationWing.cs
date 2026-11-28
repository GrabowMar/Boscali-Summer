using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;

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

        public int Rank;

        public bool Grounded;

        public bool Away;
    }

    internal sealed class WingFrame
    {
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
        private readonly float[] routeS = new float[N];
        private readonly int[] routeIds = new int[N];
        private readonly bool[] routeSeen = new bool[N];
        public readonly CollisionBias Collision = new CollisionBias(N + 1);
        public readonly WingFrame Frame = new WingFrame();
        private readonly Persistence[] established = new Persistence[N];
        private readonly MemberCapability[] caps = new MemberCapability[N];
        private readonly CollisionBody[] bodies = new CollisionBody[N + 1];
        private bool leaderWasPresent;

        public FormationWing(FormationDefinition definition, float spacing)
        {
            SetFormation(definition, spacing);
            ForgetRoutes();
        }

        public void ResetLeader()
        {
            Estimator.Reset();
            History.Clear();
            Route.Clear();
            ForgetRoutes();
        }

        public void SetFormation(FormationDefinition definition, float spacing)
        {
            if (!ReferenceEquals(Frame.Definition, definition)) Solver.ResetShape();
            Frame.Definition = definition;
            Frame.Spacing = definition.ClampSpacing(spacing);
        }

        public WingFrame Update(in AnchorSample leader, bool separateBody, in AnchorSample body, WingMemberInput[] members,
            int count, CollisionBody[] others, int otherCount, float floorY, float clearance, float leaderRadius, float dt)
        {
            count = Math.Min(count, N);
            Frame.Leader = Estimator.Update(leader, dt);
            if (leader.Present && !leaderWasPresent)
            {
                History.Clear();
                Route.Clear();

                ForgetRoutes();
            }
            leaderWasPresent = leader.Present;
            History.Push(Frame.Leader, dt);
            if (leader.Present) Route.Push(leader.Pos);
            Frame.LeaderLost = !leader.Present;
            Frame.Count = count;
            Frame.FloorY = floorY;
            Frame.Clearance = clearance;
            for (int i = 0; i < count; i++)
            {
                caps[i] = members[i].Capability;
                Frame.NearFloorY[i] = members[i].NearFloorY;
                Frame.HasNearFloor[i] = members[i].HasNearFloor;
                Frame.OwnFloorY[i] = members[i].OwnFloorY;
                Frame.HasOwnFloor[i] = members[i].HasOwnFloor;
            }
            Solver.Solve(Frame.Definition, Frame.Spacing, Frame.Leader, caps, count, floorY, clearance, dt, Frame.Slots, History);
            Frame.Stack = Solver.StackNow;
            UpdateTrail(members, count, dt);

            for (int i = 0; i < count; i++)
            {
                float error = (Frame.Slots[i].Ref.Pos - members[i].State.Pos).Length;
                Frame.Established[i] = established[i].Update(error < EstablishedFraction * Frame.Spacing, EstablishedSeconds, dt);
            }
            for (int i = 0; i < count; i++)
                Frame.StaggerClear[i] = i == 0 || Frame.Established[i - 1] || members[i - 1].Role != Role.Slot || members[i - 1].Grounded ||
                                        members[i - 1].Away || Side(Frame.Slots[i].Lateral) != Side(Frame.Slots[i - 1].Lateral);

            bodies[0] = !separateBody
                ? new CollisionBody
                {
                    Pos = leader.Present ? leader.Pos : Frame.Leader.Pos,
                    Vel = leader.Present ? leader.Vel : Frame.Leader.Vel,
                    Radius = leaderRadius,
                    Rank = 0,

                    Ignored = !leader.Present,
                }
                : new CollisionBody { Pos = body.Pos, Vel = body.Vel, Radius = leaderRadius, Rank = 0, Ignored = !body.Present };
            for (int i = 0; i < count; i++)
                bodies[i + 1] = new CollisionBody
                {
                    Pos = members[i].State.Pos, Vel = members[i].State.Vel, Radius = members[i].Radius,
                    Rank = members[i].Rank != 0 ? members[i].Rank : i + 1, Ignored = members[i].Grounded,
                };
            int extra = others == null ? 0 : Math.Min(otherCount, bodies.Length - count - 1);
            for (int k = 0; k < extra; k++) bodies[count + 1 + k] = others[k];
            Collision.Update(bodies, count + 1 + extra, Frame.Spacing, dt);
            for (int i = 0; i < count; i++)
            {
                Frame.Bias[i] = Collision.Bias[i + 1];
                Frame.Emergency[i] = Collision.Emergency[i + 1];
            }
            return Frame;
        }

        private void UpdateTrail(WingMemberInput[] members, int count, float dt)
        {
            for (int k = 0; k < N; k++) routeSeen[k] = false;
            bool haveAhead = false;
            float aheadS = 0f;
            for (int i = 0; i < N; i++)
            {
                Frame.TrailValid[i] = false;
                if (i >= count || members[i].Role != Role.Trail) continue;
                int k = RouteOf(members[i].Id);
                if (k < 0) continue;
                routeSeen[k] = true;
                if (float.IsNaN(routeS[k])) routeS[k] = Route.Nearest(members[i].State.Pos);
                float cap = haveAhead ? aheadS - Frame.Spacing : Route.Head - TrailGapSpacings * Frame.Spacing;
                float previous = routeS[k];
                routeS[k] = Math.Min(previous + members[i].Capability.MaxSpeed * dt, Math.Max(previous, cap));
                float advance = dt > 0f ? (routeS[k] - previous) / dt : 0f;

                Vec3 pos = Route.PointAt(routeS[k], out Vec3 along);
                float side = Math.Abs(members[i].Id) % 2 == 0 ? 1f : -1f;
                pos += Vec3.Cross(Vec3.Up, along) * (side * TrailStagger * Frame.Spacing);
                float y = Frame.Leader.Pos.Y - TrailBelow;
                if (!float.IsNaN(Frame.FloorY)) y = Math.Max(y, Frame.FloorY + Frame.Clearance);
                Frame.TrailRef[i] = new RefState(new Vec3(pos.X, y, pos.Z), along * advance, Vec3.Zero);
                Frame.TrailValid[i] = true;
                aheadS = routeS[k];
                haveAhead = true;
            }
            for (int k = 0; k < N; k++)
                if (!routeSeen[k])
                {
                    routeIds[k] = -1;
                    routeS[k] = float.NaN;
                }
        }

        private int RouteOf(int id)
        {
            int free = -1;
            for (int k = 0; k < N; k++)
            {
                if (routeIds[k] == id) return k;
                if (free < 0 && routeIds[k] == -1) free = k;
            }
            if (free < 0) return -1;
            routeIds[free] = id;
            routeS[free] = float.NaN;
            return free;
        }

        private void ForgetRoutes()
        {
            for (int k = 0; k < N; k++)
            {
                routeIds[k] = -1;
                routeS[k] = float.NaN;
            }
        }

        private static int Side(float lateral) => lateral > 1f ? 1 : lateral < -1f ? -1 : 0;
    }
}
