using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Maps.Runtime;

namespace BoscaliSummer.Features.Maps.Patches
{
    // Revetment spawn points sit ~1.5 m under the building base, and the baked terrain can rise above pad height, so on
    // our maps each building hangar gets a "bs_spawn_ground" point on the ground under its spawn point (the original
    // transform and its children, e.g. doors, stay put). Every peer computes it from the same static terrain: the server
    // in Hangar.OnStartServer, clients in Hangar.OnStartClient, because a remote client places its own copy of a hangar-spawned
    // aircraft at spawningHangar.GetSpawnTransform(). Clients finish MapLoader.Load before SceneReadyMessage, so the
    // terrain colliders exist before any building spawns there. Ships/carriers are skipped (only Building hangars).
    [HarmonyPatch]
    internal static class MapAirfieldGroundPatch
    {
        private const string GroundName = "bs_spawn_ground";
        private const float CastAbove = 30f;
        private const float CastLength = 40f;
        private const float MinLift = 0.02f;
        private const float MaxLift = 6f;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Hangar), "OnStartServer");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Hangar __instance)
        {
            try
            {
                if (__instance != null) LiftBuilding(__instance.GetComponentInParent<Building>());
            }
            catch (Exception e) { PatchGuard.Report("Maps.AirfieldGround", e); }
        }

        // Idempotent: a building whose hangars were already lifted (host runs both hooks) lifts and logs nothing.
        internal static void LiftBuilding(Building building)
        {
            if (building == null || MapCatalog.Loaded() == null) return;
            Hangar[] hangars = building.GetComponentsInChildren<Hangar>(true);
            if (hangars.Length == 0) return;
            // A client instantiates at the server's local (floating-origin) position; Building.OnStartClient snaps it to
            // startPosition, but its listener may fire after the Hangar's. Do the same snap first so we probe the right column.
            building.transform.position = building.startPosition.ToLocalPosition();
            Physics.SyncTransforms();
            float lifted = 0f;
            foreach (Hangar hangar in hangars) lifted = Mathf.Max(lifted, Lift(hangar, building.transform));
            if (lifted > 0f)
                MapCatalog.Log?.LogInfo("[Maps] " + building.name + ": hangar spawn raised " + lifted.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m to the ground");
        }

        private static float Lift(Hangar hangar, Transform root)
        {
            Transform spawn = hangar.spawnTransform;
            if (spawn == null || spawn == root || spawn.parent == null || spawn.name == GroundName) return 0f;
            Vector3 at = spawn.position;
            float ground = float.NegativeInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * CastAbove, Vector3.down, CastLength, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                if (!hit.collider.transform.IsChildOf(root) && hit.point.y > ground) ground = hit.point.y;
            float lift = ground - at.y;
            if (lift <= MinLift || lift >= MaxLift) return 0f;
            Transform point = new GameObject(GroundName).transform;
            point.SetParent(spawn.parent, false);
            point.SetPositionAndRotation(new Vector3(at.x, ground, at.z), spawn.rotation);
            hangar.spawnTransform = point;
            return lift;
        }
    }

    [HarmonyPatch]
    internal static class MapAirfieldGroundClientPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Hangar), "OnStartClient");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Hangar __instance)
        {
            try
            {
                if (__instance == null) return;
                MapAirfieldGroundPatch.LiftBuilding(__instance.GetComponentInParent<Building>());
            }
            catch (Exception e) { PatchGuard.Report("Maps.AirfieldGround", e); }
        }
    }
}
