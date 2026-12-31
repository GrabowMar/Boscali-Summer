using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Batched, zero-GC countermeasures flare renderer replacing per-flare vanilla particle systems and
/// real-time point lights with 3 shared Datum-space systems (starburst incandescent core + halo,
/// combustion-backlit billowing smoke ribbon, velocity-stretched magnesium sparks) plus 0..3 pooled
/// priority-ranked lights claimed via <see cref="FxFrame"/>. Preserves all vanilla IRSource/physics/ACMI logic.
/// </summary>
internal sealed class FlareField
{
    private const int MaxTrackedFlares = 128;
    private const int MaxPooledLights = 3;
    private const float MaxCoreRenderDistM = 12000f;
    private const float MaxSmokeRenderDistM = 7500f;
    private const float MaxSparkRenderDistM = 950f;
    private const float EjectionFlashRangeM = 450f;

    private sealed class TrackedFlare
    {
        public MonoBehaviour Component;
        public Transform Transform;
        public IRFlare IrFlare;
        public SpecialFlare SpecialFlare;
        public Vector3 PrevLocalPos;
        public Vector3 Velocity;
        public float BornTime;
        public float Seed;
        public float SmokeCarry;
        public float SparkCarry;
        public bool HasCustomTint;
        public Color Tint;
        public bool HasPrevPos;
    }

    private readonly List<TrackedFlare> active = new List<TrackedFlare>(64);
    private readonly Stack<TrackedFlare> entryPool = new Stack<TrackedFlare>(64);
    private readonly HashSet<int> trackedIds = new HashSet<int>();
    private readonly ParticleSystem.Particle[] coreBuffer = new ParticleSystem.Particle[MaxTrackedFlares * 2];
    private readonly TrackedFlare[] lightCandidates = new TrackedFlare[MaxPooledLights];
    private readonly float[] lightScores = new float[MaxPooledLights];
    private readonly Vector3[] lightPositions = new Vector3[MaxPooledLights];
    private readonly float[] lightDistSqs = new float[MaxPooledLights];

    private GameObject root;
    private ParticleSystem coreSystem;
    private ParticleSystem smokeSystem;
    private ParticleSystem sparkSystem;
    private Light[] pooledLights;
    private Material coreMaterial;
    private Texture2D starburstTex;
    private Transform boundDatum;
    private uint rng = 0x7F4A7C15u;
    private int appliedSmokeCap = -1;
    private int appliedSparkCap = -1;
    private int lastCoreWritten;
    private int activeLights;

    internal static FlareField Live { get; private set; }
    internal static bool IsOwningVisuals => Live != null && !GameManager.IsHeadless && !Application.isBatchMode;

    internal int ActiveFlares => active.Count;
    internal int ActiveLights => activeLights;
    internal int SmokeParticles => smokeSystem != null ? smokeSystem.particleCount : 0;
    internal int SparkParticles => sparkSystem != null ? sparkSystem.particleCount : 0;

    internal FlareField()
    {
        Live = this;
    }

    internal static void Track(IRFlare flare)
    {
        if (Live == null || flare == null || GameManager.IsHeadless || Application.isBatchMode) return;
        Live.TrackInternal(flare, flare, null);
    }

    internal static void Track(SpecialFlare flare)
    {
        if (Live == null || flare == null || GameManager.IsHeadless || Application.isBatchMode) return;
        Live.TrackInternal(flare, null, flare);
    }

