using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Formation;

namespace BoscaliSummer.Features.Wing.Domain.Tasks
{
    internal sealed class WingPlanner
    {
        public const int MaxPoints = 16;
        public static float ArriveRadius = 800f, SettleArriveRadius = 150f;
        public static float CruiseFraction = 0.85f, MinSpeedMargin = 0.1f, LeadClearance = 150f, MaxAltitude = 15000f;

        public readonly int Element;
        public WingTask Current { get; private set; }
        public TaskLead Lead { get; private set; }
        public int Leg { get; private set; } = -1;
        public bool Active => Current != null;

        private int direction;
        private Vec3 legStart;
        private float defaultAltitude, finishAt;
        private float? resumeRouteAt;
        private ArrivalAction arrival;
        private bool awaitingDeparture;

        public WingPlanner(int element = 0) => Element = element;

        public void Reset()
        {
            Current = null;
            Lead = null;
            Leg = -1;
            resumeRouteAt = null;
            arrival = ArrivalAction.None;
            awaitingDeparture = false;
        }

        public AnchorSample Sample() => awaitingDeparture ? default : Lead?.Sample() ?? default;

        public OrderResult Apply(WingTask task, in WingSnapshot wing, float time, WingEventRing events, TransitionReason reason)
        {
            bool form = task == null || task.Kind == TaskKind.Form;
            if (!form)
            {
                string refusal = Validate(task, wing);
                if (refusal != null) return OrderResult.Refused(refusal);
            }
            if (Active) Log(events, time, WingEventKind.TaskCancelled, reason);
            if (form)
            {
                Reset();
                return OrderResult.Ok;
            }

            // Map drafts and saved plans can be edited while their accepted route is flying.
            Start(task.Copy(), wing, time, events, reason);
            return OrderResult.Ok;
        }

        private void Start(WingTask task, in WingSnapshot wing, float time, WingEventRing events, TransitionReason reason)
        {
            bool previouslyGrounded = awaitingDeparture;
            awaitingDeparture = !wing.WingAirborne;
            if (awaitingDeparture)
                Lead = new TaskLead(wing.Centroid, Vec3.Zero, wing.AllRotary);
            else if (Lead == null || previouslyGrounded)
                Lead = CreateLead(wing, allowAnchor: !previouslyGrounded);
            else if (Lead.CanHover != wing.AllRotary)
                Lead = new TaskLead(Lead.Position, Lead.Velocity, wing.AllRotary, Vec3.FromHeading(Lead.HeadingDeg), Lead.BankDeg);

            Current = task;
            Leg = IsRoute(task.Kind) ? 0 : -1;
            direction = 1;
            SetOrigin(wing, time);
            resumeRouteAt = null;
            arrival = ArrivalAction.None;
            Log(events, time, WingEventKind.TaskStarted, reason);
        }

        private void SetOrigin(in WingSnapshot wing, float time)
        {
            legStart = Lead.Position;
            defaultAltitude = wing.Centroid.Y;
            finishAt = Current.Seconds > 0f ? time + Current.Seconds : float.PositiveInfinity;
        }

        private static bool IsRoute(TaskKind kind) => kind == TaskKind.Move || kind == TaskKind.Route || kind == TaskKind.Patrol;

