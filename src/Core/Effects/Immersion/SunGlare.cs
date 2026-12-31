using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Draws filmic sun glare, starburst rays, and (on High+/Ultra+) restrained horizontal anamorphic streak &amp; optical
/// ghosts around the sun in a single <see cref="LensFlareComponentSRP"/> batch. Attenuates cleanly behind storm decks
/// and occludes against terrain, airframe, and cockpit geometry using tier-gated raycasts and GPU depth probes.
/// </summary>
internal sealed class SunGlare
{
    private const float CheckInterval = 0.1f;
    private const float RayLength = 40000f;
    private const float ProxyDistance = 2.5f;
    private const int RaySize = 256;
    private const int StreakWidth = 256, StreakHeight = 32;
    private const float SolidBodyRay = 400f;

    private static readonly Color HaloTint = new Color(1f, 0.93f, 0.82f, 1f);
    private static readonly Color RayTint = new Color(1f, 0.97f, 0.92f, 1f);
    private static readonly Color StreakWarmTint = new Color(1f, 0.86f, 0.64f, 1f);
    private static readonly Color StreakCoolTint = new Color(0.84f, 0.93f, 1f, 1f);
    private static readonly Color GhostAmberTint = new Color(1f, 0.82f, 0.55f, 1f);
    private static readonly Color GhostCyanTint = new Color(0.62f, 0.88f, 1f, 1f);

    private static LensFlareDataSRP data;
    private static Texture2D rays, streakTex;
    private static System.Threading.Tasks.Task<Color32[]> rayPixels;
    private static bool rayPixelsFailed;
    private static System.Threading.Tasks.Task<Color32[]> streakPixels;

    internal static void Prewarm()
    {
        rayPixels ??= System.Threading.Tasks.Task.Run(RayPixels);
        streakPixels ??= System.Threading.Tasks.Task.Run(StreakPixels);
    }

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
        byte tier = FxBus.Profile.SunGlareTier;
        bool active = on && tier > 0;
        if (active) Prewarm();
        Light current = level != null ? level.sun : null;
        if (current != sun) Release();
        sun = current;
        flightCamera = camera;
        bool sunUp = sun != null && sun.isActiveAndEnabled && sun.intensity > 0f;
        if (!active || !sunUp || camera == null)
        {
            depthProbe.Disarm();
            if (flare != null && flare.enabled) flare.enabled = false;
            visibility = viewFade = frameIntensity = directSun = 0f;
            return;
        }

