using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Runtime cinematic VFX and synthesized 3D audio for OD-14 Redoubt orbital insertion:
// - Conformal heatshield dish + cooling TPS tile ember + detached bow-shock crescent (scrolling 256x256 filaments)
// - Violet-magenta atmospheric dissociation halo, 24 m ragged slipstream, 4 crossed shoulder flame-tongue cards
// - Velocity-stretched molten spark streaks, plasma wake ribbons, and 4+ km persistent ablation contrail scar
// - Supersonic aero-brake: 4x grid-fin tip condensation TrailRenderers, subtle Mach mist wisps, N-wave double sonic boom
// - 8x hypergolic retro hoverslam: emerald-amber ignition flash, scrolling rocket plumes, 5 Mach diamonds, exhaust sparks
// - Supersonic radial soil wall-jet + pressure rings, terrain-only scorch decal, tight N2 cryo-vent jets, bolt sparks
internal sealed class Od14Fx : MonoBehaviour
{
    private const string PlasmaCoreMatKey = "BoscaliSummer.Od14Fx.PlasmaCore";
    private const string TpsEmberMatKey = "BoscaliSummer.Od14Fx.TpsEmber";
    private const string PlasmaSheathMatKey = "BoscaliSummer.Od14Fx.PlasmaSheath";
    private const string PlasmaOuterMatKey = "BoscaliSummer.Od14Fx.PlasmaOuter";
    private const string PlasmaIonMatKey = "BoscaliSummer.Od14Fx.PlasmaIon";
    private const string PlumeOuterMatKey = "BoscaliSummer.Od14Fx.PlumeOuter";
    private const string PlumeCoreMatKey = "BoscaliSummer.Od14Fx.PlumeCore";
    private const string DiamondMatKey = "BoscaliSummer.Od14Fx.Diamond";
    private const string EmberMatKey = "BoscaliSummer.Od14Fx.Ember";
    private const string FinTrailMatKey = "BoscaliSummer.Od14Fx.FinTrail";
    private const string CryoJetMatKey = "BoscaliSummer.Od14Fx.CryoJet";
    private const string DustRingMatKey = "BoscaliSummer.Od14Fx.DustRing";

    private const int SampleRate = 22050;
    private const int MaxScorches = 12;
    private const int DiamondsPerPlume = 5;
    private static bool scorchLogged;

    private static Mesh bowCapMesh;
    private static Mesh tpsEmberMesh;
    private static Mesh bowShockMesh;
    private static Mesh ionHaloMesh;
    private static Mesh slipstreamMesh;
    private static Mesh flameCardsMesh;
    private static Mesh plumeConeMesh;
    private static Mesh cryoConeMesh;
    private static Mesh throatDiscMesh;
    private static Mesh diamondMesh;
    private static Mesh ringMesh;

    private static Texture2D bowDishTex;
    private static Texture2D tpsTileEmberTex;
    private static Texture2D sheathFilamentTex;
    private static Texture2D ionHaloTex;
    private static Texture2D rocketPlumeTex;
    private static Texture2D cryoConeTex;
    private static Texture2D emberStreakTex;
    private static Texture2D trailRibbonTex;
    private static Texture2D glowTex;

    private static Material plasmaCoreMat;
    private static Material tpsEmberMat;
    private static Material plasmaSheathMat;
    private static Material plasmaOuterMat;
    private static Material plasmaIonMat;
    private static Material plumeOuterMat;
    private static Material plumeCoreMat;
    private static Material diamondMat;
    private static Material emberMat;
    private static Material finTrailMat;
    private static Material cryoJetMat;
    private static Material dustRingMat;

    private static AudioClip plasmaLoopClip;
    private static AudioClip aeroLoopClip;
    private static AudioClip rocketLoopClip;
    private static AudioClip sonicBoomClip;
    private static AudioClip touchdownClip;
    private static AudioClip boltSnapClip;
    private static AudioClip hydraulicClip;
    private static AudioClip cryoHissClip;

    private static readonly List<GameObject> scorches = new List<GameObject>(MaxScorches);
    private static int scorchHead;
    private static int contactDustId = -2;
    private static bool sharedAttempted;

    private sealed class PlumeVisual
    {
        public Transform Root;
        public Transform OuterPivot;
        public Transform CorePivot;
        public MeshRenderer OuterRenderer;
        public MeshRenderer CoreRenderer;
        public MeshRenderer ThroatRenderer;
        public Transform[] Diamonds;
        public MeshRenderer[] DiamondRenderers;
        public MaterialPropertyBlock OuterBlock;
        public MaterialPropertyBlock CoreBlock;
        public MaterialPropertyBlock ThroatBlock;
        public MaterialPropertyBlock DiamondBlock;
        public Vector3 NozzleLocalDir = Vector3.down;
        public bool Visible;
    }

    private Transform fxRoot;
    private Transform bowGroup;
    private Transform[] finTransforms = Array.Empty<Transform>();
    private Transform[] brakeTransforms = Array.Empty<Transform>();
    private TrailRenderer[] finTrails = Array.Empty<TrailRenderer>();

    private MeshRenderer bowCoreR, tpsEmberR, bowShockR, ionHaloR, slipstreamR, flameCardsR;
    private MeshRenderer shockRingR, groundRingR, mecoFlashR;
    private MeshRenderer[] cryoCones = Array.Empty<MeshRenderer>();
    private MaterialPropertyBlock cryoConeB;
    private Transform shockRingT, groundRingT, mecoFlashT;
    private MaterialPropertyBlock bowCoreB, tpsEmberB, bowShockB, ionHaloB, slipstreamB, flameCardsB;
    private MaterialPropertyBlock shockRingB, groundRingB, mecoB;

    private Light bowLight, retroLight, groundBounceLight, beaconLight, hangarLight;
    private PlumeVisual[] plumes = Array.Empty<PlumeVisual>();
    private ParticleSystem wakePlasmaPs, ablationContrailPs, wakeSmokePs, emberPs, sparkPs, vaporWispPs;
    private AudioSource plasmaAudio, aeroAudio, rocketAudio, oneShotAudio;

    private Vector3 lastWakeSim;
    private Vector3 lastEmberSim;
    private Vector3 lastContrailSim;
    private Vector3 lastDatumPos;
    private bool haveLastWake;
    private bool haveLastContrail;
    private bool haveDatumPos;
    private readonly Vector3[] trailPosBuf = new Vector3[128];
    private bool boomPlayed;
    private float boomSecondTimer = -1f;
    private bool touchdownPlayed;
    private bool collarBoltPlayed;
    private bool rampBoltPlayed;
    private bool hydraulicPlayed;
    private float blastDustTimer;
    private float exhaustSparkTimer;
    private float wispTimer;
    private float finMistTimer;
    private float cryoMistTimer;
    private float hazeTimer;
    private float shockRingAge = -1f;
    private float groundRingAge = -1f;
    private float mecoFlashAge = -1f;
    private float uvScrollSheath;
    private float uvScrollOuter;
    private float uvScrollIon;
    private float uvScrollPlume;
    private float uvScrollCryo;
    private int lastFenrirBurstCount;
    private bool initialized;
    private bool headless;

    internal static bool IsVisualRuntime => !Application.isBatchMode && !GameManager.IsHeadless;

    internal static void ReleaseShared()
    {
        DestroyObj(ref bowCapMesh);
        DestroyObj(ref tpsEmberMesh);
        DestroyObj(ref bowShockMesh);
        DestroyObj(ref ionHaloMesh);
        DestroyObj(ref slipstreamMesh);
        DestroyObj(ref flameCardsMesh);
        DestroyObj(ref plumeConeMesh);
        DestroyObj(ref cryoConeMesh);
        DestroyObj(ref throatDiscMesh);
        DestroyObj(ref diamondMesh);
        DestroyObj(ref ringMesh);

        DestroyObj(ref bowDishTex);
        DestroyObj(ref tpsTileEmberTex);
        DestroyObj(ref sheathFilamentTex);
        DestroyObj(ref ionHaloTex);
        DestroyObj(ref rocketPlumeTex);
        DestroyObj(ref cryoConeTex);
        DestroyObj(ref emberStreakTex);
        DestroyObj(ref trailRibbonTex);
        DestroyObj(ref glowTex);

        MaterialPool.Release(PlasmaCoreMatKey);
        MaterialPool.Release(TpsEmberMatKey);
        MaterialPool.Release(PlasmaSheathMatKey);
        MaterialPool.Release(PlasmaOuterMatKey);
        MaterialPool.Release(PlasmaIonMatKey);
        MaterialPool.Release(PlumeOuterMatKey);
        MaterialPool.Release(PlumeCoreMatKey);
        MaterialPool.Release(DiamondMatKey);
        MaterialPool.Release(EmberMatKey);
        MaterialPool.Release(FinTrailMatKey);
        MaterialPool.Release(CryoJetMatKey);
        MaterialPool.Release(DustRingMatKey);

        plasmaCoreMat = tpsEmberMat = plasmaSheathMat = plasmaOuterMat = plasmaIonMat = null;
        plumeOuterMat = plumeCoreMat = diamondMat = emberMat = finTrailMat = cryoJetMat = dustRingMat = null;

        DestroyObj(ref plasmaLoopClip);
        DestroyObj(ref aeroLoopClip);
        DestroyObj(ref rocketLoopClip);
        DestroyObj(ref sonicBoomClip);
        DestroyObj(ref touchdownClip);
        DestroyObj(ref boltSnapClip);
        DestroyObj(ref hydraulicClip);
        DestroyObj(ref cryoHissClip);

        for (int i = 0; i < scorches.Count; i++)
            if (scorches[i] != null) Object.Destroy(scorches[i]);
        scorches.Clear();
        scorchHead = 0;
        contactDustId = -2;
        sharedAttempted = false;
    }

    internal void Setup(
        Transform root,
        Transform artRoot,
        IList<Transform> nozzleAnchors,
        Transform mastTop,
        IList<Transform> gridFins = null,
        IList<Transform> speedbrakes = null)
    {
        if (initialized) return;
        initialized = true;
        headless = !IsVisualRuntime;
        if (headless || root == null) return;

        EnsureSharedAssets();

        int layer = root.gameObject.layer;
        var host = new GameObject("OD14_FxRoot") { layer = layer };
        host.transform.SetParent(root, false);
        host.transform.localPosition = Vector3.zero;
        host.transform.localRotation = Quaternion.identity;
        fxRoot = host.transform;

        CopyTransforms(gridFins, out finTransforms);
        CopyTransforms(speedbrakes, out brakeTransforms);

        BuildBowShock(layer);
        BuildRingsAndFlash(layer);
        BuildPlumes(layer, artRoot != null ? artRoot : root, nozzleAnchors);
        BuildCryoCones(layer);
        BuildFinTrails(root, layer);
        BuildParticles(layer);
        BuildLights(mastTop != null ? mastTop : fxRoot);
        BuildAudio();
    }

    internal void ResetSequence()
    {
        haveLastWake = false;
        haveLastContrail = false;
        haveDatumPos = false;
        boomPlayed = false;
        boomSecondTimer = -1f;
        touchdownPlayed = false;
        collarBoltPlayed = false;
        rampBoltPlayed = false;
        hydraulicPlayed = false;
        blastDustTimer = 0f;
        exhaustSparkTimer = 0f;
        wispTimer = 0f;
        finMistTimer = 0f;
        cryoMistTimer = 0f;
        hazeTimer = 0f;
        shockRingAge = -1f;
        groundRingAge = -1f;
        mecoFlashAge = -1f;
        lastFenrirBurstCount = 0;
        StopLoops();
        ClearFinTrails();
        SetCryoCones(false, 0f);
        ClearPs(wakePlasmaPs);
        ClearPs(ablationContrailPs);
        ClearPs(wakeSmokePs);
        ClearPs(emberPs);
        ClearPs(sparkPs);
        ClearPs(vaporWispPs);
        SetPlumes(0f, 0f, -1f, 0f);
    }

    internal void UpdateDescent(
        float dt,
        in Od14DescentState state,
        Vector3 podWorldPos,
        Vector3 groundWorldPos,
        Vector3 groundNormal,
        Vector3 flightDirWorld,
        bool disabled)
    {
        if (headless || !initialized) return;
        if (disabled)
        {
            SilenceAll();
            return;
        }

        float time = Time.time;
        float flicker = 0.87f + 0.13f * Mathf.Sin(time * 57f) * Mathf.Cos(time * 31f);

        AdvanceUvScroll(dt, in state);
        UpdatePlasmaShell(dt, in state, flightDirWorld, flicker);
        UpdateWakeAndContrail(in state, podWorldPos, flightDirWorld);
        UpdateAeroEffects(dt, in state, podWorldPos, flightDirWorld);
        float igniteAge = state.TimeS >= Od14DescentDomain.AeroEndS ? state.TimeS - Od14DescentDomain.AeroEndS : -1f;
        float bellCool01 = 0f;
        if (state.TimeS > Od14DescentDomain.RetroEndS && state.TimeS < Od14DescentDomain.RetroEndS + 2.2f)
            bellCool01 = 1f - Smooth01(0f, 1f, (state.TimeS - Od14DescentDomain.RetroEndS) / 2.2f);
        SetPlumes(state.RetroThrottle01, time, igniteAge, bellCool01);
        UpdateRetroLightsAndGroundBlast(dt, in state, podWorldPos, groundWorldPos, groundNormal, igniteAge, flicker);
        UpdateUnpackAndPurgeEffects(dt, in state, podWorldPos, groundWorldPos, groundNormal, time);
        UpdateAudioLoops(dt, in state);
    }

    internal void TriggerTouchdown(Vector3 groundWorldPos, Vector3 groundNormal)
    {
        if (headless || !initialized || touchdownPlayed) return;
        touchdownPlayed = true;
        mecoFlashAge = 0f;

        if (oneShotAudio != null && touchdownClip != null)
            oneShotAudio.PlayOneShot(touchdownClip, 1.0f);
        if (oneShotAudio != null && cryoHissClip != null)
            oneShotAudio.PlayOneShot(cryoHissClip, 0.72f);

        Vector3 n = groundNormal.sqrMagnitude > 1e-4f ? groundNormal.normalized : Vector3.up;
        ParticleFx.Spawn("Shockwave", groundWorldPos + n * 0.45f, Quaternion.FromToRotation(Vector3.up, n), 3.80f);
        StampScorch(groundWorldPos, n, Od14DescentDomain.ScorchDiameterM);
        EmitTouchdownDustWave(groundWorldPos, n);
        WorldEffectCamera.Shake(groundWorldPos, 9500f, 0.88f);
    }

