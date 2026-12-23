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
    private static readonly int ShadowId = Shader.PropertyToID("_Shadow");
    private static readonly int WrapId = Shader.PropertyToID("_Wrap");
    private static readonly int AmbientScaleId = Shader.PropertyToID("_AmbientScale");
    private static readonly int GlowId = Shader.PropertyToID("_Glow");
    private static readonly int NearFadeEndId = Shader.PropertyToID("_NearFadeEnd");
    private static readonly int FarFadeId = Shader.PropertyToID("_FarFade");

    private static readonly int SunDirId = Shader.PropertyToID("_SmokeVolumeSunDir");
    private static readonly int SunColorId = Shader.PropertyToID("_SmokeVolumeSunColor");
    private static readonly int AmbientSkyId = Shader.PropertyToID("_SmokeVolumeAmbientSky");
    private static readonly int AmbientGroundId = Shader.PropertyToID("_SmokeVolumeAmbientGround");
    private static readonly int AmbientEquatorId = Shader.PropertyToID("_SmokeVolumeAmbientEquator");
    private static readonly int ParamsId = Shader.PropertyToID("_SmokeVolumeParams");
    private static readonly int LodId = Shader.PropertyToID("_SmokeVolumeLod");
    private static readonly int ImpulseId = Shader.PropertyToID("_SmokeVolumeImpulse");
    private static readonly int ImpulseHeatId = Shader.PropertyToID("_SmokeVolumeImpulseHeat");

    private sealed class TrackedMaterial
    {
        public int InstanceId;
        public Material Material;
        public string NormalizedName;
        public Shader OriginalShader;
        public string[] Keywords;
        public int RenderQueue;
        public Texture OriginalTex;
        public Vector2 TexScale = Vector2.one;
        public Vector2 TexOffset;
        public Color OriginalTint = Color.white;
        public bool HasTex;
        public bool HasTint;
        public bool Converted;
        public bool Adopted;
    }

    private struct PulseSlot
    {
        public Vector3 Position;
        public float BaseRadius;
        public float BornAt;
        public bool Active;
    }

    // First vanilla material seen per name, as it was before conversion.
    private static readonly Dictionary<string, TrackedMaterial> baselines =
        new Dictionary<string, TrackedMaterial>(16, StringComparer.Ordinal);
    private static readonly Dictionary<string, Material> nuclearRestoredMaterials =
        new Dictionary<string, Material>(8, StringComparer.Ordinal);
    private static readonly Dictionary<int, TrackedMaterial> trackedById =
        new Dictionary<int, TrackedMaterial>(32);
    private static readonly List<TrackedMaterial> tracked = new List<TrackedMaterial>(32);
    // Every Material.name read allocates, so a rescan skips the ids already found not to be smoke.
    private static readonly HashSet<int> notSmoke = new HashSet<int>();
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
        foreach (ParticleSystemRenderer psr in blastRoot.GetComponentsInChildren<ParticleSystemRenderer>(true))
            psr.sharedMaterial = Vanilla(psr.sharedMaterial);
    }

    // The stock vapour over wings and behind their tips wears smoke materials too, but it is thin mist: as smoke it comes out in solid puffs.
    private static void RestoreVapour()
    {
        foreach (VaporEffect vapour in Resources.FindObjectsOfTypeAll<VaporEffect>())
            foreach (VaporEmitter emitter in vapour.emitters)
            {
                if (emitter.particles == null || !emitter.particles.TryGetComponent(out ParticleSystemRenderer psr)) continue;
                psr.sharedMaterial = Vanilla(psr.sharedMaterial);
                if (psr.trailMaterial != null) psr.trailMaterial = Vanilla(psr.trailMaterial);      // setting none would add an empty slot
            }
    }

    // The material as the game ships it, or the same one when it is no converted smoke.
    private static Material Vanilla(Material mat)
    {
        if (mat == null) return null;
        string norm = SmokeVolumeRules.NormalizeMaterialName(mat.name);
        if (!baselines.TryGetValue(norm, out TrackedMaterial baseline) || baseline.OriginalShader == null) return mat;
        Shader volumeShader = SmokeVolumeShader.Load();
        if (volumeShader != null && mat.shader != volumeShader && !trackedById.ContainsKey(mat.GetInstanceID())) return mat;
        Material restored = GetOrCreateNuclearMaterial(norm, mat, baseline);
        return restored != null ? restored : mat;
    }

    private static Material GetOrCreateNuclearMaterial(string norm, Material source, TrackedMaterial baseline)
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

    // A mod-owned smoke material joins the unified smoke: while on, it runs as the base game's vanillaName smoke (same
    // shader, profile, texture and tint, its own texture until that vanilla material has loaded); off, it goes back to
    // its own shader and texture.
    public static void Adopt(Material mat, string vanillaName)
    {
        if (mat == null || !SmokeVolumeRules.TryGetProfile(vanillaName, out _)) return;
        int id = mat.GetInstanceID();
        if (trackedById.ContainsKey(id)) return;
        TrackedMaterial entry = Capture(mat, id, SmokeVolumeRules.NormalizeMaterialName(vanillaName));
        entry.Adopted = true;
        tracked.Add(entry);
        trackedById[id] = entry;
        Shader shader = active ? SmokeVolumeShader.Load() : null;
        if (shader != null) ConvertAdopted(entry, shader);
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
        notSmoke.Clear();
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
        // nuclearRestoredMaterials stays: the game's own prefabs wear those copies on their vapour.
        tracked.Clear();
        trackedById.Clear();
        baselines.Clear();
        notSmoke.Clear();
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
        state["smokeVolume.adoptedWithVanillaTexture"] = AdoptedWithVanillaTexture();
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
        for (int i = 0; i < tracked.Count; i++)
            if (tracked[i].Adopted) ConvertAdopted(tracked[i], target);
        for (int i = 0; i < materials.Length; i++)
        {
            Material mat = materials[i];
            if (mat == null) continue;
            int id = mat.GetInstanceID();
            if (notSmoke.Contains(id)) continue;
            string norm = SmokeVolumeRules.NormalizeMaterialName(mat.name);
            if (!SmokeVolumeRules.TryGetProfile(norm, out SmokeMaterialProfile profile))
            {
                notSmoke.Add(id);
                continue;
            }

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
                // Copy made after conversion: register against the normalized-name baseline so teardown restores it,
                // keeping the copy's own queue (cloud-deck copies sort apart from vanilla).
                if (!baselines.TryGetValue(norm, out TrackedMaterial baseline)) continue;
                var cloneEntry = new TrackedMaterial
                {
                    InstanceId = id,
                    Material = mat,
                    NormalizedName = norm,
                    OriginalShader = baseline.OriginalShader,
                    Keywords = baseline.Keywords,
                    RenderQueue = mat.renderQueue,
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
        RestoreVapour();
    }

    private static void CaptureBaselineAndTrack(Material mat, int id, string norm, SmokeMaterialProfile profile, Shader target)
    {
        if (mat.shader == null || mat.shader == target) return;
        TrackedMaterial entry = Capture(mat, id, norm);
        if (!baselines.ContainsKey(norm)) baselines[norm] = entry;
        ApplyShader(mat, entry, profile, target);
        entry.Converted = true;
        tracked.Add(entry);
        trackedById[id] = entry;
        convertedCount++;
    }

    private static TrackedMaterial Capture(Material mat, int id, string norm)
    {
        var entry = new TrackedMaterial
        {
            InstanceId = id,
            Material = mat,
            NormalizedName = norm,
            OriginalShader = mat.shader,
            Keywords = mat.shaderKeywords ?? Array.Empty<string>(),
            RenderQueue = mat.renderQueue,
        };
        int texId = mat.HasProperty(BaseMapId) ? BaseMapId : (mat.HasProperty(MainTexId) ? MainTexId : 0);
        if (texId != 0)
        {
            entry.OriginalTex = mat.GetTexture(texId);
            entry.TexScale = mat.GetTextureScale(texId);
            entry.TexOffset = mat.GetTextureOffset(texId);
            entry.HasTex = true;
        }
        int tintId = mat.HasProperty(BaseColorId) ? BaseColorId
            : (mat.HasProperty(TintColorId) ? TintColorId : (mat.HasProperty(ColorId) ? ColorId : 0));
        if (tintId != 0)
        {
            entry.OriginalTint = mat.GetColor(tintId);
            entry.HasTint = true;
        }
        return entry;
    }

    private static void ConvertAdopted(TrackedMaterial entry, Shader target)
    {
        if (entry.Material == null) return;
        ApplyShader(entry.Material, entry, SmokeVolumeRules.ProfileFor(entry.NormalizedName), target);
        if (entry.Converted) return;
        entry.Converted = true;
        convertedCount++;
    }

    private static int AdoptedWithVanillaTexture()
    {
        int count = 0;
        for (int i = 0; i < tracked.Count; i++)
            if (tracked[i].Adopted && tracked[i].Converted && baselines.TryGetValue(tracked[i].NormalizedName, out TrackedMaterial b) && b.HasTex)
                count++;
        return count;
    }

    private static void ApplyShader(Material mat, TrackedMaterial state, SmokeMaterialProfile profile, Shader target)
    {
        mat.shader = target;
        mat.shaderKeywords = Array.Empty<string>();
        mat.renderQueue = state.RenderQueue;

        TrackedMaterial look = state;
        if (state.Adopted && baselines.TryGetValue(state.NormalizedName, out TrackedMaterial vanilla) && vanilla.HasTex && vanilla.OriginalTex != null)
            look = vanilla;
        if (look.HasTex && look.OriginalTex != null)
        {
            mat.SetTexture(MainTexId, look.OriginalTex);
            mat.SetTextureScale(MainTexId, look.TexScale);
            mat.SetTextureOffset(MainTexId, look.TexOffset);
        }
        mat.SetColor(TintColorId, look.HasTint ? look.OriginalTint : Color.white);
        SetProfile(mat, profile);
    }

    private static void SetProfile(Material mat, SmokeMaterialProfile profile)
    {
        mat.SetFloat(DensityId, profile.Density);
        mat.SetFloat(BrightnessId, profile.Brightness);
        mat.SetFloat(ErosionId, profile.Erosion);
        mat.SetFloat(ScatterId, profile.Scatter);
        mat.SetFloat(SoftnessId, profile.Softness);
        mat.SetFloat(ShadowId, profile.Shadow);
        mat.SetFloat(WrapId, profile.Wrap);
        mat.SetFloat(AmbientScaleId, profile.AmbientScale);
        mat.SetFloat(GlowId, profile.Glow);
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
            Shader.SetGlobalVector(AmbientEquatorId, flat);
        }
        else
        {
            Shader.SetGlobalVector(AmbientSkyId, RenderSettings.ambientSkyColor.linear);
            Shader.SetGlobalVector(AmbientGroundId, RenderSettings.ambientGroundColor.linear);
            Shader.SetGlobalVector(AmbientEquatorId, RenderSettings.ambientEquatorColor.linear);
        }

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
