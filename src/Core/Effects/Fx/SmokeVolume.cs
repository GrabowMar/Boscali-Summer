using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Fx;

internal static class SmokeVolume
{
    private const int ImpulseSlots = 4;
    private const int MaxScans = 12;
    private const float RepeatScanInterval = 120f;
    private const float DepthCheckInterval = 1f;
    private static readonly float[] ScanLadder = { 0f, 4f, 12f, 30f, 60f };

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int DensityId = Shader.PropertyToID("_Density");
    private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
    private static readonly int ErosionId = Shader.PropertyToID("_Erosion");
    private static readonly int ScatterId = Shader.PropertyToID("_Scatter");
    private static readonly int SoftnessId = Shader.PropertyToID("_Softness");
    private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    private static readonly int WrapId = Shader.PropertyToID("_Wrap");
    private static readonly int AmbientScaleId = Shader.PropertyToID("_AmbientScale");
    private static readonly int FlowId = Shader.PropertyToID("_Flow");
    private static readonly int NearFadeEndId = Shader.PropertyToID("_NearFadeEnd");
    private static readonly int FarFadeId = Shader.PropertyToID("_FarFade");

    private static readonly int SunDirId = Shader.PropertyToID("_SmokeVolumeSunDir");
    private static readonly int SunColorId = Shader.PropertyToID("_SmokeVolumeSunColor");
    private static readonly int AmbientSkyId = Shader.PropertyToID("_SmokeVolumeAmbientSky");
    private static readonly int AmbientGroundId = Shader.PropertyToID("_SmokeVolumeAmbientGround");
    private static readonly int WindId = Shader.PropertyToID("_SmokeVolumeWind");
    private static readonly int ParamsId = Shader.PropertyToID("_SmokeVolumeParams");
    private static readonly int LodId = Shader.PropertyToID("_SmokeVolumeLod");
    private static readonly int ImpulseId = Shader.PropertyToID("_SmokeVolumeImpulse");
    private static readonly int ImpulseHeatId = Shader.PropertyToID("_SmokeVolumeImpulseHeat");

    private sealed class MaterialBaseline
    {
        public Shader OriginalShader;
        public string[] Keywords;
        public int RenderQueue;
        public Texture OriginalTex;
        public Vector2 TexScale;
        public Vector2 TexOffset;
        public Color OriginalTint;
        public bool HasTex;
        public bool HasTint;
    }

    private sealed class TrackedMaterial
    {
        public int InstanceId;
        public Material Material;
        public string NormalizedName;
        public Shader OriginalShader;
        public string[] Keywords;
        public int RenderQueue;
        public Texture OriginalTex;
        public Vector2 TexScale;
        public Vector2 TexOffset;
        public Color OriginalTint;
        public bool HasTex;
        public bool HasTint;
        public bool Converted;
    }

    private struct PulseSlot
    {
        public Vector3 Position;
        public float BaseRadius;
        public float BornAt;
        public bool Active;
    }

    private static readonly Dictionary<string, MaterialBaseline> baselines =
        new Dictionary<string, MaterialBaseline>(16, StringComparer.Ordinal);
    private static readonly Dictionary<string, Material> nuclearRestoredMaterials =
        new Dictionary<string, Material>(8, StringComparer.Ordinal);
    private static readonly Dictionary<int, TrackedMaterial> trackedById =
        new Dictionary<int, TrackedMaterial>(32);
    private static readonly List<TrackedMaterial> tracked = new List<TrackedMaterial>(32);
    private static readonly PulseSlot[] pulses = new PulseSlot[ImpulseSlots];
    private static readonly Vector4[] impulseVectors = new Vector4[ImpulseSlots];
    private static readonly Vector4[] impulseHeat = new Vector4[ImpulseSlots];

    private static bool active;
    private static bool softDepthAvailable;
    private static bool needScanReset;
    private static float nextDepthCheck;
    private static float sceneStartTime;
    private static float nextScanAt;
    private static float lastNow;
    private static int scanCount;
    private static int convertedCount;
    private static int activePulseCount;
    private static int ringCursor;
    private static long lastDriveUs;
    private static bool globalsSeeded;

