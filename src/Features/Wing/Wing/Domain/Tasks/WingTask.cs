using BoscaliSummer.Core.Math;

#pragma warning disable CS0649

namespace BoscaliSummer.Features.Wing.Domain.Tasks
{
    internal enum TaskKind : byte { Form, Move, Route, Patrol, Orbit, Hold }

    internal enum FollowOn : byte { Default, Orbit, Form }

    internal enum ArrivalAction : byte { None, Orbit, Land, Cargo }

    internal struct Waypoint
    {
        public float X, Z, Altitude, Speed;
        public ArrivalAction Action;
        public float Seconds;

        public static Waypoint At(float x, float z) => new Waypoint { X = x, Z = z, Altitude = float.NaN, Speed = float.NaN };
    }

    internal sealed class WingTask
    {
        public TaskKind Kind;
        public Waypoint[] Points = System.Array.Empty<Waypoint>();

        public bool Loop;

        public bool Left;

        public float Seconds;

        public float HeadingDeg;

        public float Altitude = float.NaN, Speed = float.NaN;
        public FollowOn Then;

        public bool Scout;

        public Waypoint Center;
        public float GuardRadius;

        internal WingTask Copy()
        {
            var task = (WingTask)MemberwiseClone();
            task.Points = (Waypoint[])Points.Clone();
            return task;
        }

        public static WingTask Form() => new WingTask { Kind = TaskKind.Form };
        public static WingTask Move(Waypoint to) => new WingTask { Kind = TaskKind.Move, Points = new[] { to } };
        public static WingTask Route(params Waypoint[] points) => new WingTask { Kind = TaskKind.Route, Points = points };
        public static WingTask Patrol(bool loop, params Waypoint[] points) =>
            new WingTask { Kind = TaskKind.Patrol, Points = points, Loop = loop };
        public static WingTask Orbit(Waypoint at, float seconds = 0f) =>
            new WingTask { Kind = TaskKind.Orbit, Points = new[] { at }, Seconds = seconds };

        public static WingTask Cap(Waypoint at, float radius) =>
            new WingTask { Kind = TaskKind.Orbit, Points = new[] { at }, Center = at, GuardRadius = AreaGuard.Clamp(radius) };

        public static WingTask Sweep(Waypoint at, float radius)
        {
            float r = AreaGuard.Clamp(radius);
            return new WingTask { Kind = TaskKind.Patrol, Loop = true, Points = AreaGuard.Circuit(at, r), Center = at, GuardRadius = r };
        }

        public static WingTask Hold(Waypoint at, float headingDeg, float seconds = 0f) =>
            new WingTask { Kind = TaskKind.Hold, Points = new[] { at }, HeadingDeg = headingDeg, Seconds = seconds };
    }

    internal struct OrderResult
    {
        public bool Accepted;
        public string Reason;

        public string Ack;
        public int Element;

        public static OrderResult Ok => new OrderResult { Accepted = true, Element = -1 };
        public static OrderResult Refused(string reason) => new OrderResult { Reason = reason, Element = -1 };
        public static OrderResult Acked(string ack, int element = -1) => new OrderResult { Accepted = true, Ack = ack, Element = element };
    }

    internal struct WingSnapshot
    {
        public int Members, Recovering;

        public Vec3 AnchorPos, AnchorVel;
        public bool AnchorPresent;

        public Vec3 AnchorFwd;
        public float AnchorBankDeg;
        public bool AnchorAirborne;

        public bool WingAirborne;

        public Vec3 Centroid, MeanVel;

        public float CruiseSpeed, MinSpeed;

        public bool AllRotary;

        public float FloorY;

        public float MapHalfX, MapHalfZ;
    }
}