    internal void TriggerFenrirRolloutDust(Vector3 exitWorldPos, Vector3 outDir)
    {
        if (headless || !initialized) return;
        EmitContactDust(exitWorldPos + Vector3.up * 0.18f, 3, 0.85f, 4.2f);
        if (sparkPs != null && Datum.origin != null)
        {
            Vector3 sim = ToSim(exitWorldPos + Vector3.up * 0.15f);
            for (int i = 0; i < 6; i++)
            {
                sparkPs.Emit(new ParticleSystem.EmitParams
                {
                    position = sim,
                    velocity = outDir * UnityEngine.Random.Range(4f, 10f) + Vector3.up * UnityEngine.Random.Range(0.8f, 2.6f) + UnityEngine.Random.insideUnitSphere * 1.4f,
                    startSize = UnityEngine.Random.Range(0.08f, 0.15f),
                    startLifetime = UnityEngine.Random.Range(0.18f, 0.36f),
                    startColor = new Color(0.68f, 0.60f, 0.48f, 0.72f),
                }, 1);
            }
        }
    }

    internal void SilenceAll()
    {
        haveDatumPos = false;
        StopLoops();
        ClearFinTrails();
        SetCryoCones(false, 0f);
        SetPlumes(0f, 0f, -1f, 0f);
        SetEnabled(bowCoreR, false);
        SetEnabled(tpsEmberR, false);
        SetEnabled(bowShockR, false);
        SetEnabled(ionHaloR, false);
        SetEnabled(slipstreamR, false);
        SetEnabled(flameCardsR, false);
        SetEnabled(shockRingR, false);
        SetEnabled(groundRingR, false);
        SetEnabled(mecoFlashR, false);
        SetLightEnabled(bowLight, false);
        SetLightEnabled(retroLight, false);
        SetLightEnabled(groundBounceLight, false);
        SetLightEnabled(beaconLight, false);
        SetLightEnabled(hangarLight, false);
    }

    private void OnDestroy()
    {
        StopLoops();
        for (int i = 0; i < finTrails.Length; i++)
            if (finTrails[i] != null) Object.Destroy(finTrails[i].gameObject);
        finTrails = Array.Empty<TrailRenderer>();
        if (fxRoot != null) Object.Destroy(fxRoot.gameObject);
        if (groundBounceLight != null) Object.Destroy(groundBounceLight.gameObject);
        if (groundRingR != null) Object.Destroy(groundRingR.gameObject);
        DestroyPsHost(ref wakePlasmaPs);
        DestroyPsHost(ref ablationContrailPs);
        DestroyPsHost(ref wakeSmokePs);
        DestroyPsHost(ref emberPs);
        DestroyPsHost(ref sparkPs);
        DestroyPsHost(ref vaporWispPs);
    }

    private void AdvanceUvScroll(float dt, in Od14DescentState state)
    {
        if (state.Plasma01 > 0.02f)
        {
            uvScrollSheath = Mathf.Repeat(uvScrollSheath - dt * 6.5f, 1f);
            uvScrollOuter = Mathf.Repeat(uvScrollOuter - dt * 5.2f, 1f);
            uvScrollIon = Mathf.Repeat(uvScrollIon - dt * 4.5f, 1f);
            SetTexOffset(plasmaSheathMat, new Vector2(Mathf.Repeat(Time.time * 0.24f, 1f), uvScrollSheath));
            SetTexOffset(plasmaOuterMat, new Vector2(Mathf.Repeat(-Time.time * 0.16f, 1f), uvScrollOuter));
            SetTexOffset(plasmaIonMat, new Vector2(Mathf.Repeat(Time.time * 0.12f, 1f), uvScrollIon));
        }
        if (state.RetroThrottle01 > 0.02f)
        {
            uvScrollPlume = Mathf.Repeat(uvScrollPlume - dt * 10.0f, 1f);
            SetTexOffset(plumeOuterMat, new Vector2(Mathf.Repeat(Time.time * 0.35f, 1f), uvScrollPlume));
        }
        if (state.PurgeGas01 > 0.04f && state.TimeS >= Od14DescentDomain.RetroEndS &&
            state.TimeS <= Od14DescentDomain.RetroEndS + 1.25f)
        {
            uvScrollCryo = Mathf.Repeat(uvScrollCryo - dt * 8.0f, 1f);
            SetTexOffset(cryoJetMat, new Vector2(Mathf.Repeat(Time.time * 0.25f, 1f), uvScrollCryo));
        }
    }

    private void UpdatePlasmaShell(float dt, in Od14DescentState state, Vector3 flightDirWorld, float flicker)
    {
        float plasma = state.Plasma01;
        float ember = state.EmberGlow01;
        bool showPlasma = plasma > 0.03f;
        bool showEmber = ember > 0.04f;

        if (bowGroup != null && showPlasma)
        {
            Vector3 fwd = flightDirWorld.sqrMagnitude > 1e-4f ? flightDirWorld.normalized : Vector3.down;
            // Orient detached bow-shock & slipstream (+Z nose apex) directly into oncoming airflow.
            bowGroup.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            float pulse = 0.985f + 0.03f * Mathf.Sin(Time.time * 37f);
            bowGroup.localScale = new Vector3(pulse, pulse, 0.94f + 0.14f * plasma);
        }

        // Conformal heatshield stagnation glow (fiery white-gold apex -> molten amber rim, strictly off once plasma ends).
        SetMeshGlow(bowCoreR, bowCoreB, showPlasma,
            Hdr(new Color(1.0f, 0.72f, 0.22f, Mathf.Clamp01(plasma * 0.96f)), 2.2f * flicker));

        // Tight detached bow-shock crescent (additive fiery white-gold -> amber-orange ridges).
        SetMeshGlow(bowShockR, bowShockB, showPlasma,
            Hdr(new Color(1.0f, 0.38f, 0.02f, Mathf.Clamp01(plasma * 0.96f)), 2.15f * flicker));

        // Faint golden-white bow-crest rim ONLY (zero lavender/pink washout anywhere).
        SetMeshGlow(ionHaloR, ionHaloB, showPlasma,
            Hdr(new Color(1.0f, 0.92f, 0.65f, Mathf.Clamp01(plasma * 0.16f)), 1.30f * flicker));

        // Tapered warm golden-amber slipstream + feathered shoulder flame tongues (zero salmon-pink shift).
        SetMeshGlow(slipstreamR, slipstreamB, showPlasma,
            Hdr(new Color(1.0f, 0.42f, 0.04f, Mathf.Clamp01(plasma * 0.42f)), 1.55f * flicker));
        SetMeshGlow(flameCardsR, flameCardsB, showPlasma,
            Hdr(new Color(1.0f, 0.48f, 0.05f, Mathf.Clamp01(plasma * 0.86f)), 1.75f * flicker));

        // Cooling conformal TPS tile dish fixed to the physical underside heatshield:
        // searing white-orange in PlasmaEntry -> bold cherry-red in AeroBrake -> dull charred crimson in RetroHover.
        if (showEmber || showPlasma)
        {
            Color tileColor;
            float tileBoost;
            float tileAlpha;
            if (plasma > 0.12f)
            {
                float k = Mathf.Clamp01(plasma);
                tileColor = Color.Lerp(new Color(0.92f, 0.14f, 0.015f), new Color(1.0f, 0.44f, 0.06f), k);
                tileBoost = Mathf.Lerp(0.85f, 1.35f, k) * flicker;
                tileAlpha = Mathf.Lerp(0.55f, 0.74f, k);
            }
            else if (state.Phase == Od14Phase.RetroHover)
            {
                // Dull charred crimson during retro burn so zero bright yellow spotlight dot sits under the pod.
                float cool = Mathf.Clamp01(ember / 0.85f);
                tileColor = new Color(0.48f, 0.05f, 0.01f);
                tileBoost = 0.45f;
                tileAlpha = Mathf.Clamp01(cool * 0.38f);
            }
            else
            {
                float cool = Mathf.Clamp01(ember / 0.85f);
                tileColor = Color.Lerp(new Color(0.68f, 0.05f, 0.008f), new Color(1.0f, 0.18f, 0.015f), cool);
                tileBoost = Mathf.Lerp(0.95f, 1.45f, cool);
                tileAlpha = Mathf.Clamp01(cool * 0.88f);
            }
            tileColor.a = tileAlpha;
            SetMeshGlow(tpsEmberR, tpsEmberB, tileAlpha > 0.02f, Hdr(tileColor, tileBoost));
        }
        else
        {
            SetEnabled(tpsEmberR, false);
        }

        if (bowLight != null)
        {
            float lightLv = Mathf.Max(plasma, ember * 0.26f);
            bool on = lightLv > 0.04f;
            SetLightEnabled(bowLight, on);
            if (on)
            {
                bowLight.color = Color.Lerp(new Color(0.92f, 0.20f, 0.06f), new Color(1.0f, 0.68f, 0.36f), plasma);
                bowLight.intensity = lightLv * 54f * flicker;
            }
        }

        // Expanding Mach bow-pressure ring pulsing off the capsule during peak PlasmaEntry.
        if (shockRingR != null && shockRingT != null)
        {
            if (shockRingAge < 0f && state.Phase == Od14Phase.PlasmaEntry && state.TimeS >= 0.40f && state.TimeS < 4.5f)
                shockRingAge = 0f;
                if (shockRingAge >= 0f)
                {
                    shockRingAge += dt;
                    float u = shockRingAge / 0.95f;
                    if (u >= 1f)
                    {
                        shockRingR.enabled = false;
                        shockRingAge = state.Phase == Od14Phase.PlasmaEntry && state.TimeS < 4.2f ? -0.25f : -1f;
                    }
                    else
                    {
                        shockRingT.localPosition = new Vector3(0f, -2.95f, 0f);
                        shockRingT.rotation = Quaternion.LookRotation(flightDirWorld.sqrMagnitude > 1e-4f ? flightDirWorld.normalized : Vector3.down, Vector3.up);
                        shockRingT.localScale = Vector3.one * Mathf.Lerp(7.8f, 26.8f, 1f - (1f - u) * (1f - u));
                        SetMeshGlow(shockRingR, shockRingB, true, Hdr(new Color(1.0f, 0.72f, 0.30f, (1f - u) * (1f - u) * 0.18f), 1.25f));
                    }
                }
        }
    }

    private void UpdateWakeAndContrail(in Od14DescentState state, Vector3 podWorldPos, Vector3 flightDirWorld)
    {
        if (Datum.origin == null) return;
        Vector3 fwd = flightDirWorld.sqrMagnitude > 1e-4f ? flightDirWorld.normalized : Vector3.down;
        Vector3 backDir = -fwd;
        Vector3 uAxis = Vector3.Cross(fwd, Vector3.up);
        if (uAxis.sqrMagnitude < 1e-4f) uAxis = Vector3.Cross(fwd, Vector3.right);
        uAxis.Normalize();
        Vector3 vAxis = Vector3.Cross(fwd, uAxis);

        Vector3 simPos = ToSim(podWorldPos + backDir * 11.5f);
        Vector3 emberSimPos = ToSim(podWorldPos + backDir * 3.5f);

        // High-speed plasma streaks & molten TPS spark streaks (strictly during PlasmaEntry).
        if (state.Plasma01 > 0.05f)
        {
            if (!haveLastWake)
            {
                lastWakeSim = simPos;
                lastEmberSim = emberSimPos;
                haveLastWake = true;
            }
            else
            {
                Vector3 span = simPos - lastWakeSim;
                float dist = span.magnitude;
                if (dist >= 4.0f)
                {
                    int steps = Mathf.Clamp((int)(dist / 8.0f), 1, 48);
                    for (int i = 0; i < steps; i++)
                    {
                        float tStep = (i + 0.5f) / steps;
                        Vector3 p = Vector3.Lerp(lastWakeSim, simPos, tStep);
                        Vector3 ep = Vector3.Lerp(lastEmberSim, emberSimPos, tStep);
                        float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                        Vector3 rim = uAxis * Mathf.Cos(ang) + vAxis * Mathf.Sin(ang);

                        if (wakePlasmaPs != null)
                        {
                            wakePlasmaPs.Emit(new ParticleSystem.EmitParams
                            {
                                position = p + rim * UnityEngine.Random.Range(1.4f, 7.5f),
                                velocity = backDir * UnityEngine.Random.Range(38f, 88f) + rim * UnityEngine.Random.Range(3f, 14f),
                                startSize = UnityEngine.Random.Range(3.6f, 6.2f),
                                startLifetime = UnityEngine.Random.Range(0.24f, 0.52f),
                                startColor = Color.Lerp(new Color(1.0f, 0.34f, 0.02f, 0.92f), new Color(1.0f, 0.78f, 0.26f, 0.98f), state.Plasma01 * 0.55f),
                            }, 1);
                        }
                        if (emberPs != null)
                        {
                            for (int e = 0; e < 6; e++)
                            {
                                float ea = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                                Vector3 er = uAxis * Mathf.Cos(ea) + vAxis * Mathf.Sin(ea);
                                bool hot = (e & 1) == 0;
                                bool wideOuter = e >= 3;
                                emberPs.Emit(new ParticleSystem.EmitParams
                                {
                                    position = ep + er * (wideOuter ? UnityEngine.Random.Range(7.5f, 12.0f) : UnityEngine.Random.Range(6.4f, 8.6f)),
                                    velocity = wideOuter
                                        ? (backDir * UnityEngine.Random.Range(0f, 26f) + er * UnityEngine.Random.Range(12f, 34f))
                                        : (backDir * UnityEngine.Random.Range(26f, 75f) + er * UnityEngine.Random.Range(3.0f, 14.0f)),
                                    startSize = wideOuter ? UnityEngine.Random.Range(0.7f, 1.5f) : UnityEngine.Random.Range(0.6f, 1.25f),
                                    startLifetime = UnityEngine.Random.Range(0.14f, 0.28f),
                                    startColor = hot
                                        ? new Color(1.0f, 0.94f, 0.62f, 1.0f)
                                        : new Color(1.0f, 0.52f, 0.08f, 1.0f),
                                }, 1);
                            }
                        }
                    }
                    lastWakeSim = simPos;
                    lastEmberSim = emberSimPos;
                }
            }
        }
        else
        {
            haveLastWake = false;
        }

        // Sleek multi-km reentry ablation contrail scar high across the sky (stops below 450 m so retro stays crisp).
        bool contrailActive = state.AltitudeM >= 450f && (state.Plasma01 > 0.04f || state.HeatFlux01 > 0.06f || state.Phase == Od14Phase.AeroBrake);
        if (contrailActive && ablationContrailPs != null)
        {
            Vector3 cSim = ToSim(podWorldPos + backDir * 6.6f);
            if (!haveLastContrail)
            {
                lastContrailSim = cSim;
                haveLastContrail = true;
            }
            else
            {
                float dist = (cSim - lastContrailSim).magnitude;
                if (dist >= 10.0f)
                {
                    int steps = Mathf.Clamp((int)(dist / 14.0f), 1, 40);
                    float coolFrac = state.Phase == Od14Phase.AeroBrake ? 0.65f : 1.0f;
                    for (int i = 0; i < steps; i++)
                    {
                        Vector3 p = Vector3.Lerp(lastContrailSim, cSim, (i + 0.5f) / steps);
                        float warm = Mathf.Clamp01(state.Plasma01 * 0.55f);
                        bool sootCore = (i % 3) == 0;
                        Color baseCol = sootCore
                            ? new Color(0.28f, 0.26f, 0.25f, UnityEngine.Random.Range(0.38f, 0.52f) * coolFrac)
                            : new Color(0.72f, 0.70f, 0.68f, UnityEngine.Random.Range(0.38f, 0.50f) * coolFrac);
                        Color col = Color.Lerp(
                            baseCol,
                            new Color(0.80f, 0.46f, 0.20f, UnityEngine.Random.Range(0.40f, 0.52f)),
                            warm * (sootCore ? 0.30f : 0.48f));
                        ablationContrailPs.Emit(new ParticleSystem.EmitParams
                        {
                            position = p + UnityEngine.Random.insideUnitSphere * 2.2f,
                            velocity = UnityEngine.Random.insideUnitSphere * 2.5f,
                            startSize = UnityEngine.Random.Range(8.0f, 13.0f) * (state.Phase == Od14Phase.AeroBrake ? 0.80f : 1.0f),
                            startLifetime = 12.0f,
                            startColor = col,
                        }, 1);
                    }
                    lastContrailSim = cSim;
                }
            }
        }
        else
        {
            haveLastContrail = false;
        }
    }

