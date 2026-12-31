using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirage;
using NuclearOption.Jobs;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

/// <summary>
/// Game patches that make PMC and Pirates work as extra factions: headquarters, joining players, map icons, radar and
/// mission editor, and that keep sides at peace from detecting each other.
/// </summary>
internal static class PmcPatches
{
    internal static readonly Type[] All =
    {
        typeof(SpawnSceneObjectsPatch), typeof(SetMissionPatch), typeof(StartMissionPatch), typeof(EditorSpawnPatch),
        typeof(FactionFromNamePatch), typeof(HqFromNamePatch), typeof(HqFromFactionPatch), typeof(RegisterFactionPatch),
        typeof(HqUpdatePatch), typeof(SetupAirbaseFactionsPatch), typeof(RegisterUnitPatch), typeof(RemoveUnitPatch),
        typeof(MunitionCostPatch), typeof(GenerateMapPatch), typeof(SavedUnitPatch), typeof(EditorUnitColorPatch),
        typeof(DetectTargetPatch), typeof(TrackingPatch), typeof(RadarCheckPatch), typeof(RadarReturnPatch), typeof(RequestRearmPatch), typeof(RearmerPatch), typeof(ForgetAtPeacePatch),
        typeof(SpawnHandlerPatch), typeof(ClientAirbasePatch)
    };

    private static bool AtPeace(FactionHQ a, FactionHQ b) =>
        a != null && b != null && a != b && a.faction != null && b.faction != null && FactionPeace.Between(a.faction.factionName, b.faction.factionName);

    // 0.35's Mirage added a filtered overload; the parameterless one still runs last on every map load.
    [HarmonyPatch(typeof(ServerObjectManager), "SpawnSceneObjects", new Type[0])]
    internal static class SpawnSceneObjectsPatch
    {
        [HarmonyPostfix]
        private static void After(ServerObjectManager __instance)
        {
            try
            {
                ExtraSides.Som = __instance;
                foreach (ExtraSide side in ExtraSides.All)
                    if (side.Wanted(MissionManager.CurrentMission)) side.Ensure();
            }
            catch (Exception e) { PatchGuard.Report("PmcSpawnScene", e); }
        }
    }

    [HarmonyPatch(typeof(MissionManager), "SetMission")]
    internal static class SetMissionPatch
    {
        [HarmonyPostfix]
        private static void After()
        {
            try
            {
                // A joined player's spawned HQ stays, whatever their copy of the mission lists.
                foreach (ExtraSide side in ExtraSides.All)
                    if (!side.Wanted(MissionManager.CurrentMission) && (GameAccess.IsServer() || side.Hq == null)) side.Forget();
            }
            catch (Exception e) { PatchGuard.Report("PmcSetMission", e); }
        }
    }

    [HarmonyPatch(typeof(MissionManager), "StartMission")]
    internal static class StartMissionPatch
    {
        [HarmonyPrefix]
        private static void Before()
        {
            try
            {
                foreach (ExtraSide side in ExtraSides.All)
                    if (side.Wanted(MissionManager.CurrentMission)) side.Ensure();
            }
            catch (Exception e) { PatchGuard.Report("PmcStartMission", e); }
        }
    }

    [HarmonyPatch(typeof(Spawner), "SpawnFromMissionInEditor")]
    internal static class EditorSpawnPatch
    {
        [HarmonyPrefix]
        private static void Before()
        {
            try
            {
                NuclearOption.SavedMission.Mission mission = MissionManager.CurrentMission;
                ExtraSide pmc = ExtraSides.Pmc;
                if (pmc == null || pmc.Faction == null || mission == null) return;
                if (!mission.TryGetFaction(pmc.Key, out _)) mission.factions.Add(new MissionFaction(pmc.Key));
                pmc.Ensure();
            }
            catch (Exception e) { PatchGuard.Report("PmcEditorSpawn", e); }
        }
    }

    [HarmonyPatch(typeof(FactionRegistry), nameof(FactionRegistry.FactionFromName))]
    internal static class FactionFromNamePatch
    {
        [HarmonyPostfix]
        private static void After(string factionName, ref Faction __result)
        {
            if (__result != null) return;
            ExtraSide side = ExtraSides.Named(factionName);
            if (side != null && side.Hq != null) __result = side.Faction;
        }
    }

