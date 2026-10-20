using System;
using System.Collections.Generic;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Spooktober.Runtime;

namespace BoscaliSummer.Features.Spooktober.Patches
{
    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.TakeDamage))]
    internal static class FallenAcePartDamagePatch
    {
        private static bool Prefix(UnitPart __instance, ref float pierceDamage, ref float blastDamage, float amountAffected,
                                   ref float fireDamage, ref float impactDamage, PersistentID dealerID, bool ___criticalPart)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || ace == null || __instance == null) return true;
            try
            {
                if (__instance.parentUnit == ace)
                    return FallenAce.TakePartHit(__instance, ___criticalPart, ref pierceDamage, ref blastDamage, amountAffected, ref fireDamage, ref impactDamage);
                if (dealerID == ace.persistentID)
                    FallenAce.ScaleGunHit(__instance.GetArmorProperties(), ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage);
            }
            catch (Exception e) { PatchGuard.Report("Spooktober.AceTakeDamage", e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    internal static class FallenAcePilotDamagePatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static bool Prefix(Pilot __instance, ref float pierceDamage, ref float blastDamage, ref float fireDamage, ref float impactDamage,
                                   float ___hitPoints)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || ace == null || __instance == null || __instance.aircraft != ace || !ace.IsServer) return true;
            try { return FallenAce.TakePilotHit(___hitPoints, ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage); }
            catch (Exception e) { PatchGuard.Report("Spooktober.AcePilotDamage", e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeDamage))]
    internal static class FallenAcePilotGunPatch
    {
        private static void Prefix(Pilot __instance, ref float pierceDamage, ref float blastDamage, ref float fireDamage, ref float impactDamage,
                                   PersistentID dealerID)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || ace == null || __instance == null || dealerID != ace.persistentID || __instance.aircraft == ace) return;
            try { FallenAce.ScaleGunHit(__instance.GetArmorProperties(), ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage); }
            catch (Exception e) { PatchGuard.Report("Spooktober.AcePilotGun", e); }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class FallenAceEjectionPatch
    {
        private static bool Prefix(Aircraft __instance)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || __instance != ace || !ace.IsServer) return true;
            try { return !FallenAce.SkipEjection(ace); }
            catch (Exception e) { PatchGuard.Report("Spooktober.AceEjection", e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
    internal static class FallenAcePhantomPatch
    {
        private static void Prefix(Missile __instance, ref GlobalPosition aimPoint)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || ace == null || __instance == null || __instance.targetID != ace.persistentID) return;
            try { FallenAce.Aim(__instance, ref aimPoint); }
            catch (Exception e) { PatchGuard.Report("Spooktober.AcePhantom", e); }
        }
    }

    [HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
    internal static class FallenAceTargetPatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
        {
            Aircraft ace = FallenAce.Current;
            if (ReferenceEquals(ace, null) || searcher != ace) return;
            try { FallenAce.ChooseTarget(ace, stationList, ref __result); }
            catch (Exception e) { PatchGuard.Report("Spooktober.AceTarget", e); }
        }
    }
}