    private void TrackInternal(MonoBehaviour comp, IRFlare ir, SpecialFlare special)
    {
        int id = comp.GetInstanceID();
        if (!trackedIds.Add(id)) return;

        bool hasTint = false;
        Color tint = Color.white;
        if (ir != null)
        {
            SilenceVanillaVisuals(
                GameRefs.VfxRefs.IrFlareParticlesRef != null ? GameRefs.VfxRefs.IrFlareParticlesRef(ir) : null,
                GameRefs.VfxRefs.IrFlareSmokeParticlesRef != null ? GameRefs.VfxRefs.IrFlareSmokeParticlesRef(ir) : null,
                GameRefs.VfxRefs.IrFlareLightRef != null ? GameRefs.VfxRefs.IrFlareLightRef(ir) : null);
        }
        else if (special != null)
        {
            Light light = GameRefs.VfxRefs.SpecialFlareLightRef != null ? GameRefs.VfxRefs.SpecialFlareLightRef(special) : null;
            if (light != null)
            {
                hasTint = true;
                tint = light.color;
            }
            SilenceVanillaVisuals(
                GameRefs.VfxRefs.SpecialFlareParticlesRef != null ? GameRefs.VfxRefs.SpecialFlareParticlesRef(special) : null,
                GameRefs.VfxRefs.SpecialFlareSmokeParticlesRef != null ? GameRefs.VfxRefs.SpecialFlareSmokeParticlesRef(special) : null,
                light);
        }

        if (active.Count >= MaxTrackedFlares)
        {
            TrackedFlare dropped = active[0];
            active.RemoveAt(0);
            if (dropped.Component != null) trackedIds.Remove(dropped.Component.GetInstanceID());
            RecycleEntry(dropped);
        }

        TrackedFlare entry = entryPool.Count > 0 ? entryPool.Pop() : new TrackedFlare();
        entry.Component = comp;
        entry.Transform = comp.transform;
        entry.IrFlare = ir;
        entry.SpecialFlare = special;
        entry.PrevLocalPos = comp.transform.position;
        entry.Velocity = ReadVelocity(entry);
        entry.BornTime = Time.time;
        entry.Seed = ((uint)(id * 2654435761u) & 0xFFFFu) / 65536f;
        entry.SmokeCarry = 0.85f; // emit initial puff promptly right out of dispenser
        entry.SparkCarry = 0f;
        entry.HasCustomTint = hasTint;
        entry.Tint = tint;
        entry.HasPrevPos = true;
        active.Add(entry);

        ref readonly VisualProfile vp = ref FxBus.Profile;
        if (vp.FlareTier >= 4 && !vp.ReducedFlashes && Datum.origin != null &&
            FxFrame.IsVisible(entry.PrevLocalPos, EjectionFlashRangeM, out _, checkBehind: true, behindMarginM: 35f))
        {
            EmitEjectionPop(entry, Datum.origin);
        }
    }

    // Keep vanilla flareParticles.isPlaying == true so IRFlare/SpecialFlare.Update still handles
    // burnout, ACMI destruction logging, IRSource removal, and GameObject cleanup!
    private static void SilenceVanillaVisuals(ParticleSystem flarePs, ParticleSystem smokePs, Light flareLight)
    {
        if (flareLight != null) flareLight.enabled = false;
        if (flarePs != null)
        {
            ParticleSystem.EmissionModule em = flarePs.emission;
            em.enabled = false;
            flarePs.Clear(true);
            if (flarePs.TryGetComponent(out ParticleSystemRenderer r))
            {
                // Preserve minParticleSize floor for compatibility checks while keeping the vanilla renderer silenced.
                if (r.minParticleSize < ChaffVisuals.FlareMinScreen) r.minParticleSize = ChaffVisuals.FlareMinScreen;
                r.enabled = false;
            }
        }
        if (smokePs != null)
        {
            // The prefab destroys its smoke once it stops; cleared here, it would be gone before the flare's own burnout needs it.
            ParticleSystem.MainModule main = smokePs.main;
            main.stopAction = ParticleSystemStopAction.None;
            ParticleSystem.EmissionModule em = smokePs.emission;
            em.enabled = false;
            smokePs.Clear(true);
            if (smokePs.TryGetComponent(out ParticleSystemRenderer r)) r.enabled = false;
        }
    }

    internal void Tick(float ambientLight, float dt, float now, LevelInfo level)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        Transform datum = Datum.origin;
        if (datum == null)
        {
            if (active.Count > 0 || root != null) Reset();
            return;
        }
        if (boundDatum != null && boundDatum != datum) Reset();
        if (active.Count == 0 && (coreSystem == null || (lastCoreWritten == 0 && activeLights == 0)))
        {
            activeLights = 0;
            return;
        }

