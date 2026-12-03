using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class SatelliteSky : MonoBehaviour, ISceneService
    {
        private const float DisplayRange = 60000f;
        private const float ApparentSize = 0.004f;
        private const float GlintSize = 0.0022f;
        private const float KillFlashSeconds = 6f;

        private static readonly Vector3[] Directions = { new Vector3(0.55f, 1.15f, -0.75f).normalized,
            new Vector3(-0.15f, 1.35f, -0.6f).normalized, new Vector3(-0.7f, 1.1f, -0.85f).normalized };

        internal static Vector3 LineOfSight(BirdKind bird, GlobalPosition origin, float missionSeconds) =>
            Track((int)bird, missionSeconds, origin);

        internal static Vector3 Track(int bird, float missionSeconds) => Track(bird, missionSeconds, default);

        private static Vector3 Track(int bird, float missionSeconds, GlobalPosition origin)
        {
            int kind = Mathf.Clamp(bird, 0, Directions.Length - 1);
            return hasGeo[kind] && latest[kind].Orbital
                ? Direction(latest[kind], missionSeconds, origin, TheaterFrame.Resolve()) : Directions[kind];
        }

        private static Vector3 Direction(GeoBird geo, float now, GlobalPosition eye, Vector2 span)
        {
            geo.Project(now, out float u, out float v);
            return new Vector3((u - 0.5f) * span.x - eye.x, 1000f * geo.AltitudeKm - eye.y,
                (0.5f - v) * span.y - eye.z).normalized;
        }

        internal static void TriggerKill(Vector3 direction)
        {
            if (direction.sqrMagnitude > 0.0001f) pendingKillDirs.Add(direction.normalized);
        }

        private static readonly List<Vector3> pendingKillDirs = new List<Vector3>();
        private static readonly GeoBird[] latest = new GeoBird[SpaceRules.BirdCount];
        private static readonly bool[] hasGeo = new bool[SpaceRules.BirdCount];
        private static readonly Vector3 DefaultHostileDirection = new Vector3(0.2f, 1f, 0.2f).normalized;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private sealed class Orbiter
        {
            public BirdKind Payload;
            public Transform Root, Wings;
            public MeshRenderer Glint;
            public Vector3 Direction;
        }

        private SupportManager support;
        private readonly Orbiter[] orbiters = new Orbiter[OpsWire.GeoCount];
        private readonly Mesh[] meshes = new Mesh[SpaceRules.BirdCount * 2];
        private Material[] materials;
        private Material glintMaterial;
        private Mesh glintMesh;
        private float failedUntil;
        private uint faction;
        private Vector3 lastHostileDir = DefaultHostileDirection;
        private int lastKillPingSeq;
        private readonly List<(MeshRenderer renderer, Vector3 dir, float born)> flashes = new();
        private MaterialPropertyBlock glintBlock;

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Place;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Place;

        private void Place(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera != MainCamera()) return;
            Vector3 eye = camera.transform.position;
            foreach (Orbiter orbiter in orbiters)
                if (orbiter != null && orbiter.Root.gameObject.activeSelf)
                    orbiter.Root.position = eye + orbiter.Direction * DisplayRange;
            foreach (var flash in flashes)
                if (flash.renderer != null) flash.renderer.transform.position = eye + flash.dir * DisplayRange;
        }

        private static Camera MainCamera()
        {
            var manager = SceneSingleton<CameraStateManager>.i;
            return manager != null ? manager.mainCamera : Camera.main;
        }

        public void Configure(SupportManager manager) => support = manager;

        public void ResetForScene()
        {
            ClearOrbiters();
            for (int i = 0; i < meshes.Length; i++)
            {
                if (meshes[i] != null) Destroy(meshes[i]);
                meshes[i] = null;
            }
            if (materials != null)
                foreach (Material material in materials)
                {
                    if (material == null) continue;
                    Texture map = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
                    if (map != null && map.name.StartsWith("BoscaliSat", StringComparison.Ordinal)) Destroy(map);
                    Destroy(material);
                }
            materials = null;
            if (glintMaterial != null) Destroy(glintMaterial);
            if (glintMesh != null) Destroy(glintMesh);
            glintMaterial = null;
            glintMesh = null;
            failedUntil = 0f;
            faction = 0;
        }

        private void ClearOrbiters()
        {
            for (int i = 0; i < orbiters.Length; i++) RemoveOrbiter(i);
            foreach (var flash in flashes)
                if (flash.renderer != null)
                {
                    flash.renderer.gameObject.SetActive(false);
                    Destroy(flash.renderer.gameObject);
                }
            flashes.Clear();
            pendingKillDirs.Clear();
            Array.Clear(hasGeo, 0, hasGeo.Length);
            lastKillPingSeq = 0;
            lastHostileDir = DefaultHostileDirection;
        }

        private void OnDestroy() => ResetForScene();

        private void LateUpdate()
        {
            if (Time.unscaledTime < failedUntil) return;
            try { Frame(); }
            catch (Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                Plugin.Logger?.LogError("[Support.Space] Satellite sky failed: " + e);
                ClearOrbiters();
            }
        }

        private void Frame()
        {
            if (support == null || Application.isBatchMode || support.Settings == null || !support.Settings.Enabled.Value)
            {
                ClearOrbiters();
                return;
            }
            FactionHQ owner = GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? player.HQ : null;
            uint ownerId = SupportManager.FactionWireOf(owner);
            if (ownerId != faction)
            {
                ClearOrbiters();
                faction = ownerId;
            }
            if (owner == null) return;

            OpsMirror mirror = support.OpsMirror;
            OpsStateData ops = mirror.Known && mirror.State.Active && mirror.State.Faction == ownerId ? mirror.State : null;
            bool ownState = GameAccess.IsServer() || ops != null;
            for (int i = 0; i < hasGeo.Length; i++)
                hasGeo[i] = ownState && support.TryOwnGeo(owner, i, out latest[i]);

            Camera camera = MainCamera();
            if (camera == null) return;
            float now = SupportManager.MissionNow();
            if (ops != null) ObserveKillPings(ops, now);
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            float night = level != null ? 1f - Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight()) : 0f;
            float dusk = Mathf.Clamp01(night * 1.6f);
            Vector3 toSun = level != null && level.sun != null ? -level.sun.transform.forward : Vector3.up;
            GlobalPosition eye = camera.transform.position.ToGlobalPosition();
            Vector2 theater = TheaterFrame.Resolve();
            for (int i = 0; i < orbiters.Length; i++)
            {
                bool hostile = i >= OpsWire.SlotCount;
                GeoBird geo;
                if (!hostile)
                {
                    if (!ownState || !support.TryOwnSlotGeo(owner, i, out geo) || !geo.Orbital)
                    {
                        RemoveOrbiter(i);
                        continue;
                    }
                    if (!geo.NextTheatrePass(now, out OrbitPass pass) || !pass.Contains(now))
                    {
                        if (orbiters[i] != null) orbiters[i].Root.gameObject.SetActive(false);
                        continue;
                    }
                }
                else
                {
                    int slot = i - OpsWire.SlotCount;
                    if (ops == null || ops.EnemyTrackIds[slot] == 0 || (ops.EnemyLive & (1 << slot)) == 0)
                    {
                        RemoveOrbiter(i);
                        continue;
                    }
                    // Enemy orbits in the mirror contain the reported sector centre.
                    geo = ops.Geo[i];
                }
                Orbiter orbiter = orbiters[i];
                if (orbiter == null || orbiter.Payload != geo.Payload)
                {
                    RemoveOrbiter(i);
                    orbiter = BuildOrbiter(i, geo.Payload, hostile);
                }
                orbiter.Direction = Direction(geo, now, eye, theater);
                if (hostile) lastHostileDir = orbiter.Direction;
                UpdateOrbiter(orbiter, camera, toSun);
                UpdateGlint(orbiter.Glint, i, now, dusk, hostile);
            }
            UpdateKillFlashes(camera);
        }

        private static void UpdateOrbiter(Orbiter orbiter, Camera camera, Vector3 toSun)
        {
            orbiter.Root.gameObject.SetActive(true);
            Transform view = camera.transform;
            orbiter.Root.position = view.position + orbiter.Direction * DisplayRange;
            orbiter.Glint.transform.rotation = view.rotation;
            if (orbiter.Wings == null) return;
            Vector3 sun = orbiter.Wings.parent.InverseTransformDirection(toSun);
            orbiter.Wings.localRotation = Quaternion.AngleAxis(Mathf.Atan2(sun.z, sun.y) * Mathf.Rad2Deg, Vector3.right);
        }

        private void UpdateGlint(MeshRenderer glint, int slot, float now, float dusk, bool hostile)
        {
            bool show = hostile || dusk > 0.02f;
            glint.enabled = show;
            if (!show) return;
            float pulse = hostile
                ? 0.45f + 0.55f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 2.1f + slot * 1.7f)), 4f)
                : 0.3f + 0.7f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 0.7f + slot * 2.4f)), 10f);
            float span = hostile ? 2.6f + 2.8f * pulse : 3f + 4f * pulse;
            glint.transform.localScale = Vector3.one * DisplayRange * GlintSize * span;
            Color color = hostile
                ? new Color(1f, 0.25f, 0.28f, (0.55f + 0.4f * dusk) * pulse)
                : new Color(1f, 0.93f, 0.75f, dusk * pulse * 0.9f);
            SetGlintColor(glint, color);
        }

        private void SetGlintColor(MeshRenderer renderer, Color color)
        {
            glintBlock ??= new MaterialPropertyBlock();
            glintBlock.SetColor(BaseColor, color);
            renderer.SetPropertyBlock(glintBlock);
        }

        private void ObserveKillPings(OpsStateData ops, float now)
        {
            foreach (OpsPingRow ping in ops.Pings)
            {
                if (ping.Kind != OpKind.Asat || ping.Phase != OpPingPhase.Loss || ping.Until <= now || ping.Seq <= lastKillPingSeq) continue;
                lastKillPingSeq = ping.Seq;
                pendingKillDirs.Add(lastHostileDir);
            }
        }

        private void UpdateKillFlashes(Camera camera)
        {
            foreach (Vector3 dir in pendingKillDirs)
                flashes.Add((BuildGlint(transform, "BoscaliSatKillFlash"), dir, Time.unscaledTime));
            pendingKillDirs.Clear();
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                var flash = flashes[i];
                float age = Time.unscaledTime - flash.born;
                if (age >= KillFlashSeconds || flash.renderer == null)
                {
                    if (flash.renderer != null) Destroy(flash.renderer.gameObject);
                    flashes.RemoveAt(i);
                    continue;
                }
                float u = age / KillFlashSeconds;
                Transform view = camera.transform;
                Transform flashTransform = flash.renderer.transform;
                flashTransform.SetPositionAndRotation(view.position + flash.dir * DisplayRange, view.rotation);
                flashTransform.localScale = Vector3.one * DisplayRange * GlintSize * Mathf.Lerp(5f, 24f, u * (2f - u));
                SetGlintColor(flash.renderer, Color.Lerp(new Color(1f, 0.96f, 0.85f, 1f), new Color(1f, 0.35f, 0.1f, 0f), u));
            }
        }

        private Orbiter BuildOrbiter(int slot, BirdKind payload, bool hostile)
        {
            var root = new GameObject((hostile ? "BoscaliHostileBird:" : "BoscaliBird:") + payload + ":" + slot).transform;
            root.SetParent(transform, false);
            var orbiter = new Orbiter { Payload = payload, Root = root };
            orbiters[slot] = orbiter;
            var model = new GameObject("Attitude").transform;
            model.SetParent(root, false);
            GameObject prefab = SpaceModelArt.Spawn(SpaceModelArt.SatPrefab(payload), model, "Payload");
            Transform wings;
            if (prefab != null)
                wings = prefab.transform.Find("Wings");
            else
            {
                materials ??= SatelliteModels.Materials();
                int index = (int)payload * 2;
                if (meshes[index] == null) meshes[index] = SatelliteModels.Body(payload);
                if (meshes[index + 1] == null) meshes[index + 1] = SatelliteModels.Wings(payload);
                Dress(model.gameObject, meshes[index]);
                wings = new GameObject("Wings").transform;
                wings.SetParent(model, false);
                Dress(wings.gameObject, meshes[index + 1]);
            }
            var bounds = new Bounds(model.position, Vector3.one);
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                bounds.Encapsulate(renderer.bounds);
            }
            float span = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            model.localScale = Vector3.one * (DisplayRange * ApparentSize / span);
            GeoOrbit.Direction(payload, out float east, out float south);
            model.localRotation = Quaternion.LookRotation(new Vector3(east, 0f, -south));
            orbiter.Wings = wings;
            orbiter.Glint = BuildGlint(root, "Glint");
            return orbiter;
        }

        private MeshRenderer BuildGlint(Transform parent, string name)
        {
            if (glintMesh == null)
            {
                glintMesh = new Mesh { name = "BirdGlint" };
                glintMesh.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(.5f, -.5f, 0), new Vector3(-.5f, .5f, 0), new Vector3(.5f, .5f, 0) };
                glintMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
                glintMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                glintMesh.RecalculateBounds();
                glintMaterial = new Material(SupportParticles.Material(true)) { name = "BoscaliBirdGlint" };
            }
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = glintMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = glintMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private void Dress(GameObject go, Mesh mesh)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }

        private void RemoveOrbiter(int slot)
        {
            Orbiter orbiter = orbiters[slot];
            if (orbiter == null) return;
            orbiters[slot] = null;
            if (orbiter.Root == null) return;
            orbiter.Root.gameObject.SetActive(false);
            Destroy(orbiter.Root.gameObject);
        }
    }
}
