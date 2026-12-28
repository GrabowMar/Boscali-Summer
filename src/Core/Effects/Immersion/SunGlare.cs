using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Draws the glare and fine rays round the sun as a lens flare, and checks whether terrain, airframe or cockpit hides it,
/// by raycasts and by reading the depth buffer.
/// </summary>
internal sealed class SunGlare
{
    private const float CheckInterval = 0.1f;
    private const float RayLength = 40000f;
    private const float ProxyDistance = 2.5f;
    private const int RaySize = 512;
    private const float SolidBodyRay = 400f;

    private static readonly Color HaloTint = new Color(1f, 0.93f, 0.82f, 1f), RayTint = new Color(1f, 0.97f, 0.92f, 1f);
    private static LensFlareDataSRP data;
    private static Texture2D rays;

    private static System.Threading.Tasks.Task<Color32[]> rayPixels;

    internal static void Prewarm() => rayPixels ??= System.Threading.Tasks.Task.Run(RayPixels);

    private readonly SunDepthProbe depthProbe = new SunDepthProbe();
    private Light sun;
    private GameObject proxy;
    private LensFlareComponentSRP flare;
    private float visibility, viewFade, frameIntensity, directSun;
    private bool terrainBlocked, bodyBlocked;
    private float nextCheck;
    private Camera flightCamera;

    public float Gain { get; set; } = 1f;
    public float Intensity => frameIntensity * viewFade;
    internal float Visibility => visibility * viewFade;
    internal float DirectSun => directSun;
    internal float WorldOpen => depthProbe.WorldOpen;
    internal float CockpitOpen => depthProbe.CockpitOpen;
    internal bool WorldDepthFresh => depthProbe.IsWorldFresh(Time.unscaledTime);
    internal bool CockpitDepthFresh => depthProbe.IsCockpitFresh(Time.unscaledTime);

    public void Tick(LevelInfo level, Camera camera, bool on, float dt, float transmission = 1f, Camera cockpitCamera = null)
    {
        if (on) Prewarm();
        Light current = level != null ? level.sun : null;
        if (current != sun) Release();
        sun = current;
        flightCamera = camera;
        bool sunUp = sun != null && sun.isActiveAndEnabled && sun.intensity > 0f;
        if (!on || !sunUp || camera == null)
        {
            depthProbe.Disarm();
            if (flare != null && flare.enabled) flare.enabled = false;
            visibility = viewFade = frameIntensity = directSun = 0f;
            return;
        }

        Vector3 toSun = -sun.transform.forward;
        Vector3 eye = camera.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero);
        viewFade = ViewFade(camera, toSun, out float sunU, out float sunV);
        if (viewFade <= 0f)
        {
            depthProbe.Disarm();
            visibility = Mathf.MoveTowards(visibility, 0f, 6f * dt);
            frameIntensity = 0f;
            directSun = 0f;
            if (flare != null && flare.enabled) flare.intensity = 0f;
            return;
        }

        if (flare == null)
        {
            flare = Proxy().AddComponent<LensFlareComponentSRP>();
            flare.useOcclusion = false;
            flare.allowOffScreen = true;
            flare.attenuationByLightShape = false;
            flare.maxAttenuationDistance = 1000f;
            flare.maxAttenuationScale = 1000f;
            flare.distanceAttenuationCurve = AnimationCurve.Constant(0f, 1f, 1f);
            flare.scaleByDistanceCurve = AnimationCurve.Constant(0f, 1f, 1f);
            flare.scale = 1f;
            flare.intensity = 0f;
            flare.lensFlareData = Data();
        }
        if (!flare.enabled) flare.enabled = true;

        bool cockpitActive = cockpitCamera != null && cockpitCamera.isActiveAndEnabled;
        depthProbe.Arm(camera, cockpitActive ? cockpitCamera : null, toSun);

