using NuclearOption.Networking;
using System.Collections.Generic;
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
        private const float ApparentSize = 0.0022f;
        private const float MinimumSpan = 40f;
        private const float KillFlashSeconds = 6f;

        private static readonly Vector3[] Directions = { new Vector3(0.55f, 1.15f, -0.75f).normalized,
            new Vector3(-0.15f, 1.35f, -0.6f).normalized, new Vector3(-0.7f, 1.1f, -0.85f).normalized };

        internal static Vector3 LineOfSight(BirdKind bird, GlobalPosition origin, float missionSeconds) =>
            Track((int)bird, missionSeconds, origin);

        internal static Vector3 Track(int bird, float missionSeconds) => Track(bird, missionSeconds, default);

        private static Vector3 Track(int bird, float missionSeconds, GlobalPosition origin)
        {
            int k = Mathf.Clamp(bird, 0, Directions.Length - 1);
            if (!hasGeo[k] || !latest[k].Orbital) return Directions[k];
            GeoBird g = latest[k];
            Vector2 span = TheaterFrame.Resolve();
            g.Project(missionSeconds, out float u, out float v);
            return new Vector3((u - 0.5f) * span.x - origin.x, 1000f * g.AltitudeKm - origin.y, (0.5f - v) * span.y - origin.z).normalized;
        }

        internal static void TriggerKill(Vector3 direction)
        {
            if (direction.sqrMagnitude > 0.0001f) pendingKillDirs.Add(direction.normalized);
        }

        private static readonly List<Vector3> pendingKillDirs = new List<Vector3>();
        private static readonly GeoBird[] latest = new GeoBird[SpaceRules.BirdCount];
        private static readonly bool[] hasGeo = new bool[SpaceRules.BirdCount];

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private SupportManager support;
        private readonly Transform[] birds = new Transform[SpaceRules.BirdCount];
        private readonly Transform[] wings = new Transform[SpaceRules.BirdCount];
        private readonly float[] spans = new float[SpaceRules.BirdCount];
        private readonly Mesh[] meshes = new Mesh[SpaceRules.BirdCount * 2];
        private readonly bool[] has = new bool[SpaceRules.BirdCount];
        private bool present, built;
        private float nextState, failedUntil;
        private Material[] materials;
        private Material glintMaterial;
        private Mesh glintMesh;
        private readonly Transform[] glints = new Transform[SpaceRules.BirdCount];
        private readonly MeshRenderer[] glintRenderers = new MeshRenderer[SpaceRules.BirdCount];
        private readonly Transform[] hostileGlints = new Transform[OpsWire.SlotCount];
        private readonly MeshRenderer[] hostileRenderers = new MeshRenderer[OpsWire.SlotCount];
        private readonly Vector3[] hostileDirs = new Vector3[OpsWire.SlotCount];
        private readonly bool[] hostileActive = new bool[OpsWire.SlotCount];
        private Vector3 lastHostileDir = new Vector3(0.2f, 1f, 0.2f).normalized;
        private int lastKillPingSeq;
        private readonly List<(Transform t, MeshRenderer r, Vector3 dir, float born)> flashes = new List<(Transform, MeshRenderer, Vector3, float)>();
        private MaterialPropertyBlock glintBlock;
        private readonly Vector3[] skyDirections = new Vector3[SpaceRules.BirdCount];

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Place;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Place;

        private void Place(ScriptableRenderContext context, Camera camera)
        {
            var csm = SceneSingleton<CameraStateManager>.i;
            if (camera == null || camera != (csm != null ? csm.mainCamera : Camera.main)) return;
            Vector3 eye = camera.transform.position;
            for (int i = 0; i < birds.Length; i++)
            {
                if (birds[i] == null || !birds[i].gameObject.activeSelf) continue;
                birds[i].position = eye + skyDirections[i] * DisplayRange;
                if (glints[i] != null && glints[i].gameObject.activeSelf) glints[i].position = birds[i].position;
            }
            for (int i = 0; i < hostileGlints.Length; i++)
                if (hostileGlints[i] != null && hostileGlints[i].gameObject.activeSelf)
                    hostileGlints[i].position = eye + hostileDirs[i] * DisplayRange;
            for (int i = 0; i < flashes.Count; i++)
                if (flashes[i].t != null) flashes[i].t.position = eye + flashes[i].dir * DisplayRange;
        }

        public void Configure(SupportManager manager) => support = manager;

        public void ResetForScene()
        {
            System.Array.Clear(hasGeo, 0, hasGeo.Length);
            pendingKillDirs.Clear();
            for (int i = 0; i < birds.Length; i++)
            {
                if (birds[i] != null) Destroy(birds[i].gameObject);
                if (glints[i] != null) Destroy(glints[i].gameObject);
                birds[i] = null; wings[i] = null; glints[i] = null;
            }
            for (int i = 0; i < hostileGlints.Length; i++)
            {
                if (hostileGlints[i] != null) Destroy(hostileGlints[i].gameObject);
                hostileGlints[i] = null; hostileRenderers[i] = null; hostileActive[i] = false;
            }
            for (int i = 0; i < flashes.Count; i++) if (flashes[i].t != null) Destroy(flashes[i].t.gameObject);
            flashes.Clear();
            lastKillPingSeq = 0;
            for (int i = 0; i < meshes.Length; i++) { if (meshes[i] != null) Destroy(meshes[i]); meshes[i] = null; }
            if (materials != null)
                foreach (Material m in materials)
                {
                    if (m == null) continue;

                    Texture map = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                    if (map != null && map.name.StartsWith("BoscaliSat", System.StringComparison.Ordinal)) Destroy(map);
                    Destroy(m);
                }
            materials = null;
            built = false;
            present = false;
            nextState = 0f;
            failedUntil = 0f;
            if (glintMaterial != null) Destroy(glintMaterial);
            if (glintMesh != null) Destroy(glintMesh);
            glintMaterial = null; glintMesh = null;
        }

        private void OnDestroy() => ResetForScene();

        private void LateUpdate()
        {
            if (Time.unscaledTime < failedUntil) return;
            try { Frame(); }
            catch (System.Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                Plugin.Logger?.LogError("[Support.Space] Satellite sky failed: " + e);
                Hide();
            }
        }

        private void Frame()
        {
            if (support == null || Application.isBatchMode || support.Settings == null ||
                !support.Settings.Enabled.Value)
            {
                Hide();
                return;
            }
            float now = SupportManager.MissionNow();
            if (now >= nextState)
            {
                nextState = now + 5f;
                present = false;
                if (GameManager.GetLocalPlayer<Player>(out Player player) && player != null && support.TryGetSpaceFamily(player.HQ, out _))
                    for (int i = 0; i < has.Length; i++) { has[i] = support.HasSpaceBird(player.HQ, (BirdKind)i); present |= has[i]; }
            }
            if (GameManager.GetLocalPlayer<Player>(out Player me) && me != null)
                for (int i = 0; i < hasGeo.Length; i++) hasGeo[i] = support.TryOwnGeo(me.HQ, i, out latest[i]);
            else System.Array.Clear(hasGeo, 0, hasGeo.Length);

            OpsStateData ops = support.OpsMirror != null && support.OpsMirror.Known && support.OpsMirror.State.Active ? support.OpsMirror.State : null;
            bool anyHostile = ops != null && ops.EnemyLive != 0;
            bool anyKills = ops != null && ObserveKillPings(ops, now);
            if (!present && !anyHostile && !anyKills && flashes.Count == 0 && pendingKillDirs.Count == 0) { Hide(); return; }
            if (!built) Build();

            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            float night = level != null ? 1f - Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight()) : 0f;
            Vector3 toSun = level != null && level.sun != null ? -level.sun.transform.forward : Vector3.up;
            float apparent = Mathf.Max(MinimumSpan, DisplayRange * ApparentSize);
            var csm = SceneSingleton<CameraStateManager>.i;
            Camera cam = csm != null ? csm.mainCamera : Camera.main;
            GlobalPosition eye = cam != null ? cam.transform.position.ToGlobalPosition() : default;

            float dusk = Mathf.Clamp01(night * 1.6f);
            glintBlock ??= new MaterialPropertyBlock();
            for (int i = 0; i < birds.Length; i++)
            {
                float size = apparent / spans[i];
                skyDirections[i] = Track(i, now, eye);
                birds[i].position = (cam != null ? cam.transform.position : Vector3.zero) + skyDirections[i] * DisplayRange;
                birds[i].localScale = new Vector3(size, size, size);
                bool visible = has[i] && hasGeo[i] && latest[i].NextTheatrePass(now, out OrbitPass pass) && pass.Contains(now);
                if (birds[i].gameObject.activeSelf != visible) birds[i].gameObject.SetActive(visible);
                if (visible && wings[i] != null)
                {
                    Vector3 s = birds[i].InverseTransformDirection(toSun);
                    wings[i].localRotation = Quaternion.AngleAxis(Mathf.Atan2(s.z, s.y) * Mathf.Rad2Deg, Vector3.right);
                }
                Transform glint = glints[i];
                if (glint == null || !visible || cam == null) { if (glint != null && glint.gameObject.activeSelf) glint.gameObject.SetActive(false); continue; }
                float flare = 0.3f + 0.7f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 0.7f + i * 2.4f)), 10f);
                bool glinting = dusk > 0.02f;
                if (glint.gameObject.activeSelf != glinting) glint.gameObject.SetActive(glinting);
                if (!glinting) continue;
                glint.SetPositionAndRotation(birds[i].position, cam.transform.rotation);
                float span = apparent * (3f + 4f * flare);
                glint.localScale = new Vector3(span, span, span);
                glintBlock.SetColor(BaseColor, new Color(1f, 0.93f, 0.75f, dusk * flare * 0.9f));
                glintRenderers[i].SetPropertyBlock(glintBlock);
            }

            UpdateHostileBeacons(ops, cam, eye, now, apparent, dusk);
            UpdateKillFlashes(cam, now, apparent);
        }

        private bool ObserveKillPings(OpsStateData ops, float now)
        {
            bool spawned = false;
            foreach (OpsPingRow ping in ops.Pings)
            {
                if (ping.Kind != OpKind.Asat || ping.Phase != OpPingPhase.Loss || ping.Until <= now || ping.Seq <= lastKillPingSeq) continue;
                lastKillPingSeq = ping.Seq;
                pendingKillDirs.Add(lastHostileDir);
                spawned = true;
            }
            return spawned;
        }

        private void UpdateHostileBeacons(OpsStateData ops, Camera cam, GlobalPosition eye, float now, float apparent, float dusk)
        {
            Vector2 spanWorld = TheaterFrame.Resolve();
            for (int i = 0; i < hostileGlints.Length; i++)
            {
                bool show = ops != null && cam != null && ops.EnemyTrackIds[i] != 0 && (ops.EnemyLive & (1 << i)) != 0;
                if (!show)
                {
                    hostileActive[i] = false;
                    if (hostileGlints[i] != null && hostileGlints[i].gameObject.activeSelf) hostileGlints[i].gameObject.SetActive(false);
                    continue;
                }
                GeoBird g = ops.Geo[OpsWire.SlotCount + i];
                g.Project(now, out float u, out float v);
                Vector3 dir = new Vector3((u - 0.5f) * spanWorld.x - eye.x, 1000f * Mathf.Max(80f, g.AltitudeKm) - eye.y, (0.5f - v) * spanWorld.y - eye.z).normalized;
                hostileDirs[i] = dir;
                hostileActive[i] = true;
                lastHostileDir = dir;
                Transform hg = hostileGlints[i];
                if (!hg.gameObject.activeSelf) hg.gameObject.SetActive(true);
                hg.SetPositionAndRotation(cam.transform.position + dir * DisplayRange, cam.transform.rotation);
                float pulse = 0.45f + 0.55f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 2.1f + i * 1.7f)), 4f);
                float s = apparent * (2.6f + 2.8f * pulse);
                hg.localScale = new Vector3(s, s, s);
                glintBlock.SetColor(BaseColor, new Color(1f, 0.25f, 0.28f, (0.55f + 0.4f * dusk) * pulse));
                hostileRenderers[i].SetPropertyBlock(glintBlock);
            }
        }

        private void UpdateKillFlashes(Camera cam, float now, float apparent)
        {
            while (pendingKillDirs.Count > 0)
            {
                int last = pendingKillDirs.Count - 1;
                Vector3 dir = pendingKillDirs[last];
                pendingKillDirs.RemoveAt(last);
                var go = new GameObject("BoscaliSatKillFlash");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = glintMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = glintMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                flashes.Add((go.transform, mr, dir, Time.unscaledTime));
            }
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                var f = flashes[i];
                float age = Time.unscaledTime - f.born;
                if (age >= KillFlashSeconds || f.t == null)
                {
                    if (f.t != null) Destroy(f.t.gameObject);
                    flashes.RemoveAt(i);
                    continue;
                }
                if (cam == null) continue;
                float u = age / KillFlashSeconds;
                f.t.SetPositionAndRotation(cam.transform.position + f.dir * DisplayRange, cam.transform.rotation);
                float s = apparent * Mathf.Lerp(5f, 24f, 1f - (1f - u) * (1f - u));
                f.t.localScale = new Vector3(s, s, s);
                Color col = Color.Lerp(new Color(1f, 0.96f, 0.85f, 1f), new Color(1f, 0.35f, 0.1f, 0f), u);
                glintBlock.SetColor(BaseColor, col);
                f.r.SetPropertyBlock(glintBlock);
            }
        }

        private void Build()
        {
            built = true;
            materials = SatelliteModels.Materials();
            glintMesh = new Mesh { name = "BirdGlint" };
            glintMesh.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(.5f, -.5f, 0), new Vector3(-.5f, .5f, 0), new Vector3(.5f, .5f, 0) };
            glintMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            glintMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            glintMesh.RecalculateBounds();
            glintMaterial = new Material(SupportParticles.Material(true)) { name = "BoscaliBirdGlint" };
            for (int i = 0; i < birds.Length; i++)
            {
                var kind = (BirdKind)i;
                var go = new GameObject("BoscaliBird:" + kind);
                go.transform.SetParent(transform, false);
                go.transform.localRotation = Quaternion.Euler(0f, i * 120f + 20f, 0f);
                birds[i] = go.transform;

                GameObject prefabGo = SpaceModelArt.Spawn(SpaceModelArt.SatPrefab(kind), go.transform, "Model");
                if (prefabGo != null)
                {
                    Bounds combined = new Bounds(go.transform.position, Vector3.one * 2f);
                    bool anyBound = false;
                    foreach (Renderer r in prefabGo.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        r.receiveShadows = false;
                        if (!anyBound) { combined = r.bounds; anyBound = true; }
                        else combined.Encapsulate(r.bounds);
                    }
                    spans[i] = Mathf.Max(1f, Mathf.Max(combined.size.x, Mathf.Max(combined.size.y, combined.size.z)));
                    wings[i] = prefabGo.transform.Find("Wings");
                }
                else
                {
                    Mesh body = meshes[i * 2] = SatelliteModels.Body(kind);
                    Mesh wing = meshes[i * 2 + 1] = SatelliteModels.Wings(kind);
                    spans[i] = Mathf.Max(1f, wing.bounds.size.x);
                    Dress(go, body);
                    var w = new GameObject("Wings");
                    w.transform.SetParent(go.transform, false);
                    wings[i] = w.transform;
                    Dress(w, wing);
                }

                var glint = new GameObject("BoscaliGlint:" + kind);
                glint.transform.SetParent(transform, false);
                glint.AddComponent<MeshFilter>().sharedMesh = glintMesh;
                var glintRenderer = glint.AddComponent<MeshRenderer>();
                glintRenderer.sharedMaterial = glintMaterial;
                glintRenderer.shadowCastingMode = ShadowCastingMode.Off;
                glintRenderer.receiveShadows = false;
                glints[i] = glint.transform;
                glintRenderers[i] = glintRenderer;
                glint.SetActive(false);
            }
            for (int i = 0; i < hostileGlints.Length; i++)
            {
                var hg = new GameObject("BoscaliHostileGlint:" + i);
                hg.transform.SetParent(transform, false);
                hg.AddComponent<MeshFilter>().sharedMesh = glintMesh;
                var mr = hg.AddComponent<MeshRenderer>();
                mr.sharedMaterial = glintMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                hostileGlints[i] = hg.transform;
                hostileRenderers[i] = mr;
                hg.SetActive(false);
            }
        }

        private void Dress(GameObject go, Mesh mesh)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterials = materials;
        }

        private void Hide()
        {
            for (int i = 0; i < birds.Length; i++)
            {
                if (birds[i] != null && birds[i].gameObject.activeSelf) birds[i].gameObject.SetActive(false);
                if (glints[i] != null && glints[i].gameObject.activeSelf) glints[i].gameObject.SetActive(false);
            }
            for (int i = 0; i < hostileGlints.Length; i++)
                if (hostileGlints[i] != null && hostileGlints[i].gameObject.activeSelf) hostileGlints[i].gameObject.SetActive(false);
        }
    }
}
