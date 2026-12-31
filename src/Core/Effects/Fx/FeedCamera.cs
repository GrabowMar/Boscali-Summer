using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Fx;

internal enum FeedLook : byte
{
    Seeker,
    Eo,
    WhiteHot,
    Nvg,
}

/// <summary>
/// A second in-game camera that renders into a texture for cockpit video such as missile, drone, taxi or satellite feeds,
/// with its own frame rate, fog switch and thermal or night look.
/// </summary>
internal sealed class FeedCamera
{
    private readonly string name;
    private readonly int width, height;
    private readonly bool point;
    private FeedLook look;
    private Camera cam;
    private VolumeStack stack;
    private RenderTexture picture;
    private float nextFrame;
    private int enabledFrame;
    private bool hasRendered;
    private bool refused;

    public float Fps = 15f, FieldOfView = 40f, NearClip = 0.5f, FarClip = 0f;
    public bool DisableFog;

    private ColorAdjustments ours;

    private bool Hdr => true;

    private static readonly HashSet<Camera> Lenses = new HashSet<Camera>();
    private static readonly HashSet<Camera> FogOffLenses = new HashSet<Camera>();
    private static readonly HashSet<Camera> FogDisabledBy = new HashSet<Camera>();
    private static readonly List<Camera> CameraPruneScratch = new List<Camera>(8);
    private static bool fogHooked, savedFog;
    private static readonly HashSet<UniversalAdditionalCameraData> KnownCameraData = new HashSet<UniversalAdditionalCameraData>();
    private static readonly List<UniversalAdditionalCameraData> PruneScratch = new List<UniversalAdditionalCameraData>();

    internal static bool IsLens(Camera camera) => Lenses.Contains(camera);

    private static readonly Predicate<Camera> DeadLens = lens => lens == null;

    internal static void PruneDead()
    {
        if (Lenses.Count > 0)
        {
            CameraPruneScratch.Clear();
            foreach (Camera lens in Lenses)
                if (lens == null) CameraPruneScratch.Add(lens);
            for (int i = 0; i < CameraPruneScratch.Count; i++) Lenses.Remove(CameraPruneScratch[i]);
            CameraPruneScratch.Clear();
        }
        if (FogOffLenses.Count > 0)
        {
            CameraPruneScratch.Clear();
            foreach (Camera lens in FogOffLenses)
                if (lens == null) CameraPruneScratch.Add(lens);
            for (int i = 0; i < CameraPruneScratch.Count; i++) FogOffLenses.Remove(CameraPruneScratch[i]);
            CameraPruneScratch.Clear();
        }
        if (KnownCameraData.Count > 0)
        {
            PruneScratch.Clear();
            foreach (UniversalAdditionalCameraData known in KnownCameraData)
                if (known == null) PruneScratch.Add(known);
            for (int i = 0; i < PruneScratch.Count; i++) KnownCameraData.Remove(PruneScratch[i]);
            PruneScratch.Clear();
        }
        if (FogDisabledBy.Count > 0 && FogDisabledBy.RemoveWhere(DeadLens) > 0 && FogDisabledBy.Count == 0) RenderSettings.fog = savedFog;
    }

    internal static void TrackCameraData(UniversalAdditionalCameraData data)
    {
        if (data == null) return;
        if (KnownCameraData.Count >= 64)
        {
            PruneScratch.Clear();
            foreach (UniversalAdditionalCameraData known in KnownCameraData)
                if (known == null) PruneScratch.Add(known);
            for (int i = 0; i < PruneScratch.Count; i++) KnownCameraData.Remove(PruneScratch[i]);
            PruneScratch.Clear();
        }
        KnownCameraData.Add(data);
    }