    public static bool IsActive => active && SmokeVolumeShader.IsLoaded;

    public static void RestoreNuclearParticles(GameObject blastRoot)
    {
        if (blastRoot == null || baselines.Count == 0) return;
        ParticleSystemRenderer[] renderers = blastRoot.GetComponentsInChildren<ParticleSystemRenderer>(true);
        if (renderers == null || renderers.Length == 0) return;
        Shader volumeShader = SmokeVolumeShader.Load();

        for (int i = 0; i < renderers.Length; i++)
        {
            ParticleSystemRenderer psr = renderers[i];
            if (psr == null) continue;
            Material mat = psr.sharedMaterial;
            if (mat == null) continue;
            string norm = SmokeVolumeRules.NormalizeMaterialName(mat.name);
            if (!baselines.TryGetValue(norm, out MaterialBaseline baseline) || baseline.OriginalShader == null) continue;
            if (volumeShader != null && mat.shader != volumeShader && !trackedById.ContainsKey(mat.GetInstanceID())) continue;

            Material restored = GetOrCreateNuclearMaterial(norm, mat, baseline);
            if (restored != null) psr.sharedMaterial = restored;
        }
    }

    private static Material GetOrCreateNuclearMaterial(string norm, Material source, MaterialBaseline baseline)
    {
        if (nuclearRestoredMaterials.TryGetValue(norm, out Material cached) && cached != null)
            return cached;

        try
        {
            var restored = new Material(source)
            {
                name = norm + "_nuclear_lit",
                hideFlags = HideFlags.HideAndDontSave,
            };
            restored.shader = baseline.OriginalShader;
            restored.shaderKeywords = baseline.Keywords ?? Array.Empty<string>();
            restored.renderQueue = baseline.RenderQueue;
            if (baseline.HasTex && baseline.OriginalTex != null)
            {
                if (restored.HasProperty(BaseMapId))
                {
                    restored.SetTexture(BaseMapId, baseline.OriginalTex);
                    restored.SetTextureScale(BaseMapId, baseline.TexScale);
                    restored.SetTextureOffset(BaseMapId, baseline.TexOffset);
                }
                else if (restored.HasProperty(MainTexId))
                {
                    restored.SetTexture(MainTexId, baseline.OriginalTex);
                    restored.SetTextureScale(MainTexId, baseline.TexScale);
                    restored.SetTextureOffset(MainTexId, baseline.TexOffset);
                }
            }
            if (baseline.HasTint)
            {
                if (restored.HasProperty(BaseColorId)) restored.SetColor(BaseColorId, baseline.OriginalTint);
                else if (restored.HasProperty(TintColorId)) restored.SetColor(TintColorId, baseline.OriginalTint);
                else if (restored.HasProperty(ColorId)) restored.SetColor(ColorId, baseline.OriginalTint);
            }
            nuclearRestoredMaterials[norm] = restored;
            return restored;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("SmokeVolume.RestoreNuclear", ex);
            return null;
        }
    }

    public static bool TryGetVanillaTexture(string normalizedName, out Texture texture, out Vector2 scale, out Vector2 offset)
    {
        if (!string.IsNullOrEmpty(normalizedName) && baselines.TryGetValue(normalizedName, out MaterialBaseline b) && b.HasTex && b.OriginalTex != null)
        {
            texture = b.OriginalTex;
            scale = b.TexScale;
            offset = b.TexOffset;
            return true;
        }
        texture = null;
        scale = Vector2.one;
        offset = Vector2.zero;
        return false;
    }

