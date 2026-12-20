using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Procedural multi-stage thermonuclear explosion, mushroom cloud, shock condensation, and particle VFX
// driven by Sa74CloudKinematics / Sa74Flash and Boscali/Sa74* URP shaders with safe runtime fallbacks.
[DefaultExecutionOrder(2020)]
internal sealed class Sa74ThermonuclearVfx : MonoBehaviour
{
    private const string VfxBundleName = "BoscaliSummer.Vanguard.sa74n-vfx.bundle";
    private const int IceSkirtCount = 4;
    private const int ShockRingCount = 4;

    private static readonly int PropColorCore = Shader.PropertyToID("_ColorCore");
    private static readonly int PropColorMid = Shader.PropertyToID("_ColorMid");
    private static readonly int PropColorLimb = Shader.PropertyToID("_ColorLimb");
    private static readonly int PropColorIon = Shader.PropertyToID("_ColorIon");
    private static readonly int PropEmission = Shader.PropertyToID("_Emission");
    private static readonly int PropAge = Shader.PropertyToID("_Age");
    private static readonly int PropFlashPhase = Shader.PropertyToID("_FlashPhase");
    private static readonly int PropIonStrength = Shader.PropertyToID("_IonStrength");
    private static readonly int PropMottle = Shader.PropertyToID("_Mottle");
    private static readonly int PropLobeAmp = Shader.PropertyToID("_LobeAmp");
    private static readonly int PropGroundY = Shader.PropertyToID("_GroundY");
    private static readonly int PropColumn = Shader.PropertyToID("_Column");
    private static readonly int PropAlpha = Shader.PropertyToID("_Alpha");

    private static readonly int PropColorLit = Shader.PropertyToID("_ColorLit");
    private static readonly int PropColorShadow = Shader.PropertyToID("_ColorShadow");
    private static readonly int PropColorEmber = Shader.PropertyToID("_ColorEmber");
    private static readonly int PropEmberStrength = Shader.PropertyToID("_EmberStrength");
    private static readonly int PropRollOffset = Shader.PropertyToID("_RollOffset");
    private static readonly int PropDispAmp = Shader.PropertyToID("_DispAmp");
    private static readonly int PropNoiseScale = Shader.PropertyToID("_NoiseScale");
    private static readonly int PropSunDir = Shader.PropertyToID("_SunDir");
    private static readonly int PropSunColor = Shader.PropertyToID("_SunColor");
    private static readonly int PropAmbientColor = Shader.PropertyToID("_AmbientColor");
    private static readonly int PropFogColor = Shader.PropertyToID("_FogColor");
    private static readonly int PropFogDensity = Shader.PropertyToID("_FogDensity");
    private static readonly int PropCauliTex = Shader.PropertyToID("_CauliTex");

    private static readonly int PropOpacity = Shader.PropertyToID("_Opacity");
    private static readonly int PropFresnelPow = Shader.PropertyToID("_FresnelPow");
    private static readonly int PropBandFreq = Shader.PropertyToID("_BandFreq");
    private static readonly int PropScroll = Shader.PropertyToID("_Scroll");
    private static readonly int PropSoftDepth = Shader.PropertyToID("_SoftDepth");
    private static readonly int PropMode = Shader.PropertyToID("_Mode");

    // Shared procedural geometry & fallback noise caches (cleaned up by ResetShared).
    private static Mesh sharedIcosphere;
    private static Mesh sharedTorus;
    private static Mesh sharedOvershoot;
    private static Mesh sharedStem;
    private static Mesh sharedPedestal;
    private static Mesh sharedMachWall;
    private static Mesh sharedIceSkirt;
    private static Mesh sharedGroundShockRing;
    private static Texture2D sharedFallbackFbm;
    private static Texture2D sharedFallbackCauli;
    private static Texture2D bundleFbm;
    private static Texture2D bundleCauli;
    private static bool bundleTexturesChecked;

    private static readonly float[] IceSkirtHeightFracs = { 0.28f, 0.43f, 0.59f, 0.75f };
    private static readonly float[] IceSkirtStartTimes = { 10f, 18f, 29f, 44f };
    private static readonly float[] ShockRingHeightOffsets = { -0.25f, 0.24f, 0.72f, 1.24f };
    private static readonly float[] ShockRingMaxRadii = { 26000f, 34000f, 30000f, 24000f };
    private static readonly float[] ShockRingFadeSeconds = { 16f, 22f, 20f, 17f };

    // Shared active plume publisher (zero per-frame allocations, max NuclearCloudPlumes.MaxPlumes = 4).
    private static readonly List<Sa74ThermonuclearVfx> activeInstances = new List<Sa74ThermonuclearVfx>(8);
    private static readonly VolumetricMushroomPlume[] plumeBuffer = new VolumetricMushroomPlume[NuclearCloudPlumes.MaxPlumes];
    private static int plumeRevision;

    private Sa74Fallout.Site site;
    private float groundGlobalY;
    private float groundLocalY;
    private float hScale = 1f;
    private float yScale = 1f;
    private Quaternion windRotation = Quaternion.identity;

    private readonly List<Material> ownedMaterials = new List<Material>(16);
    private Transform fireballXf, ionHaloXf, wilsonXf;
    private Transform capXf, throatXf, anvilXf, overshootXf;
    private Transform stemXf, pedestalXf, machWallXf, groundShockRingXf, waterColumnXf, waterSurgeXf;
    private readonly Transform[] iceSkirtXfs = new Transform[IceSkirtCount];
    private readonly Transform[] shockRingXfs = new Transform[ShockRingCount];

    private MeshRenderer fireballRnd, ionHaloRnd, wilsonRnd;
    private MeshRenderer capRnd, throatRnd, anvilRnd, overshootRnd;
    private MeshRenderer stemRnd, pedestalRnd, machWallRnd, groundShockRingRnd, waterColumnRnd, waterSurgeRnd;
    private readonly MeshRenderer[] iceSkirtRnds = new MeshRenderer[IceSkirtCount];
    private readonly MeshRenderer[] shockRingRnds = new MeshRenderer[ShockRingCount];

    private Material fireballMat, ionHaloMat, wilsonMat;
    private Material capMat, throatMat, anvilMat, overshootMat;
    private Material stemMat, pedestalMat, machWallMat, groundShockRingMat, waterColumnMat, waterSurgeMat;
    private readonly Material[] iceSkirtMats = new Material[IceSkirtCount];
    private readonly Material[] shockRingMats = new Material[ShockRingCount];

    private bool fireballIsCustom, ionIsCustom, capIsCustom, throatIsCustom, anvilIsCustom, overshootIsCustom;
    private bool stemIsCustom, pedestalIsCustom, wilsonIsCustom, machIsCustom, groundShockIsCustom, waterColIsCustom, waterSurgeIsCustom;
    private readonly bool[] iceSkirtIsCustom = new bool[IceSkirtCount];
    private readonly bool[] shockRingIsCustom = new bool[ShockRingCount];

    private ParticleSystem popcornPs, baseSurgePs, ejectaPs, lightningPs, waterMistPs, capSkirtPuffsPs, stemCollarPuffsPs;
    private ParticleSystem.EmissionModule popcornEmit, baseSurgeEmit, ejectaEmit, lightningEmit, waterMistEmit, capSkirtEmit, stemCollarEmit;
    private ParticleSystem.ShapeModule popcornShape, baseSurgeShape, ejectaShape, lightningShape, waterMistShape, capSkirtShape, stemCollarShape;
    private ParticleSystem.MainModule baseSurgeMain, ejectaMain, waterMistMain, capSkirtMain, stemCollarMain;

    private bool initialized;
    private bool retired;
    private VolumetricMushroomPlume currentPlume;
    private bool hasActivePlume;
    private float currentPlumePriority;

    internal void Initialize(Sa74Fallout.Site blastSite, float surfaceLocalY)
    {
        site = blastSite;
        groundLocalY = surfaceLocalY;
        groundGlobalY = surfaceLocalY - (Datum.origin != null ? Datum.origin.position.y : 0f);
        if (site == null) return;

        float yieldKt = site.YieldKilotons > 1f ? site.YieldKilotons : Sa74BlastShape.DefaultYieldKt;
        yScale = Sa74BlastShape.YieldScale(yieldKt);
        hScale = Mathf.Pow(yieldKt / Sa74BlastShape.DefaultYieldKt, 0.22f);

        Vector3 windDir = new Vector3(site.WindDirX, 0f, site.WindDirZ);
        if (windDir.sqrMagnitude < 1e-4f) windDir = Vector3.right;
        windRotation = Quaternion.LookRotation(windDir.normalized, Vector3.up);

        EnsureSharedAssets();
        BuildVisualHierarchy();
        BuildParticles();
        if (!activeInstances.Contains(this)) activeInstances.Add(this);
        initialized = true;
        TickVisuals();
    }

    private void LateUpdate()
    {
        if (!initialized || site == null || Application.isBatchMode || Datum.origin == null) return;
        TickVisuals();
    }