        float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
        float now = Time.unscaledTime;
        if (now >= nextCheck)
        {
            nextCheck = now + CheckInterval;
            terrainBlocked = Physics.Raycast(eye, toSun, RayLength, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            bodyBlocked = SolidBodyBlocks(eye, toSun, cockpitActive);
        }

        bool onScreen = sunU >= 0f && sunU <= 1f && sunV >= 0f && sunV <= 1f;
        float open = SunDiscMath.CombineOcclusion(
            terrainBlocked, bodyBlocked, onScreen,
            depthProbe.IsWorldFresh(now), depthProbe.WorldOpen,
            cockpitActive, depthProbe.IsCockpitFresh(now), depthProbe.CockpitOpen);
        directSun = open;

        float through = Mathf.Clamp01(transmission);
        float target = open * SunDiscMath.AboveHorizon(elevation) * through * through * through;
        visibility = Mathf.MoveTowards(visibility, target, (target < visibility ? 18f : 4f) * dt);

        SunDiscMath.Transmission(elevation, WeatherState.Airless ? 1e6f : camera.transform.GlobalPosition().y, out float r, out float g, out float b);
        float peak = Mathf.Max(Mathf.Max(r, g), Mathf.Max(b, 1e-4f));
        var air = new Color(r / peak, g / peak, b / peak, 1f);
        LensFlareDataElementSRP[] elements = flare.lensFlareData.elements;
        elements[0].tint = HaloTint * air;
        elements[1].tint = RayTint * air;
        elements[2].tint = RayTint * air;

        frameIntensity = visibility * Gain * Mathf.Sqrt(0.2126f * r + 0.7152f * g + 0.0722f * b);
        flare.intensity = frameIntensity * viewFade;
    }

    private static readonly RaycastHit[] airframeHits = new RaycastHit[32];

    internal static bool SolidBodyBlocks(Vector3 eye, Vector3 toSun, bool inCockpit = false)
    {
        int mask = PhysicsLayers.OnlySolid.value & ~PhysicsLayers.StaticsMask.value;
        int count = Physics.RaycastNonAlloc(eye, toSun, airframeHits, SolidBodyRay, mask, QueryTriggerInteraction.Ignore);
        Transform ownCockpit = inCockpit && GameManager.GetLocalAircraft(out Aircraft local) && local != null && local.cockpit != null
            ? local.cockpit.transform : null;
        for (int i = 0; i < count; i++)
        {
            Collider hit = airframeHits[i].collider;
            if (hit == null) continue;
            if (ownCockpit != null && airframeHits[i].distance < 1.5f && hit.transform.IsChildOf(ownCockpit)) continue;
            Unit unit = hit.GetComponentInParent<Unit>();
            Transform root = unit != null ? unit.transform : null;
            if (IsGlass(hit.transform, root)) continue;
            return true;
        }
        return false;
    }

