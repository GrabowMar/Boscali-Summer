using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// "The Fold" — procedural seeded extradimensional pocket placed far off-map via <see cref="PocketWarp.FarPocket"/>,
/// built from <see cref="FoldLayout"/> and <see cref="FoldMeshKit"/> with GPU-instanced architecture, 3 tiered Resonant
/// Anchors with pale-gold beacon beams and snapping horizon tethers, sawtooth 4-beat escalation (10 s Threshold Dread ->
/// Anchor 1 Spatial Shift -> Anchor 2 Anomaly Pulses -> Anchor 3 4 s Reality Unravel), and smooth boundary lensing.
/// </summary>
internal static class HellDimension
{
    private static readonly int SkyFractureId = Shader.PropertyToID("_Fracture");
    private static readonly int SkyIntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int SkyPhaseId = Shader.PropertyToID("_Phase");
    private static readonly int[] AnchorLightIds =
    {
        Shader.PropertyToID("_FoldAnchorLight0"),
        Shader.PropertyToID("_FoldAnchorLight1"),
        Shader.PropertyToID("_FoldAnchorLight2"),
    };

    private static readonly List<Unit> anchors = new List<Unit>(HellRules.Anchors);
    private static readonly List<Unit> guards = new List<Unit>(16);
    private const float AnchorHeartRadius = 26f;
    private static readonly List<GameObject> monumentRoots = new List<GameObject>(HellRules.Anchors);
    private static readonly List<Transform> anchorFinTransforms = new List<Transform>(HellRules.Anchors);
    private static readonly List<Transform> anchorCoreTransforms = new List<Transform>(HellRules.Anchors);
    private static readonly List<Transform> anchorShardTransforms = new List<Transform>(HellRules.Anchors);
    private static readonly List<GameObject> tetherObjects = new List<GameObject>(HellRules.Anchors);
    private static readonly List<LineRenderer> tetherLines = new List<LineRenderer>(HellRules.Anchors);
    private static readonly Vector3[] FoldTetherScratch = new Vector3[12];
    private static AnimationCurve foldTetherWidth;

    private static GameObject root, sky, ambientDustGo;
    private static Mesh skyMesh;
    private static Material skyMaterial;
    private static Gradient ambientDustGrad;
    private static HellGrowth.Handle growth;
    private static FoldLayoutData layout;
    private static ulong activeSeed;
    private static int activeResonanceTier = 3;

    private static Aircraft traveller;
    private static GlobalPosition pocketCenterGlobal;
    private static GlobalPosition returnAt;
    private static Quaternion returnHeading;

    private static float dreadEndAt;
    private static bool patrolsSpawned;
    private static float nextFeed, nextWarning;
    private static float unravelEndAt, unravelStartAt, nextUnravelPulse;
    private static int announcedBroken;

    // Anomaly Pulse state (activates after Anchor 2 shatters).
    private static float nextPulseAt, pulseTelegraphEndAt, pulseActiveEndAt;
    private static bool pulseTelegraphing, pulseActive, playerShieldedLastPulse;
    private static float anomalyDisturbance01;
    private static Vector3 skyLook;     // fracture, brightness, speed of the disc
    private static float skyPhase;
    private static float boundaryLensing01;
    private static Gradient shatterCyanGrad, shatterGoldGrad;

    internal static bool Inside { get; private set; }
    internal static bool Built => root != null;
    internal static GlobalPosition Center => root != null ? root.transform.position.ToGlobalPosition() : pocketCenterGlobal;
    internal static bool Collapsing => unravelEndAt > 0f;
    internal static float Unravel01 => unravelEndAt > 0f
        ? Mathf.Clamp01((Time.time - unravelStartAt) / HellRules.RealityUnravelSeconds)
        : 0f;

    internal static FoldLayoutData Layout => layout;
    internal static ulong Seed => activeSeed;
    internal static string ArchetypeName => layout != null ? layout.Archetype.ToString() : "";
    internal static int ResonanceTier => activeResonanceTier;
    internal static float BoundaryLensing01 => boundaryLensing01;
    internal static bool AnomalyTelegraphActive => pulseTelegraphing;
    internal static bool AnomalyPulseActive => pulseActive;
    internal static bool PlayerShieldedLastPulse => playerShieldedLastPulse;
    internal static float SpatialShift01 => growth != null ? growth.SpatialShift01 : 0f;
    internal static int InstanceCount => growth != null ? growth.TotalInstances : 0;
    internal static int InstanceDrawCalls => HellGrowth.LastDrawCalls;
    internal static int HiddenCloudRenderers => PocketWarp.HiddenCloudRenderers;
    internal static int Broken { get; private set; }
    internal static int Remaining => Built ? HellRules.Anchors - Broken : 0;
    internal static IReadOnlyList<Unit> Anchors => anchors;
    internal static IReadOnlyList<Unit> Guards => guards;
    internal static bool IsSurface(Collider collider) => root != null && collider != null && collider.transform.IsChildOf(root.transform);

    internal static bool ContainsCamera(Camera camera)
    {
        if (!Inside || root == null || camera == null) return false;
        Vector3 at = root.transform.InverseTransformPoint(camera.transform.position);
        float radius = HellRules.DimensionRadius + 1200f;
        return at.y > HellRules.DimensionFloor - 400f && at.y < HellRules.DimensionCeiling + 600f &&
               at.x * at.x + at.z * at.z < radius * radius;
    }

