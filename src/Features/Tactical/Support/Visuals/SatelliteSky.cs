using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class SatelliteSky : MonoBehaviour, ISceneService
    {
        private const float DisplayRange = 60000f;
        private const float ApparentSize = 0.0022f;
        private const float MinimumSpan = 40f;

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

        private static readonly GeoBird[] latest = new GeoBird[SpaceRules.BirdCount];
        private static readonly bool[] hasGeo = new bool[SpaceRules.BirdCount];

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
#if !PUBLIC_RELEASE

        internal static bool DemoAll;
#endif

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
        }

        public void Configure(SupportManager manager) => support = manager;

        public void ResetForScene()
        {
#if !PUBLIC_RELEASE
            DemoAll = false;
#endif
            System.Array.Clear(hasGeo, 0, hasGeo.Length);
            for (int i = 0; i < birds.Length; i++)
            {
                if (birds[i] != null) Destroy(birds[i].gameObject);
                if (glints[i] != null) Destroy(glints[i].gameObject);
                birds[i] = null; wings[i] = null; glints[i] = null;
            }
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
            if (SupportManager.MissionNow() >= nextState)
            {
                nextState = SupportManager.MissionNow() + 5f;

                present = false;
                if (GameManager.GetLocalPlayer<Player>(out Player player) && player != null && support.TryGetSpaceFamily(player.HQ, out _))
                    for (int i = 0; i < has.Length; i++) { has[i] = support.HasSpaceBird(player.HQ, (BirdKind)i); present |= has[i]; }
#if !PUBLIC_RELEASE
                if (DemoAll) { present = true; for (int i = 0; i < has.Length; i++) has[i] = true; }
#endif
            }
            if (GameManager.GetLocalPlayer<Player>(out Player me) && me != null)
                for (int i = 0; i < hasGeo.Length; i++) hasGeo[i] = support.TryOwnGeo(me.HQ, i, out latest[i]);
            else System.Array.Clear(hasGeo, 0, hasGeo.Length);
            if (!present) { Hide(); return; }
            if (!built) Build();
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            float night = level != null ? 1f - Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight()) : 0f;
            Vector3 toSun = level != null && level.sun != null ? -level.sun.transform.forward : Vector3.up;
            float apparent = Mathf.Max(MinimumSpan, DisplayRange * ApparentSize);
            var csm = SceneSingleton<CameraStateManager>.i;
            Camera cam = csm != null ? csm.mainCamera : Camera.main;
            GlobalPosition eye = cam != null ? cam.transform.position.ToGlobalPosition() : default;
            float now = SupportManager.MissionNow();

            float dusk = Mathf.Clamp01(night * 1.6f);
            glintBlock ??= new MaterialPropertyBlock();
            for (int i = 0; i < birds.Length; i++)
            {
                float size = apparent / spans[i];
                skyDirections[i] = Track(i, now, eye);
                birds[i].position = (cam != null ? cam.transform.position : Vector3.zero) + skyDirections[i] * DisplayRange;
                birds[i].localScale = new Vector3(size, size, size);
                bool visible = has[i] && hasGeo[i] && latest[i].NextTheatrePass(now, out OrbitPass pass) && pass.Contains(now);
#if !PUBLIC_RELEASE
                visible |= DemoAll;
#endif
                if (birds[i].gameObject.activeSelf != visible) birds[i].gameObject.SetActive(visible);
                if (visible)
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
                glint.position = birds[i].position;
                glint.rotation = cam.transform.rotation;
                float span = apparent * (3f + 4f * flare);
                glint.localScale = new Vector3(span, span, span);
                glintBlock.SetColor(BaseColor, new Color(1f, 0.93f, 0.75f, dusk * flare * 0.9f));
                glintRenderers[i].SetPropertyBlock(glintBlock);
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
                Mesh body = meshes[i * 2] = SatelliteModels.Body(kind);
                Mesh wing = meshes[i * 2 + 1] = SatelliteModels.Wings(kind);
                spans[i] = Mathf.Max(1f, wing.bounds.size.x);
                var go = new GameObject("BoscaliBird:" + kind);
                go.transform.SetParent(transform, false);
                go.transform.localRotation = Quaternion.Euler(0f, i * 120f + 20f, 0f);
                birds[i] = go.transform;
                Dress(go, body);
                var w = new GameObject("Wings");
                w.transform.SetParent(go.transform, false);
                wings[i] = w.transform;
                Dress(w, wing);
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
        }
    }
}