    public static bool ConfigureVolumeMaterial(Material mat, Texture tex, Vector2 scale, Vector2 offset, SmokeMaterialProfile profile, Color tint)
    {
        if (mat == null || !IsActive) return false;
        Shader shader = SmokeVolumeShader.Load();
        if (shader == null) return false;
        mat.shader = shader;
        mat.shaderKeywords = Array.Empty<string>();
        mat.renderQueue = (int)RenderQueue.Transparent;
        if (tex != null)
        {
            mat.SetTexture(MainTexId, tex);
            mat.SetTextureScale(MainTexId, scale);
            mat.SetTextureOffset(MainTexId, offset);
        }
        mat.SetColor(TintColorId, tint);
        mat.SetFloat(DensityId, profile.Density);
        mat.SetFloat(BrightnessId, profile.Brightness);
        mat.SetFloat(ErosionId, profile.Erosion);
        mat.SetFloat(ScatterId, profile.Scatter);
        mat.SetFloat(SoftnessId, profile.Softness);
        mat.SetFloat(NoiseScaleId, profile.NoiseScale);
        mat.SetFloat(WrapId, profile.Wrap);
        mat.SetFloat(AmbientScaleId, profile.AmbientScale);
        mat.SetFloat(FlowId, profile.Flow);
        mat.SetFloat(NearFadeEndId, profile.NearFadeEnd);
        mat.SetFloat(FarFadeId, profile.FarFade);
        return true;
    }

    public static void Pulse(Vector3 worldPos, float radius)
    {
        if (!active || !SmokeVolumeShader.IsLoaded || radius <= 0f || float.IsNaN(radius) || float.IsInfinity(radius))
            return;

        int slot = -1;
        for (int i = 0; i < ImpulseSlots; i++)
        {
            if (!pulses[i].Active)
            {
                slot = i;
                break;
            }
        }
        if (slot < 0)
        {
            slot = ringCursor;
            ringCursor = (ringCursor + 1) % ImpulseSlots;
        }

        pulses[slot] = new PulseSlot
        {
            Position = worldPos,
            BaseRadius = radius,
            BornAt = lastNow,
            Active = true,
        };
    }

    public static void Drive(bool enabled, float particleScale, float now)
    {
        long startTicks = Stopwatch.GetTimestamp();
        float prevNow = lastNow;
        lastNow = now;

        if (!enabled)
        {
            if (active || convertedCount > 0)
            {
                RestoreAll();
                ClearPulses();
                UploadZeroImpulses();
                active = false;
            }
            lastDriveUs = ElapsedMicros(startTicks);
            return;
        }

        Shader shader = SmokeVolumeShader.Load();
        if (shader == null)
        {
            active = false;
            lastDriveUs = ElapsedMicros(startTicks);
            return;
        }

        if (!active || needScanReset || now < prevNow)
        {
            active = true;
            needScanReset = false;
            sceneStartTime = now;
            scanCount = 0;
            nextScanAt = now;
            nextDepthCheck = now;
        }

        if (scanCount < MaxScans && now >= nextScanAt)
        {
            ScanAndConvert(shader);
            ScheduleNextScan(now);
        }

        if (now >= nextDepthCheck)
        {
            softDepthAvailable = CheckSoftDepth();
            nextDepthCheck = now + DepthCheckInterval;
        }

        UploadGlobals(particleScale, now);
        UpdateImpulses(now);
        globalsSeeded = true;
        lastDriveUs = ElapsedMicros(startTicks);
    }

    public static void ResetForScene()
    {
        ClearPulses();
        UploadZeroImpulses();
        PruneDestroyed();
        scanCount = 0;
        needScanReset = true;
    }

    public static void Release()
    {
        RestoreAll();
        ClearPulses();
        if (globalsSeeded)
        {
            UploadZeroImpulses();
            globalsSeeded = false;
        }
        foreach (Material mat in nuclearRestoredMaterials.Values)
            if (mat != null) UnityEngine.Object.Destroy(mat);
        nuclearRestoredMaterials.Clear();
        tracked.Clear();
        trackedById.Clear();
        baselines.Clear();
        active = false;
        softDepthAvailable = false;
        needScanReset = false;
        scanCount = 0;
        convertedCount = 0;
        activePulseCount = 0;
        ringCursor = 0;
        lastDriveUs = 0;
        SmokeVolumeShader.ClearCache();
    }

