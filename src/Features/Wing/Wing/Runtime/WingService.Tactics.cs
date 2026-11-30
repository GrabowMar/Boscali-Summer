using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Formation;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        // The game fires again 2.5 s after lastFiredTime; a held shot is looked at again after this long.
        private const float NativeFireGap = 2.5f, HoldRecheck = 0.5f;

        private static readonly List<Aircraft> mates = new List<Aircraft>(FormationCatalog.MaxSlots);

        // True for the pilots that fly these tactics: engaged wingmen and enemy wings on a hunt.
        // With wantMates, fills mates with the others of the same team going for the same target.
        private static bool Team(AIPilotCombatModes ai, Unit target, bool wantMates)
        {
            mates.Clear();
            Aircraft a = ai.aircraft;
            WingService wing = Instance;
            WingMember m = wing != null ? wing.MemberOf(a) : null;
            if (m == null) return WingSquad.Hunters(a, target, wantMates ? mates : null);
            if (!m.Engaged) return false;
            if (wantMates)
                foreach (WingMember o in wing.Members)
                    if (!ReferenceEquals(o, m) && o.Engaged && o.Alive && ReferenceEquals(NativeTarget(o), target)) mates.Add(o.Aircraft);
            return true;
        }

        // Called before the game's missile mode each physics step: the pilot keeps the shot until the bandit is inside
        // the range that suits its aspect, instead of firing at the weapon's maximum range.
        public static void HoldLongShot(AIPilotCombatModes ai)
        {
            float now = Time.timeSinceLevelLoad;
            if (now - ai.lastFiredTime <= NativeFireGap || ai.currentWeaponInfo == null) return;
            if (!(ai.currentTarget is Aircraft target) || target == null || !Team(ai, target, false)) return;
            Vec3 vel = target.rb != null ? target.rb.velocity.ToVec3() : Vec3.Zero;
            float aspect = AirTactics.AspectDeg(ai.targetVector.ToVec3(), vel);
            if (ai.targetDist <= AirTactics.ShotRange(ai.currentWeaponInfo.targetRequirements.maxRange, aspect)) return;
            ai.lastFiredTime = now - NativeFireGap + HoldRecheck;
        }

        // Called after the game picked the point to fly at (about once a second): crank, drag or bracket instead of flying straight in.
        public static void FlyOffNose(AIPilotCombatModes ai)
        {
            if (ai.attackMode != AIPilotCombatModes.AttackMode.FlyingToTarget || ai.currentTargetTracking == null) return;
            if (!(ai.currentTarget is Aircraft target) || target == null || !Team(ai, target, true)) return;
            Aircraft a = ai.aircraft;
            Vec3 vel = target.rb != null ? target.rb.velocity.ToVec3() : Vec3.Zero;
            GlobalPosition own = a.GlobalPosition();
            // The team-mate on this bandit that its nose is most on.
            bool paired = false;
            float otherAspect = float.MaxValue;
            Vec3 fromOther = default;
            foreach (Aircraft o in mates)
            {
                GlobalPosition at = o.GlobalPosition();
                Vec3 toBandit = (ai.targetKnownPosition - at).ToVec3();
                if (toBandit.SqrLength > AirTactics.SupportRange * AirTactics.SupportRange) continue;
                float aspect = AirTactics.AspectDeg(toBandit, vel);
                if (aspect >= otherAspect) continue;
                paired = true;
                otherAspect = aspect;
                fromOther = (own - at).ToVec3();
            }
            float mine = AirTactics.AspectDeg(ai.targetVector.ToVec3(), vel);
            float deg = AirTactics.OffsetDeg(ai.targetDist, mine, ai.currentTargetTracking.missileAttacks > 0, paired,
                paired ? AirTactics.Role(mine, otherAspect) : 0);
            if (deg <= 0f) return;
            Vec3 line = (ai.destination - own).ToVec3();
            // With a partner turn away from it, so the team opens up; alone turn to the side the nose is already on.
            Vec3 off = AirTactics.OffsetToward(line, deg, paired ? fromOther : a.transform.forward.ToVec3());
            ai.destination = own + off.ToUnity();
        }

        // Called after the game's evasion each physics step. Its answer to a heat-seeker is idle power and flares while
        // flying straight on; in the last seconds this adds a hard turn across the missile's path.
        public static void LastDitch(AIPilotCombatModes ai, ref GlobalPosition evadeDestination)
        {
            if (ai.evadeMode != AIPilotCombatModes.EvadeMode.IR || ai.missileAlerts.Count == 0) return;
            Missile x = ai.missileAlerts[0];
            Aircraft a = ai.aircraft;
            if (x == null || x.rb == null || a.rb == null) return;
            GlobalPosition own = a.GlobalPosition();
            Vec3 los = (own - x.GlobalPosition()).ToVec3(), vel = a.rb.velocity.ToVec3();
            if (!AirTactics.BreakNow(los, x.rb.velocity.ToVec3() - vel) || !Team(ai, ai.currentTarget, false)) return;
            evadeDestination = own + ((AirTactics.Beam(los, vel) + Vec3.Up * AirTactics.BreakClimb) * AirTactics.BreakDistance).ToUnity();
            ai.aimEffort = 1f;
        }

        private readonly Vec3[] friendPos = new Vec3[FormationCatalog.MaxSlots + 1], friendFwd = new Vec3[FormationCatalog.MaxSlots + 1];

        // The player and every other airborne wingman, for the cover bonus in Spread.
        private int Friends(WingMember self)
        {
            int n = 0;
            Aircraft p = Player;
            if (p != null)
            {
                friendPos[n] = p.GlobalPosition().ToVec3();
                friendFwd[n++] = p.transform.forward.ToVec3();
            }
            foreach (WingMember o in Members)
            {
                if (ReferenceEquals(o, self) || o.Released || !o.Alive || o.OnGround || n >= friendPos.Length) continue;
                friendPos[n] = o.Aircraft.GlobalPosition().ToVec3();
                friendFwd[n++] = o.Aircraft.transform.forward.ToVec3();
            }
            return n;
        }

        private bool MenacesFriend(Aircraft hostile, Vec3 at, int friends)
        {
            Vec3 fwd = hostile.transform.forward.ToVec3();
            for (int i = 0; i < friends; i++)
                if (AirTactics.Menaces(at - friendPos[i], friendFwd[i], fwd)) return true;
            return false;
        }
    }
}