    private void TickVisuals()
    {
        float age = Mathf.Max(0f, Time.time - site.Started);
        if (age >= Sa74BlastShape.MaximumVisualAge)
        {
            if (hasActivePlume)
            {
                hasActivePlume = false;
                PublishActivePlumes();
            }
            if (!retired)
            {
                retired = true;
                HideAllRenderers();
                StopAllParticles();
            }
            return;
        }

        Vector3 gzLocal = site.Position.ToLocalPosition();
        groundLocalY = groundGlobalY + Datum.origin.position.y;
        Vector3 groundOrigin = new Vector3(gzLocal.x, groundLocalY, gzLocal.z);
        transform.position = groundOrigin;

        float yieldKt = site.YieldKilotons > 1f ? site.YieldKilotons : Sa74BlastShape.DefaultYieldKt;
        Sa74CloudSample kin = Sa74CloudKinematics.Evaluate(age, yieldKt, site.BurstHeightM);
        float flash = Sa74Flash.DoubleFlash(age, yieldKt);
        float ion = Sa74Flash.IonHalo(age);
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        if (reducedFlashes)
        {
            flash = Mathf.Min(flash, 0.45f);
            ion *= 0.35f;
        }

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null ? level.sun : null;
        Vector3 sunDir = sun != null ? -sun.transform.forward : new Vector3(0.4f, 0.8f, 0.4f).normalized;
        Color sunColor = sun != null ? sun.color * Mathf.Clamp(sun.intensity, 0.25f, 1.8f) : new Color(1f, 0.95f, 0.86f);
        Color ambientColor = RenderSettings.ambientLight;
        if (ambientColor.maxColorComponent < 0.14f) ambientColor = new Color(0.22f, 0.24f, 0.28f);
        Color fogColor = RenderSettings.fogColor;
        // Keep distant mushroom torus silhouettes & incandescent fissures crisp at 10-80 km instead of washing into flat beige.
        float fogDensity = Mathf.Clamp(RenderSettings.fogDensity * 0.14f, 0.000002f, 0.000018f);

        float globalFade = 1f - Scalar.SmoothStep(Sa74BlastShape.MaximumVisualAge * 0.82f, Sa74BlastShape.MaximumVisualAge, age);
        float scrollTime = age * 0.18f;

        // Publish volumetric plume uniforms every frame so FlightCloud.shader renders the raymarched mushroom cloud.
        float riseBlend = Scalar.SmoothStep(6f, 42f, age);
        float earlyCenterAboveGround = site.BurstHeightM + (site.BurstHeightM <= 120f ? kin.FireballRadius * 0.12f : 0f);
        float risingCenterAboveGround = Mathf.Max(site.BurstHeightM, kin.CapAltitude - kin.CapHeight * 0.08f);
        float fireballAltAboveGround = Mathf.Lerp(earlyCenterAboveGround, risingCenterAboveGround, riseBlend);
        float thermalCap = Mathf.Lerp(3.2f, 2.15f, Scalar.SmoothStep(0.15f, 1.4f, age));
        float fireballEmission = thermalCap * (0.35f + 0.65f * flash) * (1f - 0.65f * Scalar.SmoothStep(15f, 90f, age));
        if (reducedFlashes) fireballEmission = Mathf.Min(fireballEmission, 1.45f);
        // The volumetric fireball's radiance follows the thermal pulse (the mesh above keeps its own scale).
        float fireballRadiance = Sa74Flash.FireballRadiance(age, yieldKt);
        if (reducedFlashes) fireballRadiance = Mathf.Min(fireballRadiance, 2.5f);

        currentPlume = new VolumetricMushroomPlume(
            site.Position.x, groundGlobalY, site.Position.z, age,
            kin.CapAltitude, kin.CapRadius, kin.CapHeight, kin.AnvilRadius,
            kin.OvershootHeight, kin.OvershootRadius, kin.StemRadius, kin.StemBaseGap,
            kin.PedestalHeight, kin.PedestalRadius, kin.RollTurns, kin.EmberStrength,
            fireballAltAboveGround, kin.FireballRadius, fireballRadiance, globalFade,
            site.WindDirX, site.WindDirZ, site.IsWaterBurst ? 1f : 0f, site.BurstHeightM,
            flash, ion, yScale);
        hasActivePlume = globalFade > 0.004f;
        currentPlumePriority = hasActivePlume ? (1f / (1f + age * 0.04f)) * yScale : -1f;
        PublishActivePlumes();

        bool volumetricActive = WeatherState.CloudVolume.IsActive;

        // 1. Fireball & N2 Violet Ion Halo (hands off cleanly to sculpted volumetric plasma core before cap widens)
        float fireballY = groundLocalY + fireballAltAboveGround;
        float fireballAlpha = volumetricActive
            ? (1f - Scalar.SmoothStep(3.6f, 7.6f, age)) * globalFade
            : (1f - Scalar.SmoothStep(28f, 115f, age)) * globalFade;

        // Blackbody temperature ramp across the double flash (prompt ~8200 K -> ~3000 K dip -> ~7500 K thermal peak -> ember tail).
        float fireballTempK = FireballTemperatureK(age, yieldKt);
        BuildFireballPalette(fireballTempK, out Color fireballCore, out Color fireballMid, out Color fireballLimb);

        if (fireballAlpha > 0.004f && kin.FireballRadius > 1f)
        {
            SetActive(fireballRnd, true);
            fireballXf.position = new Vector3(gzLocal.x, fireballY, gzLocal.z);
            fireballXf.localScale = Vector3.one * kin.FireballRadius;
            ApplyFireballProps(fireballMat, fireballIsCustom, age, flash, 0.18f * ion, fireballEmission, fireballAlpha, groundLocalY,
                fireballCore, fireballMid, fireballLimb);
        }
        else SetActive(fireballRnd, false);

        if (ion > 0.004f && kin.FireballRadius > 1f)
        {
            SetActive(ionHaloRnd, true);
            ionHaloXf.position = new Vector3(gzLocal.x, fireballY, gzLocal.z);
            ionHaloXf.localScale = Vector3.one * (kin.FireballRadius * 1.05f);
            ApplyFireballProps(ionHaloMat, ionIsCustom, age, flash, ion * 2.5f, 0f, 0f, groundLocalY,
                fireballCore, fireballMid, fireballLimb);
        }
        else SetActive(ionHaloRnd, false);

        // 2. Dramatic Billowing Wilson Condensation Dome (fast supersonic onset, dissolves cleanly as mushroom cap rises)
        float frontR = Sa74BlastShape.FrontRadius(age, yieldKt, Sa74Fallout.ShockRadius);
        float wilsonFade = 1f - Scalar.SmoothStep(6.5f * yScale, 13.5f * yScale, age);
        float wilsonFast = Scalar.SmoothStep(0.10f, 1.00f, age) * wilsonFade * 0.92f;
        float wilsonAlpha = Mathf.Max(kin.WilsonAlpha * wilsonFade, wilsonFast) * globalFade;
        float wilsonR = Mathf.Max(kin.WilsonRadius, frontR * 0.78f);
        if (wilsonAlpha > 0.004f && wilsonR > 5f)
        {
            SetActive(wilsonRnd, true);
            wilsonXf.position = new Vector3(gzLocal.x, groundLocalY + site.BurstHeightM, gzLocal.z);
            wilsonXf.localScale = new Vector3(wilsonR * 1.06f, wilsonR * 0.94f, wilsonR * 1.06f);
            float warmMix = 1f - Scalar.SmoothStep(1.2f, 8.5f, age);
            Color wilsonCol = Color.Lerp(new Color(1.20f, 1.24f, 1.30f, 1f), new Color(1.42f, 1.22f, 0.98f, 1f), warmMix * (0.45f + 0.55f * flash));
            ApplyShockProps(wilsonMat, wilsonIsCustom, wilsonCol,
                wilsonAlpha * 0.88f, 2.0f, 4.8f, scrollTime * 1.20f, 180f, 0f, groundLocalY);
        }
        else SetActive(wilsonRnd, false);

        // 3..7. Legacy Solid Mushroom Meshes (disabled whenever volumetric FlightCloud rendering is active)
        if (volumetricActive)
        {
            SetActive(capRnd, false);
            SetActive(throatRnd, false);
            SetActive(anvilRnd, false);
            SetActive(overshootRnd, false);
            SetActive(stemRnd, false);
            SetActive(pedestalRnd, false);
        }
        else
        {
            // 3. Churning Mushroom Torus Cap + Inner Incandescent Throat Collar
            float capPresence = Scalar.SmoothStep(2.5f, 14f, age) * globalFade;
            Vector3 capCenter = new Vector3(gzLocal.x, groundLocalY + kin.CapAltitude, gzLocal.z);
            if (capPresence > 0.004f && kin.CapRadius > 10f && kin.CapHeight > 10f)
            {
                SetActive(capRnd, true);
                capXf.position = capCenter;
                capXf.localScale = new Vector3(kin.CapRadius, kin.CapHeight / 0.72f, kin.CapRadius);

                Color capLit = site.IsWaterBurst
                    ? Color.Lerp(new Color(0.96f, 0.97f, 0.99f), new Color(0.84f, 0.87f, 0.90f), Scalar.SmoothStep(40f, 300f, age))
                    : Color.Lerp(new Color(0.98f, 0.93f, 0.86f), new Color(0.80f, 0.76f, 0.72f), Scalar.SmoothStep(60f, 450f, age));
                Color capShadow = site.IsWaterBurst
                    ? new Color(0.24f, 0.30f, 0.36f)
                    : new Color(0.09f, 0.09f, 0.12f);
                float ember = site.IsWaterBurst ? 0f : kin.EmberStrength;

                ApplyTorusProps(capMat, capIsCustom, capLit, capShadow, new Color(4.6f, 1.35f, 0.22f, 1f),
                    ember, kin.RollTurns, 0.31f, 2.25f, sunDir, sunColor, ambientColor, fogColor, fogDensity, capPresence);
            }
            else SetActive(capRnd, false);

            float throatAlpha = site.IsWaterBurst ? 0f : kin.EmberStrength * Scalar.SmoothStep(3f, 14f, age) * globalFade;
            if (throatAlpha > 0.01f && kin.CapRadius > 10f)
            {
                SetActive(throatRnd, true);
                throatXf.position = capCenter + Vector3.down * (kin.CapHeight * 0.22f);
                throatXf.localScale = new Vector3(kin.CapRadius * 0.56f, (kin.CapHeight * 0.58f) / 0.72f, kin.CapRadius * 0.56f);
                ApplyTorusProps(throatMat, throatIsCustom, new Color(0.45f, 0.24f, 0.14f), new Color(0.16f, 0.07f, 0.04f),
                    new Color(5.5f, 1.75f, 0.26f, 1f), kin.EmberStrength * 1.45f, kin.RollTurns * 1.25f, 0.14f, 2.4f,
                    sunDir, sunColor, ambientColor, fogColor, fogDensity, throatAlpha);
            }
            else SetActive(throatRnd, false);

            // 4. Swept Stratospheric Anvil Collar
            float anvilPresence = Scalar.SmoothStep(16f, 82f, age) * globalFade;
            if (anvilPresence > 0.004f && kin.AnvilRadius > 20f)
            {
                SetActive(anvilRnd, true);
                float driftMeters = Mathf.Min(7500f * hScale, Mathf.Max(0f, age - 30f) * 8f);
                Vector3 anvilOffset = new Vector3(site.WindDirX * driftMeters, kin.CapHeight * 0.08f, site.WindDirZ * driftMeters);
                anvilXf.position = capCenter + anvilOffset;
                anvilXf.rotation = windRotation;
                float anvilWidthX = Mathf.Min(kin.AnvilRadius * 0.64f, kin.CapRadius * 1.18f);
                float anvilWidthZ = Mathf.Min(kin.AnvilRadius * 0.72f, kin.CapRadius * 1.30f);
                float anvilHeight = Mathf.Max(1100f, (kin.CapHeight * 0.56f) / 0.72f);
                anvilXf.localScale = new Vector3(anvilWidthX, anvilHeight, anvilWidthZ);

                Color anvilLit = new Color(0.96f, 0.94f, 0.91f);
                Color anvilShadow = new Color(0.24f, 0.25f, 0.30f);
                ApplyTorusProps(anvilMat, anvilIsCustom, anvilLit, anvilShadow, Color.black,
                    0f, kin.RollTurns * 0.45f, 0.22f, 1.85f, sunDir, sunColor, ambientColor, fogColor, fogDensity, anvilPresence * 0.52f);
            }
            else SetActive(anvilRnd, false);

            // 5. Secondary Buoyant Overshoot Dome
            float overshootAlpha = Scalar.SmoothStep(18f, 55f, age) * (1f - 0.35f * Scalar.SmoothStep(240f, 750f, age)) * globalFade;
            if (overshootAlpha > 0.004f && kin.OvershootRadius > 10f && kin.OvershootHeight > 10f)
            {
                SetActive(overshootRnd, true);
                overshootXf.position = capCenter + Vector3.up * (kin.CapHeight * 0.36f);
                overshootXf.localScale = new Vector3(kin.OvershootRadius, kin.OvershootHeight, kin.OvershootRadius);
                ApplyTorusProps(overshootMat, overshootIsCustom, new Color(0.97f, 0.94f, 0.90f), new Color(0.34f, 0.34f, 0.38f),
                    Color.black, 0f, kin.RollTurns * 0.55f, 0.14f, 1.8f, sunDir, sunColor, ambientColor, fogColor, fogDensity, overshootAlpha * 0.72f);
            }
            else SetActive(overshootRnd, false);

            // 6. Flared Suction Stem Column
            float stemTop = Mathf.Max(kin.StemBaseGap + 25f, kin.CapAltitude - kin.CapHeight * 0.28f);
            float stemHeight = Mathf.Max(0f, stemTop - kin.StemBaseGap);
            float stemAlpha = Scalar.SmoothStep(14f, 34f, age) * globalFade;
            if (stemAlpha > 0.004f && stemHeight > 20f && kin.StemRadius > 10f)
            {
                SetActive(stemRnd, true);
                stemXf.position = new Vector3(gzLocal.x, groundLocalY + kin.StemBaseGap, gzLocal.z);
                stemXf.localScale = new Vector3(kin.StemRadius, stemHeight, kin.StemRadius);

                Color stemLit = site.IsWaterBurst ? new Color(0.84f, 0.88f, 0.90f) : new Color(0.58f, 0.50f, 0.44f);
                Color stemShadow = site.IsWaterBurst ? new Color(0.28f, 0.34f, 0.38f) : new Color(0.16f, 0.14f, 0.13f);
                float stemEmber = site.IsWaterBurst ? 0f : kin.EmberStrength * 0.38f;
                ApplyTorusProps(stemMat, stemIsCustom, stemLit, stemShadow, new Color(3.6f, 0.95f, 0.15f, 1f),
                    stemEmber, age * 0.06f, 0.16f, 2.2f, sunDir, sunColor, ambientColor, fogColor, fogDensity, stemAlpha);
            }
            else SetActive(stemRnd, false);

            // 7. Rising Airburst Dust Pedestal
            float pedestalAlpha = !site.IsWaterBurst ? Scalar.SmoothStep(2f, 12f, age) * (1f - 0.35f * Scalar.SmoothStep(280f, 900f, age)) * globalFade : 0f;
            float pedestalHeight = Mathf.Min(kin.PedestalHeight, kin.CapAltitude * 0.42f);
            float pedestalRadius = Mathf.Min(kin.PedestalRadius, Mathf.Max(kin.StemRadius * 1.95f, 3800f * yScale));
            if (pedestalAlpha > 0.004f && pedestalHeight > 15f && pedestalRadius > 15f)
            {
                SetActive(pedestalRnd, true);
                pedestalXf.position = groundOrigin;
                pedestalXf.localScale = new Vector3(pedestalRadius, pedestalHeight, pedestalRadius);
                ApplyTorusProps(pedestalMat, pedestalIsCustom, new Color(0.36f, 0.30f, 0.26f), new Color(0.13f, 0.12f, 0.12f),
                    Color.black, 0f, age * 0.035f, 0.19f, 2.0f, sunDir, sunColor, ambientColor, fogColor, fogDensity, pedestalAlpha * 0.85f);
            }
            else SetActive(pedestalRnd, false);

        }

        // 8a. Immediate supersonic atmospheric shock condensation rings (matches basegame CloudRing drama at megaton scale)
        UpdateShockRings(age, yieldKt, frontR, gzLocal, groundLocalY, flash, globalFade, scrollTime);

        // 8b. 3D Ground-sweeping radial blast shockwave & Mach-stem dust wave ring (replaces broken flat donor decal)
        UpdateGroundShockWave(age, yieldKt, frontR, groundOrigin, flash, globalFade, scrollTime);

        // 9. Stacked tropospheric ice-skirt / condensation rings around the rising stem and cap.
        UpdateIceSkirts(age, gzLocal, groundLocalY, kin, globalFade, scrollTime, volumetricActive);

        // 8c. Legacy Vertical Mach-Stem Wall (only used when volumetric FlightCloud rendering is disabled)
        if (!volumetricActive && kin.MachAlpha > 0.004f && kin.MachRadius > 15f && kin.MachHeight > 15f)
        {
            SetActive(machWallRnd, true);
            machWallXf.position = groundOrigin;
            machWallXf.localScale = new Vector3(kin.MachRadius, kin.MachHeight, kin.MachRadius);
            ApplyShockProps(machWallMat, machIsCustom, new Color(1.04f, 1.04f, 1.02f, 1f),
                kin.MachAlpha * globalFade * 0.72f, 2.0f, 7.0f, scrollTime * 1.4f, 45f, 1f, groundLocalY);
        }
        else SetActive(machWallRnd, false);

        // 10. Water-Burst Spray Column & Base Surge Wall (ground-level splash). Volumetric mode keeps a slimmer, dimmer
        // column so it complements the FlightCloud water plume instead of hiding it.
        if (site.IsWaterBurst)
        {
            float colAlpha = Scalar.SmoothStep(0.3f, 3.5f, age) * (1f - Scalar.SmoothStep(60f, 190f, age)) * globalFade
                * (volumetricActive ? 0.60f : 1f);
            float colHeight = Mathf.Min(kin.CapAltitude * 0.85f, age * 460f * hScale + 300f * yScale)
                * (volumetricActive ? 0.88f : 1f);
            float colRadius = (1800f + 1600f * Scalar.SmoothStep(0f, 40f, age)) * yScale
                * (volumetricActive ? 0.86f : 1f);
            if (colAlpha > 0.004f && colHeight > 20f)
            {
                SetActive(waterColumnRnd, true);
                waterColumnXf.position = groundOrigin;
                waterColumnXf.localScale = new Vector3(colRadius, colHeight, colRadius);
                ApplyTorusProps(waterColumnMat, waterColIsCustom, new Color(0.92f, 0.97f, 1.0f), new Color(0.45f, 0.55f, 0.62f),
                    Color.black, 0f, age * 0.12f, 0.14f, 2.0f, sunDir, sunColor, ambientColor, fogColor, fogDensity, colAlpha * 0.90f);
            }
            else SetActive(waterColumnRnd, false);

            float surgeAlpha = Scalar.SmoothStep(0.6f, 4.5f, age) * (1f - Scalar.SmoothStep(45f, 145f, age)) * globalFade;
            float surgeRadius = 1900f * yScale + age * 145f * yScale;
            float surgeHeight = Mathf.Lerp(1450f, 420f, Scalar.SmoothStep(15f, 145f, age)) * hScale;
            if (surgeAlpha > 0.004f)
            {
                SetActive(waterSurgeRnd, true);
                waterSurgeXf.position = groundOrigin;
                waterSurgeXf.localScale = new Vector3(surgeRadius, surgeHeight, surgeRadius);
                ApplyShockProps(waterSurgeMat, waterSurgeIsCustom, new Color(0.95f, 1.05f, 1.12f, 1f),
                    surgeAlpha * 0.85f, 1.6f, 6.5f, scrollTime * 1.2f, 35f, 3f, groundLocalY);
            }
            else SetActive(waterSurgeRnd, false);
        }
        else
        {
            SetActive(waterColumnRnd, false);
            SetActive(waterSurgeRnd, false);
        }

        UpdateParticles(age, groundOrigin, kin, globalFade, volumetricActive);
    }