    private void UpdateAeroEffects(float dt, in Od14DescentState state, Vector3 podWorldPos, Vector3 flightDirWorld)
    {
        // Double-crack N-wave sonic boom sweeping through Mach 1.
        if (!boomPlayed && state.Phase == Od14Phase.AeroBrake && state.SpeedMs <= 365f)
        {
            boomPlayed = true;
            boomSecondTimer = 0.09f;
            if (oneShotAudio != null && sonicBoomClip != null)
                oneShotAudio.PlayOneShot(sonicBoomClip, 0.96f);
            WorldEffectCamera.Shake(podWorldPos, 6500f, 0.38f);
        }
        if (boomSecondTimer >= 0f)
        {
            boomSecondTimer -= dt;
            if (boomSecondTimer <= 0f)
            {
                boomSecondTimer = -1f;
                if (oneShotAudio != null && sonicBoomClip != null)
                    oneShotAudio.PlayOneShot(sonicBoomClip, 0.84f);
                WorldEffectCamera.Shake(podWorldPos, 6000f, 0.28f);
            }
        }

        // Shift existing world-space trail vertices when FloatingOrigin rebases Datum.origin to prevent straight chord lines.
        if (Datum.origin != null)
        {
            Vector3 datumPos = Datum.origin.position;
            if (haveDatumPos)
            {
                Vector3 datumShift = datumPos - lastDatumPos;
                if (datumShift.sqrMagnitude > 4f)
                {
                    for (int i = 0; i < finTrails.Length; i++)
                    {
                        TrailRenderer tr = finTrails[i];
                        if (tr == null || !tr.emitting) continue;
                        int n = tr.GetPositions(trailPosBuf);
                        if (n > 0)
                        {
                            var shifted = new Vector3[n];
                            for (int k = 0; k < n; k++) shifted[k] = trailPosBuf[k] + datumShift;
                            tr.SetPositions(shifted);
                        }
                    }
                }
            }
            lastDatumPos = datumPos;
            haveDatumPos = true;
        }

        // Grid-fin tip condensation TrailRenderers enabled ONLY during AeroBrake once fins deploy.
        bool trailsOn = state.Phase == Od14Phase.AeroBrake && state.GridFins01 > 0.50f;
        for (int i = 0; i < finTrails.Length; i++)
        {
            TrailRenderer tr = finTrails[i];
            if (tr != null && tr.emitting != trailsOn)
            {
                if (trailsOn) tr.Clear();
                tr.emitting = trailsOn;
            }
        }

        // Organic wispy condensation puffs off the 4 grid-fin tips while fin trails are active.
        if (trailsOn && finTrails.Length > 0 && vaporWispPs != null && Datum.origin != null)
        {
            finMistTimer -= dt;
            if (finMistTimer <= 0f)
            {
                finMistTimer = 0.020f;
                Vector3 fwd = flightDirWorld.sqrMagnitude > 1e-4f ? flightDirWorld.normalized : Vector3.down;
                Vector3 uAxis = Vector3.Cross(fwd, Vector3.up);
                if (uAxis.sqrMagnitude < 1e-4f) uAxis = Vector3.Cross(fwd, Vector3.right);
                uAxis.Normalize();
                for (int i = 0; i < finTrails.Length; i++)
                {
                    TrailRenderer tr = finTrails[i];
                    if (tr == null) continue;
                    Vector3 tipWorld = tr.transform.position;
                    Vector3 radial = Vector3.ProjectOnPlane(tipWorld - podWorldPos, fwd);
                    radial = radial.sqrMagnitude > 1e-4f ? radial.normalized : uAxis;
                    vaporWispPs.Emit(new ParticleSystem.EmitParams
                    {
                        position = ToSim(tipWorld),
                        velocity = -fwd * UnityEngine.Random.Range(32f, 58f) + radial * UnityEngine.Random.Range(1.5f, 6.0f),
                        startSize = UnityEngine.Random.Range(0.9f, 1.9f),
                        startLifetime = UnityEngine.Random.Range(0.12f, 0.24f),
                        startColor = new Color(0.95f, 0.98f, 1.0f, UnityEngine.Random.Range(0.12f, 0.20f)),
                    }, 1);
                }
            }
        }

        // Subtle soft lip mist off brake lips during high-Q aero brake & Mach 1 (zero rigid sticks over hull).
        if (state.Phase == Od14Phase.AeroBrake && (state.DynamicPressureKpa > 45f || state.VaporCone01 > 0.12f) && vaporWispPs != null && Datum.origin != null)
        {
            wispTimer -= dt;
            if (wispTimer <= 0f)
            {
                wispTimer = 0.028f;
                Vector3 fwd = flightDirWorld.sqrMagnitude > 1e-4f ? flightDirWorld.normalized : Vector3.down;
                Vector3 uAxis = Vector3.Cross(fwd, Vector3.up);
                if (uAxis.sqrMagnitude < 1e-4f) uAxis = Vector3.Cross(fwd, Vector3.right);
                uAxis.Normalize();
                Vector3 vAxis = Vector3.Cross(fwd, uAxis);
                int wisps = brakeTransforms.Length > 0 ? brakeTransforms.Length : 4;
                float qAlpha = Mathf.Clamp01(Mathf.Max(state.VaporCone01, (state.DynamicPressureKpa - 45f) / 140f));
                for (int i = 0; i < wisps; i++)
                {
                    Vector3 radial;
                    Vector3 origin;
                    if (i < brakeTransforms.Length && brakeTransforms[i] != null)
                    {
                        origin = ToSim(brakeTransforms[i].position);
                        radial = (brakeTransforms[i].position - podWorldPos);
                        radial = Vector3.ProjectOnPlane(radial, fwd);
                        radial = radial.sqrMagnitude > 1e-4f ? radial.normalized : uAxis;
                    }
                    else
                    {
                        float a = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                        radial = uAxis * Mathf.Cos(a) + vAxis * Mathf.Sin(a);
                        origin = ToSim(podWorldPos + Vector3.up * 0.6f) + radial * UnityEngine.Random.Range(6.8f, 8.6f);
                    }
                    vaporWispPs.Emit(new ParticleSystem.EmitParams
                    {
                        position = origin - fwd * UnityEngine.Random.Range(0.5f, 3.0f),
                        velocity = -fwd * UnityEngine.Random.Range(38f, 68f) + radial * UnityEngine.Random.Range(2.5f, 7.5f),
                        startSize = UnityEngine.Random.Range(1.4f, 2.8f),
                        startLifetime = UnityEngine.Random.Range(0.08f, 0.16f),
                        startColor = new Color(0.95f, 0.98f, 1.0f, Mathf.Lerp(0.14f, 0.22f, qAlpha)),
                    }, 1);
                }
            }
        }
    }

    private void SetPlumes(float throttle01, float time, float igniteAgeS, float bellCool01 = 0f)
    {
        bool show = throttle01 > 0.04f;
        bool showThroat = show || bellCool01 > 0.02f;
        // Hypergolic TEB/TEA vivid emerald-amber ignition flare (0.0-0.22 s after AeroEndS).
        float ignFlash = (igniteAgeS >= 0f && igniteAgeS < 0.22f) ? 1f - (igniteAgeS / 0.22f) : 0f;

        for (int i = 0; i < plumes.Length; i++)
        {
            PlumeVisual pv = plumes[i];
            if (pv == null || pv.Root == null) continue;
            if (pv.Visible != show)
            {
                pv.Visible = show;
                if (pv.OuterRenderer != null) pv.OuterRenderer.enabled = show;
                if (pv.CoreRenderer != null) pv.CoreRenderer.enabled = show;
                for (int d = 0; d < pv.Diamonds.Length; d++)
                    if (pv.DiamondRenderers[d] != null) pv.DiamondRenderers[d].enabled = show;
            }

            if (showThroat)
            {
                Color throatColor;
                float throatBoost;
                if (show)
                {
                    throatColor = Color.Lerp(
                        new Color(1.0f, 0.92f, 0.62f, Mathf.Clamp01(throttle01)),
                        new Color(0.55f, 1.0f, 0.72f, Mathf.Clamp01(throttle01)),
                        ignFlash * 0.75f);
                    throatBoost = 2.6f;
                }
                else
                {
                    throatColor = Color.Lerp(new Color(0.42f, 0.03f, 0.008f), new Color(1.0f, 0.36f, 0.06f), bellCool01);
                    throatColor.a = Mathf.Clamp01(bellCool01 * 0.90f);
                    throatBoost = Mathf.Lerp(0.35f, 1.65f, bellCool01);
                }
                SetMeshGlow(pv.ThroatRenderer, pv.ThroatBlock, true, Hdr(throatColor, throatBoost));
            }
            else
            {
                SetEnabled(pv.ThroatRenderer, false);
            }

            if (!show) continue;

            float wave = 0.91f + 0.09f * Mathf.Sin(time * 53f + i * 1.7f);
            float outerLen = Mathf.Lerp(9.5f, 30.0f, throttle01) * wave;
            float outerRad = Mathf.Lerp(1.25f, 2.90f, throttle01);
            if (pv.OuterPivot != null) pv.OuterPivot.localScale = new Vector3(outerRad, outerLen, outerRad);

            float coreLen = outerLen * 0.58f;
            float coreRad = outerRad * 0.28f;
            if (pv.CorePivot != null) pv.CorePivot.localScale = new Vector3(coreRad, coreLen, coreRad);

            if (pv.OuterRenderer != null)
            {
                // Incandescent amber-gold rocket fire (prevents ACES neon red-orange shift).
                Color baseOuter = Color.Lerp(
                    new Color(1.0f, 0.62f, 0.16f, 0.88f),
                    new Color(0.20f, 1.0f, 0.34f, 0.95f),
                    ignFlash * 0.85f);
                SetBlockColor(pv.OuterBlock, Hdr(baseOuter, Mathf.Lerp(1.35f, 2.2f, ignFlash)));
                pv.OuterRenderer.SetPropertyBlock(pv.OuterBlock);
            }
            if (pv.CoreRenderer != null)
            {
                Color baseCore = Color.Lerp(
                    new Color(1.0f, 0.93f, 0.66f, 0.95f),
                    new Color(0.58f, 1.0f, 0.68f, 0.98f),
                    ignFlash * 0.75f);
                SetBlockColor(pv.CoreBlock, Hdr(baseCore, Mathf.Lerp(2.35f, 2.5f, ignFlash)));
                pv.CoreRenderer.SetPropertyBlock(pv.CoreBlock);
            }

            // 5 crisp bright white-gold Mach shock diamonds inside incandescent rocket fire.
            for (int d = 0; d < pv.Diamonds.Length; d++)
            {
                Transform dt = pv.Diamonds[d];
                MeshRenderer dr = pv.DiamondRenderers[d];
                if (dt == null || dr == null) continue;
                float frac = (d + 0.55f) / (DiamondsPerPlume + 0.35f);
                float shimmer = 0.86f + 0.14f * Mathf.Sin(time * 74f + i * 2.1f + d * 1.5f);
                float y = -outerLen * 0.72f * frac;
                float r = Mathf.Lerp(0.76f, 0.38f, frac) * 0.85f * (0.72f + 0.38f * throttle01) * shimmer;
                float h = Mathf.Lerp(1.42f, 0.76f, frac) * 1.15f * (0.72f + 0.38f * throttle01);
                dt.localPosition = new Vector3(0f, y, 0f);
                dt.localScale = new Vector3(r, h, r);
                Color diamondCol = new Color(1.0f, 0.97f, 0.82f, Mathf.Clamp01((1.0f - frac * 0.30f) * throttle01));
                SetBlockColor(pv.DiamondBlock, Hdr(diamondCol, 2.8f));
                dr.SetPropertyBlock(pv.DiamondBlock);
            }
        }
    }