    internal static void ReleaseAll()
    {
        Lenses.Clear();
        FogOffLenses.Clear();
        if (fogHooked)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginLensRender;
            RenderPipelineManager.endCameraRendering -= OnEndLensRender;
            fogHooked = false;
            if (FogDisabledBy.Count > 0)
            {
                RenderSettings.fog = savedFog;
                FogDisabledBy.Clear();
            }
        }
        CameraPruneScratch.Clear();
        KnownCameraData.Clear();
        PruneScratch.Clear();
        if (noise != null)
        {
            UnityEngine.Object.Destroy(noise);
            noise = null;
        }
    }

    internal static void CollectProtectedStacks(HashSet<VolumeStack> protectedStacks)
    {
        if (protectedStacks == null) return;
        foreach (Camera lens in Lenses)
            if (lens != null && lens.TryGetComponent(out UniversalAdditionalCameraData data) && data.volumeStack != null)
                protectedStacks.Add(data.volumeStack);
        PruneScratch.Clear();
        foreach (UniversalAdditionalCameraData data in KnownCameraData)
        {
            if (data == null) PruneScratch.Add(data);
            else if (data.volumeStack != null) protectedStacks.Add(data.volumeStack);
        }
        for (int i = 0; i < PruneScratch.Count; i++) KnownCameraData.Remove(PruneScratch[i]);
        PruneScratch.Clear();
    }

    public FeedCamera(string name, int width, int height, FeedLook look, bool pointFilter)
    {
        this.name = name;
        this.width = width;
        this.height = height;
        this.look = look;
        point = pointFilter;
    }

    public Texture Texture => picture;

    public FeedLook Look
    {
        get => look;
        set
        {
            if (look == value) return;
            look = value;
            if (stack != null) Grade(stack, look);
            if (cam != null) cam.allowHDR = Hdr;
        }
    }

    public bool Shoot(Vector3 position, Quaternion rotation, float now)
    {
        Settle();
        if (!Ensure()) return false;
        if (Fps > 0f)
        {
            float interval = 1f / Fps;
            if (hasRendered && now < nextFrame) return true;
            nextFrame = hasRendered && now - nextFrame < interval ? nextFrame + interval : now + interval;
        }
        cam.transform.SetPositionAndRotation(position, rotation);
        cam.fieldOfView = FieldOfView;
        cam.nearClipPlane = Mathf.Max(0.1f, NearClip);
        if (FarClip > 0f) cam.farClipPlane = FarClip;
        UpdateFogRegistration();
        if (Hdr && ours != null)
            ours.postExposure.value = Exposure() + (look == FeedLook.WhiteHot ? -0.35f : look == FeedLook.Nvg ? 0.15f : 0f);
        cam.enabled = true;
        enabledFrame = Time.frameCount;
        hasRendered = true;
        return true;
    }

    public bool WorldToViewport(Vector3 worldPos, out Vector3 viewport)
    {
        if (cam == null) { viewport = default; return false; }
        viewport = cam.WorldToViewportPoint(worldPos);
        return viewport.z > 0f;
    }

    private void UpdateFogRegistration()
    {
        if (cam == null) return;
        if (DisableFog)
        {
            FogOffLenses.Add(cam);
            if (!fogHooked)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginLensRender;
                RenderPipelineManager.endCameraRendering += OnEndLensRender;
                fogHooked = true;
            }
        }
        else
        {
            FogOffLenses.Remove(cam);
        }
    }

    private static void OnBeginLensRender(ScriptableRenderContext ctx, Camera c)
    {
        if (FogOffLenses.Count == 0 || c == null || !FogOffLenses.Contains(c)) return;
        if (FogDisabledBy.Add(c) && FogDisabledBy.Count == 1)
            savedFog = RenderSettings.fog;
        RenderSettings.fog = false;
    }

    private static void OnEndLensRender(ScriptableRenderContext ctx, Camera c)
    {
        if (FogDisabledBy.Count == 0 || c == null) return;
        if (FogDisabledBy.Remove(c) && FogDisabledBy.Count == 0)
            RenderSettings.fog = savedFog;
    }

    public void Idle()
    {
        Settle();
        if (cam != null) cam.enabled = false;
    }

    private void Settle()
    {
        if (cam != null && cam.enabled && Time.frameCount > enabledFrame) cam.enabled = false;
    }

    private bool Ensure()
    {
        if (refused) return false;
        if (picture == null)
        {
            picture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = name, filterMode = point ? FilterMode.Point : FilterMode.Bilinear };
            picture.Create();
            if (!FxRtPool.Own(picture))
            {
                picture.Release();
                UnityEngine.Object.Destroy(picture);
                picture = null;
                refused = true;
                return false;
            }
        }
        if (cam != null) return true;
        CameraStateManager state = SceneSingleton<CameraStateManager>.i;
        Camera main = state != null ? state.mainCamera : null;
        if (main == null) return false;
        cam = new GameObject(name + "Camera", typeof(Camera)).GetComponent<Camera>();
        hasRendered = false;
        nextFrame = 0f;
        cam.CopyFrom(main);
        cam.enabled = false;
        Lenses.Add(cam);
        cam.targetTexture = picture;
        cam.ResetAspect();
        cam.fieldOfView = FieldOfView;
        cam.nearClipPlane = Mathf.Max(0.1f, NearClip);
        if (FarClip > 0f) cam.farClipPlane = FarClip;
        UpdateFogRegistration();
        cam.allowHDR = Hdr;
        cam.allowMSAA = false;
        cam.depth = -10f;
        cam.cullingMask = main.cullingMask & ~((1 << PhysicsLayers.UI) | (1 << PhysicsLayers.HUD) | (1 << PhysicsLayers.Cockpit));
        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            TrackCameraData(data);
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            data.requiresDepthTexture = true;

            stack = VolumeManager.instance.CreateStack();
            Grade(stack, look);
            ours = stack.GetComponent<ColorAdjustments>();
            cam.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);
            data.volumeStack = stack;
            data.renderPostProcessing = true;
        }
        return true;
    }

    private static void Grade(VolumeStack s, FeedLook look)
    {
        bool mono = look == FeedLook.WhiteHot || look == FeedLook.Nvg;
        ColorAdjustments color = s.GetComponent<ColorAdjustments>();
        color.saturation.value = mono ? -100f : 0f;
        color.contrast.value = look == FeedLook.WhiteHot ? 36f : look == FeedLook.Nvg ? 24f : 4f;
        color.colorFilter.value = look == FeedLook.Nvg ? new Color(0.54f, 1.0f, 0.72f, 1f) : Color.white;
        color.postExposure.value = 0f;
        s.GetComponent<Tonemapping>().mode.value = TonemappingMode.ACES;
        s.GetComponent<Bloom>().active = false;
        s.GetComponent<FilmGrain>().active = false;
        s.GetComponent<Vignette>().active = false;
        s.GetComponent<ChromaticAberration>().active = false;
    }

    public void Release()
    {
        if (!ReferenceEquals(cam, null))
        {
            Lenses.Remove(cam);
            FogOffLenses.Remove(cam);
            if (FogDisabledBy.Remove(cam) && FogDisabledBy.Count == 0)
                RenderSettings.fog = savedFog;
        }
        if (cam != null)
        {
            cam.enabled = false;
            if (cam.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                KnownCameraData.Remove(data);
                if (ReferenceEquals(data.volumeStack, stack)) data.volumeStack = null;
            }
            UnityEngine.Object.Destroy(cam.gameObject);
        }
        cam = null;

        if (stack != null)
        {
            VolumeManager manager = VolumeManager.instance;
            if (manager != null)
            {
                if (ReferenceEquals(manager.stack, stack)) manager.ResetMainStack();
                VolumeStack defaultStack = GameRefs.UrpRefs.VolumeManagerDefaultStackRef != null
                    ? GameRefs.UrpRefs.VolumeManagerDefaultStackRef(manager)
                    : null;
                if (!ReferenceEquals(stack, defaultStack)) stack.Dispose();
            }
            else
            {
                stack.Dispose();
            }
        }

        stack = null;
        ours = null;
        if (picture != null)
        {
            FxRtPool.Disown(picture);
            picture.Release();
            UnityEngine.Object.Destroy(picture);
        }
        picture = null;
        nextFrame = 0f;
        hasRendered = false;
        refused = false;
    }

    private static float Exposure()
    {
        ColorAdjustments game = ExposureController.colorAdjustments;
        return game != null ? game.postExposure.value : 0f;
    }

    private static Texture2D noise;

    internal static Texture2D Noise()
    {
        if (noise != null) return noise;
        const int size = 128;

        noise = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
        {
            name = "BoscaliSummer.Grain",
            wrapMode = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave
        };
        var bytes = new byte[size * size * 4];
        var rng = new System.Random(1);
        rng.NextBytes(bytes);
        for (int i = 0; i < bytes.Length; i += 4)
            bytes[i + 1] = bytes[i + 2] = bytes[i + 3] = bytes[i];
        noise.LoadRawTextureData(bytes);
        noise.Apply(false, true);
        return noise;
    }
}

[HarmonyPatch]
internal static class FeedStackRecoveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.UrpRefs.CameraDataGetOrCreateVolumeStack;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(UniversalAdditionalCameraData __instance)
    {
        if (__instance == null) return;
        try
        {
            FeedCamera.TrackCameraData(__instance);
            VolumeStack stack = __instance.volumeStack;
            if (stack == null || stack.GetComponent<DepthOfField>() != null) return;
            VolumeManager manager = VolumeManager.instance;
            if (manager == null) return;
            VolumeStack replacement = manager.CreateStack();
            VolumeStack defaultStack = GameRefs.UrpRefs.VolumeManagerDefaultStackRef != null
                ? GameRefs.UrpRefs.VolumeManagerDefaultStackRef(manager)
                : null;
            if (ReferenceEquals(manager.stack, stack)) manager.ResetMainStack();
            __instance.volumeStack = replacement;
            if (!ReferenceEquals(stack, defaultStack)) stack.Dispose();
            Plugin.Logger?.LogWarning($"Replaced a disposed VolumeStack on camera '{__instance.name}'.");
        }
        catch (Exception ex)
        {
            PatchGuard.Report("FeedStackRecoveryPatch.Postfix", ex);
        }
    }
}
