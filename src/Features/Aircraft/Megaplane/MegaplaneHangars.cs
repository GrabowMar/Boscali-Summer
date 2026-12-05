using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneHangars
    {
        internal const float AirStartHeight = 1500f;
        internal const float NearViewClip = .2f;

        internal static void Include(Hangar hangar)
        {
            AircraftDefinition mega = MegaplaneTemplate.Definition;
            if (hangar == null || mega == null) return;
            MegaplaneStores.CompletePreset(mega);
            AircraftDefinition[] aircraft = hangar.availableAircraft;
            if (aircraft == null || aircraft.Contains(mega) || !aircraft.Any(IsDarkreach)) return;
            var expanded = new AircraftDefinition[aircraft.Length + 1];
            Array.Copy(aircraft, expanded, aircraft.Length);
            expanded[aircraft.Length] = mega;
            hangar.availableAircraft = expanded;
        }

        private static bool IsDarkreach(AircraftDefinition d) => d != null && (d.jsonKey == "Darkreach" || d.unitName == "SFB-81 Darkreach");
    }

    [HarmonyPatch]
    internal static class MegaplaneHangarAvailabilityPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.GetAvailableAircraft));
            yield return AccessTools.Method(typeof(Hangar), nameof(Hangar.CanSpawnAircraft));
        }

        [HarmonyAfter("com.marci.boscalisummer.module.skylark")]
        private static void Prefix(Hangar __instance) => MegaplaneHangars.Include(__instance);
    }

    // BOTE AircraftSelectionMenuPatches.SpawnPreview: the Groza does not fit on an airbase's selection pad, so it is
    // previewed on a temporary pad far from the base, and the camera is brought back for the next aircraft.
    [HarmonyPatch]
    internal static class MegaplanePreviewPatch
    {
        private static bool displaced;

        internal static void ClearDisplaced() => displaced = false;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AircraftSelectionMenu), "SpawnPreview");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AircraftSelectionMenu __instance, out (Transform Pad, GameObject Temp) __state)
        {
            __state = default;
            try
            {
                Airbase airbase = __instance.airbase;
                if (airbase == null) return;
                int index = __instance.selectionIndex;
                AircraftDefinition selected = index >= 0 && index < __instance.aircraftSelection.Count ? __instance.aircraftSelection[index] : null;
                if (selected == null || selected.jsonKey != MegaplaneTemplate.Key)
                {
                    if (displaced) SceneSingleton<CameraStateManager>.i.FocusAirbase(airbase, false);
                    displaced = false;
                    return;
                }
                var temp = new GameObject("BS_GrozaPreviewPad") { layer = PhysicsLayers.Statics };
                GlobalPosition padPos = airbase.aircraftSelectionTransform.GlobalPosition();
                padPos.y = Mathf.Max(padPos.y, 0f) + 2500f;
                temp.transform.SetPositionAndRotation(padPos.ToLocalPosition(), airbase.aircraftSelectionTransform.rotation);
                BoxCollider pad = temp.AddComponent<BoxCollider>();
                pad.isTrigger = true;
                pad.size = new Vector3(400f, 1f, 400f);
                __state = (airbase.aircraftSelectionTransform, temp);
                airbase.aircraftSelectionTransform = temp.transform;
                displaced = true;
                SceneSingleton<CameraStateManager>.i.FocusAirbase(airbase, false);
            }
            catch (Exception e) { BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Megaplane.Preview", e); }
        }

        private static void Postfix(AircraftSelectionMenu __instance, (Transform Pad, GameObject Temp) __state)
        {
            if (__state.Temp == null) return;
            __instance.airbase.aircraftSelectionTransform = __state.Pad;
            // The temporary pad is a trigger over open sea: nothing holds the airframe up, so it sank into the water.
            // Pin it at its spawnOffset height instead (the preview is local-only and destroyed on the next pick).
            Aircraft preview = __instance.previewAircraft;
            if (preview != null)
                foreach (Rigidbody rb in preview.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
            UnityEngine.Object.Destroy(__state.Temp);
        }
    }

    [HarmonyPatch(typeof(AircraftSelectionMenu), "HideSelection")]
    internal static class MegaplaneHideSelectionPatch
    {
        private static void Postfix() => MegaplanePreviewPatch.ClearDisplaced();
    }

    // AircraftSelectionMenu.OnDestroy unconditionally resets mainCamera.nearClipPlane to 1 m at end-of-frame.
    // Because the Groza air-start spawns synchronously inside RequestSpawnAtAirbase before HideSelection destroys
    // the menu, OnDestroy runs after CameraCockpitState.EnterState (0.2 m) and slices the Layer-0 flight-deck roof.
    [HarmonyPatch(typeof(AircraftSelectionMenu), "OnDestroy")]
    internal static class MegaplaneSelectionDestroyPatch
    {
        private static void Postfix()
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null || cam.mainCamera == null) return;
            if (cam.currentState == cam.cockpitState || cam.currentState == cam.chaseState)
                cam.mainCamera.nearClipPlane = MegaplaneHangars.NearViewClip;
        }
    }

    [HarmonyPatch(typeof(Hangar), "SpawnAircraft")]
    internal static class MegaplaneHangarAirStartPatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.gamemodes")]
        private static bool Prefix(Hangar __instance, NuclearOption.Networking.Player player, AircraftDefinition definition, Loadout loadout, float fuelLevel,
            LiveryKey livery, Transform ___spawnTransform, ref GameObject ___spawnedObject, bool __runOriginal)
        {
            if (!__runOriginal || definition == null || definition.jsonKey != MegaplaneTemplate.Key) return true;
            MegaplanePreviewPatch.ClearDisplaced();
            Transform at = ___spawnTransform != null ? ___spawnTransform : __instance.transform;
            Vector3 forward = Vector3.ProjectOnPlane(at.forward, Vector3.up);
            Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward, Vector3.up);

            GlobalPosition spawnGlobal = at.GlobalPosition();
            spawnGlobal.y = Mathf.Max(spawnGlobal.y, 0f) + MegaplaneHangars.AirStartHeight;
            if (player != null && player.IsLocalPlayer && FloatingOrigin.Instance != null)
                FloatingOrigin.Instance.OriginShift(spawnGlobal.ToLocalPosition());
            float speed = (MegaplaneFlight.MinSpeed + MegaplaneFlight.MaxSpeed) * .5f;
            Aircraft aircraft = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, definition.unitPrefab, loadout, fuelLevel, livery,
                spawnGlobal, rotation, rotation * Vector3.forward * speed, null, __instance.attachedUnit.NetworkHQ, null, 1f, .5f);
            if (aircraft == null) return false;
            if (loadout == null) aircraft.Networkloadout = aircraft.weaponManager.SelectAIAircraftWeapons(__instance.parentAirbase);
            ___spawnedObject = aircraft.gameObject;
            return false;
        }
    }
}