    [HarmonyPatch(typeof(FactionRegistry), nameof(FactionRegistry.HqFromName))]
    internal static class HqFromNamePatch
    {
        [HarmonyPrefix]
        private static bool Before(string factionName, ref FactionHQ __result)
        {
            ExtraSide side = ExtraSides.Named(factionName);
            if (side == null) return true;
            __result = side.Hq;
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionRegistry), nameof(FactionRegistry.HQFromFaction))]
    internal static class HqFromFactionPatch
    {
        [HarmonyPrefix]
        private static bool Before(Faction faction, ref FactionHQ __result)
        {
            ExtraSide side = ExtraSides.Of(faction);
            if (side == null) return true;
            __result = side.Hq;
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionRegistry), nameof(FactionRegistry.RegisterFaction))]
    internal static class RegisterFactionPatch
    {
        [HarmonyPostfix]
        private static void After(Faction faction)
        {
            if (ExtraSides.Of(faction) != null) FactionRegistry.HQLookup.Remove(faction);
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "Update")]
    internal static class HqUpdatePatch
    {
        [HarmonyPrefix]
        private static bool Before(FactionHQ __instance) => !ExtraSides.AnyHq || ExtraSides.Of(__instance) == null || __instance.aircraftThreatTracker != null;
    }

    [HarmonyPatch(typeof(FactionHQ), "SetupAirbaseFactions")]
    internal static class SetupAirbaseFactionsPatch
    {
        [HarmonyPrefix]
        private static bool Before(FactionHQ __instance) => !ExtraSides.AnyHq || ExtraSides.Of(__instance) == null || !GameAccess.IsServer();
    }

    // Each connection registers its prefabs anew; a joined player then builds the extra HQs the host spawns.
    [HarmonyPatch]
    internal static class SpawnHandlerPatch
    {
        private static bool Prepare() => TargetMethod() != null;

        private static MethodBase TargetMethod() => GameRefs.NativeCore.NetworkManagerRegisterPrefabs;

        [HarmonyPostfix]
        private static void After(NetworkManagerNuclearOption __instance)
        {
            try
            {
                ClientObjectManager objects = __instance.ClientObjectManager;
                foreach (ExtraSide side in ExtraSides.All)
                {
                    objects.UnregisterSpawnHandler(side.SpawnHash);
                    objects.RegisterSpawnHandler(side.SpawnHash, (SpawnHandlerDelegate)(_ => side.ClientSpawn()), side.ClientUnspawn);
                }
            }
            catch (Exception e) { PatchGuard.Report("PmcSpawnHandler", e); }
        }
    }

    // The game looks a joined player's airbase sides up in HQLookup, which the extra sides are kept out of.
    [HarmonyPatch(typeof(Airbase), "OnStartClientOnly")]
    internal static class ClientAirbasePatch
    {
        [HarmonyPostfix]
        private static void After(Airbase __instance)
        {
            if (GameAccess.IsServer()) return;
            try
            {
                foreach (ExtraSide side in ExtraSides.All)
                    if (side.Hq != null && side.Hq.ContainsAirbase(__instance)) __instance.SetFactionWithoutEvent(side.Hq, false);
            }
            catch (Exception e) { PatchGuard.Report("PmcClientAirbase", e); }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "RegisterFactionUnit")]
    internal static class RegisterUnitPatch
    {
        [HarmonyPrefix]
        private static bool Before(FactionHQ __instance, Unit unit)
        {
            ExtraSide side = ExtraSides.Of(__instance);
            if (side == null || unit == null) return true;
            side.UnitIds.Add(unit.GetInstanceID());
            side.UnitPids.Add(unit.persistentID);

            try { __instance.DisplayFactionUnit(unit.persistentID); }
            catch (Exception e) { PatchGuard.Report("PmcRegisterUnit", e); }
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "RemoveFactionUnit")]
    internal static class RemoveUnitPatch
    {
        [HarmonyPrefix]
        private static bool Before(FactionHQ __instance, Unit unit)
        {
            ExtraSide side = ExtraSides.Of(__instance);
            if (side == null || unit == null) return true;
            side.UnitIds.Remove(unit.GetInstanceID());
            side.UnitPids.Remove(unit.persistentID);
            return false;
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.RequestRearm))]
    internal static class RequestRearmPatch
    {
        [HarmonyPrefix]
        private static bool Before(Unit __instance) => !ExtraSides.AnyHq || __instance == null || ExtraSides.Of(__instance.NetworkHQ) == null;
    }

    [HarmonyPatch]
    internal static class RearmerPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            if (GameRefs.NativeCore.RearmerOnInitialize != null) yield return GameRefs.NativeCore.RearmerOnInitialize;
            if (GameRefs.NativeCore.RearmerOnUnitDisabled != null) yield return GameRefs.NativeCore.RearmerOnUnitDisabled;
            if (GameRefs.NativeCore.RearmerOnChangeFaction != null) yield return GameRefs.NativeCore.RearmerOnChangeFaction;
        }

        [HarmonyPrefix]
        private static bool Before(Rearmer __instance) => !ExtraSides.AnyHq || __instance == null || __instance.attachedUnit == null || ExtraSides.Of(__instance.attachedUnit.NetworkHQ) == null;
    }

    [HarmonyPatch(typeof(MissionStatsTracker), "MunitionCost")]
    internal static class MunitionCostPatch
    {
        [HarmonyPrefix]
        private static bool Before(Unit unit) => !ExtraSides.AnyHq || unit == null || !ExtraSides.Holds(unit.GetInstanceID());
    }

    [HarmonyPatch(typeof(DynamicMap), "GenerateMap")]
    internal static class GenerateMapPatch
    {
        [HarmonyPostfix]
        private static void After(DynamicMap __instance, FactionHQ HQ)
        {
            if (!ExtraSides.AnyHq || HQ == null) return;
            try
            {
                foreach (ExtraSide side in ExtraSides.All)
                    if (side.Hq != null && side.UnitPids.Count > 0)
                        foreach (PersistentID id in side.UnitPids)
                            if (HQ == side.Hq || HQ.trackingDatabase.ContainsKey(id)) __instance.AddIcon(id);
            }
            catch (Exception e) { PatchGuard.Report("PmcGenerateMap", e); }
        }
    }

    [HarmonyPatch(typeof(SavedUnit), "AfterCreate")]
    internal static class SavedUnitPatch
    {
        [HarmonyPostfix]
        private static void After(SavedUnit __instance, Unit unit)
        {
            if (!ExtraSides.AnyHq || unit == null) return;
            for (int i = 0; i < ExtraSides.All.Length; i++)
            {
                ExtraSide side = ExtraSides.All[i];
                if (side.Hq != null && (side.Owns(unit.NetworkHQ) || side.UnitIds.Contains(unit.GetInstanceID()))) __instance.faction = side.Key;
            }
        }
    }

    [HarmonyPatch]
    internal static class EditorUnitColorPatch
    {
        private static bool Prepare() => GameRefs.EditorRefs.EditorCursorSetUnitColor != null;

        private static MethodBase TargetMethod() => GameRefs.EditorRefs.EditorCursorSetUnitColor;

        [HarmonyPrefix]
        private static void Before(Unit unit, ref Faction faction)
        {
            if (faction != null || unit == null) return;
            foreach (ExtraSide side in ExtraSides.All)
                if (side.Faction != null && (unit.SavedUnit?.faction == side.Key || side.Owns(unit.NetworkHQ))) faction = side.Faction;
        }
    }

    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class DetectTargetPatch
    {
        [HarmonyPrefix]
        private static bool Before(TargetDetector __instance, Unit target)
        {
            if (!FactionPeace.Any || target == null) return true;
            Unit own = __instance.GetAttachedUnit();
            return own == null || !AtPeace(own.NetworkHQ, target.NetworkHQ);
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo))]
    internal static class TrackingPatch
    {
        [HarmonyPrefix]
        private static bool Before(FactionHQ __instance, PersistentID id) =>
            !FactionPeace.Any || !(UnitRegistry.TryGetUnit(id, out Unit unit) && AtPeace(__instance, unit.NetworkHQ));
    }

    [HarmonyPatch(typeof(FactionHQ), "HQ_OnUnitChangeFaction")]
    internal static class ForgetAtPeacePatch
    {
        [HarmonyPostfix]
        private static void After(FactionHQ __instance, Unit unit)
        {
            if (FactionPeace.Any && unit != null && AtPeace(__instance, unit.NetworkHQ)) __instance.DeregisterTrackedUnit(unit);
        }
    }

    [HarmonyPatch(typeof(Radar), "RadarCheck")]
    internal static class RadarCheckPatch
    {
        [HarmonyPostfix]
        private static void After(Radar __instance)
        {
            if (!ExtraSides.AnyHq || __instance == null) return;
            try
            {
                Unit own = __instance.GetAttachedUnit();
                UnityEngine.Transform scanner = __instance.GetScanPoint();
                if (own == null || scanner == null) return;
                GlobalPosition at = scanner.GlobalPosition();
                float range = __instance.RadarParameters.maxRange * 2f, cone = __instance.radarCone;
                for (int i = 0; i < ExtraSides.All.Length; i++)
                {
                    ExtraSide side = ExtraSides.All[i];
                    if (side.Hq == null || side.UnitPids.Count == 0 || side.Hq == own.NetworkHQ || AtPeace(own.NetworkHQ, side.Hq)) continue;
                    foreach (PersistentID id in side.UnitPids)
                        if (UnitRegistry.TryGetUnit(id, out Unit unit) && unit is IRadarReturn radarReturn && FastMath.InRange(unit.GlobalPosition(), at, range) &&
                            (!(cone > 0f) || !(UnityEngine.Vector3.Angle(unit.transform.position - scanner.position, scanner.forward) > cone)))
                            DetectorManager.RequestRadarCheck(__instance, unit, radarReturn);
                }
            }
            catch (Exception e) { PatchGuard.Report("PmcRadarCheck", e); }
        }
    }

    [HarmonyPatch(typeof(Radar), nameof(Radar.CanSeeRadarReturn))]
    internal static class RadarReturnPatch
    {
        [HarmonyPrefix]
        private static bool Before(Radar __instance, IRadarReturn radarReturn, ref bool __result)
        {
            if (!FactionPeace.Any || !(radarReturn is Unit target)) return true;
            Unit own = __instance.GetAttachedUnit();
            if (own == null || !AtPeace(own.NetworkHQ, target.NetworkHQ)) return true;
            __result = false;
            return false;
        }
    }
}