        ref readonly VisualProfile vp = ref FxBus.Profile;
        if (!EnsureSystems(datum, in vp)) return;
        SyncSystemBudgets(in vp);

        bool hasCam = FxFrame.TryGetCamera(out Vector3 eyePos, out Vector3 eyeFwd, out _);
        Vector3 wind = level != null ? level.GetWind() : Vector3.zero;
        int tier = vp.FlareTier;
        float tierScale = tier == 0 ? 0.85f : tier == 1 ? 0.95f : tier == 2 ? 1.05f : tier == 3 ? 1.15f : 1.25f;
        bool drawHalo = tier >= 1;
        bool emitSparks = tier >= 2 && vp.FlareSparkScale > 0.01f;
        int lightCap = vp.ReducedFlashes ? 0 : Mathf.Min(vp.FlareLightCap, MaxPooledLights);
        float lightRangeM = vp.FlareLightRangeM;

        for (int k = 0; k < MaxPooledLights; k++)
        {
            lightCandidates[k] = null;
            lightScores[k] = 0f;
        }

        int coreWritten = 0;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            TrackedFlare f = active[i];
            if (f.Component == null || f.Transform == null)
            {
                active.RemoveAt(i);
                RecycleEntry(f);
                continue;
            }
            float burnRem = ReadBurnTime(f);
            if (burnRem <= 0f)
            {
                trackedIds.Remove(f.Component.GetInstanceID());
                active.RemoveAt(i);
                RecycleEntry(f);
                continue;
            }

            Vector3 currPos = f.Transform.position;
            Vector3 prevPos = f.HasPrevPos ? f.PrevLocalPos : currPos;
            f.PrevLocalPos = currPos;
            f.HasPrevPos = true;

            Vector3 vel = ReadVelocity(f);
            f.Velocity = vel;
            float speed = vel.magnitude;
            float age = now - f.BornTime;

            float distSq = hasCam ? (currPos - eyePos).sqrMagnitude : 0f;
            float maxDistSq = MaxCoreRenderDistM * MaxCoreRenderDistM;
            if (hasCam && distSq > maxDistSq) continue;

            bool inFront = !hasCam || distSq < 900f || Vector3.Dot(currPos - eyePos, eyeFwd) > -0.15f * Mathf.Sqrt(distSq);
            float dist = Mathf.Sqrt(distSq);

            float flicker = FlareVfxMath.IncandescentFlicker(age, f.Seed);
            float env = FlareVfxMath.BurnEnvelope(age, burnRem);
            if (env <= 0.005f) continue;

            Vector3 datumPos = datum.InverseTransformPoint(currPos);

            // 1. Starburst incandescent core + restrained warm halo (1 batched draw call for all flares!).
            if (inFront && coreWritten + 2 <= coreBuffer.Length)
            {
                FlareVfxMath.CoreColor(env, flicker, f.HasCustomTint, f.Tint.r, f.Tint.g, f.Tint.b,
                    out float cr, out float cg, out float cb, out float ca);
                float coreRadius = FlareVfxMath.CoreRadius(dist, 0.34f, tierScale);
                float distFade = FxFrame.DistanceLod(distSq, MaxCoreRenderDistM * 0.65f, MaxCoreRenderDistM);
                float clearance = FlareVfxMath.DispenserClearance(age, 0.28f);

                coreBuffer[coreWritten++] = new ParticleSystem.Particle
                {
                    position = datumPos,
                    startSize = coreRadius * (1.35f + 0.35f * clearance),
                    startColor = ToColor32HdrClamped(cr, cg, cb, ca * (0.72f + 0.28f * clearance) * distFade),
                    remainingLifetime = 1f,
                    startLifetime = 1f,
                    rotation = (f.Seed * 90f) + age * 14f,
                };

                if (drawHalo)
                {
                    float haloSize = FlareVfxMath.HaloRadius(coreRadius, tierScale);
                    // Keep the outer halo strictly below URP Bloom threshold (<= 0.42x of coreMaterial HDR)
                    // so only the pinpoint incandescent core blooms and freshly ejected salvos never wash out the tail.
                    float haloGain = 0.42f * clearance;
                    float haloAlpha = Mathf.Clamp01(ca * (0.20f + 0.04f * tier) * clearance * distFade);
                    float hr = (f.HasCustomTint ? Mathf.Lerp(1f, f.Tint.r, 0.7f) : 1.0f) * haloGain;
                    float hg = (f.HasCustomTint ? Mathf.Lerp(0.75f, f.Tint.g, 0.7f) : 0.62f) * haloGain;
                    float hb = (f.HasCustomTint ? Mathf.Lerp(0.35f, f.Tint.b, 0.7f) : 0.20f) * haloGain;
                    coreBuffer[coreWritten++] = new ParticleSystem.Particle
                    {
                        position = datumPos,
                        startSize = haloSize,
                        startColor = ToColor32HdrClamped(hr, hg, hb, haloAlpha),
                        remainingLifetime = 1f,
                        startLifetime = 1f,
                        rotation = f.Seed * 360f,
                    };
                }
            }

