using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Effects.Buildings
{
    [HarmonyPatch]
    internal static class BuildingDestructPatch
    {
        private sealed class DestructGeometry
        {
            public bool Valid;
            public MapBuilding Building;
            public GameObject Wreck;
            public DestructGeometry Previous;
            public int BuildingId;
            public bool TreeRow;
            public Vector3 ScarPosition;
            public GlobalPosition RuinPosition;
            public Vector2 HalfExtents;
            public List<RuinDebrisPool.FacadePiece> DestroyedFacade;
        }

        [System.ThreadStatic] private static DestructGeometry capturing;
        private static readonly FieldInfo DestroyedPrefab = AccessTools.Field(typeof(MapBuilding), "destroyedPrefab");

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "Destruct");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MapBuilding __instance, out DestructGeometry __state)
        {
            __state = null;
            if (__instance == null) return;

            if (__instance.name.IndexOf("TreeRow", System.StringComparison.OrdinalIgnoreCase) < 0)
                if (BuildingCarver.Instance != null) BuildingCarver.Instance.PrepareCollapse(__instance);
            __state = Capture(__instance);
            __state.Previous = capturing; capturing = __state;
        }

        private static void Postfix(DestructGeometry __state)
        {
            if (capturing == __state) capturing = __state?.Previous;
            if (__state == null || !__state.Valid) return;
            if (BuildingHitLedger.Instance != null) BuildingHitLedger.Instance.Forget(__state.BuildingId);
            if (__state.TreeRow)
            {
                if (BuildingHitLedger.Instance != null) BuildingHitLedger.Instance.StampTreeRowAsh(
                    __state.RuinPosition, __state.HalfExtents.x * 2f, __state.HalfExtents.y * 2f);
            }
            else
            {
                if (BuildingHitLedger.Instance != null) BuildingHitLedger.Instance.StampGroundScar(
                    __state.ScarPosition, __state.HalfExtents.x * 2f, __state.HalfExtents.y * 2f);
            }

            bool custom = !__state.TreeRow && BuildingCarver.Instance != null &&
                BuildingCarver.Instance.Collapse(__state.BuildingId, __state.Wreck, Time.timeSinceLevelLoad >= 10f);
            RuinAftermathManager manager = RuinAftermathManager.Instance;
            if (manager != null) manager.RegisterRuin(
                __state.RuinPosition, __state.HalfExtents, 0f,
                Time.timeSinceLevelLoad >= 10f, !custom);

            if (!custom && !__state.TreeRow && Time.timeSinceLevelLoad < 10f && __state.DestroyedFacade != null)
                if (manager != null) manager.AttachFacade(__state.RuinPosition, __state.DestroyedFacade, true);
        }

        private static System.Exception Finalizer(System.Exception __exception, DestructGeometry __state)
        { if (capturing == __state) capturing = __state?.Previous; return __exception; }
        private static void Remember(GameObject wreck, MapBuilding building)
        { if (capturing != null && capturing.Building == building) capturing.Wreck = wreck; }
        [HarmonyPatch]
        internal static class NativeRubbleCapture
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "SpawnDestroyedPrefab");
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                foreach (CodeInstruction instruction in instructions)
                {
                    yield return instruction;
                    if (!(instruction.operand is MethodInfo method) || method.DeclaringType != typeof(Object) ||
                        method.Name != "Instantiate" || !method.IsGenericMethod || method.GetGenericArguments()[0] != typeof(GameObject)) continue;
                    yield return new CodeInstruction(OpCodes.Dup);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BuildingDestructPatch), nameof(Remember)));
                }
            }
        }

        private static DestructGeometry Capture(MapBuilding building)
        {
            bool treeRow = building.name.IndexOf(
                "TreeRow", System.StringComparison.OrdinalIgnoreCase) >= 0;
            var geometry = new DestructGeometry
            {
                Valid = true, Building = building,
                BuildingId = building.GetInstanceID(),
                TreeRow = treeRow,
                DestroyedFacade = treeRow || Time.timeSinceLevelLoad >= 10f ? null : CaptureDestroyedPrefab(building)
            };
            float? street = BuildingCarver.Instance != null && BuildingCarver.Instance.TryStreetLevel(building, out float level)
                ? level : (float?)null;
            BuildingFootprint.Measure(building, street, out geometry.RuinPosition, out geometry.HalfExtents, out geometry.ScarPosition);
            return geometry;
        }

        private static List<RuinDebrisPool.FacadePiece> CaptureDestroyedPrefab(MapBuilding building)
        {
            GameObject prefab = DestroyedPrefab?.GetValue(building) as GameObject;
            if (prefab == null) return null;
            List<RuinDebrisPool.FacadePiece> pieces = RuinDebrisPool.CaptureFacade(prefab.transform);
            if (pieces.Count == 0) return null;
            Transform root = prefab.transform;
            Matrix4x4 toWorld = building.transform.localToWorldMatrix *
                Matrix4x4.TRS(root.localPosition, root.localRotation, root.localScale) * root.worldToLocalMatrix;
            for (int i = 0; i < pieces.Count; i++)
            {
                RuinDebrisPool.FacadePiece piece = pieces[i];
                Matrix4x4 pose = toWorld * Matrix4x4.TRS(piece.Position, piece.Rotation, piece.Scale);
                piece.Position = pose.GetColumn(3);
                piece.Rotation = pose.rotation;
                piece.Scale = pose.lossyScale;
                pieces[i] = piece;
            }
            return pieces;
        }
    }
}