        Vector3 toSun = -sun.transform.forward;
        Vector3 eye = camera.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero);
        viewFade = ViewFade(camera, toSun, out float sunU, out float sunV);

        // Separate sharp direct solar glare (rays, streak, ghosts) from diffused Sun-in-Cloud Mie forward scatter.
        // Heavy overcast & rain suppress glare cleanly (no storm-cloud starburst bleed), while thin/upper sunlit cloud
        // walls smoothly broaden the solar disc into a luminous diffused silver-gold Mie veil instead of snapping off!
        float through = Mathf.Clamp01(transmission);
        float cloudAtten = 1f;
        float sunMieHalo = 0f;
        if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot env) && env.ValidWeather)
        {
            float overcastMask = 1f - Scalar.SmoothStep(0.35f, 0.78f, env.CloudShade01);
            float rainMask = 1f - 0.88f * Scalar.Clamp01(env.Precipitation01);
            float fogMask = 1f - Scalar.SmoothStep(0.06f, 0.34f, env.CloudDensity01);
            cloudAtten = overcastMask * rainMask * fogMask;
            InCloudOpticalState optics = CinematicGradeMath.EvaluateInCloudOptics(
                env.CloudDensity01, through, env.CloudShade01, env.Precipitation01, toSun.y, 0f, reducedFlashes: true);
            sunMieHalo = optics.SunMieHalo01 * (0.35f + 0.65f * overcastMask);
        }
        else if (WeatherState.TrySample(camera.transform.GlobalPosition().x, camera.transform.GlobalPosition().z, out WeatherViewSample sky))
        {
            float coverMask = 1f - Scalar.SmoothStep(0.55f, 0.90f, sky.Cover);
            float rainMask = 1f - 0.85f * Scalar.Clamp01(sky.Rain01);
            cloudAtten = coverMask * rainMask;
        }

        float sharpPass = through * through * through * cloudAtten;
        float opticalPass = Mathf.Max(sharpPass, sunMieHalo * 0.68f);
        if (viewFade <= 0.01f || opticalPass <= 0.012f)
        {
            depthProbe.Disarm();
            visibility = Mathf.MoveTowards(visibility, 0f, 10f * dt);
            frameIntensity = visibility * Gain * opticalPass;
            directSun = 0f;
            if (flare != null && flare.enabled) flare.intensity = frameIntensity * viewFade;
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
        // Tier-gated GPU depth probes: T1 raycast-only; T2 world-only @ 15 Hz (avoids cockpit CopyDepth);
        // T3 world+cockpit @ 20 Hz; T4+ @ 30 Hz.
        if (tier >= 2)
        {
            float probeInterval = tier == 2 ? 0.067f : tier == 3 ? 0.050f : 0.033f;
            Camera probeCockpit = tier >= 3 && cockpitActive ? cockpitCamera : null;
            depthProbe.Arm(camera, probeCockpit, toSun, probeInterval);
        }
        else
        {
            depthProbe.Disarm();
        }

        float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
        float now = Time.unscaledTime;
        if (now >= nextCheck)
        {
            nextCheck = now + CheckInterval;
            terrainBlocked = Physics.Raycast(eye, toSun, RayLength, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            bodyBlocked = SolidBodyBlocks(eye, toSun, cockpitActive);
        }

        bool onScreen = sunU >= 0f && sunU <= 1f && sunV >= 0f && sunV <= 1f;
        bool expectCockpitProbe = tier >= 3 && cockpitActive;
        float open = SunDiscMath.CombineOcclusion(
            terrainBlocked, bodyBlocked, onScreen,
            tier >= 2 && depthProbe.IsWorldFresh(now), depthProbe.WorldOpen,
            expectCockpitProbe, expectCockpitProbe && depthProbe.IsCockpitFresh(now), depthProbe.CockpitOpen);
        directSun = open;

        float target = open * SunDiscMath.AboveHorizon(elevation) * opticalPass;
        visibility = Mathf.MoveTowards(visibility, target, (target < visibility ? 18f : 4f) * dt);

        float altitudeM = WeatherState.Airless ? 1e6f : camera.transform.GlobalPosition().y;
        SunDiscMath.Transmission(elevation, altitudeM, out float r, out float g, out float b);
        float peak = Mathf.Max(Mathf.Max(r, g), Mathf.Max(b, 1e-4f));
        var air = new Color(r / peak, g / peak, b / peak, 1f);

        float lowSun = 1f - Scalar.SmoothStep(4f, 28f, elevation);
        float highAlt = Scalar.SmoothStep(6000f, 16000f, altitudeM);
        float stratComp = CinematicGradeMath.StratosphericDiscCompression(altitudeM);
        float glareAltitudeScale = Mathf.Lerp(0.74f, 1f, Mathf.Clamp01((stratComp - 0.45f) / 0.55f));
        Color streakColor = Color.Lerp(Color.Lerp(StreakCoolTint, StreakWarmTint, lowSun), StreakCoolTint, highAlt * 0.7f) * air;

        // Relative share of sharp direct solar rays vs broad diffused in-cloud Mie scatter inside the single flare batch.
        float sharpShare = opticalPass > 1e-4f ? Mathf.Clamp01(sharpPass / opticalPass) : 0f;
        float mieBlend = Mathf.Clamp01(sunMieHalo * (1f - sharpShare * 0.85f));
        Color mieHaloTint = Color.Lerp(HaloTint * air, Color.Lerp(new Color(0.95f, 0.97f, 1f, 1f), new Color(1f, 0.91f, 0.76f, 1f), lowSun), mieBlend);

        LensFlareDataElementSRP[] elements = flare.lensFlareData.elements;
        elements[0].tint = mieHaloTint;
        elements[0].uniformScale = Mathf.Lerp(3.2f, 8.2f, mieBlend);
        elements[0].localIntensity = Mathf.Lerp(0.065f, 0.34f, mieBlend);
        elements[1].tint = RayTint * air;
        elements[1].localIntensity = (tier >= 2 ? 0.28f : 0.16f) * glareAltitudeScale * sharpShare;
        elements[2].tint = RayTint * air;
        elements[2].localIntensity = 0.62f * Mathf.Lerp(0.18f, 1f, sharpShare);

        // Element 3: restrained Ace Combat 8 horizontal anamorphic streak (High+/Ultra+/Cinematic, direct sun only)
        if (elements.Length > 3)
        {
            float anamorphicStrength = tier >= 4 ? 0.30f : tier == 3 ? 0.20f : 0f;
            elements[3].localIntensity = anamorphicStrength * (0.75f + 0.35f * lowSun) * glareAltitudeScale * sharpShare;
            elements[3].tint = streakColor;
        }
        // Elements 4 & 5: two delicate restrained chromatic lens ghosts (Ultra/Cinematic, direct sun only)
        if (elements.Length > 5)
        {
            float ghostGain = tier >= 4 ? (0.70f + 0.30f * lowSun) * sharpShare : 0f;
            elements[4].localIntensity = 0.036f * ghostGain;
            elements[4].tint = GhostAmberTint * air;
            elements[5].localIntensity = 0.026f * ghostGain;
            elements[5].tint = GhostCyanTint * air;
        }

        frameIntensity = visibility * Gain * glareAltitudeScale * Mathf.Sqrt(0.2126f * r + 0.7152f * g + 0.0722f * b);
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
        if (!view) { flare.intensity = 0f; return; }
        Vector3 toSun = -sun.transform.forward;
        flare.intensity = frameIntensity * ViewFade(camera, toSun);
        if (flare.intensity <= 0f) return;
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
        // The last camera of the stack draws the flare, and the cockpit's may see at another angle than the world's, which draws the sun: put it where the world shows it.
        Vector3 ahead = camera.worldToCameraMatrix.MultiplyVector(toSun);
        Matrix4x4 world = flightCamera.projectionMatrix, own = camera.projectionMatrix;
        ahead.x *= world.m00 / own.m00;
        ahead.y *= world.m11 / own.m11;
        toSun = camera.cameraToWorldMatrix.MultiplyVector(ahead);
        float forwardDepth = -ahead.z;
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
        if (streakTex != null) UnityEngine.Object.Destroy(streakTex);
        data = null;
        rays = null;
        streakTex = null;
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

        internal void Arm(Camera worldCamera, Camera cockpitCamera, Vector3 toSun, float intervalSeconds)
        {
            if (!Supported()) { Disarm(); return; }
            world.Arm(worldCamera, toSun, intervalSeconds);
            if (cockpitCamera != null) cockpit.Arm(cockpitCamera, toSun, intervalSeconds);
            else cockpit.Disarm();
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
            internal AsyncReadbackTickets Tickets;
            internal int Generation;
        }

        private sealed class SlotPass : ScriptableRenderPass
        {
            private const int PatchSize = 4;
            private const int PatchCount = PatchSize * PatchSize;
            private const float PendingTimeout = 0.5f;

            private static readonly BaseRenderFunc<PassData, UnsafeGraphContext> Run = Execute;

            private readonly string label;
            private readonly CameraRenderType expectedType;
            private readonly float[] scratch = new float[PatchCount];
            private readonly AsyncReadbackTickets readbackTickets;

            private Camera camera;
            private Vector3 toSun;
            private RenderTexture target;
            private bool active, pending;
            private int generation, issuedGeneration = -1;
            private float probeInterval = 0.033f;
            private float nextProbe, pendingSince, readNear, readFar;
            private float stamp = -100f;
            private float open = 1f;

            internal float Open => open;
            internal bool IsFresh(float now, float maxAge) => stamp >= 0f && now - stamp <= maxAge;

            internal SlotPass(string name, CameraRenderType renderType)
            {
                label = name;
                expectedType = renderType;
                readbackTickets = new AsyncReadbackTickets(OnReadback);
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            internal void Arm(Camera targetCamera, Vector3 sunDir, float intervalSeconds)
            {
                probeInterval = Mathf.Clamp(intervalSeconds, 0.025f, 0.25f);
                if (targetCamera != camera)
                {
                    generation++;
                    pending = false;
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
                pending = false;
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
                int requestGeneration = generation;
                pending = true;
                pendingSince = now;
                nextProbe = now + probeInterval;

                using IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass(label, out PassData data);
                data.SourceDepth = resources.cameraDepthTexture;
                data.ActiveColor = resources.activeColorTexture;
                data.ActiveDepth = resources.activeDepthTexture;
                data.Target = target;
                data.U = u;
                data.V = v;
                data.HalfU = halfU;
                data.HalfV = halfV;
                data.Tickets = readbackTickets;
                data.Generation = requestGeneration;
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
                cmd.RequestAsyncReadback(data.Target, 0, TextureFormat.RFloat, data.Tickets.Rent(data.Generation));
            }

            private void OnReadback(AsyncGPUReadbackRequest request, int requestGeneration)
            {
                if (requestGeneration != generation) return;
                pending = false;
                if (request.hasError) return;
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
                    target.Release();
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
            localIntensity = 0.065f,
            tint = HaloTint,
            uniformScale = 3.2f,
            edgeOffset = 1f,
            fallOff = 0.5f,
            position = 0f
        };
        Texture2D rayTex = Rays();
        var burst = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Image,
            lensFlareTexture = rayTex,
            preserveAspectRatio = true,
            localIntensity = 0.28f,
            tint = RayTint,
            uniformScale = 5.5f,
            position = 0f
        };
        var core = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Circle,
            localIntensity = 0.62f,
            tint = RayTint,
            uniformScale = 1.45f,
            edgeOffset = 1f,
            fallOff = 0.55f,
            position = 0f
        };
        var anamorphic = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Image,
            lensFlareTexture = Streak(),
            preserveAspectRatio = false,
            sizeXY = new Vector2(12.5f, 0.72f),
            uniformScale = 1f,
            localIntensity = 0f,
            tint = StreakWarmTint,
            position = 0f
        };
        var ghostWarm = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Circle,
            localIntensity = 0f,
            tint = GhostAmberTint,
            uniformScale = 1.15f,
            edgeOffset = 0.75f,
            fallOff = 0.45f,
            position = 0.52f
        };
        var ghostCool = new LensFlareDataElementSRP
        {
            flareType = SRPLensFlareType.Circle,
            localIntensity = 0f,
            tint = GhostCyanTint,
            uniformScale = 0.72f,
            edgeOffset = 0.85f,
            fallOff = 0.50f,
            position = 1.12f
        };
        data.elements = new[] { halo, burst, core, anamorphic, ghostWarm, ghostCool };
        return data;
    }

    private static Texture2D Rays()
    {
        if (rays != null) return rays;
        if (rayPixelsFailed) return null;
        Prewarm();
        Color32[] pixels;
        try
        {
            pixels = rayPixels.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            rayPixelsFailed = true;
            ModLog.WarnOnce("SunGlare.Rays", ex);
            return null;
        }
        rays = new Texture2D(RaySize, RaySize, TextureFormat.RGBA32, true, true)
        {
            name = "BoscaliSummer.SunGlare.Rays",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.DontSave
        };
        rays.SetPixels32(pixels);
        rays.Apply(true, true);
        return rays;
    }

    private static Texture2D Streak()
    {
        if (streakTex != null) return streakTex;
        Prewarm();
        streakTex = new Texture2D(StreakWidth, StreakHeight, TextureFormat.RGBA32, false, true)
        {
            name = "BoscaliSummer.SunGlare.Anamorphic",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        streakTex.SetPixels32(streakPixels.Result);
        streakTex.Apply(false, true);
        return streakTex;
    }

    private static Color32[] RayPixels()
    {
        const int Bins = 512, Count = 8;
        var strength = new float[Bins];
        var length = new float[Bins];
        var random = new System.Random(7);
        for (int ray = 0; ray < Count; ray++)
        {
            int centre = ray * (Bins / Count) + random.Next(-Bins / 24, Bins / 24);
            float s = 0.35f + 0.65f * (float)random.NextDouble(), reach = 0.4f + 0.5f * (float)random.NextDouble();
            for (int k = -5; k <= 5; k++)
            {
                int bin = (centre + k + Bins) % Bins;
                float edge = s * Mathf.Exp(-k * k * 0.28f);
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

    private static Color32[] StreakPixels()
    {
        var pixels = new Color32[StreakWidth * StreakHeight];
        for (int y = 0; y < StreakHeight; y++)
        {
            float vy = (y + 0.5f) / StreakHeight * 2f - 1f;
            float coreY = Mathf.Exp(-vy * vy * 22f);
            float haloY = Mathf.Exp(-vy * vy * 5.5f) * 0.32f;
            float edgeY = 1f - Scalar.SmoothStep(0.75f, 1f, Mathf.Abs(vy));
            for (int x = 0; x < StreakWidth; x++)
            {
                float vx = (x + 0.5f) / StreakWidth * 2f - 1f;
                float ax = Mathf.Abs(vx);
                float along = Mathf.Exp(-ax * 3.8f) * (1f - Scalar.SmoothStep(0.78f, 1f, ax));
                float hotCenter = Mathf.Exp(-ax * ax * 18f);
                float intensity = Mathf.Clamp01((coreY * (0.65f + 0.35f * hotCenter) + haloY) * along * edgeY);
                byte v = (byte)(255f * intensity);
                pixels[y * StreakWidth + x] = new Color32(v, v, v, v);
            }
        }
        return pixels;
    }
}