    // Immediate fast-expanding horizontal condensation rings punched through humid atmospheric layers by the shock sphere.
    private void UpdateShockRings(float age, float yieldKt, float frontR, Vector3 gzLocal, float groundLocalY,
        float flash, float globalFade, float scrollTime)
    {
        float fbPeak = Sa74BlastShape.FireballRadiusM(yieldKt);
        float warmMix = (1f - Scalar.SmoothStep(1.5f, 12f, age)) * (0.40f + 0.60f * flash);
        Color ringColor = Color.Lerp(new Color(1.14f, 1.18f, 1.24f, 1f), new Color(1.38f, 1.18f, 0.92f, 1f), warmMix);

        for (int i = 0; i < ShockRingCount; i++)
        {
            float targetAgl = Mathf.Max(380f * hScale + i * 260f, site.BurstHeightM + ShockRingHeightOffsets[i] * fbPeak);
            float dh = targetAgl - site.BurstHeightM;
            float ringR = Sa74ShockWaveMath.HorizontalRingRadius(frontR, dh);
            if (ringR <= 120f)
            {
                SetActive(shockRingRnds[i], false);
                continue;
            }
            float hitTime = Sa74BlastShape.ArrivalSeconds(Mathf.Abs(dh), yieldKt);
            float ringAge = age - hitTime;
            float maxR = ShockRingMaxRadii[i] * yScale;
            float fadeS = ShockRingFadeSeconds[i] * Mathf.Clamp(yScale, 0.65f, 1.35f);
            float ringAlpha = Sa74ShockWaveMath.ShockRingAlpha(ringR, maxR, ringAge, fadeS) * 0.90f * globalFade;
            if (ringAlpha > 0.004f)
            {
                SetActive(shockRingRnds[i], true);
                float thickness = Mathf.Clamp(ringR * 0.14f, 380f, 2400f * hScale);
                shockRingXfs[i].position = new Vector3(gzLocal.x, groundLocalY + targetAgl, gzLocal.z);
                shockRingXfs[i].localScale = new Vector3(ringR, thickness, ringR);
                ApplyShockProps(shockRingMats[i], shockRingIsCustom[i], ringColor,
                    ringAlpha, 1.6f, 4.5f + i * 1.1f, scrollTime * 0.85f + i * 0.27f, 140f, 2f, groundLocalY);
            }
            else SetActive(shockRingRnds[i], false);
        }
    }

    // 3D billowing radial ground-sweeping shockwave & Mach-stem dust wave ring (works cleanly on hilly maps without decal rectangles).
    private void UpdateGroundShockWave(float age, float yieldKt, float frontR, Vector3 groundOrigin,
        float flash, float globalFade, float scrollTime)
    {
        float groundR = Sa74ShockWaveMath.HorizontalRingRadius(frontR, site.BurstHeightM);
        if (groundR <= 180f)
        {
            SetActive(groundShockRingRnd, false);
            return;
        }
        float shockGroundS = site.BurstHeightM > 10f ? Sa74BlastShape.ArrivalSeconds(site.BurstHeightM, yieldKt) : 0f;
        float waveAge = age - shockGroundS;
        float maxWaveR = Mathf.Clamp(44000f * yScale, 15000f, Sa74Fallout.ShockRadius * 0.65f);
        float fadeS = 26f * Mathf.Clamp(yScale, 0.7f, 1.25f);
        float waveAlpha = Sa74ShockWaveMath.ShockRingAlpha(groundR, maxWaveR, waveAge, fadeS) * 0.78f * globalFade;
        if (waveAlpha > 0.004f)
        {
            SetActive(groundShockRingRnd, true);
            float heightGrow = Scalar.SmoothStep(0f, 4.0f, waveAge);
            float waveHeight = Mathf.Clamp((220f + 380f * heightGrow) * hScale, 180f, 640f);
            groundShockRingXf.position = groundOrigin;
            groundShockRingXf.localScale = new Vector3(groundR, waveHeight, groundR);
            Color waveColor = site.IsWaterBurst
                ? new Color(1.12f, 1.18f, 1.24f, 1f)
                : Color.Lerp(new Color(1.06f, 1.01f, 0.94f, 1f), new Color(1.30f, 1.14f, 0.94f, 1f),
                    (1f - Scalar.SmoothStep(2f, 16f, waveAge)) * (0.35f + 0.65f * flash));
            ApplyShockProps(groundShockRingMat, groundShockIsCustom, waveColor,
                waveAlpha, 1.5f, 5.0f, scrollTime * 1.1f, 220f, 4f, groundOrigin.y);
        }
        else SetActive(groundShockRingRnd, false);
    }

