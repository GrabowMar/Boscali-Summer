using System;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal struct HoldOrbit
    {
        public static float BankDeg = 30f, LeadDeg = 30f, BaseHeight = 500f, SlotHeight = 100f;

        public Vec3 Center;
        public float Radius, Speed;

        public float Angle;

        public static float RadiusFor(float speed) => speed * speed / (Scalar.G * (float)Math.Tan(BankDeg * Scalar.Deg2Rad));

        public void Begin(Vec3 center, float speed, Vec3 memberPos)
        {
            Center = center;
            Speed = speed;
            Radius = RadiusFor(speed);
            Vec3 d = memberPos - center;
            Angle = (float)Math.Atan2(d.X, d.Z) + LeadDeg * Scalar.Deg2Rad;
        }

        public RefState Step(Vec3 center, Vec3 centerVel, float dt)
        {
            Center = center;
            if (Radius > 1f) Angle += Speed / Radius * dt;
            float s = (float)Math.Sin(Angle), c = (float)Math.Cos(Angle);
            var radial = new Vec3(s, 0f, c);
            var tangent = new Vec3(c, 0f, -s);
            return new RefState(center + radial * Radius, tangent * Speed + centerVel.Horizontal,
                radial * (-Speed * Speed / Math.Max(1f, Radius)));
        }
    }
}
