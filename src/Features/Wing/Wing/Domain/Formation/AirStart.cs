using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal static class AirStart
    {
        public static float BehindM = 2000f, BelowM = 150f, LateralM = 200f, LateralStepM = 150f;
        public static float TerrainClearanceM = 300f, MinSpeedFactor = 1.5f;

        public static Vec3 Velocity(Vec3 leaderVel, float loadedMinimum)
        {
            float floor = MinSpeedFactor * loadedMinimum;
            return leaderVel.Length >= floor ? leaderVel : Direction(leaderVel) * floor;
        }

        public static Vec3 Heading(Vec3 leaderVel)
        {
            Vec3 h = leaderVel.Horizontal;
            return h.SqrLength > 1f ? h.Normalized : Vec3.Forward;
        }

        public static Vec3 Direction(Vec3 leaderVel) => leaderVel.SqrLength > 1f ? leaderVel.Normalized : Heading(leaderVel);

        public static Vec3 ForSlot(FormationDefinition def, int slot, Vec3 leaderPos, Vec3 leaderVel, float groundY) =>
            Position(leaderPos, leaderVel, SlotSolver.SlotFor(def, slot).Right, slot, groundY);

        public static float RotaryBehindM = 1000f, RotaryAboveM = 50f, RotaryTerrainClearanceM = 150f;

        public static Vec3 RotaryPosition(Vec3 leaderPos, Vec3 leaderVel, float slotRight, int index, float groundY)
        {
            Vec3 fwd = Heading(leaderVel);
            Vec3 right = Vec3.Cross(Vec3.Up, fwd);
            float side = slotRight < 0f ? -1f : 1f;
            Vec3 p = leaderPos - fwd * RotaryBehindM + right * (side * (LateralM + LateralStepM * index));
            float y = Math.Max(leaderPos.Y + RotaryAboveM, groundY + RotaryTerrainClearanceM);
            return new Vec3(p.X, y, p.Z);
        }

        public static Vec3 RotaryVelocity(Vec3 leaderVel, float cruise)
        {
            Vec3 h = leaderVel.Horizontal;
            float speed = h.Length;
            return speed > 1e-3f ? h * (Math.Min(speed, cruise) / speed) : Vec3.Zero;
        }

        public static Vec3 Position(Vec3 leaderPos, Vec3 leaderVel, float slotRight, int index, float groundY)
        {
            Vec3 fwd = Heading(leaderVel);
            Vec3 right = Vec3.Cross(Vec3.Up, fwd);
            float side = slotRight < 0f ? -1f : 1f;
            Vec3 p = leaderPos - fwd * BehindM + right * (side * (LateralM + LateralStepM * index));
            float y = Math.Max(leaderPos.Y - BelowM, groundY + TerrainClearanceM);
            return new Vec3(p.X, y, p.Z);
        }
    }
}