    // Stacked stem condensation rings.
    private void UpdateIceSkirts(float age, Vector3 gzLocal, float groundLocalY, in Sa74CloudSample kin,
        float globalFade, float scrollTime, bool volumetricActive)
    {
        float maxCapAlt = 31000f * hScale + site.BurstHeightM * 0.12f;
        float ringMaxR = volumetricActive
            ? Mathf.Max(kin.StemRadius * 2.2f, kin.CapRadius * 0.72f)
            : Mathf.Max(kin.StemRadius * 2.2f, kin.CapRadius * 0.95f);
        float overlay = volumetricActive ? 0.52f : 1f;
        float fadeStart = volumetricActive ? 32f : 34f;
        float fadeEnd = volumetricActive ? 88f : 92f;
        Color ringColor = volumetricActive ? new Color(1.10f, 1.14f, 1.20f, 1f) : new Color(1.18f, 1.25f, 1.36f, 1f);
        for (int i = 0; i < IceSkirtCount; i++)
        {
            float ringAge = age - IceSkirtStartTimes[i] * hScale;
            float fadeIn = Scalar.SmoothStep(0f, 6f * hScale, ringAge);
            float fadeOut = 1f - Scalar.SmoothStep(fadeStart * hScale, fadeEnd * hScale, ringAge);
            float ringAlpha = fadeIn * fadeOut * 0.78f * overlay * globalFade;
            if (ringAlpha > 0.004f)
            {
                SetActive(iceSkirtRnds[i], true);
                float ringAlt;
                float ringR;
                float ringThickness;
                if (volumetricActive)
                {
                    ringAlt = groundLocalY + Mathf.Max(kin.StemBaseGap + 500f * yScale, kin.CapAltitude * IceSkirtHeightFracs[i]);
                    ringR = Mathf.Min(kin.StemRadius * 1.45f + ringAge * 40f * yScale, ringMaxR);
                    ringThickness = Mathf.Max(900f, 1800f * hScale);
                }
                else
                {
                    ringAlt = groundLocalY + maxCapAlt * IceSkirtHeightFracs[i];
                    ringR = Mathf.Min(kin.StemRadius * 1.45f + ringAge * 48f * yScale, ringMaxR);
                    ringThickness = Mathf.Max(200f, 550f * hScale);
                }
                iceSkirtXfs[i].position = new Vector3(gzLocal.x, ringAlt, gzLocal.z);
                iceSkirtXfs[i].localScale = new Vector3(ringR, ringThickness, ringR);
                ApplyShockProps(iceSkirtMats[i], iceSkirtIsCustom[i], ringColor,
                    ringAlpha, 1.8f, 5.0f + i * 1.2f,
                    scrollTime * (volumetricActive ? 0.28f : 0.55f) + i * 0.21f, 80f, 2f, groundLocalY);
            }
            else SetActive(iceSkirtRnds[i], false);
        }
    }

    private void UpdateParticles(float age, Vector3 groundOrigin, in Sa74CloudSample kin, float globalFade, bool volumetricActive)
    {
        float pScale = FxBus.Scales.Particles;
        float landCoupling = 0f;
        if (!site.IsWaterBurst)
        {
            float couplingYieldKt = site.YieldKilotons > 1f ? site.YieldKilotons : Sa74BlastShape.DefaultYieldKt;
            Sa74CraterProfile couplingProfile = Sa74Effects.CraterProfile(couplingYieldKt, site.BurstHeightM);
            float contactLip = Sa74Effects.CraterProfile(couplingYieldKt, 0f).LipRadiusM + 1f;
            float craterContact = Mathf.Clamp01(couplingProfile.LipRadiusM / contactLip);
            landCoupling = craterContact * Scalar.SmoothStep(0.01f, 0.04f, craterContact);
        }

        // Layer 1: Pre-shock thermal popcorn smoke wisps (land, 0.4s..14s)
        if (popcornPs != null)
        {
            float popRate = !site.IsWaterBurst ? Scalar.SmoothStep(0.3f, 1.2f, age) * (1f - Scalar.SmoothStep(6f, 14f, age)) * globalFade : 0f;
            popcornPs.transform.position = groundOrigin + Vector3.up * 8f;
            popcornShape.radius = Mathf.Clamp(11000f * yScale, 1500f, 18000f);
            popcornEmit.rateOverTimeMultiplier = popRate * 32f * pScale;
        }

        // Layer 2: Supersonic pyroclastic base-surge dust skirt. Soften near-camera alpha when observer sits inside the skirt.
        if (baseSurgePs != null)
        {
            float surgeOverlay = volumetricActive
                ? (site.IsWaterBurst ? 0.50f : Mathf.Lerp(0.32f, 0.56f, landCoupling))
                : 1f;
            if (!baseSurgePs.isPlaying) baseSurgePs.Play();
            float surgeRate = Scalar.SmoothStep(0.5f, 3.5f, age) * (1f - Scalar.SmoothStep(38f, 110f, age)) * globalFade;
            float surgeRadiusBoost = 1f + 0.12f * landCoupling;
            float surgeRadius = Mathf.Clamp((kin.PedestalRadius * 0.82f + age * 85f * yScale) * surgeRadiusBoost, 800f, 22000f);
            float nearSurgeFade = 1f;
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera cam = cameras != null ? cameras.mainCamera : null;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - groundOrigin;
                float camDistXZ = Mathf.Sqrt(toCam.x * toCam.x + toCam.z * toCam.z);
                float clearance = Mathf.Max(0f, toCam.y - 1200f) * 2f;
                // Fade base surge completely to zero when camera sits inside the dust wall so ground views never hit an opaque brown curtain.
                nearSurgeFade = Scalar.SmoothStep(surgeRadius * 0.50f, surgeRadius * 1.65f, camDistXZ + clearance);
            }
            baseSurgePs.transform.position = groundOrigin + Vector3.up * 18f;
            baseSurgeShape.radius = surgeRadius;
            baseSurgeMain.startColor = site.IsWaterBurst
                ? new Color(0.84f, 0.90f, 0.94f, 0.46f * surgeOverlay * nearSurgeFade)
                : new Color(0.67f, 0.61f, 0.53f, 0.46f * surgeOverlay * nearSurgeFade * (0.85f + 0.25f * landCoupling));
            baseSurgeEmit.rateOverTimeMultiplier = surgeRate * 42f * pScale * surgeOverlay * nearSurgeFade;
        }

        // Layer 3: Ballistic molten ejecta arcs (land bursts with ground coupling: full on contact, partial for low airbursts)
        if (ejectaPs != null)
        {
            // Fade out negligible coupling so optimal/high airbursts stay clean while low airbursts throw partial ejecta.
            float ejectaCoupling = landCoupling;
            float ejRate = ejectaCoupling > 0f
                ? Scalar.SmoothStep(0.1f, 0.9f, age) * (1f - Scalar.SmoothStep(4.5f, 11f, age)) * globalFade * ejectaCoupling
                : 0f;
            ejectaPs.transform.position = groundOrigin + Vector3.up * 12f;
            ejectaShape.radius = 1200f * yScale;
            ejectaMain.startSpeed = new ParticleSystem.MinMaxCurve(180f * yScale, 520f * yScale);
            ejectaEmit.rateOverTimeMultiplier = ejRate * 75f * pScale;
        }

        // Layer 4: Triboelectric dirty-thunderstorm blue-white lightning flashes in upper stem
        if (lightningPs != null)
        {
            float stormRate = Scalar.SmoothStep(16f, 35f, age) * (1f - Scalar.SmoothStep(150f, 280f, age)) * globalFade;
            float stemMidY = groundOrigin.y + Mathf.Lerp(kin.StemBaseGap, kin.CapAltitude, 0.72f);
            lightningPs.transform.position = new Vector3(groundOrigin.x, stemMidY, groundOrigin.z);
            lightningShape.radius = Mathf.Max(400f, kin.StemRadius * 1.15f);
            lightningEmit.rateOverTimeMultiplier = stormRate * 18f * pScale;
        }

        // Layer 5: Water-burst steam mist
        if (waterMistPs != null)
        {
            float mistRate = site.IsWaterBurst ? Scalar.SmoothStep(0.4f, 3f, age) * (1f - Scalar.SmoothStep(65f, 165f, age)) * globalFade : 0f;
            float mistRadius = Mathf.Clamp(2200f * yScale + age * 115f * yScale, 1200f, 18000f);
            float nearMistFade = 1f;
            CameraStateManager mistCams = SceneSingleton<CameraStateManager>.i;
            Camera mistCam = mistCams != null ? mistCams.mainCamera : null;
            if (mistCam != null)
            {
                Vector3 toCam = mistCam.transform.position - groundOrigin;
                float camDistXZ = Mathf.Sqrt(toCam.x * toCam.x + toCam.z * toCam.z);
                float clearance = Mathf.Max(0f, toCam.y - 1000f) * 2f;
                nearMistFade = Scalar.SmoothStep(mistRadius * 0.45f, mistRadius * 1.50f, camDistXZ + clearance);
            }
            waterMistPs.transform.position = groundOrigin + Vector3.up * 35f;
            waterMistShape.radius = mistRadius;
            waterMistMain.startColor = new Color(0.92f, 0.96f, 1f, 0.55f * nearMistFade);
            waterMistEmit.rateOverTimeMultiplier = mistRate * 40f * pScale * nearMistFade;
        }

