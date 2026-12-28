using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Fx;

internal static class TextureBake
{
    internal static Texture2D Make(string name, int w, int h, Func<int, int, Color32> pixel, bool linear = false, bool mips = false)
    {
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, mips, linear)
            { name = name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                pixels[y * w + x] = pixel(x, y);
        texture.SetPixels32(pixels);
        texture.Apply(mips, true);
        return texture;
    }
}

internal static class VolumeFrustum
{
    internal static Matrix4x4 Rays(Matrix4x4 inverseView, Matrix4x4 inverseProjection)
    {
        var m = new Matrix4x4();
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = inverseProjection.MultiplyPoint(new Vector3((i & 1) == 0 ? -1f : 1f,
                i < 2 ? -1f : 1f, -1f));
            m.SetRow(i, inverseView.MultiplyVector(corner / -corner.z));
        }
        return m;
    }
}

/// <summary>
/// Frees post-processing volume stacks that no camera uses any more when the player clears the mod's cache, sparing those
/// of game cameras and video feeds.
/// </summary>
internal static class RenderCacheMaintenance
{
    public static int ClearUnusedStacks(out string error)
    {
        error = null;
        int cleared = 0;
        try
        {
            Func<List<VolumeStack>> readCache = GameRefs.UrpRefs.ReadCachedVolumeStacks;
            var defaultStackRef = GameRefs.UrpRefs.VolumeManagerDefaultStackRef;
            if (readCache == null || defaultStackRef == null)
            {
                error = "Unused render cache is unavailable in this renderer version.";
                return 0;
            }
            List<VolumeStack> cache = readCache();
            if (cache == null || cache.Count == 0) return 0;
            VolumeManager manager = VolumeManager.instance;
            var protectedStacks = new HashSet<VolumeStack> { manager != null ? defaultStackRef(manager) : null };
            foreach (Camera cam in Camera.allCameras)
                ProtectCamera(cam);
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            if (cameras != null)
            {
                ProtectCamera(cameras.mainCamera);
                ProtectCamera(cameras.cockpitCamRender);
            }
            FeedCamera.CollectProtectedStacks(protectedStacks);
            var visitedRoots = new HashSet<Transform>();
            var camScratch = new List<UniversalAdditionalCameraData>(8);
            ScanRoot(Datum.origin);
            if (cameras != null) ScanRoot(cameras.transform);
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level != null) ScanRoot(level.transform);
            GameplayUI gameplayUi = SceneSingleton<GameplayUI>.i;
            if (gameplayUi != null)
            {
                if (gameplayUi.menuCanvas != null) ScanRoot(gameplayUi.menuCanvas.transform);
                if (gameplayUi.gameplayCanvas != null) ScanRoot(gameplayUi.gameplayCanvas.transform);
            }
            DynamicMap dynamicMap = SceneSingleton<DynamicMap>.i;
            if (dynamicMap != null) ScanRoot(dynamicMap.transform);

            void ProtectCamera(Camera cam)
            {
                if (cam == null || !cam.TryGetComponent(out UniversalAdditionalCameraData data)) return;
                if (data.volumeStack != null) protectedStacks.Add(data.volumeStack);
                List<Camera> stack = data.cameraStack;
                if (stack == null) return;
                for (int i = 0; i < stack.Count; i++)
                {
                    Camera overlay = stack[i];
                    if (overlay != null && overlay.TryGetComponent(out UniversalAdditionalCameraData overlayData) &&
                        overlayData.volumeStack != null)
                        protectedStacks.Add(overlayData.volumeStack);
                }
            }

            void ScanRoot(Transform candidate)
            {
                if (candidate == null) return;
                Transform root = candidate.root;
                if (root == null || !visitedRoots.Add(root)) return;
                camScratch.Clear();
                root.GetComponentsInChildren(true, camScratch);
                for (int c = 0; c < camScratch.Count; c++)
                    if (camScratch[c] != null && camScratch[c].volumeStack != null)
                        protectedStacks.Add(camScratch[c].volumeStack);
            }
            VolumeStack[] unused = cache.ToArray();
            cache.Clear();
            var seen = new HashSet<VolumeStack>();
            foreach (VolumeStack stack in unused)
            {
                if (stack == null || protectedStacks.Contains(stack) || !seen.Add(stack)) continue;
                try
                {
                    if (ReferenceEquals(manager.stack, stack)) manager.ResetMainStack();
                    stack.Dispose();
                    cleared++;
                }
                catch (Exception failure) { error = "An unused render stack could not be released: " + failure.Message; }
            }
        }
        catch (Exception failure) { error = "Unused render cache could not be read: " + failure.Message; }
        return cleared;
    }
}
