using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The view from a crew member's seat. Opens the interior of the controlled unit (<see cref="UnitCockpitState"/>) the first
    /// time it is looked from, turns the interior and the head every frame, and closes it when the unit is given up. No other
    /// unit ever has an interior, and this one is only drawn while the eyes are in it. It hangs on the unit, so it moves with
    /// it when the world's origin shifts, and dies with it.
    /// </summary>
    internal sealed class UnitCockpitView
    {
        // How fast each follows, per second: a commander's station its turret, a driver's head the lean of the cab, an operator's room the view.
        private const float StationRate = 12f, LeanRate = 6f, RoomRate = 16f, RoomLagDeg = 5f;
        // Of a hill under the tracks a commander's station shows this much: enough to feel it, not enough to hide the target.
        private const float StationTilt = 0.6f;

        // The eyes sit over and ahead of the joint the head turns on.
        private static readonly Vector3 Neck = new Vector3(0f, 0.04f, 0.06f);

        private Unit unit;
        private UnitCockpit cockpit;
        private bool available, seated, roomPlaced;
        private Quaternion interior = Quaternion.identity, head = Quaternion.identity;

        /// <summary>Whether the unit has an interior to look from.</summary>
        public bool Available => available;
        public string Station => cockpit != null ? cockpit.Station : string.Empty;
        public float Fov { get; private set; }

        /// <summary>The interior on view, or null.</summary>
        public UnitCockpit Current => seated && Alive ? cockpit : null;

        public float NearClip => cockpit != null ? Mathf.Max(0.1f * cockpit.Scale, 0.03f) : 0.1f;

        public Vector3 Eye => Alive ? cockpit.Seat.position : unit != null ? unit.transform.position + Vector3.up * 2f : Vector3.zero;

        private bool Alive => cockpit != null && cockpit.Root != null && cockpit.Seat != null;

        public void Attach(Unit target)
        {
            Detach();
            unit = target;
            available = UnitCockpitState.Has(target);
            Fov = UnitCockpitMath.OpeningFov(PlayerSettings.defaultFoV);
        }

        public void Detach()
        {
            seated = false;
            if (cockpit != null) UnitCockpitState.Close(cockpit);
            cockpit = null;
            unit = null;
            available = false;
        }

        /// <summary>
        /// Takes the seat, or keeps it; false when the unit has none, or its interior cannot be shown. The interior itself comes
        /// into view with <see cref="Pose"/>, in the frame that puts the eyes into it.
        /// </summary>
        public bool Enter()
        {
            if (seated && Alive) return true;
            seated = false;
            if (!available || unit == null) return false;
            if (!Alive)
            {
                if (cockpit != null) UnitCockpitState.Close(cockpit); // its seat is gone, with a turret perhaps
                cockpit = UnitCockpitState.Open(unit);
            }
            if (!Alive)
            {
                available = false;
                return false;
            }
            seated = true;
            roomPlaced = false;
            Quaternion seat = cockpit.Seat.rotation;
            interior = head = cockpit.Ride == UnitCockpitRide.Commander ? StationOf(seat) : seat;
            return true;
        }

        public void Leave()
        {
            if (!seated) return;
            seated = false;
            if (cockpit != null && cockpit.Root != null) cockpit.Root.SetActive(false);
        }

        /// <summary>Turns a driver's look to the front when it points anywhere the windscreen is not.</summary>
        public void LookAhead(ref float yaw, ref float pitch)
        {
            if (!Alive || cockpit.Ride != UnitCockpitRide.Driver) return;
            Quaternion seat = cockpit.Seat.rotation;
            Angles(Quaternion.Inverse(seat) * Direction(yaw, pitch), out float aside, out _);
            if (Mathf.Abs(Scalar.Wrap180(aside)) > UnitCockpitMath.FrontDeg) Angles(seat * Direction(0f, -2f), out yaw, out pitch);
        }

        /// <summary>One frame of the seat's own movement. A driver's look goes along with the cab, a commander's stays on its aim.</summary>
        public void Follow(float dt, ref float yaw, ref float pitch, ref float smoothYaw, ref float smoothPitch)
        {
            if (!seated || !Alive || cockpit.Ride == UnitCockpitRide.Operator) return;
            Quaternion seat = cockpit.Seat.rotation;
            if (cockpit.Ride == UnitCockpitRide.Commander)
            {
                interior = head = Quaternion.Slerp(interior, StationOf(seat), 1f - Mathf.Exp(-StationRate * dt));
                return;
            }

            // The cab is bolted down and shakes; the head takes its heading at once and its lean a little later.
            interior = seat;
            Quaternion before = head;
            head = Upright(seat * Vector3.forward, Vector3.Slerp(before * Vector3.up, seat * Vector3.up, 1f - Mathf.Exp(-LeanRate * dt)));
            Quaternion turn = head * Quaternion.Inverse(before);
            Angles(turn * Direction(yaw, pitch), out yaw, out pitch);
            Angles(turn * Direction(smoothYaw, smoothPitch), out smoothYaw, out smoothPitch);
        }

        /// <summary>Keeps a look within what the head can do in this seat.</summary>
        public void Limit(ref float yaw, ref float pitch)
        {
            if (!Alive) return;
            if (cockpit.Ride == UnitCockpitRide.Operator)
            {
                pitch = Mathf.Clamp(pitch, -45f, 82f);
                return;
            }
            Angles(Quaternion.Inverse(head) * Direction(yaw, pitch), out float aside, out float above);
            if (UnitCockpitMath.Limit(ref aside, ref above)) Angles(head * Direction(aside, above), out yaw, out pitch);
        }

        /// <summary>One frame of zooming; true when the player rolls in past the narrowest view and wants the sight.</summary>
        public bool Zoom(float wheel, float axis, float dt)
        {
            Fov = UnitCockpitMath.ZoomedFov(Fov, wheel, axis, dt, out bool past);
            return past;
        }

        /// <summary>Shows and places the interior and says where the eyes are and which way they look.</summary>
        public void Pose(float yaw, float pitch, float dt, out Vector3 eye, out Quaternion rot)
        {
            if (!cockpit.Root.activeSelf) cockpit.Root.SetActive(true);
            eye = cockpit.Seat.position;
            if (cockpit.Ride == UnitCockpitRide.Operator)
            {
                rot = Quaternion.Euler(-pitch, yaw, 0f);
                interior = roomPlaced ? Quaternion.RotateTowards(rot, Quaternion.Slerp(interior, rot, 1f - Mathf.Exp(-RoomRate * dt)), RoomLagDeg) : rot;
                roomPlaced = true;
                cockpit.Root.transform.SetPositionAndRotation(eye, interior);
                return;
            }

            rot = Quaternion.LookRotation(Direction(yaw, pitch), head * Vector3.up);
            cockpit.Root.transform.SetPositionAndRotation(eye, interior);
            eye += interior * ((Quaternion.Inverse(interior) * rot * Neck - Neck) * cockpit.Scale);
        }

        // A commander's station stands on its turret, upright but for a share of the slope.
        private static Quaternion StationOf(Quaternion seat) =>
            Upright(seat * Vector3.forward, Vector3.Slerp(Vector3.up, seat * Vector3.up, StationTilt));

        private static Quaternion Upright(Vector3 forward, Vector3 up)
        {
            Vector3 level = Vector3.ProjectOnPlane(forward, up);
            return Quaternion.LookRotation(level.sqrMagnitude > 1e-6f ? level : forward, up);
        }

        // The camera's convention: yaw clockwise from north, pitch up.
        private static Vector3 Direction(float yaw, float pitch) => Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;

        private static void Angles(Vector3 direction, out float yaw, out float pitch)
        {
            yaw = Scalar.Wrap360(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
            pitch = Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        }
    }
}