        internal static string Validate(WingTask task, in WingSnapshot wing)
        {
            if (task == null || task.Kind == TaskKind.Form) return null;
            if (wing.Members <= wing.Recovering) return "no wingman to give it to";
            if (task.Kind > TaskKind.Hold || task.Then > FollowOn.Form) return "unknown task";
            int count = task.Points?.Length ?? 0;
            if (task.Kind == TaskKind.Patrol && count < 2) return "a patrol needs two points";
            if (count == 0) return "it needs one point";
            bool multiple = task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol;
            if (count > (multiple ? MaxPoints : 1)) return multiple ? $"at most {MaxPoints} points" : "it takes one point";
            if (!OptionalRange(task.Altitude, MaxAltitude)) return "the altitude is out of range";
            if (!OptionalRange(task.Speed, float.MaxValue)) return "the speed is out of range";
            if (!Scalar.IsFinite(task.HeadingDeg) || !Duration(task.Seconds)) return "invalid heading or duration";

            foreach (Waypoint p in task.Points)
            {
                if (!Scalar.IsFinite(p.X) || !Scalar.IsFinite(p.Z)) return "a point is not a number";
                if ((wing.MapHalfX > 0f && Math.Abs(p.X) > wing.MapHalfX) ||
                    (wing.MapHalfZ > 0f && Math.Abs(p.Z) > wing.MapHalfZ)) return "a point is off the map";
                if (!OptionalRange(p.Altitude, MaxAltitude)) return "a point's altitude is out of range";
                if (!OptionalRange(p.Speed, float.MaxValue)) return "a point's speed is out of range";
                if (p.Action > ArrivalAction.Cargo || !Duration(p.Seconds)) return "invalid waypoint action or duration";
            }
            return null;
        }

        private static bool OptionalRange(float value, float maximum) => float.IsNaN(value) || (value >= 0f && value <= maximum);
        private static bool Duration(float value) => Scalar.IsFinite(value) && value >= 0f;

        public ArrivalAction TakeArrival()
        {
            var action = arrival;
            arrival = ArrivalAction.None;
            return action;
        }

        public bool Skip(in WingSnapshot wing, float time, WingEventRing events)
        {
            if (Leg < 0) return false;
            Advance(wing, time, events);
            return true;
        }

        public void Step(in WingSnapshot wing, float time, float dt, WingEventRing events)
        {
            if (!Active) return;
            if (wing.Members <= wing.Recovering)
            {
                Log(events, time, WingEventKind.TaskFailed, TransitionReason.NoWing);
                Reset();
                return;
            }
            if (dt <= 0f || !Scalar.IsFinite(dt)) return;
            if (awaitingDeparture)
            {
                if (!wing.WingAirborne) return;
                // The element may have taxied a long way since accepting the order.
                // Start its clock and path from the aircraft that actually departed.
                Lead = CreateLead(wing, allowAnchor: false);
                SetOrigin(wing, time);
                awaitingDeparture = false;
            }

            if (Leg < 0 && time >= finishAt)
            {
                Complete(wing, time, events);
                return;
            }
            if (resumeRouteAt.HasValue && time >= resumeRouteAt.Value)
            {
                Advance(wing, time, events);
                return;
            }

            Waypoint waypoint = Current.Points[Leg < 0 ? 0 : Leg];
            Vec3 to = new Vec3(waypoint.X, Lead.Position.Y, waypoint.Z);
            float altitude = !float.IsNaN(waypoint.Altitude) ? waypoint.Altitude : Current.Altitude;
            if (float.IsNaN(altitude)) altitude = defaultAltitude;
            if (!float.IsNaN(wing.FloorY)) altitude = Math.Max(altitude, wing.FloorY + LeadClearance);
            float cruise = wing.CruiseSpeed > 0f ? wing.CruiseSpeed : Math.Max(Lead.Speed, 1f);
            float minimum = MinimumSpeed(wing);
            float requested = !float.IsNaN(waypoint.Speed) ? waypoint.Speed : Current.Speed;
            float speed = Scalar.Clamp(float.IsNaN(requested) ? CruiseFraction * cruise : requested, minimum, Math.Max(minimum, cruise));

            if (Leg < 0 || resumeRouteAt.HasValue)
            {
                if (Current.Kind == TaskKind.Hold && Lead.CanHover) Lead.FlyHover(to, Current.HeadingDeg, altitude, speed, dt);
                else Lead.FlyOrbit(to, TaskLead.OrbitRadius(speed), Current.Left, altitude, speed, dt);
                return;
            }

            Vec3 before = Lead.Position;
            bool settling = waypoint.Action == ArrivalAction.Land || waypoint.Action == ArrivalAction.Cargo;
            if (settling && Lead.CanHover) Lead.FlyHover(to, Current.HeadingDeg, altitude, speed, dt);
            else
            {
                // A wide turn can pass the end of a leg without entering the waypoint.
                if (Vec3.Dot((to - before).Horizontal, (to - legStart).Horizontal) < 0f) legStart = before;
                Lead.FlyLeg(legStart, to, altitude, speed, dt);
            }
            float radius = settling ? SettleArriveRadius : ArriveRadius;
            if (!PassedWithin(before, Lead.Position, to, radius)) return;

            Log(events, time, WingEventKind.WaypointReached, TransitionReason.None);
            if (waypoint.Action == ArrivalAction.Orbit && waypoint.Seconds > 0f)
                resumeRouteAt = time + waypoint.Seconds;
            else
            {
                Advance(wing, time, events);
                if (waypoint.Action == ArrivalAction.Land || waypoint.Action == ArrivalAction.Cargo) arrival = waypoint.Action;
            }
        }