    private void UpdateRetroLightsAndGroundBlast(
        float dt,
        in Od14DescentState state,
        Vector3 podWorldPos,
        Vector3 groundWorldPos,
        Vector3 groundNormal,
        float igniteAgeS,
        float flicker)
    {
        float ignFlash = (igniteAgeS >= 0f && igniteAgeS < 0.22f) ? 1f - (igniteAgeS / 0.22f) : 0f;

        if (retroLight != null)
        {
            bool on = state.RetroThrottle01 > 0.04f;
            SetLightEnabled(retroLight, on);
            if (on)
            {
                retroLight.color = Color.Lerp(new Color(1.0f, 0.48f, 0.12f), new Color(0.28f, 1.0f, 0.40f), ignFlash * 0.85f);
                retroLight.intensity = Mathf.Lerp(70f, 86f, ignFlash) * state.RetroThrottle01 * flicker;
            }
        }

        // Short golden-yellow exhaust sparks kept tight inside/just below the roaring rocket plumes.
        if (state.RetroThrottle01 > 0.12f && sparkPs != null && Datum.origin != null)
        {
            exhaustSparkTimer -= dt;
            if (exhaustSparkTimer <= 0f)
            {
                exhaustSparkTimer = 0.022f;
                for (int i = 0; i < plumes.Length; i++)
                {
                    PlumeVisual pv = plumes[i];
                    if (pv == null || pv.Root == null) continue;
                    Vector3 axis = -pv.Root.up;
                    for (int k = 0; k < 2; k++)
                    {
                        Vector3 origin = ToSim(pv.Root.position + axis * UnityEngine.Random.Range(1.2f, 12.0f));
                        sparkPs.Emit(new ParticleSystem.EmitParams
                        {
                            position = origin + UnityEngine.Random.insideUnitSphere * 0.50f,
                            velocity = axis * UnityEngine.Random.Range(55f, 105f) + UnityEngine.Random.insideUnitSphere * 6.0f,
                            startSize = UnityEngine.Random.Range(0.32f, 0.62f),
                            startLifetime = UnityEngine.Random.Range(0.08f, 0.15f),
                            startColor = ignFlash > 0.25f
                                ? new Color(0.45f, 1.0f, 0.50f, 0.98f)
                                : new Color(1.0f, 0.85f, 0.30f, 1.0f),
                        }, 1);
                    }
                }
            }
        }

        if (mecoFlashR != null && mecoFlashT != null)
        {
            if (mecoFlashAge >= 0f)
            {
                mecoFlashAge += dt;
                float u = mecoFlashAge / 0.24f;
                if (u >= 1f) mecoFlashR.enabled = false;
                else
                {
                    mecoFlashT.localScale = Vector3.one * Mathf.Lerp(11.8f, 35.0f, u);
                    SetMeshGlow(mecoFlashR, mecoB, true, Hdr(new Color(1.0f, 0.84f, 0.52f, (1f - u) * 0.92f), 2.4f));
                }
            }
        }

        Vector3 n = groundNormal.sqrMagnitude > 1e-4f ? groundNormal.normalized : Vector3.up;
        float wallJetIntensity = (state.RetroThrottle01 > 0.05f && state.AltitudeM < Od14DescentDomain.BlastRingStartAltM)
            ? state.RetroThrottle01 * Mathf.Clamp01(1f - state.AltitudeM / Od14DescentDomain.BlastRingStartAltM)
            : 0f;

        if (groundBounceLight != null)
        {
            bool bounceOn = wallJetIntensity > 0.03f || state.GroundBlast01 > 0.15f;
            SetLightEnabled(groundBounceLight, bounceOn);
            if (bounceOn)
            {
                groundBounceLight.transform.position = groundWorldPos + n * 7.0f;
                groundBounceLight.color = new Color(1.0f, 0.52f, 0.16f);
                groundBounceLight.intensity = Mathf.Max(wallJetIntensity, state.GroundBlast01 * 0.65f) * 150f * flicker;
            }
        }

        // Rapid expanding ground pressure rings directly underneath the hovering bastion (alt < 175 m).
        if (groundRingR != null && groundRingT != null)
        {
            if (groundRingAge < 0f && wallJetIntensity > 0.25f && state.AltitudeM < 175f)
                groundRingAge = 0f;
            if (groundRingAge >= 0f)
            {
                groundRingAge += dt;
                float u = groundRingAge / 0.55f;
                if (u >= 1f)
                {
                    groundRingR.enabled = false;
                    groundRingAge = (wallJetIntensity > 0.25f && state.AltitudeM < 175f) ? 0f : -1f;
                }
                else
                {
                    Vector3 tangent = Vector3.ProjectOnPlane(Vector3.forward, n);
                    if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.right;
                    groundRingT.SetPositionAndRotation(groundWorldPos + n * 0.35f, Quaternion.LookRotation(-n, tangent.normalized));
                    groundRingT.localScale = Vector3.one * Mathf.Lerp(6.0f, 60.0f, u);
                    SetMeshGlow(groundRingR, groundRingB, true, new Color(0.62f, 0.55f, 0.44f, (1f - u) * 0.42f * wallJetIntensity));
                }
            }
        }

        // Cohesive 60 m supersonic ground-impingement wall-jet (khaki-tan soil sheet hugging low AGL).
        if (wallJetIntensity > 0.04f && Datum.origin != null)
        {
            blastDustTimer -= dt;
            if (blastDustTimer <= 0f)
            {
                blastDustTimer = Mathf.Lerp(0.055f, 0.028f, wallJetIntensity);
                int count = Mathf.RoundToInt(Mathf.Lerp(12f, 16f, wallJetIntensity));
                Vector3 tangent = Vector3.ProjectOnPlane(Vector3.forward, n);
                if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.right;
                tangent.Normalize();
                Vector3 binorm = Vector3.Cross(n, tangent);

                for (int i = 0; i < count; i++)
                {
                    float a = (i / (float)count) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.22f, 0.22f);
                    Vector3 radial = tangent * Mathf.Cos(a) + binorm * Mathf.Sin(a);
                    float r0 = UnityEngine.Random.Range(2.8f, 14.5f);
                    Vector3 p = groundWorldPos + radial * r0 + n * UnityEngine.Random.Range(0.35f, 2.60f);
                    if (wakeSmokePs != null)
                    {
                        float dustSpeed = UnityEngine.Random.Range(38f, 78f) * Mathf.Lerp(0.65f, 1.0f, wallJetIntensity);
                        float soilShade = UnityEngine.Random.Range(0.86f, 1.06f);
                        bool innerBounce = r0 < 9.5f;
                        Color soil = innerBounce
                            ? new Color(0.66f, 0.48f, 0.28f, 0.48f)
                            : new Color(0.50f * soilShade, 0.46f * soilShade, 0.39f * soilShade, 0.50f);
                        wakeSmokePs.Emit(new ParticleSystem.EmitParams
                        {
                            position = ToSim(p),
                            velocity = radial * dustSpeed + n * UnityEngine.Random.Range(1.0f, 3.8f) + UnityEngine.Random.insideUnitSphere * 2.2f,
                            startSize = UnityEngine.Random.Range(4.4f, 8.2f),
                            startLifetime = UnityEngine.Random.Range(0.85f, 1.55f),
                            startColor = soil,
                        }, 1);
                    }
                    if (sparkPs != null && (i % 2 == 0))
                    {
                        sparkPs.Emit(new ParticleSystem.EmitParams
                        {
                            position = ToSim(p),
                            velocity = radial * UnityEngine.Random.Range(42f, 82f) + n * UnityEngine.Random.Range(2.4f, 8.8f),
                            startSize = UnityEngine.Random.Range(0.28f, 0.56f),
                            startLifetime = UnityEngine.Random.Range(0.12f, 0.24f),
                            startColor = (i % 4 == 0)
                                ? new Color(1.0f, 0.80f, 0.28f, 0.96f)
                                : new Color(0.58f, 0.49f, 0.36f, 0.85f),
                        }, 1);
                    }
                }
            }
        }
    }

    private void UpdateUnpackAndPurgeEffects(
        float dt,
        in Od14DescentState state,
        Vector3 podWorldPos,
        Vector3 groundWorldPos,
        Vector3 groundNormal,
        float time)
    {
        // 4 attached tapering white N2 cryo-vent jet cones venting straight out of the 4 cardinal retro pods post-MECO.
        bool showCryo = state.PurgeGas01 > 0.06f && state.TimeS >= Od14DescentDomain.RetroEndS &&
                        state.TimeS <= Od14DescentDomain.RetroEndS + 1.25f;
        SetCryoCones(showCryo, showCryo ? Mathf.Clamp01(state.PurgeGas01 * 1.0f) : 0f);

        // Billowing cold-gas N2 mist puffs streaming out of the 4 cardinal vent exits post-MECO.
        if (showCryo && cryoCones.Length > 0 && wakeSmokePs != null && Datum.origin != null)
        {
            cryoMistTimer -= dt;
            if (cryoMistTimer <= 0f)
            {
                cryoMistTimer = 0.022f;
                for (int i = 0; i < cryoCones.Length; i++)
                {
                    if (cryoCones[i] == null) continue;
                    Transform ct = cryoCones[i].transform;
                    Vector3 dir = ct.forward;
                    Vector3 exitWorld = ct.position + dir * 0.25f;
                    wakeSmokePs.Emit(new ParticleSystem.EmitParams
                    {
                        position = ToSim(exitWorld),
                        velocity = dir * UnityEngine.Random.Range(22f, 38f) + Vector3.up * UnityEngine.Random.Range(-1.0f, 3.5f),
                        startSize = UnityEngine.Random.Range(1.6f, 3.2f),
                        startLifetime = UnityEngine.Random.Range(0.55f, 1.05f),
                        startColor = new Color(0.90f, 0.96f, 1.0f, 0.34f),
                    }, 1);
                }
            }
        }

        if (hangarLight != null)
        {
            bool lit = state.Ramps01 > 0.15f;
            SetLightEnabled(hangarLight, lit);
            if (lit)
                hangarLight.intensity = Smooth01(0.15f, 0.85f, state.Ramps01) * 9.5f;
        }

        // Gentle residual post-orbital heat-haze steam wisps rising off huge engine sponsons & heatshield during UnpackDeploy.
        if (state.Phase == Od14Phase.UnpackDeploy && wakeSmokePs != null && Datum.origin != null)
        {
            hazeTimer -= dt;
            if (hazeTimer <= 0f)
            {
                hazeTimer = 0.08f;
                Vector3 heatOrigin = groundWorldPos + Vector3.up * UnityEngine.Random.Range(1.5f, 6.8f) +
                                     new Vector3(UnityEngine.Random.Range(-5.2f, 5.2f), 0f, UnityEngine.Random.Range(-5.2f, 5.2f));
                wakeSmokePs.Emit(new ParticleSystem.EmitParams
                {
                    position = ToSim(heatOrigin),
                    velocity = Vector3.up * UnityEngine.Random.Range(2.2f, 5.0f) + UnityEngine.Random.insideUnitSphere * 0.65f,
                    startSize = UnityEngine.Random.Range(1.3f, 2.7f),
                    startLifetime = UnityEngine.Random.Range(1.8f, 3.0f),
                    startColor = new Color(0.80f, 0.80f, 0.82f, UnityEngine.Random.Range(0.20f, 0.28f)),
                }, 1);
            }
        }

        if (!collarBoltPlayed && state.TimeS >= Od14DescentDomain.CrushEndS)
        {
            collarBoltPlayed = true;
            if (oneShotAudio != null && boltSnapClip != null) oneShotAudio.PlayOneShot(boltSnapClip, 0.78f);
            BurstBoltSparks(podWorldPos + Vector3.up * 5.8f, 24);
        }
        if (!hydraulicPlayed && state.TimeS >= Od14DescentDomain.CrushEndS + 0.20f)
        {
            hydraulicPlayed = true;
            if (oneShotAudio != null && hydraulicClip != null) oneShotAudio.PlayOneShot(hydraulicClip, 0.72f);
        }
        if (!rampBoltPlayed && state.TimeS >= 12.95f)
        {
            rampBoltPlayed = true;
            if (oneShotAudio != null && boltSnapClip != null) oneShotAudio.PlayOneShot(boltSnapClip, 0.70f);
            BurstBoltSparks(podWorldPos + transform.forward * 6.8f, 16);
            BurstBoltSparks(podWorldPos - transform.forward * 6.8f, 16);
            BurstBoltSparks(podWorldPos + transform.right * 6.8f, 16);
            BurstBoltSparks(podWorldPos - transform.right * 6.8f, 16);
        }

        if (beaconLight != null)
        {
            bool active = state.Phase >= Od14Phase.UnpackDeploy;
            SetLightEnabled(beaconLight, active);
            if (active)
            {
                bool ready = state.Phase == Od14Phase.Deployed;
                beaconLight.color = ready ? new Color(0.28f, 1.0f, 0.48f) : new Color(1.0f, 0.65f, 0.18f);
                float pulse = Mathf.Repeat(time * (ready ? 0.65f : 1.8f), 1f) < 0.16f ? 1f : 0.12f;
                beaconLight.intensity = 3.0f * pulse;
            }
        }

        if (state.FenrirReleasedCount > lastFenrirBurstCount)
            lastFenrirBurstCount = state.FenrirReleasedCount;
    }

    // Cohesive 360 deg low-hugging radial soil dust wave (56 evenly spaced overlapping soil puffs + stretched ejecta).
    private void EmitTouchdownDustWave(Vector3 groundWorldPos, Vector3 normal)
    {
        if (Datum.origin == null) return;
        Vector3 n = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
        Vector3 tangent = Vector3.ProjectOnPlane(Vector3.forward, n);
        if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.right;
        tangent.Normalize();
        Vector3 binorm = Vector3.Cross(n, tangent);

        const int WaveCount = 56;
        for (int i = 0; i < WaveCount; i++)
        {
            float a = (i / (float)WaveCount) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.08f, 0.08f);
            Vector3 radial = tangent * Mathf.Cos(a) + binorm * Mathf.Sin(a);
            Vector3 p = groundWorldPos + radial * UnityEngine.Random.Range(9.0f, 14.0f) + n * UnityEngine.Random.Range(0.25f, 1.4f);
            if (wakeSmokePs != null)
            {
                Color soil = Color.Lerp(
                    new Color(0.36f, 0.32f, 0.27f, 0.48f),
                    new Color(0.56f, 0.50f, 0.41f, 0.58f),
                    UnityEngine.Random.value);
                wakeSmokePs.Emit(new ParticleSystem.EmitParams
                {
                    position = ToSim(p),
                    velocity = radial * UnityEngine.Random.Range(36f, 74f) + n * UnityEngine.Random.Range(3.5f, 9.0f),
                    startSize = UnityEngine.Random.Range(5.5f, 9.8f),
                    startLifetime = UnityEngine.Random.Range(1.3f, 2.2f),
                    startColor = soil,
                }, 1);
            }
            if (sparkPs != null)
            {
                sparkPs.Emit(new ParticleSystem.EmitParams
                {
                    position = ToSim(p),
                    velocity = radial * UnityEngine.Random.Range(40f, 80f) + n * UnityEngine.Random.Range(3.5f, 11.5f),
                    startSize = UnityEngine.Random.Range(0.28f, 0.52f),
                    startLifetime = UnityEngine.Random.Range(0.12f, 0.24f),
                    startColor = (i % 2 == 0)
                        ? new Color(1.0f, 0.72f, 0.24f, 0.98f)
                        : new Color(0.48f, 0.42f, 0.32f, 0.80f),
                }, 1);
            }
        }
    }

    private void BurstBoltSparks(Vector3 worldPos, int count)
    {
        if (sparkPs == null || Datum.origin == null) return;
        Vector3 sim = ToSim(worldPos);
        for (int i = 0; i < count; i++)
        {
            sparkPs.Emit(new ParticleSystem.EmitParams
            {
                position = sim + UnityEngine.Random.insideUnitSphere * 0.85f,
                velocity = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(16f, 42f),
                startSize = UnityEngine.Random.Range(0.20f, 0.38f),
                startLifetime = UnityEngine.Random.Range(0.22f, 0.44f),
                startColor = new Color(1.0f, 0.88f, 0.42f, 1.0f),
            }, 1);
        }
    }

    private void UpdateAudioLoops(float dt, in Od14DescentState state)
    {
        DriveLoop(plasmaAudio, state.Plasma01 * 0.88f, Mathf.Lerp(0.75f, 1.38f, state.Plasma01), dt);
        float aeroLv = state.Phase == Od14Phase.AeroBrake ? Mathf.Clamp01(0.45f + 0.55f * (state.SpeedMs / 520f)) : 0f;
        DriveLoop(aeroAudio, aeroLv * 0.65f, Mathf.Lerp(0.78f, 1.50f, state.SpeedMs / 540f), dt);
        DriveLoop(rocketAudio, state.RetroThrottle01 * 0.95f, Mathf.Lerp(0.84f, 1.18f, state.RetroThrottle01), dt);
    }

    private static void DriveLoop(AudioSource src, float targetVol, float targetPitch, float dt)
    {
        if (src == null || src.clip == null) return;
        if (targetVol > 0.03f)
        {
            if (!src.isPlaying) src.Play();
            src.volume = Mathf.Lerp(src.volume, targetVol, Mathf.Clamp01(dt * 9f));
            src.pitch = Mathf.Lerp(src.pitch, targetPitch, Mathf.Clamp01(dt * 6f));
        }
        else if (src.isPlaying)
        {
            src.volume = Mathf.Lerp(src.volume, 0f, Mathf.Clamp01(dt * 12f));
            if (src.volume < 0.01f) src.Stop();
        }
    }

    private void StopLoops()
    {
        if (plasmaAudio != null && plasmaAudio.isPlaying) plasmaAudio.Stop();
        if (aeroAudio != null && aeroAudio.isPlaying) aeroAudio.Stop();
        if (rocketAudio != null && rocketAudio.isPlaying) rocketAudio.Stop();
    }

    private void ClearFinTrails()
    {
        for (int i = 0; i < finTrails.Length; i++)
        {
            TrailRenderer tr = finTrails[i];
            if (tr == null) continue;
            tr.emitting = false;
            tr.Clear();
        }
    }

    private void BuildBowShock(int layer)
    {
        var group = new GameObject("OD14_BowShock") { layer = layer };
        group.transform.SetParent(fxRoot, false);
        group.transform.localPosition = new Vector3(0f, -2.65f, 0f);
        bowGroup = group.transform;

        bowCoreB = new MaterialPropertyBlock();
        tpsEmberB = new MaterialPropertyBlock();
        bowShockB = new MaterialPropertyBlock();
        ionHaloB = new MaterialPropertyBlock();
        slipstreamB = new MaterialPropertyBlock();
        flameCardsB = new MaterialPropertyBlock();

        bowCoreR = AddFxMesh(bowGroup, "ConformalCap", bowCapMesh, plasmaCoreMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
        // Sits cleanly 3-7 cm below flat octagonal SHIELD_APEX_Z=0.900 (y=-3.30 m) so zero plane-clipping ring or corner ears appear.
        tpsEmberR = AddFxMesh(fxRoot, "OD14_TpsEmber", tpsEmberMesh, tpsEmberMat, layer, new Vector3(0f, -3.33f, 0f), Quaternion.identity, Vector3.one);
        bowShockR = AddFxMesh(bowGroup, "DetachedShock", bowShockMesh, plasmaSheathMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
        ionHaloR = AddFxMesh(bowGroup, "IonHalo", ionHaloMesh, plasmaIonMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
        slipstreamR = AddFxMesh(bowGroup, "Slipstream", slipstreamMesh, plasmaOuterMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
        flameCardsR = AddFxMesh(bowGroup, "FlameCards", flameCardsMesh, plasmaSheathMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
    }

    private void BuildRingsAndFlash(int layer)
    {
        shockRingB = new MaterialPropertyBlock();
        shockRingR = AddFxMesh(fxRoot, "OD14_ShockRing", ringMesh, plasmaOuterMat, layer, new Vector3(0f, -2.95f, 0f), Quaternion.identity, Vector3.one);
        shockRingT = shockRingR != null ? shockRingR.transform : null;

        groundRingB = new MaterialPropertyBlock();
        Transform worldParent = Datum.origin != null ? Datum.origin : fxRoot;
        groundRingR = AddFxMesh(worldParent, "OD14_GroundRing", ringMesh, dustRingMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
        groundRingT = groundRingR != null ? groundRingR.transform : null;

        mecoB = new MaterialPropertyBlock();
        mecoFlashR = AddFxMesh(fxRoot, "OD14_MecoFlash", ringMesh, plasmaCoreMat, layer, new Vector3(0f, -3.1f, 0f), Quaternion.Euler(90f, 0f, 0f), Vector3.one);
        mecoFlashT = mecoFlashR != null ? mecoFlashR.transform : null;
    }

    private void BuildPlumes(int layer, Transform artRoot, IList<Transform> nozzleAnchors)
    {
        var list = new List<PlumeVisual>(Od14DescentDomain.RetroNozzleCount);
        float cantRad = Od14DescentDomain.RetroCantDeg * Mathf.Deg2Rad;
        float sinCant = Mathf.Sin(cantRad);
        float cosCant = Mathf.Cos(cantRad);

        if (nozzleAnchors != null && nozzleAnchors.Count > 0)
        {
            for (int i = 0; i < nozzleAnchors.Count; i++)
            {
                Transform a = nozzleAnchors[i];
                if (a == null) continue;
                Vector3 localInArt = artRoot != null ? artRoot.InverseTransformPoint(a.position) : a.localPosition;
                Vector3 cardinal = Mathf.Abs(localInArt.z) >= Mathf.Abs(localInArt.x)
                    ? new Vector3(0f, 0f, localInArt.z >= 0f ? 1f : -1f)
                    : new Vector3(localInArt.x >= 0f ? 1f : -1f, 0f, 0f);
                Vector3 exhaustDir = (cardinal * sinCant + Vector3.down * cosCant).normalized;
                Quaternion cantRot = Quaternion.FromToRotation(Vector3.down, exhaustDir);
                list.Add(BuildSinglePlume(a, "OD14_Plume_" + i, layer, Vector3.zero, cantRot, exhaustDir));
            }
        }
        else
        {
            float localY = Od14DescentDomain.RetroPodHeightBlenderM - Od14DescentDomain.RideHeightM;
            int idx = 0;
            for (int p = 0; p < 4; p++)
            {
                float azDeg = p * 90f;
                Quaternion azRot = Quaternion.Euler(0f, azDeg, 0f);
                Vector3 radial = azRot * Vector3.forward;
                Vector3 tangent = azRot * Vector3.right;
                Vector3 exhaustDir = (radial * sinCant + Vector3.down * cosCant).normalized;
                Quaternion cantRot = Quaternion.FromToRotation(Vector3.down, exhaustDir);
                float twinOffset = p == 0 ? Od14DescentDomain.RetroForeTwinOffsetM : Od14DescentDomain.RetroTwinOffsetM;
                for (int pair = -1; pair <= 1; pair += 2)
                {
                    Vector3 localPos = radial * Od14DescentDomain.RetroPodRadiusM +
                                       tangent * (pair * twinOffset) +
                                       Vector3.up * localY;
                    list.Add(BuildSinglePlume(artRoot, "OD14_Plume_" + (idx++), layer, localPos, cantRot, exhaustDir));
                }
            }
        }
        plumes = list.ToArray();
    }

    private static PlumeVisual BuildSinglePlume(Transform parent, string name, int layer, Vector3 localPos, Quaternion localRot, Vector3 localDir)
    {
        var root = new GameObject(name) { layer = layer };
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = localRot;

        MeshRenderer outerR = AddFxMesh(root.transform, "Outer", plumeConeMesh, plumeOuterMat, layer, new Vector3(0f, 0.12f, 0f), Quaternion.identity, Vector3.one);
        MeshRenderer coreR = AddFxMesh(root.transform, "Core", plumeConeMesh, plumeCoreMat, layer, new Vector3(0f, 0.12f, 0f), Quaternion.identity, Vector3.one);
        MeshRenderer throatR = AddFxMesh(root.transform, "ThroatGlow", throatDiscMesh, diamondMat, layer, new Vector3(0f, 0.14f, 0f), Quaternion.identity, Vector3.one);

        var diamonds = new Transform[DiamondsPerPlume];
        var diamondRs = new MeshRenderer[DiamondsPerPlume];
        for (int d = 0; d < DiamondsPerPlume; d++)
        {
            MeshRenderer dr = AddFxMesh(root.transform, "Diamond_" + d, diamondMesh, diamondMat, layer, Vector3.zero, Quaternion.identity, Vector3.one);
            diamondRs[d] = dr;
            diamonds[d] = dr != null ? dr.transform : null;
        }

        return new PlumeVisual
        {
            Root = root.transform,
            OuterPivot = outerR != null ? outerR.transform : null,
            CorePivot = coreR != null ? coreR.transform : null,
            OuterRenderer = outerR,
            CoreRenderer = coreR,
            ThroatRenderer = throatR,
            Diamonds = diamonds,
            DiamondRenderers = diamondRs,
            OuterBlock = new MaterialPropertyBlock(),
            CoreBlock = new MaterialPropertyBlock(),
            ThroatBlock = new MaterialPropertyBlock(),
            DiamondBlock = new MaterialPropertyBlock(),
            NozzleLocalDir = localDir,
        };
    }

    private void BuildCryoCones(int layer)
    {
        if (cryoConeMesh == null || cryoJetMat == null)
        {
            cryoCones = Array.Empty<MeshRenderer>();
            return;
        }
        cryoConeB = new MaterialPropertyBlock();
        float localY = Od14DescentDomain.RetroPodHeightBlenderM - Od14DescentDomain.RideHeightM;
        Vector3[] cardinals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
        cryoCones = new MeshRenderer[cardinals.Length];
        for (int i = 0; i < cardinals.Length; i++)
        {
            Vector3 d = cardinals[i];
            cryoCones[i] = AddFxMesh(fxRoot, "OD14_CryoJet_" + i, cryoConeMesh, cryoJetMat, layer,
                d * (Od14DescentDomain.RetroPodRadiusM + 0.55f) + Vector3.up * localY,
                Quaternion.LookRotation(d, Vector3.up),
                new Vector3(1.25f, 1.25f, 8.8f));
        }
    }

    private void SetCryoCones(bool show, float alpha)
    {
        for (int i = 0; i < cryoCones.Length; i++)
            SetMeshGlow(cryoCones[i], cryoConeB, show && alpha > 0.02f, Hdr(new Color(0.95f, 0.99f, 1.0f, alpha), 1.25f));
    }

    private void BuildFinTrails(Transform podRoot, int layer)
    {
        if (finTransforms.Length == 0 || finTrailMat == null)
        {
            finTrails = Array.Empty<TrailRenderer>();
            return;
        }
        var list = new List<TrailRenderer>(finTransforms.Length);
        for (int i = 0; i < finTransforms.Length; i++)
        {
            Transform fin = finTransforms[i];
            if (fin == null) continue;
            Vector3 localTip = FindFinOuterTipLocal(fin, podRoot);
            var go = new GameObject("OD14_FinTrail_" + i) { layer = layer };
            go.transform.SetParent(fin, false);
            go.transform.localPosition = localTip;
            var tr = go.AddComponent<TrailRenderer>();
            tr.time = 0.15f;
            tr.widthMultiplier = 1f;
            tr.widthCurve = AnimationCurve.Linear(0f, 0.24f, 1f, 1.35f);
            tr.minVertexDistance = 0.60f;
            tr.sharedMaterial = finTrailMat;
            tr.textureMode = LineTextureMode.Stretch;
            tr.alignment = LineAlignment.View;
            tr.numCornerVertices = 2;
            tr.numCapVertices = 2;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.95f, 0.98f, 1.0f), 0f), new GradientColorKey(new Color(0.95f, 0.98f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0.26f, 0f), new GradientAlphaKey(0.10f, 0.40f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = grad;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.emitting = false;
            list.Add(tr);
            Debug.Log($"[OD14Fx] FinTrail[{i}] on {fin.name} localTip={localTip}");
        }
        finTrails = list.ToArray();
    }

    private static Vector3 FindFinOuterTipLocal(Transform fin, Transform podRoot)
    {
        // Use mesh-local bounds (not world AABB) so pitched rotations never inflate the outer tip offset.
        MeshFilter[] filters = fin.GetComponentsInChildren<MeshFilter>(true);
        float maxDistSq = -1f;
        var corners = new List<Vector3>(32);
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter mf = filters[i];
            if (mf == null || mf.sharedMesh == null) continue;
            Bounds b = mf.sharedMesh.bounds;
            Vector3 c = b.center, e = b.extents;
            Transform t = mf.transform;
            for (int m = 0; m < 8; m++)
            {
                Vector3 localCorner = new Vector3(
                    c.x + ((m & 1) != 0 ? e.x : -e.x),
                    c.y + ((m & 2) != 0 ? e.y : -e.y),
                    c.z + ((m & 4) != 0 ? e.z : -e.z));
                Vector3 inFin = fin.InverseTransformPoint(t.TransformPoint(localCorner));
                corners.Add(inFin);
                float dSq = inFin.sqrMagnitude;
                if (dSq > maxDistSq) maxDistSq = dSq;
            }
        }
        if (maxDistSq <= 0.04f)
            return new Vector3(0f, 2.0f, 0f);

        float cutoff = Mathf.Sqrt(maxDistSq) - 0.18f;
        float cutoffSq = cutoff * cutoff;
        Vector3 sum = Vector3.zero;
        int n = 0;
        for (int i = 0; i < corners.Count; i++)
        {
            if (corners[i].sqrMagnitude >= cutoffSq)
            {
                sum += corners[i];
                n++;
            }
        }
        Vector3 tip = n > 0 ? sum / n : new Vector3(0f, 2.0f, 0f);
        return Vector3.ClampMagnitude(tip, 3.2f);
    }

    private void BuildParticles(int layer)
    {
        if (Datum.origin == null) return;
        Material smoke = SmokeFx.Puff;
        if (emberMat != null)
        {
            var wakeGrad = new Gradient();
            wakeGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.96f, 0.74f), 0f),
                    new GradientColorKey(new Color(1.0f, 0.50f, 0.08f), 0.28f),
                    new GradientColorKey(new Color(0.76f, 0.12f, 0.03f), 0.70f),
                    new GradientColorKey(new Color(0.32f, 0.04f, 0.02f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0.88f, 0f),
                    new GradientAlphaKey(0.78f, 0.35f),
                    new GradientAlphaKey(0.32f, 0.75f),
                    new GradientAlphaKey(0f, 1f),
                });
            wakePlasmaPs = MakeWorldEmitter("OD14_WakePlasma", layer, emberMat, 640, 0f, 0.95f, 1.55f,
                ParticleSystemRenderMode.Stretch, 2.0f, 0.012f, 1.25f, wakeGrad);

            emberPs = MakeWorldEmitter("OD14_Embers", layer, emberMat, 1200, 0.06f, 1.0f, 0.35f,
                ParticleSystemRenderMode.Stretch, 3.8f, 0.020f, 1.4f, MakeAlphaGrad(1.0f, 1.0f, 0.65f));
            sparkPs = MakeWorldEmitter("OD14_Sparks", layer, emberMat, 560, 0.55f, 1.0f, 0.30f,
                ParticleSystemRenderMode.Stretch, 2.0f, 0.015f, 0.8f, MakeAlphaGrad(0.98f));
        }
        if (smoke != null)
        {
            ablationContrailPs = MakeWorldEmitter("OD14_AblationContrail", layer, smoke, 2400, 0.01f, 0.85f, 1.45f,
                ParticleSystemRenderMode.Billboard, 1f, 0f, 0.45f, MakeAlphaGrad(0.55f, 1.0f, 0.68f));
            wakeSmokePs = MakeWorldEmitter("OD14_GroundDust", layer, smoke, 960, 0.03f, 0.85f, 1.95f,
                ParticleSystemRenderMode.Billboard, 1f, 0f, 0.38f, MakeAlphaGrad(0.55f, 0.95f, 0.58f));
        }
        if (finTrailMat != null)
        {
            vaporWispPs = MakeWorldEmitter("OD14_VaporWisps", layer, finTrailMat, 160, 0f, 0.75f, 1.35f,
                ParticleSystemRenderMode.Stretch, 1.1f, 0.006f, 0.18f, MakeAlphaGrad(0.55f, 0.85f, 0.35f));
        }
    }

    private void BuildLights(Transform mastTop)
    {
        bowLight = AddPointLight(fxRoot, "OD14_BowLight", new Color(1.0f, 0.62f, 0.24f), 750f, 0f);
        bowLight.transform.localPosition = new Vector3(0f, -3.8f, 0f);
        // Placed well below the TPS heatshield so it never casts a bright spotlight dot dead-center underside.
        retroLight = AddPointLight(fxRoot, "OD14_RetroLight", new Color(1.0f, 0.48f, 0.12f), 560f, 0f);
        retroLight.transform.localPosition = new Vector3(0f, -12.0f, 0f);

        Transform parent = Datum.origin != null ? Datum.origin : fxRoot;
        groundBounceLight = AddPointLight(parent, "OD14_GroundBounce", new Color(1.0f, 0.52f, 0.16f), 360f, 0f);

        beaconLight = AddPointLight(mastTop, "OD14_Beacon", new Color(1.0f, 0.65f, 0.18f), 30f, 0f);
        beaconLight.transform.localPosition = Vector3.up * 0.8f;

        hangarLight = AddPointLight(fxRoot, "OD14_HangarLight", new Color(1.0f, 0.62f, 0.22f), 16f, 0f);
        hangarLight.transform.localPosition = new Vector3(0f, -1.05f, 0f);
    }

    private void BuildAudio()
    {
        plasmaAudio = AddAudio(plasmaLoopClip, 120f, 14000f, true, 90);
        aeroAudio = AddAudio(aeroLoopClip, 80f, 9500f, true, 95);
        rocketAudio = AddAudio(rocketLoopClip, 110f, 12000f, true, 88);
        oneShotAudio = AddAudio(null, 75f, 10000f, false, 85);
    }

    private AudioSource AddAudio(AudioClip clip, float minDist, float maxDist, bool loop, int priority)
    {
        AudioSource src = gameObject.AddComponent<AudioSource>();
        AvAudioSynth.Configure3D(src, minDist, maxDist, loop, priority);
        src.clip = clip;
        src.volume = 0f;
        AudioKit.Route(src, AudioMixerKind.Effects);
        return src;
    }

    private static MeshRenderer AddFxMesh(Transform parent, string name, Mesh mesh, Material mat, int layer, Vector3 localPos, Quaternion localRot, Vector3 localScale)
    {
        if (parent == null || mesh == null || mat == null) return null;
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.enabled = false;
        return mr;
    }

    private static Light AddPointLight(Transform parent, string name, Color color, float range, float intensity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Light l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.range = range;
        l.intensity = intensity;
        l.shadows = LightShadows.None;
        l.enabled = intensity > 0f;
        return l;
    }

    private static Gradient MakeAlphaGrad(float a0, float aPeak = 1f, float aMid = 0.55f)
    {
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(a0, 0f), new GradientAlphaKey(aPeak, 0.08f), new GradientAlphaKey(aMid, 0.55f), new GradientAlphaKey(0f, 1f) });
        return grad;
    }

    private static ParticleSystem MakeWorldEmitter(
        string name,
        int layer,
        Material mat,
        int maxParticles,
        float gravity,
        float growFrom,
        float growTo,
        ParticleSystemRenderMode renderMode,
        float lengthScale,
        float velocityScale,
        float maxParticleSize,
        Gradient colorGrad)
    {
        var go = new GameObject(name) { layer = layer };
        go.SetActive(false);
        go.transform.SetParent(Datum.origin, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.gravityModifier = gravity;
        var em = ps.emission;
        em.enabled = false;
        var sh = ps.shape;
        sh.enabled = false;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = colorGrad;
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, growFrom, 1f, growTo));
        ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
        if (mat == SmokeFx.Puff)
            SmokeFx.Bind(r, mat);
        else
            r.sharedMaterial = mat;
        r.renderMode = renderMode;
        if (renderMode == ParticleSystemRenderMode.Stretch)
        {
            r.lengthScale = lengthScale;
            r.velocityScale = velocityScale;
            r.cameraVelocityScale = 0f;
        }
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.maxParticleSize = maxParticleSize;
        go.SetActive(true);
        ps.Play();
        return ps;
    }

    private static float Smooth01(float edge0, float edge1, float x)
    {
        float u = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return u * u * (3f - 2f * u);
    }

    private static Color Hdr(Color c, float boost) => new Color(c.r * boost, c.g * boost, c.b * boost, c.a);

    private static void SetEnabled(MeshRenderer mr, bool on)
    {
        if (mr != null && mr.enabled != on) mr.enabled = on;
    }

    private static void SetLightEnabled(Light l, bool on)
    {
        if (l != null && l.enabled != on) l.enabled = on;
    }

    private static void SetBlockColor(MaterialPropertyBlock block, Color color)
    {
        if (block == null) return;
        block.SetColor(ShaderIds.BaseColor, color);
        block.SetColor(ShaderIds.Color, color);
    }

    private static void SetMeshGlow(MeshRenderer mr, MaterialPropertyBlock block, bool show, Color color)
    {
        if (mr == null || block == null) return;
        if (mr.enabled != show) mr.enabled = show;
        if (!show) return;
        SetBlockColor(block, color);
        mr.SetPropertyBlock(block);
    }

    private static void SetTexOffset(Material mat, Vector2 offset)
    {
        if (mat == null) return;
        if (mat.HasProperty(ShaderIds.BaseMap)) mat.SetTextureOffset(ShaderIds.BaseMap, offset);
        if (mat.HasProperty(ShaderIds.MainTex)) mat.SetTextureOffset(ShaderIds.MainTex, offset);
    }

    private static void ClearPs(ParticleSystem ps)
    {
        if (ps != null) ps.Clear();
    }

    private static void CopyTransforms(IList<Transform> src, out Transform[] dst)
    {
        if (src == null || src.Count == 0)
        {
            dst = Array.Empty<Transform>();
            return;
        }
        dst = new Transform[src.Count];
        for (int i = 0; i < src.Count; i++) dst[i] = src[i];
    }

    private static Vector3 ToSim(Vector3 world) => Datum.origin != null ? Datum.origin.InverseTransformPoint(world) : world;

    private static void EmitContactDust(Vector3 worldPos, int count, float startSize, float speed)
    {
        ParticleEffectManager mgr = ParticleEffectManager.i;
        if (mgr == null) return;
        if (contactDustId == -2) contactDustId = mgr.GetSystemID("ContactDust");
        if (contactDustId < 0) return;
        mgr.EmitParticles(contactDustId, count, worldPos.ToGlobalPosition(), Vector3.up * 0.45f, 0.72f, 1.0f, 0.36f, startSize, 0.30f, speed, 0.50f, 0.24f);
    }

    private static void StampScorch(Vector3 ground, Vector3 normal, float size)
    {
        bool hasPrefab = GameAssets.i != null && GameAssets.i.scorchMarkDecal != null;
        if (!scorchLogged)
        {
            scorchLogged = true;
            DecalProjector sample = hasPrefab ? GameAssets.i.scorchMarkDecal.GetComponent<DecalProjector>() : null;
            Debug.Log($"[OD14Fx] StampScorch datum={(Datum.origin != null)} prefab={hasPrefab} " +
                      $"mask={(sample != null ? sample.renderingLayerMask.ToString() : "null")} " +
                      $"size={size:0.0} pos={ground}");
        }
        if (Datum.origin == null || !hasPrefab) return;

        // Stack 3 concentric decals (42 m / 26 m / 16 m) rotated cleanly so the charred crater reads unmistakably on sunlit terrain.
        // Clamp top strictly below hull floor (+0.18 m -> -1.02 m) and preserve native renderingLayerMask (zero hull/ramp smears).
        const float Depth = 1.20f;
        Vector3 n = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
        Vector3 center = ground - n * 0.42f;
        Vector3 upHint = Vector3.ProjectOnPlane(Vector3.forward, n);
        if (upHint.sqrMagnitude < 1e-4f) upHint = Vector3.ProjectOnPlane(Vector3.right, n);

        float[] scales = { 1.0f, 0.62f, 0.38f };
        for (int s = 0; s < scales.Length; s++)
        {
            GameObject mark;
            if (scorches.Count < MaxScorches)
            {
                mark = Object.Instantiate(GameAssets.i.scorchMarkDecal, Datum.origin, false);
                mark.name = "BoscaliSummer.Od14Scorch";
                scorches.Add(mark);
            }
            else
            {
                mark = scorches[scorchHead];
                scorchHead = (scorchHead + 1) % scorches.Count;
            }
            if (mark == null) continue;
            mark.SetActive(true);
            if (!mark.TryGetComponent(out DecalProjector proj)) continue;
            mark.transform.SetPositionAndRotation(center,
                Quaternion.AngleAxis(s * 120f + UnityEngine.Random.Range(0f, 40f), n) * Quaternion.LookRotation(-n, upHint));
            proj.pivot = Vector3.zero;
            float d = size * scales[s];
            proj.size = new Vector3(d, d, Depth);
            proj.startAngleFade = 60f;
            proj.endAngleFade = 85f;
            proj.fadeFactor = 1f;
            proj.drawDistance = 6000f;
        }
    }

    private static void EnsureSharedAssets()
    {
        if (sharedAttempted) return;
        sharedAttempted = true;

        bowCapMesh = BuildBowCapMesh(32, 10, 7.0f, 1.30f, 1.45f);
        // Flat 8-seg octagon aligned to +/-X/+/-Z (r_corner=5.55 < 5.737 m, flat=5.13 < 5.30 m) with 4 cm camber.
        tpsEmberMesh = BuildBowCapMesh(8, 8, 5.55f, 0.04f, 0.0f, downward: true, angleOffsetRad: Mathf.PI / 8f);
        bowShockMesh = BuildBowShockMesh(48, 16, 7.2f, 8.1f, 13.0f, 2.35f, 0.45f);
        ionHaloMesh = BuildBowShockMesh(40, 12, 7.65f, 8.40f, 5.1f, 2.58f, 0.42f);
        slipstreamMesh = BuildSlipstreamMesh(36, 18, 6.6f, 0.8f, 56.0f, 0.14f);
        flameCardsMesh = BuildFlameCardsMesh(4, 18, 6.5f, 2.85f, 42.0f, 0.14f);
        plumeConeMesh = BuildPlumeConeMesh(20, 8);
        cryoConeMesh = BuildCryoConeMesh(16, 6);
        throatDiscMesh = BuildBowCapMesh(12, 2, 0.36f, 0.02f, 0f, downward: true);
        diamondMesh = BuildDiamondMesh(8);
        ringMesh = BuildRingMesh(40, 0.78f, 1.0f);

        bowDishTex = BuildBowDishTex(128);
        tpsTileEmberTex = BuildTpsTileEmberTex(128);
        sheathFilamentTex = BuildFilamentTex("OD14_SheathFilaments", 256, ionMode: false);
        ionHaloTex = BuildFilamentTex("OD14_IonHalo", 256, ionMode: true);
        rocketPlumeTex = BuildRocketPlumeTex("OD14_RocketPlume", 256);
        cryoConeTex = BuildCryoConeTex("OD14_CryoConeTex", 128);
        emberStreakTex = BuildEmberStreakTex(64);
        trailRibbonTex = BuildTrailRibbonTex(64);
        glowTex = BuildRadialTex(64);

        // Use deterministic URP/Particles/Unlit (same shader SmokeFx.Make uses) for predictable HDR color & alpha.
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!MaterialPool.IsUsable(shader)) shader = Shader.Find("Particles/Standard Unlit");
        if (!MaterialPool.IsUsable(shader)) shader = Shader.Find("Sprites/Default");

        if (MaterialPool.IsUsable(shader))
        {
            plasmaCoreMat = MakeAdditiveMat(PlasmaCoreMatKey, shader, bowDishTex, new Color(1.0f, 0.72f, 0.22f, 0.96f));
            tpsEmberMat = MakeAlphaMat(TpsEmberMatKey, shader, tpsTileEmberTex, new Color(0.95f, 0.16f, 0.02f, 0.78f));
            plasmaSheathMat = MakeAdditiveMat(PlasmaSheathMatKey, shader, sheathFilamentTex, new Color(1.0f, 0.38f, 0.02f, 0.96f));
            plasmaOuterMat = MakeAdditiveMat(PlasmaOuterMatKey, shader, sheathFilamentTex, new Color(1.0f, 0.42f, 0.04f, 0.42f));
            plasmaIonMat = MakeAdditiveMat(PlasmaIonMatKey, shader, ionHaloTex, new Color(1.0f, 0.92f, 0.65f, 0.16f));
            plumeOuterMat = MakeAlphaMat(PlumeOuterMatKey, shader, rocketPlumeTex, new Color(1.0f, 0.62f, 0.16f, 0.88f));
            plumeCoreMat = MakeAdditiveMat(PlumeCoreMatKey, shader, rocketPlumeTex, new Color(1.0f, 0.93f, 0.66f, 0.95f));
            diamondMat = MakeAdditiveMat(DiamondMatKey, shader, glowTex, new Color(1.0f, 0.97f, 0.82f, 1.0f));
            emberMat = MakeAdditiveMat(EmberMatKey, shader, emberStreakTex, new Color(2.4f, 1.85f, 0.95f, 1.0f));
            finTrailMat = MakeAlphaMat(FinTrailMatKey, shader, trailRibbonTex, new Color(0.95f, 0.98f, 1.0f, 1.0f));
            cryoJetMat = MakeAlphaMat(CryoJetMatKey, shader, cryoConeTex, new Color(0.92f, 0.97f, 1.0f, 1.0f));
            dustRingMat = MakeAlphaMat(DustRingMatKey, shader, glowTex, new Color(0.56f, 0.50f, 0.41f, 0.46f));
        }

        plasmaLoopClip = BuildNoiseLoopClip("OD14_PlasmaLoop", 1.4f, 0.085f, 74f, 0.34f, 0x14A1u);
        aeroLoopClip = BuildNoiseLoopClip("OD14_AeroLoop", 1.2f, 0.19f, 340f, 0.25f, 0x14B2u);
        rocketLoopClip = BuildNoiseLoopClip("OD14_RocketLoop", 1.5f, 0.065f, 58f, 0.42f, 0x14C3u);
        sonicBoomClip = BuildBoomClip("OD14_SonicBoom", 0.55f, 118f, 28f, 0.92f, 0x14D4u);
        touchdownClip = BuildBoomClip("OD14_Touchdown", 1.35f, 72f, 22f, 0.95f, 0x14E5u);
        boltSnapClip = BuildBoomClip("OD14_BoltSnap", 0.18f, 620f, 180f, 0.60f, 0x14F6u);
        hydraulicClip = BuildHydraulicClip("OD14_Hydraulic", 1.15f);
        cryoHissClip = BuildCryoHissClip("OD14_CryoHiss", 1.4f);
    }

    private static Material MakeAdditiveMat(string key, Shader shader, Texture2D tex, Color color)
    {
        Material m = MaterialPool.GetOrCreate(key, shader);
        MaterialPool.ConfigureTransparent(m, zWrite: false, srcBlend: BlendMode.SrcAlpha, dstBlend: BlendMode.One, cull: CullMode.Off);
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, tex);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, color);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, color);
        return m;
    }

    private static Material MakeAlphaMat(string key, Shader shader, Texture2D tex, Color color)
    {
        Material m = MaterialPool.GetOrCreate(key, shader);
        MaterialPool.ConfigureTransparent(m, zWrite: false, srcBlend: BlendMode.SrcAlpha, dstBlend: BlendMode.OneMinusSrcAlpha, cull: CullMode.Off);
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, tex);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, color);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, color);
        return m;
    }

    // Tight conformal spherical-paraboloid dish hugging the blunt heatshield (+Z apex, or -Y downward for TPS ember).
    private static Mesh BuildBowCapMesh(int segs, int rings, float radius, float depth, float apexZ, bool downward = false, float angleOffsetRad = 0f)
    {
        var verts = new Vector3[rings * segs + 1];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new List<int>(rings * segs * 6);

        verts[0] = downward ? new Vector3(0f, -depth, 0f) : new Vector3(0f, 0f, apexZ);
        uvs[0] = new Vector2(0.5f, 0.5f);
        colors[0] = downward ? new Color(1f, 1f, 1f, 1f) : new Color(1f, 0.98f, 0.88f, 1f);

        for (int r = 1; r <= rings; r++)
        {
            float v = (float)r / rings;
            float rad = radius * v;
            float dishDrop = depth * v * v;
            float alpha = downward ? (1f - Smooth01(0.50f, 1.0f, v)) : (1f - Smooth01(0.76f, 1.0f, v));
            Color c = downward
                ? new Color(1f, 1f, 1f, alpha)
                : Color.Lerp(new Color(1f, 0.96f, 0.82f, alpha), new Color(1f, 0.36f, 0.04f, alpha), Mathf.Pow(v, 0.85f));
            for (int s = 0; s < segs; s++)
            {
                float a = s * (Mathf.PI * 2f / segs) + angleOffsetRad;
                int idx = 1 + (r - 1) * segs + s;
                verts[idx] = downward
                    ? new Vector3(Mathf.Cos(a) * rad, -depth + dishDrop, Mathf.Sin(a) * rad)
                    : new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, apexZ - dishDrop);
                uvs[idx] = new Vector2(0.5f + Mathf.Cos(a) * v * 0.48f, 0.5f + Mathf.Sin(a) * v * 0.48f);
                colors[idx] = c;
            }
        }
        for (int s = 0; s < segs; s++)
        {
            int next = (s + 1) % segs;
            tris.Add(0); tris.Add(1 + s); tris.Add(1 + next);
        }
        for (int r = 1; r < rings; r++)
        {
            int rowA = 1 + (r - 1) * segs;
            int rowB = rowA + segs;
            for (int s = 0; s < segs; s++)
            {
                int next = (s + 1) % segs;
                tris.Add(rowA + s); tris.Add(rowB + s); tris.Add(rowB + next);
                tris.Add(rowA + s); tris.Add(rowB + next); tris.Add(rowA + next);
            }
        }
        var m = new Mesh
        {
            name = downward ? "BS_Od14TpsEmber" : "BS_Od14BowCap",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris.ToArray(),
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Detached hypersonic bow-shock crescent flaring around the shoulder with vertex-encoded thermal ramp & fade.
    private static Mesh BuildBowShockMesh(int segs, int rings, float shoulderR, float exitR, float length, float apexZ, float fadeOutStart = 0.45f)
    {
        var verts = new Vector3[rings * segs + 1];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new List<int>(rings * segs * 6);

        verts[0] = new Vector3(0f, 0f, apexZ);
        uvs[0] = new Vector2(0.5f, 0f);
        colors[0] = new Color(1.0f, 0.96f, 0.85f, 0.82f);

        for (int r = 1; r <= rings; r++)
        {
            float v = (float)r / rings;
            float rad = v <= 0.30f
                ? shoulderR * Mathf.Pow(v / 0.30f, 0.56f)
                : Mathf.Lerp(shoulderR, exitR, Mathf.Pow((v - 0.30f) / 0.70f, 0.82f));
            float z = apexZ - length * v;
            float fadeIn = Smooth01(0f, 0.08f, v);
            float fadeOut = 1f - Smooth01(fadeOutStart, 1.0f, v);
            float alpha = Mathf.Lerp(0.82f, 1.0f, fadeIn) * fadeOut;
            Color c = Color.Lerp(new Color(1.0f, 0.96f, 0.84f), new Color(1.0f, 0.36f, 0.05f), Mathf.Clamp01(v * 1.15f));
            c.a = alpha;
            for (int s = 0; s < segs; s++)
            {
                float a = s * (Mathf.PI * 2f / segs);
                int idx = 1 + (r - 1) * segs + s;
                verts[idx] = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, z);
                uvs[idx] = new Vector2((float)s / segs * 2f, v * 1.5f);
                colors[idx] = c;
            }
        }
        for (int s = 0; s < segs; s++)
        {
            int next = (s + 1) % segs;
            tris.Add(0); tris.Add(1 + s); tris.Add(1 + next);
        }
        for (int r = 1; r < rings; r++)
        {
            int rowA = 1 + (r - 1) * segs;
            int rowB = rowA + segs;
            for (int s = 0; s < segs; s++)
            {
                int next = (s + 1) % segs;
                tris.Add(rowA + s); tris.Add(rowB + s); tris.Add(rowB + next);
                tris.Add(rowA + s); tris.Add(rowB + next); tris.Add(rowA + next);
            }
        }
        var m = new Mesh
        {
            name = "BS_Od14BowShock",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris.ToArray(),
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Long 24 m ragged turbulent plasma slipstream cylinder tapering downstream from heatshield shoulder.
    private static Mesh BuildSlipstreamMesh(int segs, int rings, float startR, float endR, float length, float startZ)
    {
        var verts = new Vector3[(rings + 1) * (segs + 1)];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new List<int>(rings * segs * 6);

        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float baseRad = Mathf.Lerp(startR, endR, Mathf.Pow(v, 0.72f));
            float z = startZ - length * v;
            float alpha = Smooth01(0f, 0.08f, v) * Mathf.Pow(Mathf.Clamp01(1f - v), 2.2f);
            Color c = Color.Lerp(new Color(1.0f, 0.62f, 0.12f), new Color(0.76f, 0.18f, 0.02f), Mathf.Pow(v, 0.7f));
            c.a = alpha;
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * Mathf.PI * 2f;
                float ruffle = 1f + 0.08f * Mathf.Sin(a * 5f + v * 9f) * v;
                int idx = r * (segs + 1) + s;
                verts[idx] = new Vector3(Mathf.Cos(a) * baseRad * ruffle, Mathf.Sin(a) * baseRad * ruffle, z);
                uvs[idx] = new Vector2(u * 2f, v * 2.4f);
                colors[idx] = c;
            }
        }
        for (int r = 0; r < rings; r++)
        {
            int rowA = r * (segs + 1);
            int rowB = rowA + (segs + 1);
            for (int s = 0; s < segs; s++)
            {
                tris.Add(rowA + s); tris.Add(rowB + s); tris.Add(rowB + s + 1);
                tris.Add(rowA + s); tris.Add(rowB + s + 1); tris.Add(rowA + s + 1);
            }
        }
        var m = new Mesh
        {
            name = "BS_Od14Slipstream",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris.ToArray(),
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // 4 crossed feathered flame-tongue cards tapering smoothly from 0 at v=0 -> peak at v=0.14 -> 0 at v=0.78.
    private static Mesh BuildFlameCardsMesh(int cardCount, int segsAlong, float innerR, float maxW, float length, float startZ)
    {
        int stride = (segsAlong + 1) * 3;
        var verts = new Vector3[cardCount * stride];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new List<int>(cardCount * segsAlong * 12);

        for (int k = 0; k < cardCount; k++)
        {
            float ang = k * (Mathf.PI * 2f / cardCount) + Mathf.PI * 0.25f;
            Vector3 rad = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
            int vBase = k * stride;
            for (int i = 0; i <= segsAlong; i++)
            {
                float v = (float)i / segsAlong;
                float z = startZ - length * v;
                float flutter = 0.84f + 0.16f * Mathf.Sin(v * 14f + k * 1.9f);
                float env = v <= 0.14f
                    ? Smooth01(0f, 0.14f, v)
                    : (v >= 0.78f ? 0f : 1f - Smooth01(0.14f, 0.78f, v));
                float w = maxW * env * flutter;
                float rIn = Mathf.Lerp(innerR, 0.35f, v * 0.88f);
                float alpha = env;
                Color cCore = Color.Lerp(new Color(1.0f, 0.76f, 0.22f), new Color(0.82f, 0.22f, 0.02f), v);
                Color cEdge = new Color(cCore.r, cCore.g * 0.55f, 0f, 0f);
                cCore.a = alpha;
                int idx = vBase + i * 3;
                verts[idx] = rad * rIn + new Vector3(0f, 0f, z);
                verts[idx + 1] = rad * (rIn + w * 0.42f) + new Vector3(0f, 0f, z);
                verts[idx + 2] = rad * (rIn + w) + new Vector3(0f, 0f, z);
                uvs[idx] = new Vector2(0.05f + k * 0.23f, v * 2.2f);
                uvs[idx + 1] = new Vector2(0.25f + k * 0.23f, v * 2.2f);
                uvs[idx + 2] = new Vector2(0.45f + k * 0.23f, v * 2.2f);
                colors[idx] = cEdge;
                colors[idx + 1] = cCore;
                colors[idx + 2] = cEdge;
            }
            for (int i = 0; i < segsAlong; i++)
            {
                int a = vBase + i * 3;
                tris.Add(a); tris.Add(a + 3); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(a + 3); tris.Add(a + 4);
                tris.Add(a + 1); tris.Add(a + 4); tris.Add(a + 2);
                tris.Add(a + 2); tris.Add(a + 4); tris.Add(a + 5);
            }
        }
        var m = new Mesh
        {
            name = "BS_Od14FlameCards",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris.ToArray(),
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Realistic De Laval rocket flame spear: 0.24 (v=0) -> 0.58 (v=0.38) -> 0.22 (v=1.0), smooth tip fade from v=0.45.
    private static Mesh BuildPlumeConeMesh(int sides, int rings)
    {
        var verts = new Vector3[(rings + 1) * (sides + 1)];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new int[rings * sides * 6];
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float rad = v <= 0.38f
                ? Mathf.Lerp(0.24f, 0.58f, Mathf.Sin((v / 0.38f) * Mathf.PI * 0.5f))
                : Mathf.Lerp(0.58f, 0.22f, Mathf.Pow((v - 0.38f) / 0.62f, 0.85f));
            float alpha = v < 0.06f
                ? v / 0.06f
                : (v <= 0.45f ? 1.0f : Mathf.Pow(1f - Mathf.Clamp01((v - 0.45f) / 0.55f), 1.45f));
            Color c = new Color(1f, 1f, 1f, alpha);
            for (int i = 0; i <= sides; i++)
            {
                float u = (float)i / sides;
                float a = u * Mathf.PI * 2f;
                int idx = r * (sides + 1) + i;
                verts[idx] = new Vector3(Mathf.Cos(a) * rad, -v, Mathf.Sin(a) * rad);
                uvs[idx] = new Vector2(u * 2f, v * 2.0f);
                colors[idx] = c;
            }
        }
        int t = 0;
        for (int r = 0; r < rings; r++)
        {
            int rowA = r * (sides + 1);
            int rowB = rowA + (sides + 1);
            for (int i = 0; i < sides; i++)
            {
                tris[t++] = rowA + i; tris[t++] = rowA + i + 1; tris[t++] = rowB + i;
                tris[t++] = rowB + i; tris[t++] = rowA + i + 1; tris[t++] = rowB + i + 1;
            }
        }
        var m = new Mesh
        {
            name = "BS_Od14PlumeCone",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris,
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Tapering N2 cryo-vent jet cone extending along +Z (rad=0.12 m at nozzle -> 0.46 m at tip).
    private static Mesh BuildCryoConeMesh(int sides, int rings)
    {
        var verts = new Vector3[(rings + 1) * (sides + 1)];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new int[rings * sides * 6];
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float rad = Mathf.Lerp(0.14f, 0.58f, Mathf.Pow(v, 0.85f));
            float alpha = Smooth01(0f, 0.06f, v) * (1f - Smooth01(0.24f, 1.0f, v));
            Color c = new Color(1f, 1f, 1f, alpha);
            for (int i = 0; i <= sides; i++)
            {
                float u = (float)i / sides;
                float a = u * Mathf.PI * 2f;
                int idx = r * (sides + 1) + i;
                verts[idx] = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, v);
                uvs[idx] = new Vector2(u * 2f, v * 2.0f);
                colors[idx] = c;
            }
        }
        int t = 0;
        for (int r = 0; r < rings; r++)
        {
            int rowA = r * (sides + 1);
            int rowB = rowA + (sides + 1);
            for (int i = 0; i < sides; i++)
            {
                tris[t++] = rowA + i; tris[t++] = rowB + i; tris[t++] = rowA + i + 1;
                tris[t++] = rowB + i; tris[t++] = rowB + i + 1; tris[t++] = rowA + i + 1;
            }
        }
        var m = new Mesh
        {
            name = "BS_Od14CryoCone",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris,
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildDiamondMesh(int sides)
    {
        var verts = new Vector3[sides + 2];
        var uvs = new Vector2[verts.Length];
        var tris = new int[sides * 6];
        verts[0] = new Vector3(0f, 0.5f, 0f);
        verts[1] = new Vector3(0f, -0.5f, 0f);
        uvs[0] = uvs[1] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            verts[i + 2] = new Vector3(Mathf.Cos(a) * 0.5f, 0f, Mathf.Sin(a) * 0.5f);
            uvs[i + 2] = new Vector2(0.5f + Mathf.Cos(a) * 0.35f, 0.5f + Mathf.Sin(a) * 0.35f);
        }
        for (int i = 0; i < sides; i++)
        {
            int cur = i + 2;
            int nxt = ((i + 1) % sides) + 2;
            int t = i * 6;
            tris[t] = 0; tris[t + 1] = nxt; tris[t + 2] = cur;
            tris[t + 3] = 1; tris[t + 4] = cur; tris[t + 5] = nxt;
        }
        var m = new Mesh { name = "BS_Od14Diamond", hideFlags = HideFlags.HideAndDontSave, vertices = verts, uv = uvs, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Softly feathered 3-ring annulus (inner & outer vertex alpha = 0, peak crest at mid-ring).
    private static Mesh BuildRingMesh(int sides, float innerR, float outerR)
    {
        float midR = Mathf.Lerp(innerR, outerR, 0.42f);
        var verts = new Vector3[sides * 3];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new int[sides * 12];
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            float cx = Mathf.Cos(a), sy = Mathf.Sin(a);
            int v0 = i * 3;
            verts[v0] = new Vector3(cx * innerR, sy * innerR, 0f);
            verts[v0 + 1] = new Vector3(cx * midR, sy * midR, 0f);
            verts[v0 + 2] = new Vector3(cx * outerR, sy * outerR, 0f);
            uvs[v0] = new Vector2(0.5f + cx * 0.20f, 0.5f + sy * 0.20f);
            uvs[v0 + 1] = new Vector2(0.5f + cx * 0.30f, 0.5f + sy * 0.30f);
            uvs[v0 + 2] = new Vector2(0.5f + cx * 0.40f, 0.5f + sy * 0.40f);
            colors[v0] = new Color(1f, 1f, 1f, 0f);
            colors[v0 + 1] = new Color(1f, 1f, 1f, 1f);
            colors[v0 + 2] = new Color(1f, 1f, 1f, 0f);

            int nxt = ((i + 1) % sides) * 3;
            int t = i * 12;
            tris[t] = v0; tris[t + 1] = v0 + 1; tris[t + 2] = nxt;
            tris[t + 3] = nxt; tris[t + 4] = v0 + 1; tris[t + 5] = nxt + 1;
            tris[t + 6] = v0 + 1; tris[t + 7] = v0 + 2; tris[t + 8] = nxt + 1;
            tris[t + 9] = nxt + 1; tris[t + 10] = v0 + 2; tris[t + 11] = nxt + 2;
        }
        var m = new Mesh
        {
            name = "BS_Od14Ring",
            hideFlags = HideFlags.HideAndDontSave,
            vertices = verts, uv = uvs, colors = colors, triangles = tris,
        };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Texture2D BuildBowDishTex(int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
            { name = "OD14_BowDishTex", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float core = Mathf.Exp(-r * r * 3.8f);
                float lip = 0.55f * Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.22f, 2f));
                float a = Mathf.Clamp01((core + lip) * (1f - Smooth01(0.76f, 0.99f, r)));
                Color c = Color.Lerp(new Color(1f, 0.44f, 0.06f), new Color(1f, 0.98f, 0.86f), Mathf.Clamp01(core * 1.15f));
                px[y * res + x] = new Color(c.r, c.g, c.b, a);
            }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    private static Texture2D BuildTpsTileEmberTex(int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
            { name = "OD14_TpsTileTex", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                // Mottled ceramic TPS glow with subtle hex seams and wide feathered radial falloff (zero sticker ring!).
                float hx = u * 4.5f, hy = v * 4.5f;
                float q = hx * 0.666667f;
                float sHex = (-hx * 0.333333f + hy * 0.577350f);
                float rq = Mathf.Round(q), rs = Mathf.Round(sHex), rr = Mathf.Round(-q - sHex);
                float dq = Mathf.Abs(rq - q), ds = Mathf.Abs(rs - sHex), dr = Mathf.Abs(rr + q + sHex);
                if (dq > ds && dq > dr) rq = -rs - rr;
                else if (ds > dr) rs = -rq - rr;
                else rr = -rq - rs;
                float hexEdge = Mathf.Max(Mathf.Abs(q - rq), Mathf.Max(Mathf.Abs(sHex - rs), Mathf.Abs(-q - sHex - rr)));
                float seam = hexEdge > 0.42f ? 0.52f : 1.0f;
                float n = 0.52f + 0.48f * Mathf.PerlinNoise(u * 3.8f + 3f, v * 3.8f + 7f);
                float edge = 1f - Smooth01(0.52f, 0.96f, r);
                float a = Mathf.Clamp01(n * seam * edge);
                px[y * res + x] = new Color(1f, 1f, 1f, a);
            }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    // Periodic 256x256 seamless high-contrast longitudinal plasma-filament texture (Repeat in both U and V for scrolling).
    private static Texture2D BuildFilamentTex(string name, int res, bool ionMode)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            float vAng = (float)y / res * Mathf.PI * 2f;
            float cv = Mathf.Cos(vAng), sv = Mathf.Sin(vAng);
            for (int x = 0; x < res; x++)
            {
                float uAng = (float)x / res * Mathf.PI * 2f;
                float cu = Mathf.Cos(uAng), su = Mathf.Sin(uAng);
                // Domain warp ensures fiery streaks curl naturally while remaining 100% tile-seamless.
                float warp = Mathf.PerlinNoise(cu * 1.4f + 4.1f, su * 1.4f + cv * 0.6f + 2.3f) - 0.5f;
                float wAng = uAng + warp * 1.15f;
                float n1 = Mathf.PerlinNoise(Mathf.Cos(wAng) * 3.8f + 7f, Mathf.Sin(wAng) * 3.8f + sv * 0.9f + 7f);
                float n2 = Mathf.PerlinNoise(Mathf.Cos(wAng * 2f) * 2.6f + 13f, Mathf.Sin(wAng * 2f) * 2.6f + cv * 1.2f + 13f);
                float ridges = Mathf.Pow(Mathf.Abs(Mathf.Sin(wAng * (ionMode ? 5f : 8f) + n1 * 4.5f)), ionMode ? 3.0f : 2.8f);
                float fil = n1 * 0.44f + n2 * 0.28f + ridges * 0.60f;
                // Carve crisp dark troughs between roaring golden-orange tongues (zero flat pastel sheet!).
                float a = ionMode
                    ? Smooth01(0.46f, 0.94f, fil) * 0.65f
                    : Smooth01(0.46f, 0.88f, fil);
                float hot = Smooth01(0.60f, 1.0f, fil);
                Color c = ionMode
                    ? Color.Lerp(new Color(1.0f, 0.90f, 0.58f), new Color(1.0f, 0.98f, 0.86f), hot)
                    : Color.Lerp(new Color(1.0f, 0.36f, 0.02f), new Color(1.0f, 0.92f, 0.55f), hot);
                px[y * res + x] = new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
            }
        }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    // Periodic 256x256 seamless turbulent rocket-fire texture with Mach shear striations.
    private static Texture2D BuildRocketPlumeTex(string name, int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            float vAng = (float)y / res * Mathf.PI * 2f;
            float cv = Mathf.Cos(vAng), sv = Mathf.Sin(vAng);
            for (int x = 0; x < res; x++)
            {
                float uAng = (float)x / res * Mathf.PI * 2f;
                float cu = Mathf.Cos(uAng), su = Mathf.Sin(uAng);
                float shear = Mathf.PerlinNoise(cu * 4.5f + 5f, su * 4.5f + sv * 1.1f + 5f);
                float turb = Mathf.PerlinNoise(cu * 7.2f + 15f, su * 7.2f + cv * 1.8f + 15f);
                float band = 0.74f + 0.26f * Mathf.Sin(vAng * 5f + shear * 2.5f);
                float val = (shear * 0.55f + turb * 0.45f) * band;
                float a = Smooth01(0.08f, 0.52f, val);
                float hot = Smooth01(0.48f, 0.94f, val);
                Color c = Color.Lerp(new Color(1.0f, 0.56f, 0.12f), new Color(1.0f, 0.94f, 0.56f), hot);
                px[y * res + x] = new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
            }
        }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    // Periodic 128x128 seamless wispy white-blue pressurized N2 cryo-vent streak texture.
    private static Texture2D BuildCryoConeTex(string name, int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            float vAng = (float)y / res * Mathf.PI * 2f;
            float cv = Mathf.Cos(vAng), sv = Mathf.Sin(vAng);
            for (int x = 0; x < res; x++)
            {
                float uAng = (float)x / res * Mathf.PI * 2f;
                float cu = Mathf.Cos(uAng), su = Mathf.Sin(uAng);
                float s1 = Mathf.PerlinNoise(cu * 3.2f + 2f, su * 3.2f + sv * 0.8f + 9f);
                float s2 = Mathf.PerlinNoise(cu * 6.0f + 11f, su * 6.0f + cv * 1.4f + 4f);
                float a = Smooth01(0.28f, 0.78f, s1 * 0.6f + s2 * 0.4f);
                px[y * res + x] = new Color(0.95f, 0.98f, 1.0f, Mathf.Clamp01(a));
            }
        }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    private static Texture2D BuildEmberStreakTex(int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
            { name = "OD14_EmberStreakTex", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                // In Unity Stretch particles, U is the velocity/length axis and V is width:
                // keep V razor-tight and U smoothly elongated for crisp fiery spark streaks.
                float d2 = u * u * 2.4f + v * v * 18f;
                float a = Mathf.Exp(-d2) * (1f - Smooth01(0.75f, 1.0f, Mathf.Abs(u)));
                px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    private static Texture2D BuildTrailRibbonTex(int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
            { name = "OD14_TrailRibbonTex", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            float v = (y + 0.5f) / res * 2f - 1f;
            float cross = Mathf.Exp(-v * v * 3.0f) * (1f - Smooth01(0.75f, 1f, Mathf.Abs(v)));
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res;
                float headSoft = Smooth01(0f, 0.05f, u);
                float endFade = 1f - Smooth01(0.45f, 1f, u);
                px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(cross * headSoft * endFade));
            }
        }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    private static Texture2D BuildRadialTex(int res)
    {
        var t = new Texture2D(res, res, TextureFormat.RGBA32, false)
            { name = "OD14_GlowTex", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = (Mathf.Exp(-r * r * 5.2f) + 0.35f * Mathf.Exp(-r * 2.8f)) * (1f - Smooth01(0.75f, 1f, r));
                px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        t.SetPixels(px);
        t.Apply(false, true);
        return t;
    }

    private static AudioClip BuildNoiseLoopClip(string name, float durS, float lpAlpha, float humHz, float targetRms, uint seed)
    {
        int len = Mathf.Max(512, Mathf.RoundToInt(durS * SampleRate));
        var samples = new float[len];
        uint rng = seed;
        float lp = 0f, crackle = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / SampleRate;
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lp += (n - lp) * lpAlpha;
            if (AvAudioSynth.NextWhiteNoise(ref rng) > 0.96f) crackle = 0.8f;
            crackle *= 0.88f;
            float hum = Mathf.Sin(2f * Mathf.PI * humHz * t) * 0.20f + Mathf.Sin(2f * Mathf.PI * humHz * 1.97f * t) * 0.09f;
            samples[i] = lp * 0.78f + hum + crackle * 0.25f * n;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, targetRms);
        return AudioKit.CreateMonoClip(name, samples, SampleRate);
    }

    private static AudioClip BuildBoomClip(string name, float durS, float startHz, float endHz, float targetRms, uint seed)
    {
        int len = Mathf.Max(256, Mathf.RoundToInt(durS * SampleRate));
        var samples = new float[len];
        uint rng = seed;
        float phase = 0f, lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float u = (float)i / len;
            float env = Mathf.Pow(1f - u, 2.2f);
            phase += 2f * Mathf.PI * Mathf.Lerp(startHz, endHz, u) / SampleRate;
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lp += (n - lp) * 0.14f;
            samples[i] = (Mathf.Sin(phase) * 0.62f + lp * 0.72f) * env;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, targetRms);
        return AudioKit.CreateMonoClip(name, samples, SampleRate);
    }

    private static AudioClip BuildHydraulicClip(string name, float durS)
    {
        int len = Mathf.Max(256, Mathf.RoundToInt(durS * SampleRate));
        var samples = new float[len];
        uint rng = 0x1499u;
        float lp = 0f, hp = 0f;
        for (int i = 0; i < len; i++)
        {
            float u = (float)i / len;
            float env = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI);
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lp += (n - lp) * 0.25f;
            hp = n - lp;
            float whine = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(320f, 440f, u) * i / SampleRate) * 0.16f;
            samples[i] = (hp * 0.48f + whine) * env;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, 0.22f);
        return AudioKit.CreateMonoClip(name, samples, SampleRate);
    }

    private static AudioClip BuildCryoHissClip(string name, float durS)
    {
        int len = Mathf.Max(256, Mathf.RoundToInt(durS * SampleRate));
        var samples = new float[len];
        uint rng = 0x1477u;
        float lpHigh = 0f, lpLow = 0f;
        for (int i = 0; i < len; i++)
        {
            float u = (float)i / len;
            float env = Smooth01(0f, 0.04f, u) * Mathf.Pow(1f - u, 1.35f);
            float flutter = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 19f * i / SampleRate);
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lpHigh += (n - lpHigh) * 0.68f;
            lpLow += (n - lpLow) * 0.16f;
            float band = lpHigh - lpLow;
            samples[i] = band * env * flutter;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, 0.26f);
        return AudioKit.CreateMonoClip(name, samples, SampleRate);
    }

    private static void DestroyObj<T>(ref T obj) where T : Object
    {
        if (obj != null) Object.Destroy(obj);
        obj = null;
    }

    private static void DestroyPsHost(ref ParticleSystem ps)
    {
        if (ps != null) Object.Destroy(ps.gameObject);
        ps = null;
    }
}
