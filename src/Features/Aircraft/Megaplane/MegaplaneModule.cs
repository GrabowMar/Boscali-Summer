using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SceneLoading;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("megaplane", "KY-44 Groza");
        public Type[] PatchTypes => new[] { typeof(MegaplaneBlueprinterPatch), typeof(MegaplaneEncyclopediaPatch), typeof(MegaplaneAeroInitializePatch), typeof(MegaplanePhysicsLodPatch), typeof(MegaplaneFilterPatch), typeof(MegaplaneTurretPatch), typeof(MegaplaneLoadoutPatch), typeof(MegaplaneSavedLoadoutPatch), typeof(MegaplaneCargoStationPatch), typeof(MegaplaneCargoReleasePatch), typeof(MegaplaneHangarAvailabilityPatch), typeof(MegaplaneHangarAirStartPatch), typeof(MegaplaneBatteryFirePatch), typeof(MegaplaneBatteryAimPatch), typeof(MegaplaneBatterySafetyPatch), typeof(MegaplaneBatteryBulletPatch), typeof(MegaplaneBatteryVolleyPatch), typeof(MegaplaneAiLoadoutPatch), typeof(MegaplanePreviewPatch), typeof(MegaplaneHideSelectionPatch), typeof(MegaplaneSelectionDestroyPatch), typeof(MegaplaneSiloSelectPatch), typeof(MegaplaneSiloFirePatch), typeof(MegaplaneSelfHitPatch), typeof(MegaplaneMassPatch), typeof(MegaplaneStatusInitializePatch) };
        public void Install(ModuleContext context)
        {
            MegaplaneSettings.Current = context.Settings.Megaplane;
            MapLoadPatch.WrapResult = MegaplaneClientMapReady.WaitIfNeeded;
            context.OnTeardown(() => MapLoadPatch.WrapResult = null);
            context.AddService<ICarrierBayControl>(new MegaplaneBayControls());
            if (!GameManager.IsHeadless) context.AddSceneService<MegaplaneOperationsHud>(57);
            MegaplaneNet.Ensure();
        }

        internal static bool Is(Unit unit) => unit != null && unit.definition != null && unit.definition.jsonKey == MegaplaneTemplate.Key;
    }

    [HarmonyPatch]
    internal static class MegaplaneBlueprinterPatch
    {
        private static readonly Type Entry = AccessTools.TypeByName("Blueprinter.LoadedBundle");
        internal static System.Reflection.MethodBase TargetMethod() => Entry?.Assembly.GetType("Blueprinter.Ops.EncyclopediaLoader")?.GetMethod("Load",
            new[] { typeof(Encyclopedia), typeof(System.Collections.Generic.IReadOnlyList<>).MakeGenericType(Entry) });
        internal static bool Available => TargetMethod() != null;
        private static bool Prepare() => Available;

        [HarmonyAfter("com.marci.boscalisummer.module.skylark")]
        private static void Postfix(Encyclopedia __0) => MegaplaneTemplate.Register(__0);
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
    internal static class MegaplaneEncyclopediaPatch
    {
        private static void Prefix(Encyclopedia __instance)
        {
            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == MegaplaneTemplate.Key);
            __instance.weaponMounts.RemoveAll(MegaplaneStores.IsSpecialMount);
        }

        [HarmonyAfter("com.marci.boscalisummer.module.sea-content", "com.marci.boscalisummer.module.skylark")]
        private static void Postfix(Encyclopedia __instance)
        {
            if (MegaplaneTemplate.Definition != null || !MegaplaneBlueprinterPatch.Available) MegaplaneTemplate.Register(__instance);
        }
    }

    internal static class MegaplaneClientMapReady
    {
        private static bool Registered => Encyclopedia.Lookup != null && Encyclopedia.Lookup.ContainsKey(MegaplaneTemplate.Key);

        internal static UniTask<MapLoader.LoadResult> WaitIfNeeded(UniTask<MapLoader.LoadResult> loading)
        {
            NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
            if (manager != null && manager.Client != null && manager.Client.Active && (manager.Server == null || !manager.Server.Active) && MegaplaneBlueprinterPatch.Available && !Registered)
                return WaitForCatalogue(loading, manager);
            return loading;
        }

        private static async UniTask<MapLoader.LoadResult> WaitForCatalogue(UniTask<MapLoader.LoadResult> loading, NetworkManagerNuclearOption manager)
        {
            MapLoader.LoadResult result = await loading;
            if (result != MapLoader.LoadResult.ChangedScene && result != MapLoader.LoadResult.ChangedWorldPrefab && result != MapLoader.LoadResult.AlreadyLoaded)
                return result;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (manager != null && manager.Client.Active && !Registered && Time.realtimeSinceStartup < deadline)
                await UniTask.Yield();
            if (manager != null && manager.Client.Active && !Registered)
                Debug.LogWarning("[Megaplane] Groza catalogue did not register before the map-load deadline. Continuing the native connection.");
            return result;
        }
    }

    [HarmonyPatch(typeof(AeroPart), "AeroPart_OnInitialize")]
    internal static class MegaplaneAeroInitializePatch
    {
        private static void Prefix(AeroPart __instance, ref Vector3 ___collisionSize, ref Vector3 ___centerOfLift)
        {
            if (!MegaplaneModule.Is(__instance.parentUnit)) return;
            var bounds = new Bounds(__instance.transform.position, Vector3.one * .02f);
            foreach (MegaplaneHitbox h in __instance.parentUnit.GetComponentsInChildren<MegaplaneHitbox>(true))
                if (h.Owner == __instance) bounds.Encapsulate(h.GetComponent<Collider>().bounds);
            ___collisionSize = Vector3.Max(bounds.extents, Vector3.one * .01f);
            ___centerOfLift = Vector3.zero;
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    internal static class MegaplanePhysicsLodPatch
    {
        private static bool Prefix(Aircraft __instance)
        {
            if (!MegaplaneModule.Is(__instance)) return !MegaplaneCapture.FlyingCapture(__instance);
            __instance.simplePhysics = true;
            Rigidbody rb = __instance.GetComponent<Rigidbody>();
            rb.mass = __instance.definition.mass;
            rb.ResetCenterOfMass();
            rb.ResetInertiaTensor();
            return false;
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class MegaplaneFilterPatch
    {
        private static bool Prefix(Aircraft __instance) => !MegaplaneModule.Is(__instance);
    }
}
