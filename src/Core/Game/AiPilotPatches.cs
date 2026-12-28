using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Game;

/// <summary>Gives the game's own AI pilots the habits of their tier: how they defend, when they shoot, how they work as a pair.</summary>
internal static class AiPilotPatches
{
    internal static readonly Type[] PatchTypes =
    {
        typeof(ChooseEvadeModePatch), typeof(RunEvadeModePatch), typeof(HeloCountermeasuresPatch), typeof(FlightStatePatch),
        typeof(HoldLongShotPatch), typeof(FlyOffNosePatch), typeof(KeepFlaresPatch)
    };

    private const float FireGap = 2.5f, HoldRecheck = 0.5f;   // the game's own pause between missiles; how soon to look again

    // AiEvasion picks the threat and works the countermeasures.
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.ChooseEvadeMode))]
    private static class ChooseEvadeModePatch
    {
        private static bool Prefix(AIPilotCombatModes __instance) => PilotTierState.Of(__instance.aircraft) == null;
    }

    [HarmonyPatch(typeof(AIHeloCombatState), nameof(AIHeloCombatState.Countermeasures))]
    private static class HeloCountermeasuresPatch
    {
        private static bool Prefix(AIHeloCombatState __instance) => PilotTierState.Of(__instance.aircraft) == null;
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.RunEvadeMode))]
    private static class RunEvadeModePatch
    {
        private static bool Prefix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
        {
            TierPilot p = PilotTierState.Of(__instance.aircraft);
            if (p == null) return true;
            try { AiEvasion.FlyPlane(__instance, p, ref evadeDestination); }
            catch (Exception ex)
            {
                evadeDestination = __instance.destination;
                PatchGuard.Report("AiPilot.FlyPlane", ex);
            }
            return false;
        }
    }

    /// <summary>The states that only fly somewhere: helicopters, transports, and everyone on the way home.</summary>
    [HarmonyPatch]
    private static class FlightStatePatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => GameRefs.LobotomyRefs.AiFlightStates;

        // After the war's formation followers, which skip the game's step themselves.
        [HarmonyPriority(Priority.Low)]
        private static bool Prefix(PilotBaseState __instance, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            TierPilot p = PilotTierState.Of(__instance.aircraft);
            if (p == null) return true;
            bool rotary = __instance is AIHeloCombatState || __instance is AIHeloTransportState || __instance is AIHeloLandingState;
            try { return !AiEvasion.Fly(__instance.aircraft, p, rotary); }
            catch (Exception ex)
            {
                PatchGuard.Report("AiPilot.Fly", ex);
                return true;
            }
        }
    }

    /// <summary>A missile at the edge of its range is wasted on a fighter that can turn; wait for one that hits.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.UseMissiles))]
    private static class HoldLongShotPatch
    {
        private static void Prefix(AIPilotCombatModes __instance, bool checkMode)
        {
            AIPilotCombatModes ai = __instance;
            float now = Time.timeSinceLevelLoad;
            if (checkMode || now - ai.lastFiredTime <= FireGap || ai.currentWeaponInfo == null) return;
            if (!(ai.currentTarget is Aircraft target) || target == null) return;
            TierPilot p = PilotTierState.Of(ai.aircraft);
            if (p == null) return;
            float aspect = AirTactics.AspectDeg(ai.targetVector.ToVec3(), Velocity(target));
            float range = AirTactics.ShotRange(ai.currentWeaponInfo.targetRequirements.maxRange, aspect);
            if (ai.targetDist > range * PilotTiers.Profile(p.Tier).ShotShare) ai.lastFiredTime = now - FireGap + HoldRecheck;
        }
    }

    /// <summary>Two on one bandit come at it from two sides; one with a missile out turns aside while it flies.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.FlyToTarget))]
    private static class FlyOffNosePatch
    {
        private static void Postfix(AIPilotCombatModes __instance, bool checkMode)
        {
            AIPilotCombatModes ai = __instance;
            if (!checkMode || ai.attackMode != AIPilotCombatModes.AttackMode.FlyingToTarget || ai.currentTargetTracking == null) return;
            if (!(ai.currentTarget is Aircraft target) || target == null) return;
            Aircraft a = ai.aircraft;
            if (PilotTierState.Of(a) == null) return;
            try
            {
                Vec3 vel = Velocity(target);
                GlobalPosition own = a.GlobalPosition();
                bool paired = false;
                float otherAspect = float.MaxValue;
                Vec3 fromOther = default;
                foreach (Aircraft o in UnitRegistry.allAircraft)
                {
                    if (o == null || o == a || o.disabled || o.NetworkHQ != a.NetworkHQ || !ReferenceEquals(TargetOf(o), target)) continue;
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
                ai.destination = own + AirTactics.OffsetToward(line, deg, paired ? fromOther : a.transform.forward.ToVec3()).ToUnity();
            }
            catch (Exception ex) { PatchGuard.Report("AiPilot.FlyOffNose", ex); }
        }
    }

    /// <summary>The game's pilot drops flares every second near anything that shoots, though they only fool a missile already in the air.</summary>
    [HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.PopFlares))]
    private static class KeepFlaresPatch
    {
        private static bool Prefix(CountermeasureManager __instance) =>
            PilotTierState.Of(__instance.aircraft) is not { Tier: > PilotTier.Novice };
    }

    private static Unit TargetOf(Aircraft o) =>
        o.pilots.Length > 0 && o.pilots[0] != null && o.pilots[0].currentState is AIPilotCombatModes ai ? ai.currentTarget : null;

    private static Vec3 Velocity(Unit unit) => unit.rb != null ? unit.rb.linearVelocity.ToVec3() : Vec3.Zero;
}