    public static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["smokeVolume.enabled"] = active;
        state["smokeVolume.shaderReady"] = SmokeVolumeShader.IsLoaded;
        state["smokeVolume.converted"] = convertedCount;
        state["smokeVolume.tracked"] = tracked.Count;
        state["smokeVolume.baselines"] = baselines.Count;
        state["smokeVolume.scans"] = scanCount;
        state["smokeVolume.activePulses"] = activePulseCount;
        state["smokeVolume.softDepth"] = softDepthAvailable;
        state["smokeVolume.lastDriveUs"] = lastDriveUs;
    }

    private static void ScheduleNextScan(float now)
    {
        scanCount++;
        if (scanCount < ScanLadder.Length)
            nextScanAt = sceneStartTime + ScanLadder[scanCount];
        else
            nextScanAt = now + RepeatScanInterval;
    }

    private static void ScanAndConvert(Shader target)
    {
        PruneDestroyed();
        Material[] materials;
        try
        {
            materials = Resources.FindObjectsOfTypeAll<Material>();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("SmokeVolume.Scan", ex);
            return;
        }

        if (materials == null) return;
        for (int i = 0; i < materials.Length; i++)
        {
            Material mat = materials[i];
            if (mat == null) continue;
            string norm = SmokeVolumeRules.NormalizeMaterialName(mat.name);
            if (!SmokeVolumeRules.TryGetProfile(norm, out SmokeMaterialProfile profile)) continue;

            int id = mat.GetInstanceID();
            if (trackedById.TryGetValue(id, out TrackedMaterial existing))
            {
                if (!existing.Converted && mat.shader != target)
                {
                    ApplyShader(mat, existing, profile, target);
                    existing.Converted = true;
                    convertedCount++;
                }
                continue;
            }

            if (mat.shader == target)
            {
                // Post-conversion (Instance) clone: register against the normalized-name baseline so teardown restores it.
                if (!baselines.TryGetValue(norm, out MaterialBaseline baseline)) continue;
                var cloneEntry = new TrackedMaterial
                {
                    InstanceId = id,
                    Material = mat,
                    NormalizedName = norm,
                    OriginalShader = baseline.OriginalShader,
                    Keywords = baseline.Keywords,
                    RenderQueue = baseline.RenderQueue,
                    OriginalTex = baseline.OriginalTex,
                    TexScale = baseline.TexScale,
                    TexOffset = baseline.TexOffset,
                    OriginalTint = baseline.OriginalTint,
                    HasTex = baseline.HasTex,
                    HasTint = baseline.HasTint,
                    Converted = true,
                };
                tracked.Add(cloneEntry);
                trackedById[id] = cloneEntry;
                convertedCount++;
                continue;
            }

            CaptureBaselineAndTrack(mat, id, norm, profile, target);
        }
    }

    private static void CaptureBaselineAndTrack(Material mat, int id, string norm, SmokeMaterialProfile profile, Shader target)
    {
        Shader originalShader = mat.shader;
        if (originalShader == null || originalShader == target) return;

        string[] keywords = mat.shaderKeywords ?? Array.Empty<string>();
        int queue = mat.renderQueue;

        Texture tex = null;
        Vector2 scale = Vector2.one;
        Vector2 offset = Vector2.zero;
        bool hasTex = false;
        if (mat.HasProperty(BaseMapId))
        {
            tex = mat.GetTexture(BaseMapId);
            scale = mat.GetTextureScale(BaseMapId);
            offset = mat.GetTextureOffset(BaseMapId);
            hasTex = true;
        }
        else if (mat.HasProperty(MainTexId))
        {
            tex = mat.GetTexture(MainTexId);
            scale = mat.GetTextureScale(MainTexId);
            offset = mat.GetTextureOffset(MainTexId);
            hasTex = true;
        }

        Color tint = Color.white;
        bool hasTint = false;
        if (mat.HasProperty(BaseColorId))
        {
            tint = mat.GetColor(BaseColorId);
            hasTint = true;
        }
        else if (mat.HasProperty(TintColorId))
        {
            tint = mat.GetColor(TintColorId);
            hasTint = true;
        }
        else if (mat.HasProperty(ColorId))
        {
            tint = mat.GetColor(ColorId);
            hasTint = true;
        }

        if (!baselines.ContainsKey(norm))
        {
            baselines[norm] = new MaterialBaseline
            {
                OriginalShader = originalShader,
                Keywords = keywords,
                RenderQueue = queue,
                OriginalTex = tex,
                TexScale = scale,
                TexOffset = offset,
                OriginalTint = tint,
                HasTex = hasTex,
                HasTint = hasTint,
            };
        }

        var entry = new TrackedMaterial
        {
            InstanceId = id,
            Material = mat,
            NormalizedName = norm,
            OriginalShader = originalShader,
            Keywords = keywords,
            RenderQueue = queue,
            OriginalTex = tex,
            TexScale = scale,
            TexOffset = offset,
            OriginalTint = tint,
            HasTex = hasTex,
            HasTint = hasTint,
            Converted = true,
        };

        ApplyShader(mat, entry, profile, target);
        tracked.Add(entry);
        trackedById[id] = entry;
        convertedCount++;
    }

    private static void ApplyShader(Material mat, TrackedMaterial state, SmokeMaterialProfile profile, Shader target)
    {
        mat.shader = target;
        mat.shaderKeywords = Array.Empty<string>();
        mat.renderQueue = state.RenderQueue;

        if (state.HasTex && state.OriginalTex != null)
        {
            mat.SetTexture(MainTexId, state.OriginalTex);
            mat.SetTextureScale(MainTexId, state.TexScale);
            mat.SetTextureOffset(MainTexId, state.TexOffset);
        }
        mat.SetColor(TintColorId, state.HasTint ? state.OriginalTint : Color.white);
        mat.SetFloat(DensityId, profile.Density);
        mat.SetFloat(BrightnessId, profile.Brightness);
        mat.SetFloat(ErosionId, profile.Erosion);
        mat.SetFloat(ScatterId, profile.Scatter);
        mat.SetFloat(SoftnessId, profile.Softness);
        mat.SetFloat(NoiseScaleId, profile.NoiseScale);
        mat.SetFloat(WrapId, profile.Wrap);
        mat.SetFloat(AmbientScaleId, profile.AmbientScale);
        mat.SetFloat(FlowId, profile.Flow);
        mat.SetFloat(NearFadeEndId, profile.NearFadeEnd);
        mat.SetFloat(FarFadeId, profile.FarFade);
    }

    private static void RestoreAll()
    {
        for (int i = tracked.Count - 1; i >= 0; i--)
        {
            TrackedMaterial entry = tracked[i];
            if (entry.Material == null)
            {
                trackedById.Remove(entry.InstanceId);
                tracked.RemoveAt(i);
                continue;
            }
            if (!entry.Converted || entry.OriginalShader == null) continue;

            try
            {
                Material mat = entry.Material;
                mat.shader = entry.OriginalShader;
                mat.shaderKeywords = entry.Keywords ?? Array.Empty<string>();
                mat.renderQueue = entry.RenderQueue;
                if (entry.HasTex && entry.OriginalTex != null)
                {
                    if (mat.HasProperty(BaseMapId))
                    {
                        mat.SetTexture(BaseMapId, entry.OriginalTex);
                        mat.SetTextureScale(BaseMapId, entry.TexScale);
                        mat.SetTextureOffset(BaseMapId, entry.TexOffset);
                    }
                    else if (mat.HasProperty(MainTexId))
                    {
                        mat.SetTexture(MainTexId, entry.OriginalTex);
                        mat.SetTextureScale(MainTexId, entry.TexScale);
                        mat.SetTextureOffset(MainTexId, entry.TexOffset);
                    }
                }
                if (entry.HasTint)
                {
                    if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, entry.OriginalTint);
                    else if (mat.HasProperty(TintColorId)) mat.SetColor(TintColorId, entry.OriginalTint);
                    else if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, entry.OriginalTint);
                }
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("SmokeVolume.Restore", ex);
            }
            entry.Converted = false;
        }
        convertedCount = 0;
    }

    private static void PruneDestroyed()
    {
        int liveConverted = 0;
        for (int i = tracked.Count - 1; i >= 0; i--)
        {
            TrackedMaterial entry = tracked[i];
            if (entry.Material == null)
            {
                trackedById.Remove(entry.InstanceId);
                tracked.RemoveAt(i);
            }
            else if (entry.Converted)
            {
                liveConverted++;
            }
        }
        convertedCount = liveConverted;
    }

    private static bool CheckSoftDepth()
    {
        try
        {
            RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
            return asset is UniversalRenderPipelineAsset urp && urp.supportsCameraDepthTexture;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("SmokeVolume.CheckSoftDepth", ex);
            return false;
        }
    }

    private static void UploadGlobals(float particleScale, float now)
    {
        Light sun = RenderSettings.sun;
        if (sun != null)
        {
            Vector3 toSun = -sun.transform.forward;
            Shader.SetGlobalVector(SunDirId, new Vector4(toSun.x, toSun.y, toSun.z, Mathf.Max(0f, sun.intensity)));
            Shader.SetGlobalVector(SunColorId, sun.color.linear);
        }
        else
        {
            Shader.SetGlobalVector(SunDirId, new Vector4(0f, 1f, 0f, 0f));
            Shader.SetGlobalVector(SunColorId, Color.black);
        }

        if (RenderSettings.ambientMode == AmbientMode.Flat)
        {
            Color flat = RenderSettings.ambientLight.linear;
            Shader.SetGlobalVector(AmbientSkyId, flat);
            Shader.SetGlobalVector(AmbientGroundId, flat);
        }
        else
        {
            Shader.SetGlobalVector(AmbientSkyId, RenderSettings.ambientSkyColor.linear);
            Shader.SetGlobalVector(AmbientGroundId, RenderSettings.ambientGroundColor.linear);
        }

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.GetWind() : Vector3.zero;
        Shader.SetGlobalVector(WindId, new Vector4(wind.x, wind.y, wind.z, wind.magnitude));

        float densityScale = SmokeVolumeRules.QualityDensity(particleScale);
        Shader.SetGlobalVector(ParamsId, new Vector4(
            now,
            densityScale,
            SmokeVolumeRules.NearFadeStartMeters,
            softDepthAvailable ? 1f : 0f));

        Shader.SetGlobalVector(LodId, new Vector4(
            SmokeVolumeRules.QualityFarFadeScale(particleScale),
            SmokeVolumeRules.QualityErosionScale(particleScale),
            SmokeVolumeRules.QualityBlastPushScale(particleScale),
            0f));
    }

    private static void UpdateImpulses(float now)
    {
        int live = 0;
        for (int i = 0; i < ImpulseSlots; i++)
        {
            if (!pulses[i].Active)
            {
                impulseVectors[i] = Vector4.zero;
                impulseHeat[i] = Vector4.zero;
                continue;
            }

            float age = now - pulses[i].BornAt;
            float heat = SmokeVolumeRules.ImpulseHeat(age);
            if (age < 0f || heat <= 0.0001f)
            {
                pulses[i].Active = false;
                impulseVectors[i] = Vector4.zero;
                impulseHeat[i] = Vector4.zero;
                continue;
            }

            float radius = SmokeVolumeRules.ImpulseRadius(age, pulses[i].BaseRadius);
            Vector3 p = pulses[i].Position;
            impulseVectors[i] = new Vector4(p.x, p.y, p.z, radius);
            impulseHeat[i] = new Vector4(heat, 0f, 0f, 0f);
            live++;
        }

        activePulseCount = live;
        Shader.SetGlobalVectorArray(ImpulseId, impulseVectors);
        Shader.SetGlobalVectorArray(ImpulseHeatId, impulseHeat);
    }

    private static void ClearPulses()
    {
        for (int i = 0; i < ImpulseSlots; i++)
        {
            pulses[i] = default;
            impulseVectors[i] = Vector4.zero;
            impulseHeat[i] = Vector4.zero;
        }
        activePulseCount = 0;
        ringCursor = 0;
    }

    private static void UploadZeroImpulses()
    {
        Shader.SetGlobalVectorArray(ImpulseId, impulseVectors);
        Shader.SetGlobalVectorArray(ImpulseHeatId, impulseHeat);
    }

    private static long ElapsedMicros(long startTicks) =>
        (Stopwatch.GetTimestamp() - startTicks) * 1_000_000L / Stopwatch.Frequency;
}