        // Layer 6 & 7: Billowing mushroom puff clusters. Volumetric clouds blend in faint cap-skirt and stem-collar
        // overlays to enrich the raymarched silhouette and stem edge.
        if (capSkirtPuffsPs != null)
        {
            float capOverlay = volumetricActive ? 0.42f : 1f;
            if (!capSkirtPuffsPs.isPlaying) capSkirtPuffsPs.Play();
            float skirtRate = Scalar.SmoothStep(4f, 20f, age) * (1f - 0.45f * Scalar.SmoothStep(260f, 750f, age)) * globalFade;
            capSkirtPuffsPs.transform.position = new Vector3(groundOrigin.x, groundLocalY + kin.CapAltitude - kin.CapHeight * 0.24f, groundOrigin.z);
            capSkirtShape.radius = Mathf.Clamp(kin.CapRadius * 0.72f, 400f, 16000f);
            float puffScale = Mathf.Clamp(kin.CapRadius * 0.16f, 260f, 1450f);
            capSkirtMain.startSize = new ParticleSystem.MinMaxCurve(puffScale * 0.65f, puffScale * 1.25f);
            capSkirtMain.startColor = new Color(0.86f, 0.82f, 0.76f, 0.48f * capOverlay);
            capSkirtEmit.rateOverTimeMultiplier = skirtRate * 34f * pScale * capOverlay;
        }

