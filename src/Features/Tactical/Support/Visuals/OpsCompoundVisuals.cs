using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class OpsCompoundVisuals : MonoBehaviour, ISceneService
    {
        private const float ScanInterval = 2f;
        private const int ScanCap = 4096;

        private static readonly string[][] Kinds =
        {
            new[] { SupportNaming.Prefix + "Uplink:", "uplink" },
            new[] { SupportNaming.Prefix + "Cyber:Center:", "center" },
            new[] { SupportNaming.Prefix + "Cyber:Truck:", "truck" },
            new[] { SupportNaming.Prefix + "Cyber:Camp:", "camp" },
            new[] { SupportNaming.Prefix + "Cyber:Launcher:", "launcher" },
        };

        private sealed class Dressed
        {
            public GameObject Model;
            public readonly List<Renderer> Hidden = new List<Renderer>(16);
        }

        private readonly Dictionary<Unit, Dressed> dressed = new Dictionary<Unit, Dressed>();
        private readonly List<Unit> scratch = new List<Unit>();
        private float nextScan;
        private int prewarmKind;
        private static int prewarmedModels, missionBuiltModels;

        private static readonly Dictionary<string, KeyValuePair<Mesh, Material[]>> models = new Dictionary<string, KeyValuePair<Mesh, Material[]>>();

        public void ResetForScene()
        {
            foreach (var pair in dressed) Undress(pair.Value);
            dressed.Clear();
            nextScan = 0f;
        }

        private void OnDestroy()
        {
            ResetForScene();
            if (live == this) live = null;
        }

        private void Update()
        {
            if (Application.isBatchMode) return;
            PrewarmModels();
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;

            scratch.Clear();
            foreach (var pair in dressed)
                if (pair.Key == null || pair.Key.disabled) scratch.Add(pair.Key);
            foreach (Unit gone in scratch) { Undress(dressed[gone]); dressed.Remove(gone); }

            List<Unit> units = UnitRegistry.allUnits;
            if (units == null) return;
            for (int i = 0; i < units.Count && i < ScanCap; i++)
            {
                Unit unit = units[i];
                if (unit == null || unit.disabled || !(unit is GroundVehicle) || dressed.ContainsKey(unit)) continue;
                string name = unit.NetworkUniqueName;
                if (name == null || !name.StartsWith(SupportNaming.Prefix, StringComparison.Ordinal)) continue;
                for (int k = 0; k < Kinds.Length; k++)
                    if (name.StartsWith(Kinds[k][0], StringComparison.Ordinal)) { Dress(unit, Kinds[k][1]); break; }
            }
        }

        private void PrewarmModels()
        {
            if (MissionManager.IsRunning || GameManager.IsHeadless || prewarmKind >= Kinds.Length) return;
            string kind = Kinds[prewarmKind][1];
            if (models.ContainsKey(kind)) { prewarmKind++; return; }
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || !shader.isSupported) return;
            if (TryModel(kind, out _, out _)) prewarmedModels++;
            prewarmKind++;
        }

        private void Dress(Unit unit, string kind)
        {
            TryModel(kind, out Mesh mesh, out Material[] materials);
            var entry = new Dressed();
            dressed[unit] = entry;
            if (mesh == null) return;

            float ground = float.MaxValue;
            foreach (Renderer r in unit.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (r.enabled && r.gameObject.activeInHierarchy) ground = Mathf.Min(ground, r.bounds.min.y);
                if (r.forceRenderingOff) continue;
                r.forceRenderingOff = true;
                entry.Hidden.Add(r);
            }

            var model = new GameObject("OpsCompound_" + kind);
            model.transform.SetParent(unit.transform, false);

            if (ground < float.MaxValue) model.transform.localPosition = new Vector3(0f, ground - unit.transform.position.y, 0f);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            entry.Model = model;
        }

        private static void Undress(Dressed entry)
        {
            if (entry.Model != null) Destroy(entry.Model);
            foreach (Renderer r in entry.Hidden) if (r != null) r.forceRenderingOff = false;
            entry.Hidden.Clear();
        }

        private static OpsCompoundVisuals live;
        private void Awake() => live = this;

        public static Dictionary<string, object> Probe(Dictionary<string, object> args)
        {
            var rows = new List<object>();
            Unit framed = null;
            int want = args != null && args.TryGetValue("frame", out object f) ? Convert.ToInt32(f) : -1;
            if (live != null)
                foreach (var pair in live.dressed)
                {
                    if (pair.Key == null) continue;
                    if (rows.Count == want) framed = pair.Key;
                    DynamicMap map = SceneSingleton<DynamicMap>.i;
                    UnitMapIcon icon = null;
                    bool hasIcon = map != null && DynamicMap.TryGetMapIcon(pair.Key, out icon) && icon != null;
                    rows.Add(new Dictionary<string, object>
                    {
                        ["name"] = pair.Key.NetworkUniqueName,
                        ["model"] = pair.Value.Model != null ? pair.Value.Model.name : null,
                        ["hidden"] = pair.Value.Hidden.Count,
                        ["own"] = map != null && map.HQ == pair.Key.NetworkHQ,
                        ["icon"] = hasIcon,
                        ["iconShown"] = hasIcon && icon.gameObject.activeInHierarchy && icon.iconImage != null && icon.iconImage.enabled,
                        ["iconSize"] = pair.Key.definition != null ? pair.Key.definition.mapIconSize : -1f,
                    });
                }

            int controlIcons = 0, controlShown = 0;
            DynamicMap dm = SceneSingleton<DynamicMap>.i;
            if (dm != null && args != null && args.ContainsKey("openMap")) dm.Maximize();
            if (dm != null)
                foreach (MapIcon m in dm.mapIcons)
                {
                    if (!(m is UnitMapIcon u) || !(u.unit is GroundVehicle) || u.unit.NetworkHQ != dm.HQ || live != null && live.dressed.ContainsKey(u.unit)) continue;
                    controlIcons++;
                    if (u.gameObject.activeInHierarchy && u.iconImage != null && u.iconImage.enabled) controlShown++;
                }
            if (framed != null)
            {
                Vector3 center = framed.transform.position + Vector3.up * 2f;
                Vector3 eye = center + Quaternion.AngleAxis(140f, Vector3.up) * framed.transform.forward * 26f + Vector3.up * 16f;
                CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
                camera.SetCameraPosition(eye.ToGlobalPosition(), Quaternion.LookRotation(center - eye));
                camera.cameraVelocity = Vector3.zero;
                camera.allowInputs = false;
                camera.SetDesiredFoV(50f, 50f);
                if (SceneSingleton<DynamicMap>.i != null) SceneSingleton<DynamicMap>.i.Minimize();
            }
            return new Dictionary<string, object> { ["ok"] = true, ["count"] = rows.Count, ["dressed"] = rows,
                ["controlIcons"] = controlIcons, ["controlShown"] = controlShown,
                ["cachedModels"] = models.Count, ["prewarmedModels"] = prewarmedModels,
                ["missionBuiltModels"] = missionBuiltModels };
        }

        private static bool TryModel(string kind, out Mesh mesh, out Material[] materials)
        {
            if (models.TryGetValue(kind, out var cached)) { mesh = cached.Key; materials = cached.Value; return mesh != null; }
            mesh = null;
            materials = null;
            AssetBundle bundle = ModAssets.Bundle("BoscaliSummer.Support.ops-compounds.bundle", 32 << 20);
            GameObject prefab = bundle == null ? null : bundle.LoadAsset<GameObject>("OpsCompound_" + kind);
            if (prefab != null)
            {
                ModAssets.UseGameShaders(prefab);
                mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
                materials = prefab.GetComponent<MeshRenderer>().sharedMaterials;
                if (MissionManager.IsRunning) missionBuiltModels++;
            }
            else Plugin.Logger?.LogWarning("[Support.Compounds] " + kind + " model missing");
            models[kind] = new KeyValuePair<Mesh, Material[]>(mesh, materials);
            return mesh != null;
        }
    }
}