        internal static bool PassedWithin(Vec3 from, Vec3 to, Vec3 waypoint, float radius)
        {
            Vec3 travel = (to - from).Horizontal;
            Vec3 offset = (waypoint - from).Horizontal;
            float lengthSquared = travel.SqrLength;
            float t = lengthSquared > 0f ? Scalar.Clamp01(Vec3.Dot(offset, travel) / lengthSquared) : 0f;
            return (offset - travel * t).SqrLength <= radius * radius;
        }

        private void Advance(in WingSnapshot wing, float time, WingEventRing events)
        {
            resumeRouteAt = null;
            Waypoint previous = Current.Points[Leg];
            legStart = new Vec3(previous.X, Lead.Position.Y, previous.Z);
            int next = Leg + direction;
            int count = Current.Points.Length;
            if (next >= 0 && next < count) Leg = next;
            else if (Current.Kind != TaskKind.Patrol) Complete(wing, time, events);
            else if (Current.Loop) Leg = 0;
            else
            {
                direction = -direction;
                Leg += direction;
            }
        }

        private void Complete(in WingSnapshot wing, float time, WingEventRing events)
        {
            WingTask done = Current;
            Log(events, time, WingEventKind.TaskCompleted, TransitionReason.None);
            bool orbit = done.Then == FollowOn.Orbit ||
                (done.Then == FollowOn.Default && (done.Kind == TaskKind.Move || done.Kind == TaskKind.Route));
            if (!orbit)
            {
                Reset();
                return;
            }
            var next = WingTask.Orbit(done.Points[done.Points.Length - 1]);
            next.Altitude = done.Altitude;
            next.Speed = done.Speed;
            next.Left = done.Left;
            next.Scout = done.Scout;
            Start(next, wing, time, events, TransitionReason.FollowOn);
        }

        private static float MinimumSpeed(in WingSnapshot wing) =>
            wing.AllRotary ? 0f : (RolePolicy.RecoverFactor + MinSpeedMargin) * wing.MinSpeed;

        private static TaskLead CreateLead(in WingSnapshot wing, bool allowAnchor)
        {
            bool useAnchor = allowAnchor && wing.AnchorPresent && wing.AnchorAirborne;
            Vec3 velocity = useAnchor ? wing.AnchorVel : wing.MeanVel;
            Vec3 forward = useAnchor ? wing.AnchorFwd : wing.MeanVel.Horizontal;
            float minimum = MinimumSpeed(wing);
            float cruise = wing.CruiseSpeed > 0f ? wing.CruiseSpeed : velocity.Length;
            float speed = Scalar.Clamp(velocity.Length, minimum, Math.Max(minimum, cruise));
            Vec3 direction = velocity.SqrLength > 1f ? velocity.Normalized : forward.Horizontal.Normalized;
            if (direction.SqrLength < 0.01f) direction = Vec3.Forward;
            return new TaskLead(useAnchor ? wing.AnchorPos : wing.Centroid, direction * speed, wing.AllRotary, forward,
                useAnchor ? wing.AnchorBankDeg : 0f);
        }

        private void Log(WingEventRing events, float time, WingEventKind kind, TransitionReason reason) =>
            events?.Push(new WingEvent { Time = time, Member = -1, Kind = kind, Reason = reason, Task = Current.Kind, Element = (byte)Element });
    }
}
