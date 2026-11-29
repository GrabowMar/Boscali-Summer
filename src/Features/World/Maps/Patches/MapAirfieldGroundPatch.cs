using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Maps.Runtime;

namespace BoscaliSummer.Features.Maps.Patches
{
    // Server only: SpawnBuilding runs on the host, and only the host spawns aircraft from Hangar.spawnTransform.
    // Revetment spawn points sit ~1.5 m under the building base, and the baked terrain can rise above pad height,
    // so on our maps each airbase hangar's spawn point is lifted onto the ground under it. The building stays put.
    [HarmonyPatch]
    internal static class MapAirfieldGroundPatch
    {
        private const float CastAbove = 30f;
        private const float CastLength = 40f;
        private const float MinLift = 0.02f;
        private const float MaxLift = 6f;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnBuilding));
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Building __result, Airbase airbase)
        {
            try
            {
                if (__result == null || airbase == null || MapCatalog.Loaded() == null) return;
                Hangar[] hangars = __result.GetComponentsInChildren<Hangar>(true);
                if (hangars.Length == 0) return;
                Physics.SyncTransforms();
                Transform root = __result.transform;
                float lifted = 0f;
                foreach (Hangar hangar in hangars)
                {
                    Transform spawn = hangar.GetSpawnTransform();
                    if (spawn == null || spawn == root) continue;
                    Vector3 at = spawn.position;
                    float ground = float.NegativeInfinity;
                    foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * CastAbove, Vector3.down, CastLength, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                        if (!hit.collider.transform.IsChildOf(root) && hit.point.y > ground) ground = hit.point.y;
                    float lift = ground - at.y;
                    if (lift <= MinLift || lift >= MaxLift) continue;
                    spawn.position = new Vector3(at.x, ground, at.z);
                    // The spawn point may carry meshes/colliders (doors, the Hangar itself); keep those planted.
                    foreach (Transform child in spawn) child.position -= Vector3.up * lift;
                    lifted = Mathf.Max(lifted, lift);
                }
                if (lifted > 0f)
                    MapCatalog.Log?.LogInfo("[Maps] " + __result.name + ": hangar spawn raised " + lifted.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m to the ground");
            }
            catch (Exception e) { PatchGuard.Report("Maps.AirfieldGround", e); }
        }
    }
}