    internal static bool IsGlass(Transform part, Transform root)
    {
        int depth = 0;
        for (Transform t = part; t != null && t != root && (root != null || depth < 4); t = t.parent, depth++)
        {
            string name = t.name;
            if (name.IndexOf("canopy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("windscreen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("windshield", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    internal static float ViewFade(Camera camera, Vector3 toSun) => ViewFade(camera, toSun, out _, out _);

    internal static float ViewFade(Camera camera, Vector3 toSun, out float u, out float v)
    {
        u = v = -1f;
        Vector3 direction = camera.worldToCameraMatrix.MultiplyVector(toSun);
        float facing = -direction.z / Mathf.Max(direction.magnitude, 1e-5f);
        if (facing <= 0f) return 0f;
        Vector4 clip = camera.projectionMatrix * new Vector4(direction.x, direction.y, direction.z, 0f);
        if (clip.w <= 1e-5f) return 0f;
        u = clip.x / clip.w * 0.5f + 0.5f;
        v = clip.y / clip.w * 0.5f + 0.5f;
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(facing * 4f)) * SunDiscMath.ScreenFade(u, v);
    }

    private GameObject Proxy()
    {
        if (proxy == null)
        {
            proxy = new GameObject("BoscaliSummer.SunGlare");
            UnityEngine.Object.DontDestroyOnLoad(proxy);
            RenderPipelineManager.beginCameraRendering += PlaceForCamera;
        }
        return proxy;
    }

    private void PlaceForCamera(ScriptableRenderContext context, Camera camera)
    {
        if (proxy == null || flare == null || !flare.enabled || sun == null || camera == null || flightCamera == null) return;

        bool view = camera == flightCamera || camera.transform.IsChildOf(flightCamera.transform);
        flare.intensity = view ? frameIntensity * ViewFade(camera, -sun.transform.forward) : 0f;
        if (!view || flare.intensity <= 0f) return;
        int mask = camera.cullingMask;
        if (mask == 0) { flare.intensity = 0f; return; }
        if ((mask & (1 << proxy.layer)) == 0)
        {
            int layer = 0;
            while (layer < 32 && (mask & (1 << layer)) == 0) layer++;
            if (layer < 32) proxy.layer = layer;
        }
        float near = camera.nearClipPlane + Mathf.Max(0.001f, camera.nearClipPlane * 0.05f);
        float far = camera.farClipPlane - Mathf.Max(0.001f, camera.farClipPlane * 0.01f);
        if (far <= near) { flare.intensity = 0f; return; }
        Vector3 toSun = -sun.transform.forward;
        float forwardDepth = -camera.worldToCameraMatrix.MultiplyVector(toSun).z;
        float distance = Mathf.Clamp(ProxyDistance, near, far) / Mathf.Max(forwardDepth, 1e-5f);

        proxy.transform.position = camera.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero) + toSun * distance;
    }

    public void Release()
    {
        depthProbe.Release();
        if (proxy != null) RenderPipelineManager.beginCameraRendering -= PlaceForCamera;
        if (flare != null) flare.intensity = 0f;
        if (flare != null) UnityEngine.Object.Destroy(flare);
        if (proxy != null) UnityEngine.Object.Destroy(proxy);
        flare = null;
        proxy = null;
        sun = null;
        flightCamera = null;
        visibility = viewFade = frameIntensity = directSun = nextCheck = 0f;
        terrainBlocked = bodyBlocked = false;
    }

    internal static void ReleaseData()
    {
        if (data != null) UnityEngine.Object.Destroy(data);
        if (rays != null) UnityEngine.Object.Destroy(rays);
        data = null;
        rays = null;
    }

    private sealed class SunDepthProbe
    {
        private const float FreshSeconds = 0.35f;

        private readonly SlotPass world = new SlotPass("Boscali Sun World Occlusion", CameraRenderType.Base);
        private readonly SlotPass cockpit = new SlotPass("Boscali Sun Cockpit Occlusion", CameraRenderType.Overlay);
        private bool hooked;

        internal float WorldOpen => world.Open;
        internal float CockpitOpen => cockpit.Open;
        internal bool IsWorldFresh(float now) => world.IsFresh(now, FreshSeconds);
        internal bool IsCockpitFresh(float now) => cockpit.IsFresh(now, FreshSeconds);

        internal void Arm(Camera worldCamera, Camera cockpitCamera, Vector3 toSun)
        {
            if (!Supported()) { Disarm(); return; }
            world.Arm(worldCamera, toSun);
            cockpit.Arm(cockpitCamera, toSun);
            if (!hooked)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                hooked = true;
            }
        }

        internal void Disarm()
        {
            world.Disarm();
            cockpit.Disarm();
            if (hooked)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                hooked = false;
            }
        }

        internal void Release()
        {
            Disarm();
            world.Release();
            cockpit.Release();
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (rendering == null) return;
            float now = Time.unscaledTime;
            world.TryEnqueue(rendering, now);
            cockpit.TryEnqueue(rendering, now);
        }

        private static bool Supported() =>
            !Application.isBatchMode &&
            SystemInfo.supportsAsyncGPUReadback &&
            SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat);

        private sealed class PassData
        {
            internal TextureHandle SourceDepth, ActiveColor, ActiveDepth;
            internal RenderTexture Target;
            internal float U, V, HalfU, HalfV;
            internal Action<AsyncGPUReadbackRequest> OnReadback;
        }

        private sealed class SlotPass : ScriptableRenderPass
        {
            private const int PatchSize = 4;
            private const int PatchCount = PatchSize * PatchSize;
            private const float ProbeInterval = 0.033f;
            private const float PendingTimeout = 0.5f;

            private static readonly BaseRenderFunc<PassData, UnsafeGraphContext> Run = Execute;

            private readonly string label;
            private readonly CameraRenderType expectedType;
            private readonly float[] scratch = new float[PatchCount];
            private readonly Action<AsyncGPUReadbackRequest> readbackHandler;

            private Camera camera;
            private Vector3 toSun;
            private RenderTexture target;
            private bool active, pending;
            private int generation, issuedGeneration = -1;
            private float nextProbe, pendingSince, readNear, readFar;
            private float stamp = -100f;
            private float open = 1f;

            internal float Open => open;
            internal bool IsFresh(float now, float maxAge) => stamp >= 0f && now - stamp <= maxAge;

            internal SlotPass(string name, CameraRenderType renderType)
            {
                label = name;
                expectedType = renderType;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                ConfigureInput(ScriptableRenderPassInput.Depth);
                readbackHandler = OnReadback;
            }

            internal void Arm(Camera targetCamera, Vector3 sunDir)
            {
                if (targetCamera != camera)
                {
                    generation++;
                    issuedGeneration = -1;
                    camera = targetCamera;
                    stamp = -100f;
                    open = 1f;
                    nextProbe = 0f;
                }
                toSun = sunDir;
                active = targetCamera != null;
            }

            internal void Disarm()
            {
                active = false;
                generation++;
                issuedGeneration = -1;
                stamp = -100f;
                open = 1f;
            }

            internal void TryEnqueue(Camera rendering, float now)
            {
                if (!active || rendering != camera) return;
                if (pending && now - pendingSince > PendingTimeout) pending = false;
                if (pending || now < nextProbe) return;
                UniversalAdditionalCameraData cameraData = rendering.GetUniversalAdditionalCameraData();
                if (cameraData == null || cameraData.renderType != expectedType || cameraData.scriptableRenderer == null) return;
                cameraData.scriptableRenderer.EnqueuePass(this);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (!active || pending) return;
                UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
                if (cameraData == null || cameraData.camera != camera) return;
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (resources == null || !resources.cameraDepthTexture.IsValid() ||
                    !resources.activeColorTexture.IsValid() || !resources.activeDepthTexture.IsValid()) return;

                Vector4 clip = cameraData.GetProjectionMatrix() * cameraData.GetViewMatrix() *
                    new Vector4(toSun.x, toSun.y, toSun.z, 0f);
                if (clip.w <= 1e-5f) return;
                float u = clip.x / clip.w * 0.5f + 0.5f;
                float v = clip.y / clip.w * 0.5f + 0.5f;

                if (!EnsureTarget()) return;
                float fovRad = Mathf.Clamp(camera.fieldOfView, 5f, 150f) * Mathf.Deg2Rad;
                float halfV = Mathf.Clamp(Mathf.Tan(SunDiscMath.AngularRadiusDeg * Mathf.Deg2Rad) /
                    Mathf.Max(Mathf.Tan(fovRad * 0.5f), 0.05f), 0.002f, 0.03f);
                float halfU = halfV / Mathf.Max(camera.aspect, 0.25f);

                float now = Time.unscaledTime;
                readNear = camera.nearClipPlane;
                readFar = camera.farClipPlane;
                issuedGeneration = generation;
                pending = true;
                pendingSince = now;
                nextProbe = now + ProbeInterval;

                using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass(label, out PassData data);
                data.SourceDepth = resources.cameraDepthTexture;
                data.ActiveColor = resources.activeColorTexture;
                data.ActiveDepth = resources.activeDepthTexture;
                data.Target = target;
                data.U = u;
                data.V = v;
                data.HalfU = halfU;
                data.HalfV = halfV;
                data.OnReadback = readbackHandler;
                builder.UseTexture(data.SourceDepth, AccessFlags.Read);
                builder.UseTexture(data.ActiveColor, AccessFlags.ReadWrite);
                builder.UseTexture(data.ActiveDepth, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(Run);
            }

            private static void Execute(PassData data, UnsafeGraphContext context)
            {
                CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                RTHandle srcDepth = data.SourceDepth;
                bool topLeft = context.GetTextureUVOrigin(in data.SourceDepth) == TextureUVOrigin.TopLeft;
                Vector2 rtScale = srcDepth.useScaling
                    ? new Vector2(srcDepth.rtHandleProperties.rtHandleScale.x, srcDepth.rtHandleProperties.rtHandleScale.y)
                    : Vector2.one;
                SunDiscMath.PatchScaleBias(data.U, data.V, data.HalfU, data.HalfV, rtScale.x, rtScale.y, topLeft,
                    out float sx, out float sy, out float bx, out float by);
                cmd.SetRenderTarget(data.Target);
                Blitter.BlitTexture(cmd, srcDepth, new Vector4(sx, sy, bx, by), 0f, false);
                cmd.SetRenderTarget(data.ActiveColor, data.ActiveDepth);
                cmd.RequestAsyncReadback(data.Target, 0, TextureFormat.RFloat, data.OnReadback);
            }

            private void OnReadback(AsyncGPUReadbackRequest request)
            {
                pending = false;
                if (issuedGeneration != generation || request.hasError) return;
                NativeArray<float> raw = request.GetData<float>();
                int count = Mathf.Min(raw.Length, PatchCount);
                if (count <= 0) return;
                for (int i = 0; i < count; i++) scratch[i] = raw[i];
                open = SunDiscMath.OpenFraction(scratch, count, readNear, readFar, SystemInfo.usesReversedZBuffer);
                stamp = Time.unscaledTime;
            }

            private bool EnsureTarget()
            {
                if (target != null) return true;
                target = new RenderTexture(PatchSize, PatchSize, 0, RenderTextureFormat.RFloat)
                {
                    name = label,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                target.Create();
                return target.IsCreated();
            }

            internal void Release()
            {
                Disarm();
                camera = null;
                pending = false;
                nextProbe = 0f;
                if (target != null)
                {
                    UnityEngine.Object.Destroy(target);
                    target = null;
                }
            }
        }
    }

    private static LensFlareDataSRP Data()
    {
        if (data != null) return data;
        data = ScriptableObject.CreateInstance<LensFlareDataSRP>();
        data.name = "BoscaliSummer.SunGlare";
        data.hideFlags = HideFlags.DontSave;

        var halo = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Circle,
            localIntensity = 0.06f,
            tint = HaloTint,
            uniformScale = 3.2f,
            edgeOffset = 1f,
            fallOff = 0.5f,
            position = 0f
        };
        var burst = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Image,
            lensFlareTexture = Rays(),
            preserveAspectRatio = true,
            localIntensity = 0.3f,
            tint = RayTint,
            uniformScale = 6f,
            position = 0f
        };
        var core = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Circle,
            localIntensity = 0.6f,
            tint = RayTint,
            uniformScale = 1.5f,
            edgeOffset = 1f,
            fallOff = 0.55f,
            position = 0f
        };
        data.elements = new[] { halo, burst, core };
        return data;
    }

    private static Texture2D Rays()
    {
        if (rays != null) return rays;
        Prewarm();
        rays = new Texture2D(RaySize, RaySize, TextureFormat.RGBA32, true, true)
        {
            name = "BoscaliSummer.SunGlare.Rays",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.DontSave
        };
        rays.SetPixels32(rayPixels.Result);
        rays.Apply(true, true);
        return rays;
    }

    private static Color32[] RayPixels()
    {
        const int Bins = 1024, Count = 8;
        var strength = new float[Bins];
        var length = new float[Bins];
        var random = new System.Random(7);
        for (int ray = 0; ray < Count; ray++)
        {
            int centre = ray * (Bins / Count) + random.Next(-Bins / 24, Bins / 24);
            float s = 0.35f + 0.65f * (float)random.NextDouble(), reach = 0.4f + 0.5f * (float)random.NextDouble();
            for (int k = -10; k <= 10; k++)
            {
                int bin = (centre + k + Bins) % Bins;
                float edge = s * Mathf.Exp(-k * k * 0.07f);
                if (edge <= strength[bin]) continue;
                strength[bin] = edge; length[bin] = reach;
            }
        }
        var pixels = new Color32[RaySize * RaySize];
        float half = (RaySize - 1) * 0.5f;
        for (int y = 0; y < RaySize; y++)
            for (int x = 0; x < RaySize; x++)
            {
                float dx = (x - half) / half, dy = (y - half) / half;
                float radius = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = (Mathf.Atan2(dy, dx) / (2f * Mathf.PI) + 0.5f) * Bins;
                int bin = (int)angle % Bins, next = (bin + 1) % Bins;
                float blend = angle - Mathf.Floor(angle);
                float reach = Mathf.Lerp(length[bin], length[next], blend);
                float along = reach > 0f ? Mathf.Clamp01(1f - radius / reach) : 0f;
                byte v = (byte)(255f * Mathf.Lerp(strength[bin], strength[next], blend) * along * along * Mathf.Sqrt(along));
                pixels[y * RaySize + x] = new Color32(v, v, v, v);
            }
        return pixels;
    }
}
