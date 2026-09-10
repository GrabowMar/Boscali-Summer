using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Command.Domain
{
    internal sealed class ReliefRig
    {
        internal const float MinZoom = 1f;
        internal const float MaxZoom = 40f;
        internal const float MinPitch = 20f;
        internal const float MaxPitch = 89f;
        internal const float DefaultPitch = 89f;
        internal const float ObliquePitch = 42f;
        private const float FitMargin = .92f;
        private const float MinimumSize = 10f;

        internal float FocusX;
        internal float FocusZ;
        internal float Yaw;
        internal float Pitch = DefaultPitch;
        internal float Zoom = MinZoom;
        private float focusBoundX, focusBoundZ;

        internal float HalfX = 1f, HalfZ = 1f, Top;

        internal float Aspect = 1f;

        internal float FitSize
        {
            get
            {
                Basis(out float rx, out float rz, out float ux, out float uy, out float uz,
                    out _, out _, out _);
                float width = 0f, height = 0f;
                for (int h = 0; h <= 1; h++)
                for (int z = -1; z <= 1; z += 2)
                for (int x = -1; x <= 1; x += 2)
                {
                    float px = x * HalfX, py = h * Top, pz = z * HalfZ;
                    width = Math.Max(width, Math.Abs(px * rx + pz * rz));
                    height = Math.Max(height, Math.Abs(px * ux + py * uy + pz * uz));
                }
                return Math.Max(MinimumSize, Math.Max(width / Math.Max(.01f, Aspect), height) / FitMargin);
            }
        }

        internal float Size => FitSize / Zoom;

        internal float ZoomLimit => Math.Max(MinZoom, Math.Min(MaxZoom, FitSize / MinimumSize));

        internal void Basis(out float rx, out float rz, out float ux, out float uy, out float uz,
            out float fx, out float fy, out float fz)
        {
            double yaw = Yaw * Math.PI / 180d, pitch = Pitch * Math.PI / 180d;
            float sy = (float)Math.Sin(yaw), cy = (float)Math.Cos(yaw);
            float sp = (float)Math.Sin(pitch), cp = (float)Math.Cos(pitch);
            rx = cy; rz = -sy;
            ux = sp * sy; uy = cp; uz = sp * cy;
            fx = cp * sy; fy = -sp; fz = cp * cy;
        }

        internal void Project(float px, float py, float pz, out float vx, out float vy)
        {
            Basis(out float rx, out float rz, out float ux, out float uy, out float uz,
                out _, out _, out _);
            float size = Size;
            float dx = px - FocusX, dz = pz - FocusZ;
            vx = .5f + (dx * rx + dz * rz) / (2f * size * Aspect);
            vy = .5f + (dx * ux + py * uy + dz * uz) / (2f * size);
        }

        internal void Unproject(float vx, float vy, float height, out float px, out float pz)
        {
            Basis(out float rx, out float rz, out float ux, out float uy, out float uz,
                out float fx, out float fy, out float fz);
            float size = Size;
            float sx = (vx - .5f) * 2f * size * Aspect, sy = (vy - .5f) * 2f * size;
            float ox = FocusX + rx * sx + ux * sy, oy = uy * sy, oz = FocusZ + rz * sx + uz * sy;
            float t = (height - oy) / fy;
            px = ox + fx * t;
            pz = oz + fz * t;
        }

        internal void Grab(float x, float height, float z, float vx, float vy)
        {
            Unproject(vx, vy, height, out float cx, out float cz);
            FocusX += x - cx;
            FocusZ += z - cz;
            ClampFocus();
        }

        internal void ZoomAt(float zoom, float vx, float vy, float height)
        {
            Unproject(vx, vy, height, out float ax, out float az);
            Zoom = Scalar.Clamp(zoom, MinZoom, ZoomLimit);
            Grab(ax, height, az, vx, vy);
        }

        internal void OrbitAbout(float yawDelta, float pitchDelta, float x, float height, float z)
        {
            Project(x, height, z, out float vx, out float vy);
            Yaw = WrapAngle(Yaw + yawDelta);
            Pitch = Scalar.Clamp(Pitch + pitchDelta, MinPitch, MaxPitch);
            Zoom = Scalar.Clamp(Zoom, MinZoom, ZoomLimit);
            Grab(x, height, z, vx, vy);
        }

        internal void ClampFocus()
        {
            FocusX = Scalar.Clamp(FocusX, Math.Min(-HalfX, focusBoundX), Math.Max(HalfX, focusBoundX));
            FocusZ = Scalar.Clamp(FocusZ, Math.Min(-HalfZ, focusBoundZ), Math.Max(HalfZ, focusBoundZ));
        }

        internal void FocusFor(float x, float height, float z, out float focusX, out float focusZ)
        {
            Unproject(.5f, .5f, height, out float centreX, out float centreZ);
            focusX = FocusX + x - centreX;
            focusZ = FocusZ + z - centreZ;
        }

        internal void AllowFocus(float x, float z)
        {
            focusBoundX = x;
            focusBoundZ = z;
        }

        internal void Reset()
        {
            FocusX = FocusZ = Yaw = 0f;
            AllowFocus(0f, 0f);
            Pitch = DefaultPitch;
            Zoom = MinZoom;
        }

        internal static float Damp(float current, float target, float dt, float tau) =>
            tau <= 0f ? target : target + (current - target) * (float)Math.Exp(-dt / tau);

        internal static float DampAngle(float current, float target, float dt, float tau) =>
            target + WrapAngle(current - target) * (tau <= 0f ? 0f : (float)Math.Exp(-dt / tau));

        internal static float WrapAngle(float degrees)
        {
            float wrapped = (degrees + 180f) % 360f;
            if (wrapped < 0f) wrapped += 360f;
            return wrapped - 180f;
        }
    }
}
