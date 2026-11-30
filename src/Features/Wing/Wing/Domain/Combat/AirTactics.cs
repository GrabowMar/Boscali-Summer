using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    // Air-to-air rules layered on the game's own combat pilot: when to shoot, when to fly off the bandit's nose, whom to cover.
    internal static class AirTactics
    {
        // Share of the weapon's maximum range a shot is held to: a bandit flying at us is hit from far, one running away is not.
        public static float HotShare = 0.8f, ColdShare = 0.4f;

        public static float CrankMinRange = 4500f, BracketMinRange = 6000f, HotAspectDeg = 60f, CrankDeg = 45f, BracketDeg = 30f;

        public static float MenaceRange = 3000f, MenaceConeDeg = 40f, CoverBonus = 2f, KeepBonus = 1.15f, PairBonus = 1.5f;

        public static float BreakSeconds = 3f, BreakDistance = 1000f, BreakClimb = 0.2f;

        // The missile is this close to hitting: time to turn across its path.
        public static bool BreakNow(Vec3 missileToUs, Vec3 missileVelMinusOurs)
        {
            float range = missileToUs.Length;
            if (range < 1f) return false;
            float closing = Vec3.Dot(missileToUs / range, missileVelMinusOurs);
            return closing > 1f && range / closing < BreakSeconds;
        }

        // Level direction square to the missile's line, on the side we are already moving to.
        public static Vec3 Beam(Vec3 missileToUs, Vec3 ownVel)
        {
            Vec3 h = missileToUs.Horizontal;
            if (h.SqrLength < 1f) h = ownVel.Horizontal;
            if (h.SqrLength < 1e-6f) return Vec3.Right;
            Vec3 side = new Vec3(h.Z, 0f, -h.X).Normalized;
            return Vec3.Dot(side, ownVel) < 0f ? -side : side;
        }

        // 0 = the target flies straight at us, 180 = straight away. A target that is not moving counts as 0.
        public static float AspectDeg(Vec3 toTarget, Vec3 targetVel)
        {
            if (targetVel.SqrLength < 1f || toTarget.SqrLength < 1f) return 0f;
            float cos = Vec3.Dot(targetVel.Normalized, -toTarget.Normalized);
            return (float)(Math.Acos(Math.Max(-1f, Math.Min(1f, cos))) * 180.0 / Math.PI);
        }

        public static float ShotRange(float maxRange, float aspectDeg) =>
            maxRange * (HotShare + (ColdShare - HotShare) * Math.Max(0f, Math.Min(1f, aspectDeg / 180f)));

        // A team-mate farther than this from the bandit is no partner yet.
        public static float SwapMarginDeg = 15f, SupportRange = 20000f;

        // Two wingmen on one bandit take turns by where its nose is: -1 = it points at me, so I drag it off the line;
        // +1 = it points at the other one, so I press; 0 = too close to call. The margin stops the roles flickering.
        public static int Role(float myAspectDeg, float otherAspectDeg) =>
            myAspectDeg + SwapMarginDeg < otherAspectDeg ? -1 : otherAspectDeg + SwapMarginDeg < myAspectDeg ? 1 : 0;

        // Degrees to fly off the direct line: crank while a missile is on its way to a bandit that still points at us or
        // while dragging it for the other wingman, straight in when pressing, bracket when the roles are undecided.
        // Zero inside the merge and against a bandit that turned away.
        public static float OffsetDeg(float range, float aspectDeg, bool missileOut, bool paired, int role = 0) =>
            range < CrankMinRange || aspectDeg > HotAspectDeg ? 0f
            : missileOut || role < 0 ? CrankDeg
            : role > 0 ? 0f
            : paired && range > BracketMinRange ? BracketDeg
            : 0f;

        public static Vec3 Offset(Vec3 v, float deg)
        {
            double rad = deg * Math.PI / 180.0;
            float c = (float)Math.Cos(rad), s = (float)Math.Sin(rad);
            return new Vec3(v.X * c + v.Z * s, v.Y, v.Z * c - v.X * s);
        }

        // Turns to the side the nose is already on.
        public static Vec3 OffsetToward(Vec3 v, float deg, Vec3 nose)
        {
            Vec3 a = Offset(v, deg), b = Offset(v, -deg);
            return Vec3.Dot(a, nose) >= Vec3.Dot(b, nose) ? a : b;
        }

        // A hostile sitting behind a friend, close, with its nose on it.
        public static bool Menaces(Vec3 friendToHostile, Vec3 friendFwd, Vec3 hostileFwd)
        {
            float sq = friendToHostile.SqrLength;
            if (sq > MenaceRange * MenaceRange || sq < 1f) return false;
            Vec3 dir = friendToHostile.Normalized;
            return Vec3.Dot(dir, friendFwd) < 0f && Vec3.Dot(hostileFwd, -dir) > (float)Math.Cos(MenaceConeDeg * Math.PI / 180.0);
        }
    }
}