            // 2. Luminous combustion-backlit billowing smoke ribbon.
            if (dist < MaxSmokeRenderDistM && (inFront || dist < 600f))
            {
                float smokeLod = FxFrame.DistanceLod(distSq, MaxSmokeRenderDistM * 0.45f, MaxSmokeRenderDistM);
                int puffs = FlareVfxMath.SmokeEmitCount(speed, smokeLod, vp.ParticleScale, dt, f.SmokeCarry, out f.SmokeCarry);
                if (puffs > 0)
                    EmitSmokePuffs(f, prevPos, currPos, vel, wind, datum, ambientLight, env * flicker, tier, puffs);
            }

            // 3. Velocity-stretched hot magnesium spark flecks.
            if (emitSparks && inFront && dist < MaxSparkRenderDistM)
            {
                float sparkLod = FxFrame.DistanceLod(distSq, MaxSparkRenderDistM * 0.5f, MaxSparkRenderDistM);
                int sparks = FlareVfxMath.SparkEmitCount(vp.FlareSparkScale * sparkLod, speed, dt, f.SparkCarry, out f.SparkCarry);
                if (sparks > 0)
                    EmitSparks(f, datumPos, vel, datum, env, sparks);
            }

            // 4. Rank top visible burning flares for pooled dynamic point lights.
            if (lightCap > 0 && lightRangeM > 0f && distSq < lightRangeM * lightRangeM)
            {
                float score = FlareVfxMath.LightPriorityScore(distSq, burnRem, inFront, lightRangeM);
                if (score > 0f) InsertLightCandidate(f, currPos, distSq, score, lightCap);
            }
        }

        if (coreWritten > 0 || lastCoreWritten > 0)
        {
            coreSystem.SetParticles(coreBuffer, coreWritten);
            lastCoreWritten = coreWritten;
        }
        UpdatePooledLights(lightCap, now);
    }

    private void InsertLightCandidate(TrackedFlare flare, Vector3 worldPos, float distSq, float score, int cap)
    {
        int slot = -1;
        for (int k = 0; k < cap; k++)
        {
            if (score > lightScores[k]) { slot = k; break; }
        }
        if (slot < 0) return;
        for (int k = cap - 1; k > slot; k--)
        {
            lightCandidates[k] = lightCandidates[k - 1];
            lightScores[k] = lightScores[k - 1];
            lightPositions[k] = lightPositions[k - 1];
            lightDistSqs[k] = lightDistSqs[k - 1];
        }
        lightCandidates[slot] = flare;
        lightScores[slot] = score;
        lightPositions[slot] = worldPos;
        lightDistSqs[slot] = distSq;
    }

    private void UpdatePooledLights(int cap, float now)
    {
        activeLights = 0;
        if (pooledLights == null) return;
        for (int k = 0; k < pooledLights.Length; k++)
        {
            Light light = pooledLights[k];
            if (light == null) continue;
            TrackedFlare f = k < cap ? lightCandidates[k] : null;
            if (f == null || !FxFrame.TryClaimPointLight(lightDistSqs[k], priority: true))
            {
                if (light.enabled) light.enabled = false;
                continue;
            }
            float age = now - f.BornTime;
            float flicker = FlareVfxMath.IncandescentFlicker(age, f.Seed);
            float env = FlareVfxMath.BurnEnvelope(age, ReadBurnTime(f));
            float lightClear = FlareVfxMath.DispenserClearance(age, 0.35f);
            light.transform.position = lightPositions[k];
            light.color = f.HasCustomTint ? Color.Lerp(Color.white, f.Tint, 0.75f) : new Color(1f, 0.76f, 0.42f);
            light.intensity = 2.2f * env * flicker * lightClear;
            light.range = 28f + 10f * env;
            if (!light.enabled) light.enabled = true;
            activeLights++;
        }
    }

    private void EmitSmokePuffs(TrackedFlare f, Vector3 prevPos, Vector3 currPos, Vector3 vel, Vector3 wind,
        Transform datum, float ambientLight, float thermal, int tier, int count)
    {
        if (smokeSystem == null) return;
        float thermalGlow = tier >= 3 ? Mathf.Clamp01(thermal * 0.85f) : Mathf.Clamp01(thermal * 0.45f);
        FlareVfxMath.SmokeColor(ambientLight, thermalGlow, f.HasCustomTint, f.Tint.r, f.Tint.g, f.Tint.b,
            out float r, out float g, out float b, out float a);
        Color color = new Color(r, g, b, a);
        float baseLife = tier >= 3 ? 6.8f : tier >= 1 ? 5.2f : 3.6f;

        for (int n = 0; n < count; n++)
        {
            float frac = count > 1 ? (n + 0.5f) / count : 1f;
            Vector3 worldAt = Vector3.Lerp(prevPos, currPos, frac);
            Vector3 jitter = new Vector3(Next(-0.35f, 0.35f), Next(-0.35f, 0.35f), Next(-0.35f, 0.35f));
            Vector3 puffVel = vel * Next(0.06f, 0.14f) + wind * 0.65f +
                new Vector3(Next(-1.6f, 1.6f), Next(0.3f, 1.8f), Next(-1.6f, 1.6f));
            smokeSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(worldAt + jitter),
                velocity = datum.InverseTransformDirection(puffVel),
                startSize = Next(1.15f, 2.05f),
                startLifetime = Next(baseLife * 0.72f, baseLife * 1.15f),
                rotation = Next(0f, 360f),
                angularVelocity = Next(-38f, 38f),
                startColor = color,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitSparks(TrackedFlare f, Vector3 datumPos, Vector3 vel, Transform datum, float env, int count)
    {
        if (sparkSystem == null) return;
        Color hot = f.HasCustomTint
            ? Color.Lerp(new Color(1f, 0.94f, 0.72f, 1f), f.Tint, 0.55f)
            : new Color(1f, 0.88f, 0.56f, 1f);
        Vector3 baseDrift = vel * 0.45f;
        for (int n = 0; n < count; n++)
        {
            Vector3 scatter = new Vector3(Next(-10f, 10f), Next(-8f, 10f), Next(-10f, 10f));
            sparkSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datumPos,
                velocity = datum.InverseTransformDirection(baseDrift + scatter),
                startSize = Next(0.13f, 0.27f) * Mathf.Clamp(env, 0.55f, 1.25f),
                startLifetime = Next(0.20f, 0.52f),
                startColor = hot,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitEjectionPop(TrackedFlare f, Transform datum)
    {
        if (!EnsureSystems(datum, in FxBus.Profile) || sparkSystem == null) return;
        Vector3 datumPos = datum.InverseTransformPoint(f.PrevLocalPos);
        Vector3 baseVel = f.Velocity * 0.55f;
        var flashColor = new Color(1f, 0.92f, 0.68f, 0.95f);
        for (int i = 0; i < 6; i++)
        {
            Vector3 burst = new Vector3(Next(-14f, 14f), Next(-14f, 14f), Next(-14f, 14f));
            sparkSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datumPos,
                velocity = datum.InverseTransformDirection(baseVel + burst),
                startSize = Next(0.14f, 0.28f),
                startLifetime = Next(0.10f, 0.24f),
                startColor = flashColor,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private static Vector3 ReadVelocity(TrackedFlare f)
    {
        if (f.IrFlare != null && GameRefs.VfxRefs.IrFlareVelocityRef != null)
            return GameRefs.VfxRefs.IrFlareVelocityRef(f.IrFlare);
        if (f.SpecialFlare != null && GameRefs.VfxRefs.SpecialFlareVelocityRef != null)
            return GameRefs.VfxRefs.SpecialFlareVelocityRef(f.SpecialFlare);
        return Vector3.zero;
    }

    private static float ReadBurnTime(TrackedFlare f)
    {
        if (f.IrFlare != null && GameRefs.VfxRefs.IrFlareBurnTimeRef != null)
            return GameRefs.VfxRefs.IrFlareBurnTimeRef(f.IrFlare);
        if (f.SpecialFlare != null && GameRefs.VfxRefs.SpecialFlareBurnTimeRef != null)
            return GameRefs.VfxRefs.SpecialFlareBurnTimeRef(f.SpecialFlare);
        return 0f;
    }

    private static Color32 ToColor32HdrClamped(float r, float g, float b, float a)
    {
        // Preserve warm-gold chromaticity when normalizing linear HDR intensity into UNorm8 particle vertex color;
        // coreMaterial's HDR BaseColor supplies the bloom headroom without clipping channels to white.
        float peak = Mathf.Max(1f, Mathf.Max(r, Mathf.Max(g, b)));
        float inv = 1f / peak;
        return new Color32(
            (byte)(Mathf.Clamp01(r * inv) * 255f + 0.5f),
            (byte)(Mathf.Clamp01(g * inv) * 255f + 0.5f),
            (byte)(Mathf.Clamp01(b * inv) * 255f + 0.5f),
            (byte)(Mathf.Clamp01(a) * 255f + 0.5f));
    }

    private float Next(float min, float max)
    {
        rng ^= rng << 13;
        rng ^= rng >> 17;
        rng ^= rng << 5;
        return min + (max - min) * (rng & 0xFFFFFFu) / 16777216f;
    }

    private void SyncSystemBudgets(in VisualProfile vp)
    {
        int smokeCap = vp.FlareTier == 0 ? 450 : vp.FlareTier == 1 ? 800 : vp.FlareTier == 2 ? 1200 : vp.FlareTier == 3 ? 1600 : 2000;
        if (smokeSystem != null && appliedSmokeCap != smokeCap)
        {
            appliedSmokeCap = smokeCap;
            ParticleSystem.MainModule main = smokeSystem.main;
            main.maxParticles = smokeCap;
        }
        int sparkCap = vp.FlareTier <= 1 ? 64 : vp.FlareTier == 2 ? 320 : vp.FlareTier == 3 ? 550 : 850;
        if (sparkSystem != null && appliedSparkCap != sparkCap)
        {
            appliedSparkCap = sparkCap;
            ParticleSystem.MainModule main = sparkSystem.main;
            main.maxParticles = sparkCap;
        }
    }

    private bool EnsureSystems(Transform datum, in VisualProfile vp)
    {
        if (root != null && boundDatum == datum) return true;
        Material puffMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (puffMat == null || glowMat == null) return false;
        EnsureCoreMaterial(glowMat);
        if (coreMaterial == null) return false;

        DestroyRoot();
        root = new GameObject("BoscaliFlareField") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(datum, false);
        boundDatum = datum;

        // 1. Starburst incandescent flare head billboard batch (driven directly via SetParticles).
        coreSystem = CreateBaseSystem(root.transform, "Cores", MaxTrackedFlares * 2, datum);
        ParticleSystem.MainModule cMain = coreSystem.main;
        cMain.startLifetime = 1f;
        ParticleSystemRenderer cRend = coreSystem.GetComponent<ParticleSystemRenderer>();
        cRend.renderMode = ParticleSystemRenderMode.Billboard;
        cRend.sharedMaterial = coreMaterial;
        cRend.minParticleSize = 0.0045f;
        cRend.maxParticleSize = 0.075f;
        cRend.sortingFudge = -2f;
        coreSystem.Play();
        coreSystem.Pause();

        // 2. Luminous billowing magnesium-oxide smoke ribbon.
        smokeSystem = CreateBaseSystem(root.transform, "SmokeRibbon", 1200, datum);
        ParticleSystem.MainModule sMain = smokeSystem.main;
        sMain.gravityModifier = -0.025f;
        ParticleSystem.LimitVelocityOverLifetimeModule sDrag = smokeSystem.limitVelocityOverLifetime;
        sDrag.enabled = true;
        sDrag.drag = 0.65f;
        sDrag.multiplyDragByParticleSize = false;
        ParticleSystem.SizeOverLifetimeModule sSize = smokeSystem.sizeOverLifetime;
        sSize.enabled = true;
        sSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.42f), new Keyframe(0.18f, 1.15f), new Keyframe(0.65f, 2.35f), new Keyframe(1f, 3.2f)));
        ParticleSystem.ColorOverLifetimeModule sCol = smokeSystem.colorOverLifetime;
        sCol.enabled = true;
        var sGrad = new Gradient();
        sGrad.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.94f, 0.84f), 0f), new GradientColorKey(Color.white, 0.14f), new GradientColorKey(new Color(0.92f, 0.93f, 0.95f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.04f), new GradientAlphaKey(0.62f, 0.45f), new GradientAlphaKey(0f, 1f) });
        sCol.color = sGrad;
        ParticleSystemRenderer sRend = smokeSystem.GetComponent<ParticleSystemRenderer>();
        sRend.renderMode = ParticleSystemRenderMode.Billboard;
        SmokeFx.Bind(sRend, puffMat);
        sRend.maxParticleSize = 0.42f;
        smokeSystem.Play();

        // 3. Velocity-stretched glowing magnesium spark flecks.
        sparkSystem = CreateBaseSystem(root.transform, "Sparks", 450, datum);
        ParticleSystem.MainModule kMain = sparkSystem.main;
        kMain.gravityModifier = 0.45f;
        ParticleSystem.LimitVelocityOverLifetimeModule kDrag = sparkSystem.limitVelocityOverLifetime;
        kDrag.enabled = true;
        kDrag.drag = 1.6f;
        kDrag.multiplyDragByParticleSize = false;
        ParticleSystem.ColorOverLifetimeModule kCol = sparkSystem.colorOverLifetime;
        kCol.enabled = true;
        var kGrad = new Gradient();
        kGrad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.78f, 0.34f), 0.35f), new GradientColorKey(new Color(1f, 0.35f, 0.06f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.55f), new GradientAlphaKey(0f, 1f) });
        kCol.color = kGrad;
        ParticleSystemRenderer kRend = sparkSystem.GetComponent<ParticleSystemRenderer>();
        kRend.renderMode = ParticleSystemRenderMode.Stretch;
        kRend.velocityScale = 0.055f;
        kRend.lengthScale = 1.55f;
        kRend.sharedMaterial = glowMat;
        kRend.maxParticleSize = 0.08f;
        sparkSystem.Play();

        // 4. Pooled real-time point lights (0..3, shadowless, reclaimed via FxFrame).
        pooledLights = new Light[MaxPooledLights];
        for (int i = 0; i < MaxPooledLights; i++)
        {
            var lgo = new GameObject("FlareLight_" + i) { hideFlags = HideFlags.DontSave };
            lgo.transform.SetParent(root.transform, false);
            Light light = lgo.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.Auto;
            light.enabled = false;
            pooledLights[i] = light;
        }

        appliedSmokeCap = -1;
        appliedSparkCap = -1;
        SyncSystemBudgets(in vp);
        return true;
    }

    private static ParticleSystem CreateBaseSystem(Transform parent, string name, int maxParticles, Transform datum)
    {
        var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
        go.transform.SetParent(parent, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = datum;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.startSpeed = 0f;
        ParticleSystem.EmissionModule em = ps.emission;
        em.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;
        ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return ps;
    }

    private void EnsureCoreMaterial(Material baseGlow)
    {
        if (coreMaterial != null) return;
        if (starburstTex == null) starburstTex = BuildStarburstTexture();
        coreMaterial = new Material(baseGlow) { name = "BoscaliFlareStarburst", hideFlags = HideFlags.HideAndDontSave };
        if (coreMaterial.HasProperty(ShaderIds.BaseMap)) coreMaterial.SetTexture(ShaderIds.BaseMap, starburstTex);
        if (coreMaterial.HasProperty(ShaderIds.MainTex)) coreMaterial.SetTexture(ShaderIds.MainTex, starburstTex);
        // Restrained HDR boost so URP bloom catches the tight pinpoint core crisply without washing out nearby wings.
        var hdr = new Color(1.55f, 1.38f, 1.12f, 1f);
        if (coreMaterial.HasProperty(ShaderIds.BaseColor)) coreMaterial.SetColor(ShaderIds.BaseColor, hdr);
        if (coreMaterial.HasProperty(ShaderIds.Color)) coreMaterial.SetColor(ShaderIds.Color, hdr);
    }

    // 64x64 procedural optical starburst: crisp pinpoint magnesium core + tight warm Mie aura + delicate 4-point diffraction spikes.
    private static Texture2D BuildStarburstTexture()
    {
        const int res = 64;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = "BoscaliFlareStarburstTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            float v = (y + 0.5f) / res * 2f - 1f;
            float av = Mathf.Abs(v);
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f;
                float au = Mathf.Abs(u);
                float r2 = u * u + v * v;
                float r = Mathf.Sqrt(r2);
                float edge = 1f - Mathf.SmoothStep(0.76f, 1f, r);
                float core = Mathf.Exp(-r2 * 28f);
                float aura = 0.26f * Mathf.Exp(-r * 5.0f);
                float spikeH = 0.22f * Mathf.Exp(-av * 28f) * Mathf.Exp(-au * 3.8f);
                float spikeV = 0.22f * Mathf.Exp(-au * 28f) * Mathf.Exp(-av * 3.8f);
                float a = Mathf.Clamp01((core + aura + spikeH + spikeV) * edge);
                px[y * res + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private void RecycleEntry(TrackedFlare entry)
    {
        entry.Component = null;
        entry.Transform = null;
        entry.IrFlare = null;
        entry.SpecialFlare = null;
        entry.HasPrevPos = false;
        if (entryPool.Count < MaxTrackedFlares) entryPool.Push(entry);
    }

    private void DestroyRoot()
    {
        if (root != null) Object.Destroy(root);
        root = null;
        coreSystem = null;
        smokeSystem = null;
        sparkSystem = null;
        pooledLights = null;
        boundDatum = null;
        lastCoreWritten = 0;
        activeLights = 0;
    }

    internal void Reset()
    {
        for (int i = 0; i < active.Count; i++) RecycleEntry(active[i]);
        active.Clear();
        trackedIds.Clear();
        System.Array.Clear(lightCandidates, 0, lightCandidates.Length);
        System.Array.Clear(lightScores, 0, lightScores.Length);
        DestroyRoot();
    }

    internal void ReleaseResources()
    {
        Reset();
        entryPool.Clear();
        if (coreMaterial != null) Object.Destroy(coreMaterial);
        if (starburstTex != null) Object.Destroy(starburstTex);
        coreMaterial = null;
        starburstTex = null;
        if (ReferenceEquals(Live, this)) Live = null;
    }
}
