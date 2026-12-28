using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Scatters rock spires, arches, monoliths and smoking vents through the Hell caldera and in a ring around the gate,
/// keeping the entry path and anchors clear.
/// </summary>
internal static class HellGrowth
{
    private const int HellPropCount = 140, HellMaxColliders = 18, HellMaxVents = 6;
    private const int GateRingCount = 14, GateMaxVents = 2;
    private static readonly string[] MeshKeys = { "hell_spire_a", "hell_spire_b", "hell_arch", "hell_monolith", "hell_vent" };
    private static Gradient ash;

    internal static int Count { get; private set; }
    internal static int Forms { get; private set; }

    internal static Handle CreateHell(Transform parent, int seed, float radius, IReadOnlyList<Vector3> anchorLocals)
    {
        if (parent == null || !float.IsFinite(radius) || radius < 100f) return null;
        var handle = new Handle();
        try
        {
            handle.BuildHell(parent, seed, radius, anchorLocals);
            return handle;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] Hell interior growth: " + e.Message);
            handle.Dispose();
            return null;
        }
    }

    internal static Handle CreateGateRing(Transform parent, int seed, Vector3 centerLocal, float innerRadius, float outerRadius)
    {
        if (parent == null || !float.IsFinite(outerRadius) || outerRadius < 40f) return null;
        var handle = new Handle();
        try
        {
            handle.BuildGateRing(parent, seed, centerLocal, innerRadius, outerRadius);
            return handle;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] Hell gate ring growth: " + e.Message);
            handle.Dispose();
            return null;
        }
    }

    internal sealed class Handle : IDisposable
    {
        private GameObject root;
        private readonly List<ParticleSystem> vents = new List<ParticleSystem>();
        private float nextHaze, hazeRange = 3000f;
        private int forms;
        private bool counted, disposed;

        internal void BuildHell(Transform parent, int seed, float radius, IReadOnlyList<Vector3> anchorLocals)
        {
            InitRoot(parent, "Hell caldera props", Vector3.zero);
            hazeRange = radius;
            var random = new System.Random(seed);
            Mesh[] meshes = LoadMeshes();
            int colliders = 0;

            for (int attempt = 0; forms < HellPropCount && attempt < HellPropCount * 16; attempt++)
            {
                int kind = PickHellKind(forms);
                Mesh mesh = meshes[kind];
                if (mesh == null) continue;

                float rFrac = kind == 3
                    ? Mathf.Lerp(0.56f, 0.88f, Next(random))
                    : kind == 4
                        ? Mathf.Lerp(0.14f, 0.60f, Mathf.Sqrt(Next(random)))
                        : Mathf.Lerp(0.16f, 0.84f, Mathf.Sqrt(Next(random)));
                float angle = Next(random) * Mathf.PI * 2f;
                float r = rFrac * radius;
                Vector3 probe = new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);

                if (InHellKeepout(probe, anchorLocals, radius)) continue;
                if (!SampleHellSurface(probe, out Vector3 local)) continue;

                float height = kind switch
                {
                    3 => Mathf.Lerp(110f, 315f, Next(random)),
                    2 => Mathf.Lerp(40f, 92f, Next(random)),
                    4 => Mathf.Lerp(14f, 28f, Next(random)),
                    _ => Mathf.Lerp(32f, 145f, Mathf.Pow(Next(random), 0.75f))
                };
                bool addCollider = (kind == 0 || kind == 1 || kind == 3) && colliders < HellMaxColliders && height >= 60f &&
                    !InEntryCorridor(probe, 450f);
                if (addCollider) colliders++;

                SpawnProp(MeshKeys[kind], mesh, local, height, Next(random) * 360f,
                    Mathf.Lerp(0.75f, 1.2f, Next(random)), Mathf.Lerp(0.75f, 1.2f, Next(random)), addCollider);

                if (kind == 4 && vents.Count < HellMaxVents)
                    AddVent(local + Vector3.up * (height * 0.85f), 4.5f, 1.4f);

                forms++;
                Forms++;
            }

            if (vents.Count > 0)
            {
                var runner = root.AddComponent<VentRunner>();
                runner.Owner = this;
            }
        }

        internal void BuildGateRing(Transform parent, int seed, Vector3 centerLocal, float innerRadius, float outerRadius)
        {
            InitRoot(parent, "Hell gate perimeter", centerLocal);
            hazeRange = 3500f;
            var random = new System.Random(seed);
            Mesh[] meshes = LoadMeshes();

            for (int attempt = 0; forms < GateRingCount && attempt < GateRingCount * 16; attempt++)
            {
                int kind = forms % 6 == 0 ? 2 : forms % 5 == 0 ? 4 : forms % 2;
                Mesh mesh = meshes[kind];
                if (mesh == null) continue;

                float angle = (forms / (float)GateRingCount) * Mathf.PI * 2f + (Next(random) - 0.5f) * 0.35f;
                float r = Mathf.Lerp(innerRadius, outerRadius, Next(random));
                Vector3 probe = new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
                Vector3 world = root.transform.TransformPoint(probe);

                if (!HellTerritory.Surface(new Vector3(world.x, world.y + 600f, world.z), out RaycastHit hit, out _)) continue;
                if (hit.point.y <= Datum.LocalSeaY + 0.5f || hit.normal.y < 0.5f) continue;
                if (GroundPlacement.ObstructsAirfield(hit.point, 24f)) continue;

                Vector3 local = root.transform.InverseTransformPoint(hit.point);
                float height = kind == 2 ? Mathf.Lerp(22f, 38f, Next(random))
                    : kind == 4 ? Mathf.Lerp(10f, 18f, Next(random))
                    : Mathf.Lerp(14f, 44f, Next(random));

                SpawnProp(MeshKeys[kind], mesh, local, height, Next(random) * 360f,
                    Mathf.Lerp(0.8f, 1.15f, Next(random)), Mathf.Lerp(0.8f, 1.15f, Next(random)), false);

                if (kind == 4 && vents.Count < GateMaxVents)
                    AddVent(local + Vector3.up * (height * 0.8f), 2.5f, 1f);

                forms++;
                Forms++;
            }

            if (vents.Count > 0)
            {
                var runner = root.AddComponent<VentRunner>();
                runner.Owner = this;
            }
        }

        private void InitRoot(Transform parent, string name, Vector3 centerLocal)
        {
            root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = centerLocal;
            counted = true;
            Count++;
        }

        private void SpawnProp(string key, Mesh mesh, Vector3 surfaceLocal, float targetHeight, float yawDeg, float sxMul, float szMul, bool addCollider)
        {
            Bounds b = mesh.bounds;
            float unit = targetHeight / Mathf.Max(0.1f, b.size.y);
            Vector3 scale = new Vector3(unit * sxMul, unit, unit * szMul);
            Vector3 offset = Quaternion.Euler(0f, yawDeg, 0f) * new Vector3(-b.center.x * scale.x, -b.min.y * scale.y - 1.5f, -b.center.z * scale.z);

            var go = new GameObject(key, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = surfaceLocal + offset;
            go.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = scale;

            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = mesh.subMeshCount <= 2 ? SpookAssets.MatterMaterials2 : SpookAssets.MatterMaterials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;

            if (addCollider)
            {
                go.layer = PhysicsLayers.Statics;
                CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
                capsule.direction = 1;
                capsule.center = b.center;
                capsule.height = Mathf.Max(0.5f, b.size.y * 0.9f);
                capsule.radius = Mathf.Max(0.2f, Mathf.Min(b.extents.x, b.extents.z) * 0.72f);
            }
        }

        private void AddVent(Vector3 localPos, float scale, float speedScale)
        {
            Material puff = SmokeFx.Puff;
            if (puff == null) return;
            ParticleSystem ps = RadGhostLook.NewEmbers("HellVentPlume", root.transform, scale, 96, Ash);
            ps.gameObject.SetActive(false);
            ps.transform.localPosition = localPos;
            ParticleSystem.MainModule main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 12f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.4f * scale, 3.6f * scale);
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 1.6f * scale;
            shape.rotation = new Vector3(90f, 0f, 0f);
            ParticleSystem.VelocityOverLifetimeModule rise = ps.velocityOverLifetime;
            rise.x = new ParticleSystem.MinMaxCurve(-0.8f * scale, 1.1f * scale);
            rise.y = new ParticleSystem.MinMaxCurve(3.5f * scale * speedScale, 7.5f * scale * speedScale);
            rise.z = new ParticleSystem.MinMaxCurve(-0.6f * scale, 0.9f * scale);
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            SmokeFx.Bind(ps.GetComponent<ParticleSystemRenderer>(), puff);
            ps.gameObject.SetActive(true);
            ps.Play();
            vents.Add(ps);
        }

        internal void RefreshHaze(float now)
        {
            if (disposed || root == null || now < nextHaze) return;
            nextHaze = now + 0.5f;
            CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
            Camera camera = camMgr != null ? camMgr.mainCamera : null;
            float rate = 8f * FxBus.Scales.Particles;
            float rangeSq = hazeRange * hazeRange;
            for (int i = 0; i < vents.Count; i++)
            {
                ParticleSystem ps = vents[i];
                if (ps == null) continue;
                bool near = camera != null && (camera.transform.position - ps.transform.position).sqrMagnitude < rangeSq;
                ParticleSystem.EmissionModule emission = ps.emission;
                emission.enabled = near && rate > 0.01f;
                emission.rateOverTime = near ? rate : 0f;
            }
        }

        private bool SampleHellSurface(Vector3 localProbe, out Vector3 surfaceLocal)
        {
            surfaceLocal = default;
            Vector3 world = root.transform.TransformPoint(localProbe);
            Vector3 from = new Vector3(world.x, root.transform.position.y + 2400f, world.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 3600f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                return false;
            if (!HellDimension.IsSurface(hit.collider) || hit.normal.y < 0.45f) return false;
            surfaceLocal = root.transform.InverseTransformPoint(hit.point);
            return true;
        }

        private static Mesh[] LoadMeshes()
        {
            var meshes = new Mesh[MeshKeys.Length];
            for (int i = 0; i < MeshKeys.Length; i++) meshes[i] = SpookAssets.Mesh(MeshKeys[i]);
            return meshes;
        }

        private static int PickHellKind(int index)
        {
            int mod = index % 20;
            if (mod == 0 || mod == 6 || mod == 12 || mod == 17) return 3; // hell_monolith (~20%)
            if (mod == 3 || mod == 10 || mod == 15) return 2;              // hell_arch (~15%)
            if (mod == 8 || mod == 18) return 4;                           // hell_vent (~10%)
            return (index & 1) == 0 ? 0 : 1;                               // hell_spire_a / hell_spire_b (~55%)
        }

        private static bool InHellKeepout(Vector3 probe, IReadOnlyList<Vector3> anchors, float radius)
        {
            if (probe.x * probe.x + probe.z * probe.z < 280f * 280f) return true;
            float south = probe.z - HellRules.SouthShelfZ;
            if (probe.x * probe.x + south * south < 420f * 420f) return true;
            if (InEntryCorridor(probe, 340f)) return true;
            if (anchors != null)
            {
                for (int i = 0; i < anchors.Count; i++)
                {
                    float dx = probe.x - anchors[i].x, dz = probe.z - anchors[i].z;
                    if (dx * dx + dz * dz < 340f * 340f) return true;
                }
            }
            return probe.x * probe.x + probe.z * probe.z > radius * radius * 0.92f;
        }

        private static bool InEntryCorridor(Vector3 probe, float halfWidth) =>
            probe.z >= HellRules.SouthShelfZ - 250f && probe.z <= -900f && Mathf.Abs(probe.x) < halfWidth;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            vents.Clear();
            if (root != null) Object.Destroy(root);
            root = null;
            Forms -= forms;
            forms = 0;
            if (counted) { Count--; counted = false; }
        }
    }

    private sealed class VentRunner : MonoBehaviour
    {
        internal Handle Owner;
        private void Update() => Owner?.RefreshHaze(Time.time);
        private void OnDestroy() => Owner?.Dispose();
    }

    private static float Next(System.Random random) => (float)random.NextDouble();

    private static Gradient Ash
    {
        get
        {
            if (ash != null) return ash;
            ash = new Gradient();
            ash.SetKeys(
                new[] { new GradientColorKey(new Color(.85f, .34f, .12f), 0f),
                    new GradientColorKey(new Color(.24f, .20f, .18f), .22f),
                    new GradientColorKey(new Color(.09f, .085f, .085f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.65f, .08f),
                    new GradientAlphaKey(.35f, .55f), new GradientAlphaKey(0f, 1f) });
            return ash;
        }
    }
}