    internal static bool Enter(HellPortal gate, int resonanceTier, ulong? seedOverride = null)
    {
        float now = Time.time;
        if (Inside || gate == null || !gate.Alive) return false;
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)) return false;

        traveller = host;
        activeResonanceTier = Mathf.Clamp(resonanceTier, 1, 3);
        Vector3 gatePos = gate.Root.transform.position;
        Vector3 gateFwd = MissionUnitOps.Flat(gate.Root.transform.forward);
        returnAt = (gate.GroundAnchor + gateFwd * 850f + Vector3.up * 650f).ToGlobalPosition();
        returnHeading = Quaternion.LookRotation(gateFwd, Vector3.up);

        GlobalPosition gateGlobal = gatePos.ToGlobalPosition();
        ulong derivedSeed = seedOverride ?? DeriveSeed(gateGlobal, HellGate.OpenedAt);

        try
        {
            Build(gatePos, derivedSeed);
            if (sky != null) sky.SetActive(true);
            Inside = true;
            dreadEndAt = now + HellRules.ThresholdDreadSeconds;
            patrolsSpawned = false;
            nextWarning = now + 45f;
            nextFeed = 0f;
            boundaryLensing01 = 0f;
            anomalyDisturbance01 = 0f;
            pulseTelegraphing = pulseActive = false;
            nextPulseAt = pulseTelegraphEndAt = pulseActiveEndAt = 0f;

            PocketWarp.Conceal(root.transform);
            PlaceAtEntry(host);
            HellAtmosphere.TriggerCrossingImpulse(1f);
            FoldAudio.PlayCrossing(0.95f);

            FallenAce.Announce("THE APERTURE HAS SEALED · SHATTER ALL THREE RESONANT ANCHORS");
            Plugin.Logger.LogInfo("[Spooktober] Entered The Fold: seed=" + activeSeed +
                " archetype=" + ArchetypeName + " tier=" + activeResonanceTier +
                " pocket=(" + pocketCenterGlobal.x.ToString("0") + "," + pocketCenterGlobal.y.ToString("0") + "," + pocketCenterGlobal.z.ToString("0") + ")");
            return true;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Spooktober] Fold entry failed: " + e);
            Clear(true);
            FallenAce.Announce("THE APERTURE REJECTED YOU");
            return false;
        }
    }

    internal static void Frame(float now, float dt)
    {
        if (!Built) return;

        // 1. Submit GPU-instanced Fold architecture, rotate Resonant Anchor monuments & publish warm gold Anchor bounce lights.
        growth?.Render(now, dt);
        AnimateMonuments(now);
        UpdateAnchorLightGlobals();

        // 2. Track anchor survival, shatter beacons & snap connected horizon tethers.
        Broken = 0;
        for (int i = 0; i < anchors.Count; i++)
        {
            bool alive = anchors[i] != null && !anchors[i].disabled;
            if (!alive) Broken++;
            if (i < monumentRoots.Count && monumentRoots[i] != null && monumentRoots[i].activeSelf != alive)
            {
                monumentRoots[i].SetActive(alive);
                if (!alive)
                {
                    SpawnPhaseBurst(monumentRoots[i].transform.position + Vector3.up * FoldLayout.AnchorCoreHeightOffset, gold: true);
                    FoldAudio.PlayShatter(1f);
                }
            }
        }
        SyncTethers();
        EaseSky(dt);

        if (Broken > announcedBroken)
        {
            announcedBroken = Broken;
            OnAnchorEscalation(now, Broken);
        }

        // 3. Beat 0 -> Beat 1 transition: spawn ambient Rift Shard patrol ONLY after the 10 s Threshold Dread beat.
        if (!patrolsSpawned && Inside && now >= dreadEndAt)
        {
            patrolsSpawned = true;
            int patrolCount = HellRules.InteriorPatrolShards(activeResonanceTier);
            if (patrolCount > 0)
            {
                SpawnRiftShards(patrolCount);
                FallenAce.Announce(patrolCount == 1
                    ? "RIFT SHARD CONTACT · RESONANCE TIER " + activeResonanceTier
                    : patrolCount + " RIFT SHARDS INTERCEPTING · RESONANCE TIER " + activeResonanceTier);
            }
        }

        // 4. Beat 3: 4 s Reality Unravel countdown -> clean exit & overworld Aperture implosion.
        float unravel01 = 0f;
        if (unravelEndAt > 0f)
        {
            unravel01 = Mathf.Clamp01((now - unravelStartAt) / HellRules.RealityUnravelSeconds);
            growth?.SetUnravel(unravel01);
            SpookAssets.SetInteriorUnravel(unravel01);

            if (now >= unravelEndAt)
            {
                unravelEndAt = 0f;
                HellAtmosphere.TriggerCrossingImpulse(1f);
                FoldAudio.PlayCrossing(1f);
                HellGate.Close(true);
                return;
            }
            if (now >= nextUnravelPulse)
            {
                nextUnravelPulse = now + 0.85f;
                Camera cam = WorldEffectCamera.Main;
                Vector3 focus = cam != null ? cam.transform.position : root.transform.position;
                WorldEffectCamera.Shake(focus, 40000f, 1.35f);
                SpawnPhaseBurst(focus + Vector3.down * 35f, gold: true);
                FoldAudio.PlayShatter(0.75f);
            }
        }

        // Drive adaptive sub-bass/harmonic Fold drone smoothly.
        FoldAudio.UpdateDrone(Inside, Broken, unravel01, dt);

        // Keep atmospheric dust motes drifting softly around the pilot camera inside The Fold.
        if (Inside && ambientDustGo != null)
        {
            Camera cam = WorldEffectCamera.Main;
            if (cam != null) ambientDustGo.transform.position = cam.transform.position;
        }

        // Keep seal through ejection/respawn until all 3 anchors fall.
        if (!Inside || !GameAccess.TryGetLiveLocalAircraft(out Aircraft current, allowEjected: true))
        {
            // No pulse without a pilot: the next one is counted afresh when they are back.
            pulseTelegraphing = pulseActive = false;
            nextPulseAt = anomalyDisturbance01 = 0f;
            HellAtmosphere.SetFoldEffects(0f, 0f, unravel01);
            return;
        }
        if (current != traveller)
        {
            traveller = current;
            PlaceAtEntry(current);
            FallenAce.Announce("THE FOLD STILL HOLDS · " + Remaining + " ANCHORS REMAIN");
        }

        // Feed radar tracking inside The Fold.
        if (now >= nextFeed)
        {
            nextFeed = now + 1f;
            GameManager.GetLocalHQ(out FactionHQ mine);
            for (int i = 0; i < anchors.Count; i++) MissionUnitOps.FeedTracking(mine, anchors[i]);
            for (int i = 0; i < guards.Count; i++)
            {
                MissionUnitOps.FeedTracking(mine, guards[i]);
                if (guards[i] is Aircraft shard && !shard.disabled) FoldBack(shard);
            }
            MissionUnitOps.FeedTracking(HellSide.Side.HQ, traveller);
        }

        Vector3 local = root.transform.InverseTransformPoint(traveller.transform.position);

        // 5. Beat 2+: Telegraphed radial Anomaly Pulses (shieldable by monolith cover or altitude >= 1850 m).
        UpdateAnomalyPulse(now, dt, local);

        // 6. Smooth non-Euclidean boundary lensing onset (r > 0.82 * R) and antipodal fold.
        boundaryLensing01 = HellRules.BoundaryDistortion(local.x, local.y, local.z);
        HellAtmosphere.SetFoldEffects(boundaryLensing01, anomalyDisturbance01, unravel01);

        if (FoldBack(traveller))
        {
            HellAtmosphere.TriggerCrossingImpulse(0.72f);
            FoldAudio.PlayCrossing(0.75f);
            FallenAce.Announce("SPACE FOLDS BACK · " + Remaining + " ANCHORS REMAIN");
            nextWarning = now + 45f;
            return;
        }

        if (now >= nextWarning && unravelEndAt <= 0f)
        {
            nextWarning = now + 45f;
            FallenAce.Announce("THE FOLD · " + Remaining + " RESONANT ANCHORS REMAIN");
        }
    }

    /// <summary>Puts an aircraft that crossed the rim back in on the far side.</summary>
    private static bool FoldBack(Aircraft aircraft)
    {
        Vector3 local = root.transform.InverseTransformPoint(aircraft.transform.position);
        if (!HellRules.TryFold(local.x, local.y, local.z, out Vec3 folded)) return false;
        Vector3 to = ToUnity(folded), inward = new Vector3(-to.x, 0f, -to.z);
        Quaternion heading = Quaternion.LookRotation(inward.sqrMagnitude > 1f ? inward : Vector3.forward, Vector3.up);
        PocketWarp.Move(aircraft, root.transform.TransformPoint(to), heading);
        return true;
    }

    private static void UpdateAnomalyPulse(float now, float dt, Vector3 playerLocal)
    {
        if (Broken < 2 || unravelEndAt > 0f)
        {
            pulseTelegraphing = pulseActive = false;
            anomalyDisturbance01 = Mathf.MoveTowards(anomalyDisturbance01, 0f, dt * 1.5f);
            return;
        }

        if (nextPulseAt <= 0f)
            nextPulseAt = now + HellRules.AnomalyPulseInterval(activeResonanceTier) * 0.55f;

        if (!pulseTelegraphing && !pulseActive && now >= nextPulseAt)
        {
            pulseTelegraphing = true;
            pulseTelegraphEndAt = now + HellRules.AnomalyPulseTelegraphSeconds;
            FoldAudio.PlayPulseCharge(0.75f);
            // One tone for the whole sequence, so each line takes the place of the last. A Warning would stand for 20 s.
            HudBus.Notice("spook", HudTone.Caution, "ANOMALY PULSE CHARGING", "GET BEHIND A FLOATING ROCK OR CLIMB ABOVE " + UnitConverter.AltitudeReading(HellRules.AnomalyPulseShownAltitude));
        }
        else if (pulseTelegraphing && now >= pulseTelegraphEndAt)
        {
            pulseTelegraphing = false;
            pulseActive = true;
            pulseActiveEndAt = now + HellRules.AnomalyPulseDurationSeconds;
            nextPulseAt = now + HellRules.AnomalyPulseInterval(activeResonanceTier);

            Vector3 pulseOrigin = FindLiveAnchorLocal();
            bool shielded = growth != null ? growth.IsShieldedFromPulse(playerLocal, pulseOrigin) : playerLocal.y >= HellRules.AnomalyPulseSafeAltitude;
            playerShieldedLastPulse = shielded;

            if (shielded)
            {
                anomalyDisturbance01 = 0.14f;
                HudBus.Notice("spook", HudTone.Caution, "ANOMALY PULSE DEFLECTED", playerLocal.y >= HellRules.AnomalyPulseSafeAltitude ? "YOU WERE ABOVE IT" : "THE ROCK TOOK IT");
            }
            else
            {
                anomalyDisturbance01 = 1f;
                FoldAudio.PlayPulseImpact(0.9f);
                WorldEffectCamera.Shake(traveller.transform.position, 25000f, 1.15f);
                HudBus.Notice("spook", HudTone.Caution,
                    SpookText.Glitch("ANOMALY PULSE IMPACT · AVIONICS DISTORTED", (int)(now * 10f), 0.22f));
            }
        }
        else if (pulseActive && now >= pulseActiveEndAt)
        {
            pulseActive = false;
        }

        float targetDisturb = pulseActive
            ? (playerShieldedLastPulse ? 0.10f : 0.95f)
            : pulseTelegraphing ? 0.24f : 0f;
        anomalyDisturbance01 = Mathf.MoveTowards(anomalyDisturbance01, targetDisturb, dt * 1.4f);
    }

    private static Vector3 FindLiveAnchorLocal()
    {
        if (layout == null) return Vector3.zero;
        for (int i = 0; i < anchors.Count && i < layout.Anchors.Length; i++)
        {
            if (anchors[i] != null && !anchors[i].disabled)
                return ToUnity(layout.Anchors[i].Position);
        }
        return Vector3.zero;
    }

    private static void AnimateMonuments(float now)
    {
        for (int i = 0; i < anchorFinTransforms.Count; i++)
        {
            Transform fins = anchorFinTransforms[i];
            if (fins != null)
            {
                fins.localRotation = Quaternion.Euler(0f, (now * (5.5f + Broken * 3.5f) + i * 60f) % 360f, 0f);
            }
        }
        for (int i = 0; i < anchorCoreTransforms.Count; i++)
        {
            Transform core = anchorCoreTransforms[i];
            if (core != null)
            {
                float phase = layout != null && i < layout.Anchors.Length ? layout.Anchors[i].HeartPulsePhase : i * 2.1f;
                Vector3 p = core.localPosition;
                p.y = FoldLayout.AnchorCoreHeightOffset + Mathf.Sin(now * 0.85f + phase) * 2.8f;
                core.localPosition = p;
                core.localRotation = Quaternion.Euler(0f, (-now * (7.5f + Broken * 4f) + i * 45f) % 360f, 0f);
            }
        }
        for (int i = 0; i < anchorShardTransforms.Count; i++)
        {
            Transform shards = anchorShardTransforms[i];
            if (shards != null)
                shards.localRotation = Quaternion.Euler(Mathf.Sin(now * 0.45f + i) * 6f, (now * (14f + Broken * 6f) + i * 90f) % 360f, 0f);
        }
        // Subtle gentle undulation along tapered pale-gold horizon tethers linking live Resonant Anchors.
        if (layout != null)
        {
            FoldTether[] tethers = layout.Tethers;
            for (int i = 0; i < tetherLines.Count && i < tethers.Length; i++)
            {
                LineRenderer lr = tetherLines[i];
                if (lr == null || !lr.gameObject.activeSelf) continue;
                FoldTether t = tethers[i];
                lr.widthMultiplier = 0.88f + 0.14f * Mathf.Sin(now * 1.6f + t.WrithePhase);
            }
        }
    }

    private static void SyncTethers()
    {
        if (layout == null) return;
        FoldTether[] tethers = layout.Tethers;
        for (int i = 0; i < tetherObjects.Count && i < tethers.Length; i++)
        {
            GameObject go = tetherObjects[i];
            if (go == null) continue;
            FoldTether t = tethers[i];
            bool aAlive = t.FromAnchor < anchors.Count && anchors[t.FromAnchor] != null && !anchors[t.FromAnchor].disabled;
            bool bAlive = t.ToAnchor < anchors.Count && anchors[t.ToAnchor] != null && !anchors[t.ToAnchor].disabled;
            bool active = aAlive && bAlive;
            if (go.activeSelf != active)
            {
                go.SetActive(active);
                if (!active)
                {
                    Vector3 mid = root.transform.TransformPoint((ToUnity(t.Start) + ToUnity(t.End)) * 0.5f);
                    SpawnPhaseBurst(mid, gold: true);
                }
            }
        }
    }

    private static void PlaceAtEntry(Aircraft aircraft)
    {
        Vector3 entryLocal = layout != null ? ToUnity(layout.EntryPoint) : new Vector3(0f, 820f, -HellRules.DimensionRadius * 0.59f);
        Vector3 entryFwd = layout != null ? ToUnity(layout.EntryForward) : Vector3.forward;
        if (entryFwd.sqrMagnitude < 1e-4f) entryFwd = Vector3.forward;
        Quaternion entryHeading = Quaternion.LookRotation(entryFwd.normalized, Vector3.up);
        PocketWarp.Move(aircraft, root.transform.TransformPoint(entryLocal), entryHeading);
    }

    private static void OnAnchorEscalation(float now, int brokenCount)
    {
        Vector3 focus = traveller != null ? traveller.transform.position : root.transform.position;
        if (brokenCount == 1)
        {
            growth?.TriggerSpatialShift();
            SpawnRiftShards(HellRules.AnchorEscalationShards(1));
            WorldEffectCamera.Shake(focus, 35000f, 1.15f);
            FallenAce.Announce("RESONANT ANCHOR SHATTERED · SPATIAL SHIFT DETECTED · 2 ANCHORS REMAIN");
        }
        else if (brokenCount == 2)
        {
            SpawnRiftShards(HellRules.AnchorEscalationShards(2));
            nextPulseAt = now + 7.5f;
            WorldEffectCamera.Shake(focus, 35000f, 1.45f);
            FallenAce.Announce("SECOND ANCHOR SHATTERED · ANOMALY PULSES IMMINENT · 1 REMAINS");
        }
        else if (HellRules.DimensionWon(brokenCount) && unravelEndAt <= 0f)
        {
            unravelStartAt = now;
            unravelEndAt = now + HellRules.RealityUnravelSeconds;
            nextUnravelPulse = now;
            pulseTelegraphing = pulseActive = false;
            HudBus.Notice("spook", HudTone.Caution, "ALL ANCHORS SHATTERED", "HOLD ON");
            FallenAce.Announce("ALL ANCHORS SHATTERED · REALITY UNRAVELING");
        }
    }

    // The sky follows the fight: calmer with every anchor standing, brighter as a pulse gathers and as the place breaks.
    private static void EaseSky(float dt)
    {
        Vector3 want = Collapsing ? new Vector3(1f, 1.85f, 1.6f)
            : pulseTelegraphing ? new Vector3(0.84f, 1.38f, 1.25f)
            : Broken >= 2 ? new Vector3(0.74f, 1.25f, 0.95f)
            : Broken == 1 ? new Vector3(0.42f, 1.15f, 0.72f)
            : new Vector3(0.14f, 1f, 0.45f);
        dt = Mathf.Clamp(dt, 0f, 0.1f);
        skyLook = Vector3.Lerp(skyLook, want, 1f - Mathf.Exp(-2.2f * dt));
        skyPhase = (skyPhase + dt * skyLook.z) % 4096f;
        ApplySky();
    }

    private static void ApplySky()
    {
        if (skyMaterial == null) return;
        if (skyMaterial.HasProperty(SkyFractureId)) skyMaterial.SetFloat(SkyFractureId, Mathf.Clamp01(skyLook.x));
        if (skyMaterial.HasProperty(SkyIntensityId)) skyMaterial.SetFloat(SkyIntensityId, skyLook.y);
        if (skyMaterial.HasProperty(SkyPhaseId)) skyMaterial.SetFloat(SkyPhaseId, skyPhase);
    }

    private static void Build(Vector3 gateWorld, ulong seed)
    {
        activeSeed = seed;
        layout = FoldLayout.Generate(seed, HellRules.DimensionRadius);

        root = new GameObject("Fold Dimension");
        if (Datum.origin != null) root.transform.SetParent(Datum.origin, false);
        root.transform.position = PocketWarp.FarPocket(gateWorld, HellRules.DimensionRadius, out pocketCenterGlobal);

        Broken = announcedBroken = 0;
        unravelStartAt = unravelEndAt = nextUnravelPulse = 0f;
        SpookAssets.SetInteriorUnravel(0f);

        // 1. Build sky dome + 2 colossal volumetric abyssal mist decks + GPU-instanced Fold geometry + 3 Anchor Pad colliders.
        BuildSky();
        BuildAbyssalMistDecks();
        BuildAmbientDust();
        growth = HellGrowth.CreateFold(root.transform, layout);
        Physics.SyncTransforms();

        // 2. Spawn 3 lockable Resonant Anchor units on distinct altitude tiers + monumental visual rigs + horizon tethers.
        VehicleDefinition anchorDef = FindVehicle(HellRules.AnchorDonorKeys);
        if (anchorDef == null) throw new InvalidOperationException("No native damageable anchor donor");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || HellSide.Side.HQ == null) throw new InvalidOperationException("No server spawner or FOLD HQ");

        int guardCountPerAnchor = HellRules.InteriorGuardStriders(activeResonanceTier);
        VehicleDefinition striderDef = FindVehicle(HellRules.GroundDonorKeys);

        for (int i = 0; i < layout.Anchors.Length; i++)
        {
            FoldAnchorSite site = layout.Anchors[i];
            Vector3 anchorLocal = ToUnity(site.Position);
            Vector3 anchorWorld = root.transform.TransformPoint(anchorLocal) + Vector3.up * 2f;

            Unit anchor = spawner.SpawnVehicle(anchorDef.unitPrefab, anchorWorld.ToGlobalPosition(),
                Quaternion.Euler(0f, i * 120f, 0f), Vector3.zero, HellSide.Side.HQ,
                "FOLD:ANCHOR:" + (i + 1), 1f, true, null);
            if (anchor == null) throw new InvalidOperationException("Resonant Anchor " + i + " failed to spawn");

            anchors.Add(anchor);
            // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
            anchor.unitName = "RESONANT ANCHOR " + (i + 1);
            if (anchor is GroundVehicle gv) gv.SetHoldPosition(true);
            HellArmy.HideStockVisuals(anchor);

            BuildAnchorMonument(anchorLocal, i, anchors[i]);
            SpawnAnchorGuards(spawner, striderDef, anchorLocal, site.PadRadius, i, guardCountPerAnchor);
        }

        BuildHorizonTethers();
        UpdateAnchorLightGlobals();
        Physics.SyncTransforms();
    }

    private static void UpdateAnchorLightGlobals()
    {
        for (int i = 0; i < AnchorLightIds.Length; i++)
        {
            bool alive = i < anchors.Count && anchors[i] != null && !anchors[i].disabled
                && i < monumentRoots.Count && monumentRoots[i] != null;
            if (alive)
            {
                Vector3 pos = monumentRoots[i].transform.position + Vector3.up * FoldLayout.AnchorCoreHeightOffset;
                Shader.SetGlobalVector(AnchorLightIds[i], new Vector4(pos.x, pos.y, pos.z, 1f));
            }
            else
            {
                Shader.SetGlobalVector(AnchorLightIds[i], Vector4.zero);
            }
        }
    }

    private static void ClearAnchorLightGlobals()
    {
        for (int i = 0; i < AnchorLightIds.Length; i++)
            Shader.SetGlobalVector(AnchorLightIds[i], Vector4.zero);
    }

    private static void BuildAnchorMonument(Vector3 anchorLocal, int index, Unit carrier)
    {
        var mon = new GameObject("Resonant Anchor Monument " + (index + 1));
        mon.transform.SetParent(root.transform, false);
        mon.transform.localPosition = anchorLocal;
        monumentRoots.Add(mon);

        Material[] mats = SpookAssets.FoldSurfaceMaterials;
        AnchorPiece(mon, "AnchorBase", FoldMeshKit.AnchorBase, new Vector3(58f, 34f, 58f), 6f, mats[0]);
        Transform heart = AnchorPiece(mon, "AnchorHeart", FoldMeshKit.AnchorHeart, new Vector3(44f, 52f, 44f), FoldLayout.AnchorCoreHeightOffset, mats[0], mats[2]);
        anchorCoreTransforms.Add(heart);
        anchorFinTransforms.Add(AnchorPiece(mon, "AnchorClaw", FoldMeshKit.AnchorClaw, new Vector3(54f, 58f, 54f), FoldLayout.AnchorCoreHeightOffset, mats[0]));
        anchorShardTransforms.Add(AnchorPiece(mon, "AnchorStones", FoldMeshKit.AnchorStones, new Vector3(54f, 56f, 54f), FoldLayout.AnchorCoreHeightOffset, mats[0]));

        // The heart is what a pilot aims at, high above the vehicle that takes the damage.
        FoldShells.MakeHide(carrier, mon.transform, Vector3.up * FoldLayout.AnchorCoreHeightOffset, AnchorHeartRadius);
        if (Application.isBatchMode) return;

        // FoldSurface lights itself from _FoldAnchorLight; this one is for aircraft and vehicles.
        var lightGo = new GameObject("AnchorHeartLight");
        lightGo.transform.SetParent(mon.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, FoldLayout.AnchorCoreHeightOffset, 0f);
        Light pt = lightGo.AddComponent<Light>();
        pt.type = LightType.Point;
        pt.color = new Color(1.00f, 0.86f, 0.56f, 1f);
        pt.range = 280f;
        pt.intensity = 28.0f;
        pt.shadows = LightShadows.None;
        pt.renderMode = LightRenderMode.ForcePixel;

        Material beamMat = SpookAssets.AnchorBeamMaterial();
        if (beamMat == null) return;
        var beam = new GameObject("AnchorBeam");
        beam.transform.SetParent(mon.transform, false);
        LineRenderer lr = beam.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, new Vector3(0f, FoldLayout.AnchorCoreHeightOffset, 0f));
        lr.SetPosition(1, new Vector3(0f, 4200f, 0f));
        lr.sharedMaterial = beamMat;
        lr.startWidth = 16f;
        lr.endWidth = 34f;
        lr.startColor = Color.white;
        lr.endColor = new Color(1f, 1f, 1f, 0f);
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
    }

    private static Transform AnchorPiece(GameObject monument, string name, Mesh mesh, Vector3 scale, float height, params Material[] materials)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(monument.transform, false);
        go.transform.localPosition = new Vector3(0f, height, 0f);
        go.transform.localScale = scale;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterials = materials;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go.transform;
    }

    private static void BuildAbyssalMistDecks()
    {
        if (root == null || Application.isBatchMode) return;
        Mesh disc = FoldMeshKit.MistDisc;
        if (disc == null) return;
        CreateMistDeck("FoldAbyssMistLow", -110f, 10000f, SpookAssets.FoldMistDeckMaterial(deepDeck: true), disc);
        CreateMistDeck("FoldAbyssMistMid", 20f, 10000f, SpookAssets.FoldMistDeckMaterial(deepDeck: false), disc);
    }

    private static void CreateMistDeck(string name, float localY, float radius, Material mat, Mesh mesh)
    {
        if (mat == null) return;
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = new Vector3(0f, localY, 0f);
        go.transform.localScale = new Vector3(radius, 1f, radius);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private static void BuildAmbientDust()
    {
        if (root == null || Application.isBatchMode) return;
        try
        {
            if (ambientDustGrad == null)
            {
                ambientDustGrad = new Gradient();
                ambientDustGrad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(0.68f, 0.84f, 0.98f), 0f),
                        new GradientColorKey(new Color(0.45f, 0.54f, 0.76f), 0.6f),
                        new GradientColorKey(new Color(0.22f, 0.28f, 0.44f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(0.28f, 0.25f),
                        new GradientAlphaKey(0f, 1f)
                    });
            }
            ParticleSystem ps = RadGhostLook.NewEmbers("FoldAmbientDust", root.transform, 1f, 64, ambientDustGrad);
            ps.gameObject.SetActive(false);
            ParticleSystem.MainModule main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.0f, 7.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.35f);
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 220f;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 14f * FxBus.Scales.Particles;
            ps.gameObject.SetActive(true);
            ps.Play();
            ambientDustGo = ps.gameObject;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold ambient dust: " + e.Message); }
    }

    private static void BuildHorizonTethers()
    {
        Material beamMat = SpookAssets.HorizonTetherMaterial();
        if (beamMat == null || layout == null) return;

        foldTetherWidth ??= new AnimationCurve(
            new Keyframe(0.00f, 0.35f),
            new Keyframe(0.50f, 1.00f),
            new Keyframe(1.00f, 0.35f));

        for (int i = 0; i < layout.Tethers.Length; i++)
        {
            FoldTether t = layout.Tethers[i];
            Vector3 from = ToUnity(t.Start);
            Vector3 to = ToUnity(t.End);
            if ((to - from).sqrMagnitude < 100f) continue;

            var go = new GameObject("HorizonTether_" + i);
            go.transform.SetParent(root.transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = FoldTetherScratch.Length;
            lr.sharedMaterial = beamMat;
            lr.widthCurve = foldTetherWidth;
            lr.widthMultiplier = 3.2f;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;

            float sag = Mathf.Clamp(t.SagAmplitude, 18f, 65f);
            Vector3 ctrl = (from + to) * 0.5f + Vector3.down * sag;
            for (int s = 0; s < FoldTetherScratch.Length; s++)
            {
                float u = s / (float)(FoldTetherScratch.Length - 1);
                float inv = 1f - u;
                FoldTetherScratch[s] = inv * inv * from + 2f * inv * u * ctrl + u * u * to;
            }
            lr.SetPositions(FoldTetherScratch);
            tetherObjects.Add(go);
            tetherLines.Add(lr);
        }
    }

    private static void SpawnAnchorGuards(Spawner spawner, VehicleDefinition striderDef, Vector3 anchorLocal, float padRadius, int anchorIndex, int count)
    {
        if (striderDef == null || count <= 0) return;
        float ringR = Mathf.Clamp(padRadius * 0.56f, 95f, 170f);
        for (int j = 0; j < count; j++)
        {
            float angle = (anchorIndex * 120f + j * (360f / count) + 25f) * Mathf.Deg2Rad;
            Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 guardLocal = anchorLocal + outward * ringR + Vector3.up * 2.5f;
            Vector3 guardWorld = root.transform.TransformPoint(guardLocal);
            Quaternion facing = Quaternion.LookRotation(outward, Vector3.up);
            Unit guard = spawner.SpawnVehicle(striderDef.unitPrefab, guardWorld.ToGlobalPosition(), facing,
                Vector3.zero, HellSide.Side.HQ, "FOLD:STRIDER:" + anchorIndex + ":" + j, 1f, true, null);
            if (guard == null) continue;
            guard.unitName = HellRules.GroundUnitName;
            guards.Add(guard);
            if (guard is GroundVehicle held) held.SetHoldPosition(true);
            HellArmy.Enlist(guard);
        }
    }

    private static void SpawnRiftShards(int count)
    {
        if (count <= 0) return;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        FactionHQ foldHq = HellSide.Side.HQ;
        if (spawner == null || foldHq == null || root == null) return;
        AircraftDefinition flyer = HellGate.FindAirDonor();
        if (flyer == null) return;

        Loadout loadout = HellGate.BuildWvrLoadout(flyer);
        float speed = MissionUnitOps.CruiseSpeed(flyer);
        for (int i = 0; i < count; i++)
        {
            float angle = (Time.time * 47f + i * (360f / count)) * Mathf.Deg2Rad;
            Vector3 localAt = new Vector3(
                Mathf.Cos(angle) * (HellRules.DimensionRadius * 0.52f),
                1150f + i * 180f,
                Mathf.Sin(angle) * (HellRules.DimensionRadius * 0.52f));
            Vector3 worldAt = root.transform.TransformPoint(localAt);
            Vector3 toward = MissionUnitOps.Flat(root.transform.position - worldAt);
            Quaternion facing = Quaternion.LookRotation(toward, Vector3.up);
            try
            {
                Aircraft jet = spawner.SpawnAircraft(null, flyer.unitPrefab, loadout, 1f, default,
                    worldAt.ToGlobalPosition(), facing, toward * speed, null, foldHq,
                    "FOLD:SHARD:" + Time.frameCount + ":" + i, 1f, 1f);
                if (jet == null) continue;
                jet.unitName = HellRules.AirUnitName;
                MissionUnitOps.WakeAi(jet);
                guards.Add(jet);
                HellArmy.Enlist(jet);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold Rift Shard spawn: " + e.Message); }
        }
    }

    private static VehicleDefinition FindVehicle(string[] keys)
    {
        if (Encyclopedia.i == null || Encyclopedia.i.vehicles == null || keys == null) return null;
        for (int k = 0; k < keys.Length; k++)
        {
            string key = keys[k];
            foreach (VehicleDefinition def in Encyclopedia.i.vehicles)
                if (def != null && def.unitPrefab != null && string.Equals(def.jsonKey, key, StringComparison.OrdinalIgnoreCase))
                    return def;
        }
        return null;
    }

    private static void BuildSky()
    {
        sky = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(sky.GetComponent<Collider>());
        sky.name = "Fold Astral Firmament";
        sky.transform.SetParent(root.transform, false);
        sky.transform.localPosition = Vector3.up * 600f;
        sky.transform.localScale = (HellRules.DimensionRadius + 6500f) * 2f * Vector3.one;

        MeshFilter filter = sky.GetComponent<MeshFilter>();
        skyMesh = Object.Instantiate(filter.sharedMesh);
        skyMesh.name = "Fold Inward Firmament";
        int[] triangles = skyMesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
            (triangles[i], triangles[i + 1]) = (triangles[i + 1], triangles[i]);
        skyMesh.triangles = triangles;
        skyMesh.RecalculateNormals();
        skyMesh.UploadMeshData(true); // static visual sphere only (collider destroyed above, never read on CPU)
        filter.sharedMesh = skyMesh;

        Shader shader = SpookAssets.FoldSky;
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        skyMaterial = new Material(shader) { name = "Fold Astral Sky" };
        var fallbackColor = new Color(0.06f, 0.08f, 0.13f, 1f);
        if (skyMaterial.HasProperty(ShaderIds.BaseColor)) skyMaterial.SetColor(ShaderIds.BaseColor, fallbackColor);
        if (skyMaterial.HasProperty(ShaderIds.Color)) skyMaterial.SetColor(ShaderIds.Color, fallbackColor);
        skyLook = new Vector3(0.14f, 1f, 0.45f);
        ApplySky();
        skyMaterial.renderQueue = 1010;

        MeshRenderer renderer = sky.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = skyMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        sky.SetActive(false);
    }

    internal static void SpawnPhaseBurst(Vector3 worldPos, bool gold = false)
    {
        if (Datum.origin == null || Application.isBatchMode) return;
        try
        {
            Gradient grad = gold ? ShatterGoldGradient : ShatterCyanGradient;
            ParticleSystem ps = RadGhostLook.NewEmbers(gold ? "FoldAnchorShatter" : "FoldPhaseShatter",
                Datum.origin, gold ? 2.4f : 1.3f, gold ? 120 : 80, grad);
            ps.gameObject.SetActive(false);
            ps.transform.position = worldPos;
            ParticleSystem.MainModule main = ps.main;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(gold ? 18f : 8f, gold ? 58f : 26f);
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = gold ? 14f : 5f;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(6, Mathf.RoundToInt((gold ? 96f : 56f) * FxBus.Scales.Particles))) });
            ps.gameObject.SetActive(true);
            ps.Play();
            Object.Destroy(ps.gameObject, 2.8f);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold phase burst: " + e.Message); }
    }

    internal static void Clear(bool returnPilot)
    {
        if (returnPilot && Inside && traveller != null && !traveller.disabled &&
            GameManager.GetLocalAircraft(out Aircraft current) && current == traveller)
            PocketWarp.Move(traveller, returnAt.ToLocalPosition(), returnHeading);

        Inside = false;
        ClearAnchorLightGlobals();
        FoldAudio.StopDroneImmediate();
        HellAtmosphere.SetFoldEffects(0f, 0f, 0f);
        SpookAssets.SetInteriorUnravel(0f);
        PocketWarp.Reveal();
        traveller = null;

        if (root != null) root.SetActive(false);

        DestroyUnits(anchors);
        DestroyUnits(guards);
        monumentRoots.Clear();
        anchorFinTransforms.Clear();
        anchorCoreTransforms.Clear();
        anchorShardTransforms.Clear();
        tetherObjects.Clear();
        tetherLines.Clear();
        ambientDustGo = null;
        growth?.Dispose();
        growth = null;
        layout = null;

        if (root != null) Object.Destroy(root);
        if (skyMesh != null) Object.Destroy(skyMesh);
        if (skyMaterial != null) Object.Destroy(skyMaterial);
        root = sky = null;
        skyMesh = null;
        skyMaterial = null;
        nextFeed = nextWarning = unravelStartAt = unravelEndAt = nextUnravelPulse = 0f;
        nextPulseAt = pulseTelegraphEndAt = pulseActiveEndAt = 0f;
        pulseTelegraphing = pulseActive = playerShieldedLastPulse = false;
        anomalyDisturbance01 = boundaryLensing01 = 0f;
        patrolsSpawned = false;
    }

    private static void DestroyUnits(List<Unit> units)
    {
        var networkManager = GameAccess.NetworkManagerOrNull;
        Mirage.ServerObjectManager som = networkManager != null ? networkManager.ServerObjectManager : null;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && unit.Identity != null && unit.Identity.NetId != 0)
            {
                try { if (som != null) som.Destroy(unit.Identity, !unit.Identity.IsSceneObject); }
                catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold unit cleanup: " + e.Message); }
            }
        }
        units.Clear();
    }

    internal static void Reset()
    {
        Clear(false);
        Broken = announcedBroken = 0;
    }

    private static ulong DeriveSeed(GlobalPosition gateGlobal, float openedAt)
    {
        unchecked
        {
            ulong x = (ulong)(long)Mathf.RoundToInt(gateGlobal.x);
            ulong z = (ulong)(long)Mathf.RoundToInt(gateGlobal.z);
            ulong t = (ulong)(long)Mathf.RoundToInt(openedAt * 10f);
            ulong s = 0xF01D5EED12345678UL ^ (x * 0x9E3779B97F4A7C15UL) ^ (z * 0xBF58476D1CE4E5B9UL) ^ (t * 0x94D049BB133111EBUL);
            return s != 0UL ? s : 0xF01D000000000666UL;
        }
    }

    private static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);

    private static Gradient ShatterCyanGradient => shatterCyanGrad ??= MakeBurstGradient(
        new Color(0.76f, 0.93f, 1.00f), new Color(0.36f, 0.56f, 0.80f));

    private static Gradient ShatterGoldGradient => shatterGoldGrad ??= MakeBurstGradient(
        new Color(1.22f, 1.12f, 0.80f), new Color(0.56f, 0.82f, 0.96f));

    private static Gradient MakeBurstGradient(Color start, Color mid)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(mid, 0.45f), new GradientColorKey(mid * 0.25f, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.08f), new GradientAlphaKey(0f, 1f) });
        return g;
    }
}
