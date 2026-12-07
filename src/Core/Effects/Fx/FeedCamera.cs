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
}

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
    private bool refused;

    public float Fps = 15f, FieldOfView = 40f;

    private ColorAdjustments ours;

    private bool Hdr => true;

    private static readonly HashSet<Camera> Lenses = new HashSet<Camera>();
    private static readonly HashSet<UniversalAdditionalCameraData> KnownCameraData = new HashSet<UniversalAdditionalCameraData>();
    private static readonly List<UniversalAdditionalCameraData> PruneScratch = new List<UniversalAdditionalCameraData>();

    internal static bool IsLens(Camera camera) => Lenses.Contains(camera);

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
        cam.transform.SetPositionAndRotation(position, rotation);
        cam.fieldOfView = FieldOfView;
        if (now < nextFrame) return true;
        nextFrame = now + 1f / Mathf.Max(1f, Fps);
        if (Hdr && ours != null)
            ours.postExposure.value = Exposure() + (look == FeedLook.WhiteHot ? -0.4f : 0f);
        cam.enabled = true;
        enabledFrame = Time.frameCount;
        return true;
    }

    public bool Project(Vector3 world, out Vector2 viewport)
    {
        viewport = default;
        if (cam == null) return false;
        Vector3 p = cam.WorldToViewportPoint(world);
        viewport = (Vector2)p;
        return p.z > 0f;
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
        cam.CopyFrom(main);
        cam.enabled = false;
        Lenses.Add(cam);
        cam.targetTexture = picture;
        cam.ResetAspect();
        cam.fieldOfView = FieldOfView;
        cam.nearClipPlane = 0.5f;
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
        bool mono = look == FeedLook.WhiteHot;
        ColorAdjustments color = s.GetComponent<ColorAdjustments>();
        color.saturation.value = mono ? -100f : 0f;
        color.contrast.value = 0f;
        color.postExposure.value = 0f;
        s.GetComponent<Tonemapping>().mode.value = TonemappingMode.ACES;
        s.GetComponent<Bloom>().active = false;
        s.GetComponent<FilmGrain>().active = false;
        s.GetComponent<Vignette>().active = false;
        s.GetComponent<ChromaticAberration>().active = false;
    }

    public void Release()
    {
        Lenses.Remove(cam);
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
                VolumeStack defaultStack = GameRefs.UrpRefs.VolumeManagerDefaultStack != null
                    ? GameRefs.UrpRefs.VolumeManagerDefaultStack.GetValue(manager) as VolumeStack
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

        noise = new Texture2D(size, size, TextureFormat.RGBA32, false, true) { name = "BoscaliSummer.Grain", wrapMode = TextureWrapMode.Repeat };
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
            VolumeStack defaultStack = GameRefs.UrpRefs.VolumeManagerDefaultStack != null
                ? GameRefs.UrpRefs.VolumeManagerDefaultStack.GetValue(manager) as VolumeStack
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