        if (stemCollarPuffsPs != null)
        {
            float collarOverlay = volumetricActive ? 0.26f : 1f;
            if (!stemCollarPuffsPs.isPlaying) stemCollarPuffsPs.Play();
            float collarRate = Scalar.SmoothStep(5f, 22f, age) * (1f - 0.45f * Scalar.SmoothStep(240f, 700f, age)) * globalFade;
            float collarY = groundLocalY + Mathf.Lerp(kin.StemBaseGap, kin.CapAltitude, 0.56f);
            stemCollarPuffsPs.transform.position = new Vector3(groundOrigin.x, collarY, groundOrigin.z);
            stemCollarShape.radius = Mathf.Clamp(kin.StemRadius * 1.05f, 350f, 5200f);
            float collarScale = Mathf.Clamp(kin.StemRadius * 0.34f, 220f, 950f);
            stemCollarMain.startSize = new ParticleSystem.MinMaxCurve(collarScale * 0.70f, collarScale * 1.35f);
            stemCollarMain.startColor = new Color(0.38f, 0.34f, 0.32f, 0.56f * collarOverlay);
            stemCollarEmit.rateOverTimeMultiplier = collarRate * 30f * pScale * collarOverlay;
        }
    }

    private static void PublishActivePlumes()
    {
        int total = activeInstances.Count;
        int count = 0;
        for (int i = 0; i < total; i++)
        {
            Sa74ThermonuclearVfx inst = activeInstances[i];
            if (inst == null || !inst.hasActivePlume) continue;
            if (count < NuclearCloudPlumes.MaxPlumes)
            {
                plumeBuffer[count++] = inst.currentPlume;
            }
            else
            {
                int worstIdx = 0;
                float worstScore = plumeBuffer[0].YieldScale / (1f + plumeBuffer[0].AgeSeconds * 0.04f);
                for (int j = 1; j < NuclearCloudPlumes.MaxPlumes; j++)
                {
                    float s = plumeBuffer[j].YieldScale / (1f + plumeBuffer[j].AgeSeconds * 0.04f);
                    if (s < worstScore)
                    {
                        worstScore = s;
                        worstIdx = j;
                    }
                }
                if (inst.currentPlumePriority > worstScore)
                    plumeBuffer[worstIdx] = inst.currentPlume;
            }
        }

        if (count == 0) NuclearCloudPlumes.Clear();
        else NuclearCloudPlumes.Publish(plumeBuffer, count, unchecked(++plumeRevision));
    }

    private void BuildVisualHierarchy()
    {
        Shader fireballShader = AssetStore.Shader(VfxBundleName, "Boscali/Sa74Fireball");
        Shader torusShader = AssetStore.Shader(VfxBundleName, "Boscali/Sa74MushroomTorus");
        Shader shockShader = AssetStore.Shader(VfxBundleName, "Boscali/Sa74ShockRing");
        Texture2D fbmTex = ResolveFbmTexture();
        Texture2D cauliTex = ResolveCauliTexture();

        fireballMat = CreateMaterial("Sa74_Fireball", fireballShader, false, out fireballIsCustom, new Color(4f, 2.2f, 0.6f, 1f), fbmTex, null);
        ionHaloMat = CreateMaterial("Sa74_IonHalo", fireballShader, true, out ionIsCustom, new Color(1.4f, 0.9f, 4.5f, 0.7f), fbmTex, null);
        wilsonMat = CreateMaterial("Sa74_Wilson", shockShader, true, out wilsonIsCustom, new Color(1f, 1.06f, 1.14f, 0.55f), fbmTex, null);

        capMat = CreateMaterial("Sa74_Cap", torusShader, false, out capIsCustom, new Color(0.75f, 0.68f, 0.60f, 1f), fbmTex, cauliTex);
        throatMat = CreateMaterial("Sa74_Throat", torusShader, false, out throatIsCustom, new Color(1.2f, 0.55f, 0.18f, 1f), fbmTex, cauliTex);
        anvilMat = CreateMaterial("Sa74_Anvil", torusShader, true, out anvilIsCustom, new Color(0.88f, 0.88f, 0.92f, 0.9f), fbmTex, cauliTex);
        overshootMat = CreateMaterial("Sa74_Overshoot", torusShader, false, out overshootIsCustom, new Color(0.90f, 0.86f, 0.82f, 1f), fbmTex, cauliTex);

        stemMat = CreateMaterial("Sa74_Stem", torusShader, false, out stemIsCustom, new Color(0.48f, 0.42f, 0.36f, 1f), fbmTex, cauliTex);
        pedestalMat = CreateMaterial("Sa74_Pedestal", torusShader, true, out pedestalIsCustom, new Color(0.42f, 0.36f, 0.30f, 0.85f), fbmTex, cauliTex);
        if (stemIsCustom && pedestalIsCustom && stemMat.HasProperty(PropColumn))
        {
            // Only the cap needs to occlude itself. The foot must blend with the ground and the column behind it.
            stemMat.SetFloat(PropColumn, 1f);
            pedestalMat.SetFloat(PropColumn, 2f);
            stemMat.SetFloat(ShaderIds.ZWrite, 0f);
            pedestalMat.SetFloat(ShaderIds.ZWrite, 0f);
        }
        machWallMat = CreateMaterial("Sa74_MachWall", shockShader, true, out machIsCustom, new Color(1.1f, 1.08f, 1.04f, 0.65f), fbmTex, null);
        groundShockRingMat = CreateMaterial("Sa74_GroundShockWave", shockShader, true, out groundShockIsCustom, new Color(1.15f, 1.12f, 1.06f, 0.75f), fbmTex, null);
        waterColumnMat = CreateMaterial("Sa74_WaterCol", torusShader, true, out waterColIsCustom, new Color(0.88f, 0.94f, 0.98f, 0.9f), fbmTex, cauliTex);
        waterSurgeMat = CreateMaterial("Sa74_WaterSurge", shockShader, true, out waterSurgeIsCustom, new Color(0.95f, 1.0f, 1.06f, 0.75f), fbmTex, null);
        if (waterColIsCustom && waterColumnMat.HasProperty(PropColumn))
        {
            // Use the column branch so the spray fades into the sea surface and writes no depth into the volumetric plume.
            waterColumnMat.SetFloat(PropColumn, 1f);
            waterColumnMat.SetFloat(ShaderIds.ZWrite, 0f);
        }

        fireballRnd = SpawnPart("Fireball", sharedIcosphere, fireballMat, out fireballXf);
        ionHaloRnd = SpawnPart("IonHalo", sharedIcosphere, ionHaloMat, out ionHaloXf);
        wilsonRnd = SpawnPart("WilsonDome", sharedIcosphere, wilsonMat, out wilsonXf);

        capRnd = SpawnPart("MushroomCap", sharedTorus, capMat, out capXf);
        throatRnd = SpawnPart("ThroatCollar", sharedTorus, throatMat, out throatXf);
        anvilRnd = SpawnPart("StratosphericAnvil", sharedTorus, anvilMat, out anvilXf);
        overshootRnd = SpawnPart("OvershootDome", sharedOvershoot, overshootMat, out overshootXf);

        stemRnd = SpawnPart("SuctionStem", sharedStem, stemMat, out stemXf);
        pedestalRnd = SpawnPart("DustPedestal", sharedPedestal, pedestalMat, out pedestalXf);
        machWallRnd = SpawnPart("MachStemWall", sharedMachWall, machWallMat, out machWallXf);
        groundShockRingRnd = SpawnPart("GroundShockWave", sharedGroundShockRing, groundShockRingMat, out groundShockRingXf);
        waterColumnRnd = SpawnPart("WaterSprayColumn", sharedStem, waterColumnMat, out waterColumnXf);
        waterSurgeRnd = SpawnPart("WaterSurgeWall", sharedMachWall, waterSurgeMat, out waterSurgeXf);

        for (int i = 0; i < IceSkirtCount; i++)
        {
            iceSkirtMats[i] = CreateMaterial("Sa74_IceSkirt_" + i, shockShader, true, out iceSkirtIsCustom[i],
                new Color(1.1f, 1.15f, 1.24f, 0.65f), fbmTex, null);
            iceSkirtRnds[i] = SpawnPart("IceSkirt_" + i, sharedIceSkirt, iceSkirtMats[i], out iceSkirtXfs[i]);
        }
        for (int i = 0; i < ShockRingCount; i++)
        {
            shockRingMats[i] = CreateMaterial("Sa74_ShockRing_" + i, shockShader, true, out shockRingIsCustom[i],
                new Color(1.18f, 1.20f, 1.25f, 0.78f), fbmTex, null);
            shockRingRnds[i] = SpawnPart("ShockRing_" + i, sharedIceSkirt, shockRingMats[i], out shockRingXfs[i]);
        }
    }

    private MeshRenderer SpawnPart(string partName, Mesh mesh, Material mat, out Transform xf)
    {
        var go = new GameObject(partName);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer rnd = go.AddComponent<MeshRenderer>();
        rnd.sharedMaterial = mat;
        rnd.shadowCastingMode = ShadowCastingMode.Off;
        rnd.receiveShadows = false;
        rnd.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        xf = go.transform;
        return rnd;
    }

    private Material CreateMaterial(string matName, Shader customShader, bool transparentFallback, out bool isCustom,
        Color fallbackColor, Texture2D fbmTex, Texture2D cauliTex)
    {
        Material mat = null;
        isCustom = false;
        if (MaterialPool.IsUsable(customShader))
        {
            mat = new Material(customShader) { name = matName, hideFlags = HideFlags.HideAndDontSave };
            isCustom = true;
            if (fbmTex != null && mat.HasProperty(ShaderIds.NoiseTex)) mat.SetTexture(ShaderIds.NoiseTex, fbmTex);
            if (cauliTex != null && mat.HasProperty(PropCauliTex)) mat.SetTexture(PropCauliTex, cauliTex);
        }
        else
        {
            Shader fallback = Shader.Find("Universal Render Pipeline/Unlit");
            if (fallback == null) fallback = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (fallback == null) fallback = Shader.Find("Sprites/Default");
            mat = new Material(fallback) { name = matName + "_Fallback", hideFlags = HideFlags.HideAndDontSave };
            if (transparentFallback)
            {
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)RenderQueue.Transparent;
                if (mat.HasProperty(ShaderIds.Surface)) mat.SetFloat(ShaderIds.Surface, 1f);
                if (mat.HasProperty(ShaderIds.SrcBlend)) mat.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
                if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty(ShaderIds.ZWrite)) mat.SetFloat(ShaderIds.ZWrite, 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, fallbackColor);
            if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, fallbackColor);
        }
        ownedMaterials.Add(mat);
        return mat;
    }

    // Effective radiating temperature of the fireball across Glasstone & Dolan's double flash: ~8200 K prompt peak,
    // collapse to the ~3000 K minimum near 0.1x the thermal peak time, reheat to ~7500 K at the second maximum,
    // then exponential cooling (matching ThermalPulse's decay tau) toward a ~1300 K ember tail.
    private static float FireballTemperatureK(float age, float yieldKt)
    {
        if (!Scalar.IsFinite(age) || age <= 0f) return 8200f;
        float w = Scalar.IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float tPeak2 = Mathf.Max(0.02f, Sa74Flash.ThermalPeakSeconds(w));
        const float PromptK = 8200f, MinimumK = 3000f, SecondPeakK = 7500f, TailK = 1300f;
        float tMin = Mathf.Min(tPeak2 * 0.5f, Mathf.Clamp(0.10f * tPeak2, 0.08f, 1.0f));
        if (age < tMin)
        {
            float tauPrompt = Mathf.Max(0.015f, tMin * 0.42f);
            float edge = Mathf.Exp(-tMin / tauPrompt);
            float frac = Mathf.Clamp01((Mathf.Exp(-age / tauPrompt) - edge) / Mathf.Max(1e-5f, 1f - edge));
            return MinimumK + (PromptK - MinimumK) * frac;
        }
        if (age < tPeak2) return Mathf.Lerp(MinimumK, SecondPeakK, Scalar.SmoothStep(tMin, tPeak2, age));
        float tauCool = Mathf.Max(3f, tPeak2 * 2.05f);
        return TailK + (SecondPeakK - TailK) * Mathf.Exp(-(age - tPeak2) / tauCool);
    }

    // Normalized warm fireball chroma (max channel 1) matched to period frames (#fff6d8 -> #ffb347 -> #e0451f -> #5a1010):
    // 1000 K ember red -> 3000 K deep orange -> 5000 K warm gold-cream -> 6500-9000 K warm white, never pale blue.
    private static Color BlackbodyChroma(float kelvin)
    {
        float k = Mathf.Clamp(kelvin, 1000f, 9000f);
        Color c;
        if (k < 1500f) c = Color.Lerp(new Color(1f, 0.13f, 0.02f, 1f), new Color(1f, 0.24f, 0.05f, 1f), (k - 1000f) / 500f);
        else if (k < 3000f) c = Color.Lerp(new Color(1f, 0.24f, 0.05f, 1f), new Color(1f, 0.55f, 0.20f, 1f), (k - 1500f) / 1500f);
        else if (k < 5000f) c = Color.Lerp(new Color(1f, 0.55f, 0.20f, 1f), new Color(1f, 0.86f, 0.68f, 1f), (k - 3000f) / 2000f);
        else if (k < 6500f) c = Color.Lerp(new Color(1f, 0.86f, 0.68f, 1f), new Color(1f, 0.95f, 0.86f, 1f), (k - 5000f) / 1500f);
        else c = Color.Lerp(new Color(1f, 0.95f, 0.86f, 1f), new Color(1f, 0.96f, 0.88f, 1f), (k - 6500f) / 2500f);
        c.a = 1f;
        return c;
    }

    // High-contrast fiery thermonuclear palette: blinding white-gold core, vivid molten orange-amber convection shell,
    // and deep crimson outer limb so ACES tonemapping preserves rich boiling plasma detail instead of flat cream washout.
    private static void BuildFireballPalette(float tempK, out Color core, out Color mid, out Color limb)
    {
        float t = Scalar.IsFinite(tempK) ? tempK : 1500f;
        float heat = Mathf.Clamp01(Mathf.InverseLerp(1200f, 8000f, t));
        Color coreChroma = BlackbodyChroma(Mathf.Max(t, 2800f));
        Color midChroma = BlackbodyChroma(Mathf.Clamp(t * 0.44f, 1450f, 3400f));
        Color rimChroma = BlackbodyChroma(Mathf.Clamp(t * 0.22f, 1050f, 2000f));
        float coreGain = Mathf.Lerp(2.4f, 5.6f, heat);
        float midGain = Mathf.Lerp(0.95f, 2.35f, heat);
        float limbGain = Mathf.Lerp(0.24f, 0.68f, heat);
        core = new Color(coreChroma.r * coreGain, coreChroma.g * coreGain, coreChroma.b * coreGain, 1f);
        mid = new Color(midChroma.r * midGain, midChroma.g * midGain, midChroma.b * midGain, 1f);
        limb = new Color(rimChroma.r * limbGain, rimChroma.g * limbGain, rimChroma.b * limbGain, 1f);
    }

    private static void ApplyFireballProps(Material mat, bool isCustom, float age, float flashPhase, float ionStrength,
        float emission, float alpha, float groundY, Color coreColor, Color midColor, Color limbColor)
    {
        if (mat == null) return;
        if (!isCustom)
        {
            Color col = Color.Lerp(new Color(1f, 0.25f, 0.05f, alpha), new Color(1f, 0.92f, 0.72f, alpha), flashPhase);
            if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, col);
            if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, col);
            return;
        }
        mat.SetColor(PropColorCore, coreColor);
        mat.SetColor(PropColorMid, midColor);
        mat.SetColor(PropColorLimb, limbColor);
        mat.SetColor(PropColorIon, new Color(1.5f, 0.95f, 4.2f, 1f));
        mat.SetFloat(PropEmission, emission);
        mat.SetFloat(PropAge, age);
        mat.SetFloat(PropFlashPhase, flashPhase);
        mat.SetFloat(PropIonStrength, ionStrength);
        mat.SetFloat(PropMottle, 0.78f);
        mat.SetFloat(PropLobeAmp, 0.14f);
        mat.SetFloat(PropGroundY, groundY);
        mat.SetFloat(PropAlpha, alpha);
    }

    private static void ApplyTorusProps(Material mat, bool isCustom, Color lit, Color shadow, Color emberCol,
        float emberStrength, float rollOffset, float dispAmp, float noiseScale,
        Vector3 sunDir, Color sunColor, Color ambientColor, Color fogColor, float fogDensity, float alpha)
    {
        if (mat == null) return;
        if (!isCustom)
        {
            Color col = Color.Lerp(shadow, lit, 0.65f);
            col.a = alpha;
            if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, col);
            if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, col);
            return;
        }
        mat.SetColor(PropColorLit, lit);
        mat.SetColor(PropColorShadow, shadow);
        mat.SetColor(PropColorEmber, emberCol);
        mat.SetFloat(PropEmberStrength, emberStrength);
        mat.SetFloat(PropRollOffset, rollOffset);
        mat.SetFloat(PropDispAmp, dispAmp);
        mat.SetFloat(PropNoiseScale, noiseScale);
        mat.SetVector(PropSunDir, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
        mat.SetColor(PropSunColor, sunColor);
        mat.SetColor(PropAmbientColor, ambientColor);
        mat.SetColor(PropFogColor, fogColor);
        mat.SetFloat(PropFogDensity, fogDensity);
        mat.SetFloat(PropAlpha, alpha);
    }

    private static void ApplyShockProps(Material mat, bool isCustom, Color color, float opacity, float fresnelPow,
        float bandFreq, float scroll, float softDepth, float mode, float groundY)
    {
        if (mat == null) return;
        if (!isCustom)
        {
            Color c = new Color(Mathf.Clamp01(color.r), Mathf.Clamp01(color.g), Mathf.Clamp01(color.b), opacity * 0.55f);
            if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, c);
            if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, c);
            return;
        }
        mat.SetColor(ShaderIds.Color, color);
        mat.SetFloat(PropOpacity, opacity);
        mat.SetFloat(PropFresnelPow, fresnelPow);
        mat.SetFloat(PropBandFreq, bandFreq);
        mat.SetFloat(PropScroll, scroll);
        mat.SetFloat(PropSoftDepth, softDepth);
        mat.SetFloat(PropMode, mode);
        mat.SetFloat(PropGroundY, groundY);
    }

    private void BuildParticles()
    {
        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;

        if (smokeMat != null)
        {
            popcornPs = CreatePs("ThermalPopcornSmoke", smokeMat, 200, new ParticleSystem.MinMaxCurve(4f, 8f),
                new ParticleSystem.MinMaxCurve(6f, 16f), new ParticleSystem.MinMaxCurve(45f, 130f),
                new Color(0.84f, 0.82f, 0.78f, 0.45f), 0f, ParticleSystemShapeType.Circle, 3500f, 0.25f, 0.08f);
            popcornEmit = popcornPs.emission;
            popcornShape = popcornPs.shape;

            baseSurgePs = CreatePs("BaseSurgeDust", smokeMat, 520, new ParticleSystem.MinMaxCurve(7f, 14f),
                new ParticleSystem.MinMaxCurve(35f, 95f), new ParticleSystem.MinMaxCurve(220f, 520f),
                new Color(0.44f, 0.38f, 0.33f, 0.46f), 0f, ParticleSystemShapeType.Circle, 3000f, 0.45f, 0.16f);
            baseSurgeEmit = baseSurgePs.emission;
            baseSurgeShape = baseSurgePs.shape;
            baseSurgeMain = baseSurgePs.main;
            var surgeRadial = InitVelocityTwoConstants(baseSurgePs, ParticleSystemSimulationSpace.Local);
            surgeRadial.radial = new ParticleSystem.MinMaxCurve(55f, 140f);

            waterMistPs = CreatePs("WaterBurstMist", smokeMat, 280, new ParticleSystem.MinMaxCurve(6f, 13f),
                new ParticleSystem.MinMaxCurve(25f, 80f), new ParticleSystem.MinMaxCurve(180f, 440f),
                new Color(0.92f, 0.96f, 1f, 0.52f), 0f, ParticleSystemShapeType.Circle, 2500f, 0.4f, 0.16f);
            waterMistEmit = waterMistPs.emission;
            waterMistShape = waterMistPs.shape;
            waterMistMain = waterMistPs.main;

            capSkirtPuffsPs = CreatePs("MushroomCapSkirtPuffs", smokeMat, 280, new ParticleSystem.MinMaxCurve(8f, 16f),
                new ParticleSystem.MinMaxCurve(12f, 42f), new ParticleSystem.MinMaxCurve(420f, 980f),
                new Color(0.82f, 0.77f, 0.72f, 0.48f), 0f, ParticleSystemShapeType.Circle, 4200f, 0.42f, 0.22f);
            capSkirtEmit = capSkirtPuffsPs.emission;
            capSkirtShape = capSkirtPuffsPs.shape;
            capSkirtMain = capSkirtPuffsPs.main;
            var capVel = InitVelocityTwoConstants(capSkirtPuffsPs, ParticleSystemSimulationSpace.World);
            capVel.y = new ParticleSystem.MinMaxCurve(-8f, 22f);
            capVel.orbitalY = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);

            stemCollarPuffsPs = CreatePs("SuctionStemCollarPuffs", smokeMat, 240, new ParticleSystem.MinMaxCurve(7f, 14f),
                new ParticleSystem.MinMaxCurve(18f, 48f), new ParticleSystem.MinMaxCurve(320f, 760f),
                new Color(0.38f, 0.34f, 0.32f, 0.56f), 0f, ParticleSystemShapeType.Circle, 1800f, 0.35f, 0.18f);
            stemCollarEmit = stemCollarPuffsPs.emission;
            stemCollarShape = stemCollarPuffsPs.shape;
            stemCollarMain = stemCollarPuffsPs.main;
            var stemVel = InitVelocityTwoConstants(stemCollarPuffsPs, ParticleSystemSimulationSpace.World);
            stemVel.y = new ParticleSystem.MinMaxCurve(34f, 88f);
            stemVel.orbitalY = new ParticleSystem.MinMaxCurve(0.12f, 0.30f);
        }

        if (glowMat != null)
        {
            ejectaPs = CreatePs("BallisticEjecta", glowMat, 280, new ParticleSystem.MinMaxCurve(2.5f, 5.5f),
                new ParticleSystem.MinMaxCurve(220f, 480f), new ParticleSystem.MinMaxCurve(22f, 58f),
                new Color(1f, 0.62f, 0.18f, 0.95f), 3.2f, ParticleSystemShapeType.Cone, 1200f, 0.2f, 0.08f);
            ejectaEmit = ejectaPs.emission;
            ejectaShape = ejectaPs.shape;
            ejectaShape.angle = 36f;
            ejectaMain = ejectaPs.main;

            lightningPs = CreatePs("DirtyThunderstormLightning", glowMat, 110, new ParticleSystem.MinMaxCurve(0.08f, 0.22f),
                new ParticleSystem.MinMaxCurve(2f, 8f), new ParticleSystem.MinMaxCurve(280f, 750f),
                new Color(0.72f, 0.88f, 1.0f, 0.95f), 0f, ParticleSystemShapeType.Sphere, 1400f, 0.35f, 0.25f);
            lightningEmit = lightningPs.emission;
            lightningShape = lightningPs.shape;
        }
    }

    private static ParticleSystem.VelocityOverLifetimeModule InitVelocityTwoConstants(
        ParticleSystem ps, ParticleSystemSimulationSpace space)
    {
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = space;
        var zero = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.x = zero;
        vel.y = zero;
        vel.z = zero;
        vel.orbitalX = zero;
        vel.orbitalY = zero;
        vel.orbitalZ = zero;
        vel.radial = zero;
        return vel;
    }

    private ParticleSystem CreatePs(string psName, Material mat, int maxParticles,
        ParticleSystem.MinMaxCurve lifetime, ParticleSystem.MinMaxCurve speed, ParticleSystem.MinMaxCurve size,
        Color color, float gravity, ParticleSystemShapeType shapeType, float radius, float radiusThickness, float maxSize)
    {
        var host = new GameObject(psName);
        host.transform.SetParent(transform, false);
        host.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = lifetime;
        main.startSpeed = speed;
        main.startSize = size;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;
        main.gravityModifier = gravity;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 1f;
        emission.rateOverTimeMultiplier = 0f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = shapeType;
        shape.radius = radius;
        shape.radiusThickness = radiusThickness;

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.14f), new GradientAlphaKey(0.75f, 0.65f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.maxParticleSize = maxSize;

        ps.Play();
        return ps;
    }

    private static void SetActive(MeshRenderer rnd, bool on)
    {
        if (rnd != null && rnd.enabled != on) rnd.enabled = on;
    }

    private void HideAllRenderers()
    {
        SetActive(fireballRnd, false);
        SetActive(ionHaloRnd, false);
        SetActive(wilsonRnd, false);
        SetActive(capRnd, false);
        SetActive(throatRnd, false);
        SetActive(anvilRnd, false);
        SetActive(overshootRnd, false);
        SetActive(stemRnd, false);
        SetActive(pedestalRnd, false);
        SetActive(machWallRnd, false);
        SetActive(groundShockRingRnd, false);
        SetActive(waterColumnRnd, false);
        SetActive(waterSurgeRnd, false);
        for (int i = 0; i < iceSkirtRnds.Length; i++) SetActive(iceSkirtRnds[i], false);
        for (int i = 0; i < shockRingRnds.Length; i++) SetActive(shockRingRnds[i], false);
    }

    private void StopAllParticles()
    {
        StopPs(popcornPs);
        StopPs(baseSurgePs);
        StopPs(ejectaPs);
        StopPs(lightningPs);
        StopPs(waterMistPs);
        StopPs(capSkirtPuffsPs);
        StopPs(stemCollarPuffsPs);
    }

    private static void StopPs(ParticleSystem ps)
    {
        if (ps != null && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    internal static Texture2D GetFbmTexture() => ResolveFbmTexture();

    private static Texture2D ResolveFbmTexture()
    {
        ResolveBundleTextures();
        if (bundleFbm != null) return bundleFbm;
        if (sharedFallbackFbm == null) sharedFallbackFbm = BuildFallbackNoiseTexture("sa74_fallback_fbm", 128, false);
        return sharedFallbackFbm;
    }

    private static Texture2D ResolveCauliTexture()
    {
        ResolveBundleTextures();
        if (bundleCauli != null) return bundleCauli;
        if (sharedFallbackCauli == null) sharedFallbackCauli = BuildFallbackNoiseTexture("sa74_fallback_cauli", 128, true);
        return sharedFallbackCauli;
    }

    private static void ResolveBundleTextures()
    {
        if (bundleTexturesChecked) return;
        bundleTexturesChecked = true;
        AssetBundle bundle = AssetStore.Bundle(VfxBundleName, 32 * 1024 * 1024);
        if (bundle == null) return;
        bundleFbm = bundle.LoadAsset<Texture2D>("sa74_noise_fbm");
        bundleCauli = bundle.LoadAsset<Texture2D>("sa74_noise_cauli");
        if (bundleFbm != null && bundleCauli != null) return;
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
        {
            if (tex == null) continue;
            if (bundleFbm == null && tex.name.IndexOf("fbm", StringComparison.OrdinalIgnoreCase) >= 0) bundleFbm = tex;
            if (bundleCauli == null && tex.name.IndexOf("cauli", StringComparison.OrdinalIgnoreCase) >= 0) bundleCauli = tex;
        }
    }

    private static Texture2D BuildFallbackNoiseTexture(string texName, int size, bool cauli)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
        {
            name = texName,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            float v = (float)y / size * Mathf.PI * 2f;
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size * Mathf.PI * 2f;
                float f1 = 0.5f + 0.25f * Mathf.Sin(u * 2f + Mathf.Cos(v * 2f)) + 0.25f * Mathf.Cos(v * 3f - Mathf.Sin(u * 3f));
                float f2 = 0.5f + 0.30f * Mathf.Sin(u * 5f + v * 4f) + 0.20f * Mathf.Cos(u * 7f - v * 6f);
                float val = cauli ? Mathf.Abs(f1 * 2f - 1f) * 0.65f + f2 * 0.35f : f1 * 0.62f + f2 * 0.38f;
                val = Mathf.Clamp01(val);
                pixels[y * size + x] = new Color(val, Mathf.Clamp01(f2), Mathf.Clamp01(1f - val * 0.5f), Mathf.Clamp01(f1));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(true, true);
        return tex;
    }

    private static void EnsureSharedAssets()
    {
        if (sharedIcosphere == null) sharedIcosphere = BuildIcosphere(4);
        if (sharedTorus == null) sharedTorus = BuildPolarTorus(96, 48, 0.64f, 0.36f);
        if (sharedOvershoot == null) sharedOvershoot = BuildOblateDisc(48, 14, 0.44f, 0.5f);
        if (sharedStem == null) sharedStem = BuildFlaredStem(56, 24, false);
        if (sharedPedestal == null) sharedPedestal = BuildFlaredStem(56, 20, true);
        if (sharedMachWall == null) sharedMachWall = BuildCylinderWall(64, 8);
        if (sharedIceSkirt == null) sharedIceSkirt = BuildAnnularSkirt(64, 8, 0.38f, 1.0f);
        if (sharedGroundShockRing == null) sharedGroundShockRing = BuildGroundShockWave(80, 12, 0.58f, 1.0f);
    }

    private static void EnsureOutwardWinding(Vector3[] verts, Vector3[] norms, int[] tris)
    {
        double signedDotSum = 0d;
        for (int k = 0; k + 2 < tris.Length; k += 3)
        {
            Vector3 v0 = verts[tris[k]];
            Vector3 v1 = verts[tris[k + 1]];
            Vector3 v2 = verts[tris[k + 2]];
            Vector3 avgN = norms[tris[k]] + norms[tris[k + 1]] + norms[tris[k + 2]];
            signedDotSum += Vector3.Dot(Vector3.Cross(v1 - v0, v2 - v0), avgN);
        }
        if (signedDotSum < 0d)
        {
            for (int k = 0; k + 2 < tris.Length; k += 3)
            {
                int tmp = tris[k + 1];
                tris[k + 1] = tris[k + 2];
                tris[k + 2] = tmp;
            }
        }
    }

    private static Mesh BuildIcosphere(int subdivisions)
    {
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var verts = new List<Vector3>
        {
            new Vector3(-1, t, 0).normalized, new Vector3(1, t, 0).normalized,
            new Vector3(-1, -t, 0).normalized, new Vector3(1, -t, 0).normalized,
            new Vector3(0, -1, t).normalized, new Vector3(0, 1, t).normalized,
            new Vector3(0, -1, -t).normalized, new Vector3(0, 1, -t).normalized,
            new Vector3(t, 0, -1).normalized, new Vector3(t, 0, 1).normalized,
            new Vector3(-t, 0, -1).normalized, new Vector3(-t, 0, 1).normalized
        };
        var tris = new List<int>
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
            1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
            4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };
        var midCache = new Dictionary<long, int>();
        for (int s = 0; s < subdivisions; s++)
        {
            var next = new List<int>(tris.Count * 4);
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                int ab = MidPoint(a, b, verts, midCache);
                int bc = MidPoint(b, c, verts, midCache);
                int ca = MidPoint(c, a, verts, midCache);
                next.Add(a); next.Add(ab); next.Add(ca);
                next.Add(b); next.Add(bc); next.Add(ab);
                next.Add(c); next.Add(ca); next.Add(bc);
                next.Add(ab); next.Add(bc); next.Add(ca);
            }
            tris = next;
        }
        var uvs = new Vector2[verts.Count];
        for (int i = 0; i < verts.Count; i++)
        {
            Vector3 n = verts[i];
            uvs[i] = new Vector2(Mathf.Atan2(n.z, n.x) / (Mathf.PI * 2f) + 0.5f, Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) / Mathf.PI + 0.5f);
        }
        var mesh = new Mesh
        {
            name = "Sa74_Icosphere",
            vertices = verts.ToArray(),
            normals = verts.ToArray(),
            uv = uvs,
            triangles = tris.ToArray(),
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 3.2f);
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static int MidPoint(int i0, int i1, List<Vector3> verts, Dictionary<long, int> cache)
    {
        long key = i0 < i1 ? ((long)i0 << 32) | (uint)i1 : ((long)i1 << 32) | (uint)i0;
        if (cache.TryGetValue(key, out int idx)) return idx;
        Vector3 mid = (verts[i0] + verts[i1]).normalized;
        idx = verts.Count;
        verts.Add(mid);
        cache[key] = idx;
        return idx;
    }

    // Seamless polar-vortex torus: v=0..1 scrolls up inner throat -> outward across top crown -> down outer rim -> inward underneath.
    private static Mesh BuildPolarTorus(int majorSegs, int minorSegs, float majorR, float minorR)
    {
        int cols = majorSegs + 1, rows = minorSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[majorSegs * minorSegs * 6];

        for (int i = 0; i <= majorSegs; i++)
        {
            float u = (float)i / majorSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= minorSegs; j++)
            {
                float v = (float)j / minorSegs;
                float phi = (v - 0.18f) * Mathf.PI * 2f;
                float cosP = Mathf.Cos(phi), sinP = Mathf.Sin(phi);
                float ringR = majorR - minorR * cosP;
                int idx = i * rows + j;
                verts[idx] = new Vector3(ringR * cosT, minorR * sinP, ringR * sinT);
                norms[idx] = new Vector3(-cosP * cosT, sinP, -cosP * sinT).normalized;
                uvs[idx] = new Vector2(u, v);
            }
        }

        int t = 0;
        for (int i = 0; i < majorSegs; i++)
        {
            for (int j = 0; j < minorSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                // Outward CW in Unity LH coords: Cross(b-a, c-a) aligns with +normal across the torus.
                tris[t++] = a; tris[t++] = b; tris[t++] = c;
                tris[t++] = a; tris[t++] = c; tris[t++] = d;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = "Sa74_PolarTorus",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(4.0f, 3.0f, 4.0f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    // Closed oblate disc/dome mapped with uv.y inside the sunlit crown band so Sa74MushroomTorus shades cleanly without false underside embers.
    private static Mesh BuildOblateDisc(int angularSegs, int latSegs, float crownUvY, float bottomSquash)
    {
        int cols = angularSegs + 1, rows = latSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[angularSegs * latSegs * 6];

        for (int i = 0; i <= angularSegs; i++)
        {
            float u = (float)i / angularSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= latSegs; j++)
            {
                float frac = (float)j / latSegs;
                float lat = Mathf.Lerp(Mathf.PI * 0.5f, -Mathf.PI * 0.5f, frac);
                float cosL = Mathf.Cos(lat), sinL = Mathf.Sin(lat);
                float yScaleLocal = sinL >= 0f ? 1f : bottomSquash;
                int idx = i * rows + j;
                verts[idx] = new Vector3(cosL * cosT, sinL * yScaleLocal, cosL * sinT);
                norms[idx] = new Vector3(cosL * cosT, sinL / Mathf.Max(0.2f, yScaleLocal), cosL * sinT).normalized;
                uvs[idx] = new Vector2(u, Mathf.Lerp(crownUvY - 0.08f, crownUvY + 0.08f, frac));
            }
        }

        int t = 0;
        for (int i = 0; i < angularSegs; i++)
        {
            for (int j = 0; j < latSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                tris[t++] = a; tris[t++] = c; tris[t++] = d;
                tris[t++] = a; tris[t++] = b; tris[t++] = c;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = "Sa74_OblateDisc",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(3.6f, 2.8f, 3.6f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Mesh BuildFlaredStem(int angularSegs, int heightSegs, bool taperInwardTop)
    {
        int cols = angularSegs + 1, rows = heightSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[angularSegs * heightSegs * 6];

        for (int i = 0; i <= angularSegs; i++)
        {
            float u = (float)i / angularSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= heightSegs; j++)
            {
                float y = (float)j / heightSegs;
                float r;
                float drdy;
                if (taperInwardTop)
                {
                    // Broad ground dust flare tapering smoothly inside the suction stem shaft (no sharp vase lip).
                    r = 0.38f + 1.05f * Mathf.Pow(1f - y, 2.4f);
                    drdy = -1.05f * 2.4f * Mathf.Pow(1f - y, 1.4f);
                }
                else
                {
                    float baseFlare = 0.72f * Mathf.Exp(-y * 5.2f);
                    float topFlare = 0.42f * Mathf.Pow(y, 3.2f);
                    r = 0.88f + baseFlare + topFlare;
                    drdy = -0.72f * 5.2f * Mathf.Exp(-y * 5.2f) + 0.42f * 3.2f * Mathf.Pow(y, 2.2f);
                }
                int idx = i * rows + j;
                verts[idx] = new Vector3(r * cosT, y, r * sinT);
                norms[idx] = new Vector3(cosT, -drdy * 0.25f, sinT).normalized;
                uvs[idx] = new Vector2(u, y);
            }
        }

        int t = 0;
        for (int i = 0; i < angularSegs; i++)
        {
            for (int j = 0; j < heightSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                tris[t++] = a; tris[t++] = d; tris[t++] = c;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = taperInwardTop ? "Sa74_PedestalSkirt" : "Sa74_FlaredStem",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(4.0f, 1.4f, 4.0f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Mesh BuildCylinderWall(int angularSegs, int heightSegs)
    {
        int cols = angularSegs + 1, rows = heightSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[angularSegs * heightSegs * 6];

        for (int i = 0; i <= angularSegs; i++)
        {
            float u = (float)i / angularSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= heightSegs; j++)
            {
                float y = (float)j / heightSegs;
                float flare = 1f + 0.08f * (1f - y);
                int idx = i * rows + j;
                verts[idx] = new Vector3(flare * cosT, y, flare * sinT);
                norms[idx] = new Vector3(cosT, 0f, sinT);
                uvs[idx] = new Vector2(u, y);
            }
        }

        int t = 0;
        for (int i = 0; i < angularSegs; i++)
        {
            for (int j = 0; j < heightSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                tris[t++] = a; tris[t++] = d; tris[t++] = c;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = "Sa74_CylinderWall",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(2.8f, 1.4f, 2.8f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Mesh BuildAnnularSkirt(int angularSegs, int radialSegs, float innerR, float outerR)
    {
        int cols = angularSegs + 1, rows = radialSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[angularSegs * radialSegs * 6];

        for (int i = 0; i <= angularSegs; i++)
        {
            float u = (float)i / angularSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= radialSegs; j++)
            {
                float rFrac = (float)j / radialSegs;
                float r = Mathf.Lerp(innerR, outerR, rFrac);
                float droop = -0.14f * rFrac * rFrac + 0.06f * Mathf.Sin(rFrac * Mathf.PI);
                int idx = i * rows + j;
                verts[idx] = new Vector3(r * cosT, droop, r * sinT);
                norms[idx] = new Vector3(0.14f * cosT, 1f, 0.14f * sinT).normalized;
                uvs[idx] = new Vector2(u, rFrac);
            }
        }

        int t = 0;
        for (int i = 0; i < angularSegs; i++)
        {
            for (int j = 0; j < radialSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                tris[t++] = a; tris[t++] = c; tris[t++] = d;
                tris[t++] = a; tris[t++] = b; tris[t++] = c;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = "Sa74_IceSkirt",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(2.8f, 1.0f, 2.8f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    // Billowing annular ground shockwave & dust-crest ring (rFrac 0 = trailing dust skirt, 1 = leading shock front).
    // Dips below y=0 at inner/outer edges to wrap hilly valleys cleanly with soft depth fade.
    private static Mesh BuildGroundShockWave(int angularSegs, int radialSegs, float innerR, float outerR)
    {
        int cols = angularSegs + 1, rows = radialSegs + 1;
        var verts = new Vector3[cols * rows];
        var norms = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[angularSegs * radialSegs * 6];

        for (int i = 0; i <= angularSegs; i++)
        {
            float u = (float)i / angularSegs;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta), sinT = Mathf.Sin(theta);
            for (int j = 0; j <= radialSegs; j++)
            {
                float rFrac = (float)j / radialSegs;
                float r = Mathf.Lerp(innerR, outerR, rFrac);
                float arch = Mathf.Pow(Mathf.Sin(rFrac * Mathf.PI), 0.72f);
                float crest = Mathf.Exp(-Mathf.Pow((rFrac - 0.80f) / 0.16f, 2f)) * 0.45f;
                float y = -0.35f + (arch * 0.80f + crest) * 1.15f;
                float slopeSign = rFrac < 0.78f ? -0.35f : 0.65f;
                int idx = i * rows + j;
                verts[idx] = new Vector3(r * cosT, y, r * sinT);
                norms[idx] = new Vector3(slopeSign * cosT, 1f, slopeSign * sinT).normalized;
                uvs[idx] = new Vector2(u, rFrac);
            }
        }

        int t = 0;
        for (int i = 0; i < angularSegs; i++)
        {
            for (int j = 0; j < radialSegs; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = (i + 1) * rows + (j + 1);
                int d = i * rows + (j + 1);
                tris[t++] = a; tris[t++] = c; tris[t++] = d;
                tris[t++] = a; tris[t++] = b; tris[t++] = c;
            }
        }
        EnsureOutwardWinding(verts, norms, tris);

        var mesh = new Mesh
        {
            name = "Sa74_GroundShockWave",
            vertices = verts,
            normals = norms,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.bounds = new Bounds(new Vector3(0f, 0.4f, 0f), new Vector3(2.8f, 2.2f, 2.8f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    internal static void ResetShared()
    {
        activeInstances.Clear();
        Array.Clear(plumeBuffer, 0, plumeBuffer.Length);
        NuclearCloudPlumes.Clear();
        DestroyAsset(ref sharedIcosphere);
        DestroyAsset(ref sharedTorus);
        DestroyAsset(ref sharedOvershoot);
        DestroyAsset(ref sharedStem);
        DestroyAsset(ref sharedPedestal);
        DestroyAsset(ref sharedMachWall);
        DestroyAsset(ref sharedIceSkirt);
        DestroyAsset(ref sharedGroundShockRing);
        DestroyAsset(ref sharedFallbackFbm);
        DestroyAsset(ref sharedFallbackCauli);
        bundleFbm = null;
        bundleCauli = null;
        bundleTexturesChecked = false;
    }

    private static void DestroyAsset<T>(ref T asset) where T : UnityEngine.Object
    {
        if (asset != null) Destroy(asset);
        asset = null;
    }

    private void OnDestroy()
    {
        hasActivePlume = false;
        activeInstances.Remove(this);
        PublishActivePlumes();
        for (int i = 0; i < ownedMaterials.Count; i++)
        {
            if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
        }
        ownedMaterials.Clear();
    }
}
