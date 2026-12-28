using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// Finds the game's best scorch mark material by searching weapon, missile and building prefabs, so blast marks and burn
/// scars use a soot texture and not a crater.
/// </summary>
internal static class ScorchDecalMaterialResolver
{
    private static Material resolved;
    private static bool searchedThisScene;

    private static readonly List<DecalProjector> projectorScratch = new List<DecalProjector>(4);
    private static readonly List<DecalSpawner> spawnerScratch = new List<DecalSpawner>(8);
    private static readonly List<UnitPart> partScratch = new List<UnitPart>(16);
    private static readonly HashSet<GameObject> inspectedPrefabs = new HashSet<GameObject>();

    internal static DiagnosticSettings Diagnostics { get; set; }

    internal static Material Resolve()
    {
        if (resolved != null) return resolved;
        if (searchedThisScene || Datum.origin == null) return null;
        Step(int.MaxValue);
        return resolved;
    }

    internal static bool Step(int budget = 200)
    {
        if (resolved != null) return true;
        if (Datum.origin == null) return false;
        if (searchedThisScene) return true;

        GameAssets assets = GameAccess.GameAssetsOrNull;
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (assets == null || encyclopedia == null) return false;

        int bestScore = 0;
        Material best = null;
        inspectedPrefabs.Clear();
        try
        {
            if (assets.scorchMarkDecal != null)
            {
                projectorScratch.Clear();
                assets.scorchMarkDecal.GetComponentsInChildren(true, projectorScratch);
                for (int i = 0; i < projectorScratch.Count; i++)
                    if (projectorScratch[i] != null)
                        Score(projectorScratch[i].material, ref bestScore, ref best);
                projectorScratch.Clear();
            }

            if (encyclopedia.weaponMounts != null)
                for (int i = 0; i < encyclopedia.weaponMounts.Count; i++)
                {
                    WeaponMount mount = encyclopedia.weaponMounts[i];
                    if (mount != null && mount.info != null)
                        InspectPrefab(mount.info.weaponPrefab, ref bestScore, ref best);
                }

            if (encyclopedia.missiles != null)
                for (int i = 0; i < encyclopedia.missiles.Count; i++)
                    if (encyclopedia.missiles[i] != null)
                        InspectPrefab(encyclopedia.missiles[i].unitPrefab, ref bestScore, ref best);

            if (encyclopedia.buildings != null)
                for (int i = 0; i < encyclopedia.buildings.Count; i++)
                {
                    BuildingDefinition building = encyclopedia.buildings[i];
                    if (building == null || building.unitPrefab == null) continue;
                    InspectPrefab(building.unitPrefab, ref bestScore, ref best);
                    Building comp = building.unitPrefab.GetComponentInChildren<Building>(true);
                    if (comp != null) InspectPrefab(comp.wreckage, ref bestScore, ref best);
                    partScratch.Clear();
                    building.unitPrefab.GetComponentsInChildren(true, partScratch);
                    for (int p = 0; p < partScratch.Count; p++)
                    {
                        UnitPart part = partScratch[p];
                        if (part == null) continue;
                        if (part.damageEffects != null)
                            for (int d = 0; d < part.damageEffects.Count; d++)
                                if (part.damageEffects[d] != null)
                                    InspectPrefab(part.damageEffects[d].prefab, ref bestScore, ref best);
                        if (part.disintegrationEffects != null)
                            for (int d = 0; d < part.disintegrationEffects.Length; d++)
                                InspectPrefab(part.disintegrationEffects[d], ref bestScore, ref best);
                    }
                    partScratch.Clear();
                }

            resolved = best;
        }
        finally
        {
            searchedThisScene = true;
            inspectedPrefabs.Clear();
            projectorScratch.Clear();
            spawnerScratch.Clear();
            partScratch.Clear();
        }

        if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
            Plugin.Logger.LogInfo(resolved != null
                ? $"Scorch decal material resolved: '{resolved.name}' " +
                  $"(shader '{resolved.shader.name}', score {bestScore})."
                : "Scorch decal material unavailable; keeping prefab default.");
        return true;
    }

    private static void InspectPrefab(GameObject prefab, ref int bestScore, ref Material best)
    {
        if (prefab == null || !inspectedPrefabs.Add(prefab)) return;
        spawnerScratch.Clear();
        prefab.GetComponentsInChildren(true, spawnerScratch);
        for (int i = 0; i < spawnerScratch.Count; i++)
            if (spawnerScratch[i] != null)
                Score(spawnerScratch[i].decalMaterial, ref bestScore, ref best);
        spawnerScratch.Clear();
    }

    internal static void ResetForScene()
    {
        if (resolved == null) searchedThisScene = false;
    }

    private static void Score(Material candidate, ref int bestScore, ref Material best)
    {
        if (candidate == null || candidate.shader == null) return;
        string shader = candidate.shader.name;
        bool isDecalShader = candidate.FindPass("DBufferProjector") >= 0 ||
                             shader.IndexOf("scorchmark", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             shader.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isDecalShader) return;

        string name = candidate.name;
        int score = 0;
        if (shader.IndexOf("scorchmark", StringComparison.OrdinalIgnoreCase) >= 0) score += 400;
        if (name.IndexOf("scorch", StringComparison.OrdinalIgnoreCase) >= 0) score += 200;
        if (name.IndexOf("soot", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("burn", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("char", StringComparison.OrdinalIgnoreCase) >= 0) score += 120;
        if (name.IndexOf("crater", StringComparison.OrdinalIgnoreCase) >= 0 ||
            shader.IndexOf("crater", StringComparison.OrdinalIgnoreCase) >= 0) score -= 300;
        if (shader.IndexOf("shockwave", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("shockwave", StringComparison.OrdinalIgnoreCase) >= 0) score -= 300;
        if (score <= bestScore) return;
        bestScore = score;
        best = candidate;
    }
}

/// <summary>
/// Projects blast marks, bullet marks and ground scars at buildings from three reused rings of decals, fading out the
/// oldest and removing a building's marks when it falls or is repaired.
/// </summary>
internal sealed class DamageDecals
{
    private struct Slot
    {
        internal DecalProjector Projector;
        internal float From, To, Start, Duration;
        internal bool Fading;
        internal int OwnerId;
        internal Vector3 LocalPos;
    }

    internal const int MainCount = 84, GroundCount = 52, GunCount = 28;
    private const int MaxCreatesPerFrame = 6, MaxWallPlacesPerFrame = 12, MaxGroundPlacesPerFrame = 8;
    private const float GroundMinSpacingSq = 18f * 18f;
    private readonly Slot[] main = new Slot[MainCount];
    private readonly Slot[] ground = new Slot[GroundCount];
    private readonly Slot[] gun = new Slot[GunCount];
    private readonly Dictionary<int, int> ownerCounts = new Dictionary<int, int>(128);
    private int mainHead, groundHead, gunHead, fading;
    private int placeFrame = -1, createsThisFrame, wallPlacesThisFrame, groundPlacesThisFrame;
    private int prewarmMain, prewarmGround;
    private Material material;
    private bool warmed;

    internal bool WarmPoolStep(int perStep = 2)
    {
        const int targetMain = 12, targetGround = 12;
        if (prewarmMain >= targetMain && prewarmGround >= targetGround) return true;
        if (Datum.origin == null || GameAssets.i == null || GameAssets.i.scorchMarkDecal == null) return false;
        int created = 0;
        while (created < perStep && prewarmMain < targetMain)
        {
            int idx = prewarmMain++;
            if (main[idx].Projector == null && Create(ref main[idx]))
            {
                main[idx].Projector.enabled = false;
                if (material != null) main[idx].Projector.material = material;
                created++;
            }
        }
        while (created < perStep && prewarmGround < targetGround)
        {
            int idx = prewarmGround++;
            if (ground[idx].Projector == null && Create(ref ground[idx]))
            {
                ground[idx].Projector.enabled = false;
                if (material != null) ground[idx].Projector.material = material;
                created++;
            }
        }
        return prewarmMain >= targetMain && prewarmGround >= targetGround;
    }

    internal int Active
    {
        get
        {
            int active = 0;
            foreach (Slot slot in main) if (slot.Projector != null && slot.Projector.enabled) active++;
            foreach (Slot slot in ground) if (slot.Projector != null && slot.Projector.enabled) active++;
            foreach (Slot slot in gun) if (slot.Projector != null && slot.Projector.enabled) active++;
            return active;
        }
    }

    internal void Place(bool isGun, Vector3 centre, Vector3 outward, float width, float height, float opacity,
        float rollDegrees, float fadeIn, int ownerId = 0, bool isGround = false)
    {
        int frame = Time.frameCount;
        if (frame != placeFrame)
        {
            placeFrame = frame;
            createsThisFrame = 0;
            wallPlacesThisFrame = 0;
            groundPlacesThisFrame = 0;
        }

        BuildingFxBudget budget = BuildingFxBudget.For(Fx.FxBus.Scales.Particles);
        Slot[] ring;
        int cap;
        int index;
        if (isGun)
        {
            ring = gun;
            cap = Mathf.Clamp(budget.GunDecals, 8, GunCount);
            index = gunHead % cap;
        }
        else if (isGround)
        {
            if (groundPlacesThisFrame >= MaxGroundPlacesPerFrame) return;
            cap = Mathf.Clamp(budget.GroundDecals, 8, GroundCount);
            for (int i = 0; i < cap; i++)
            {
                if (ground[i].Projector == null || !ground[i].Projector.enabled) continue;
                Vector3 d = ground[i].LocalPos - centre;
                if (d.x * d.x + d.z * d.z < GroundMinSpacingSq) return;
            }
            ring = ground;
            index = groundHead % cap;
        }
        else
        {
            if (wallPlacesThisFrame >= MaxWallPlacesPerFrame) return;
            ring = main;
            cap = Mathf.Clamp(budget.WallDecals, 16, MainCount);
            index = mainHead % cap;
        }

        ref Slot slot = ref ring[index];
        if (slot.Projector == null)
        {
            if (createsThisFrame >= MaxCreatesPerFrame) return;
            if (!Create(ref slot)) return;
            createsThisFrame++;
        }

        if (isGun) gunHead = (index + 1) % cap;
        else if (isGround) { groundHead = (index + 1) % cap; groundPlacesThisFrame++; }
        else { mainHead = (index + 1) % cap; wallPlacesThisFrame++; }

        int lookAhead = Mathf.Min(6, cap - 1);
        int next = (index + lookAhead) % cap;
        if (ring[next].Projector != null && ring[next].Projector.enabled)
            FadeTo(ref ring[next], 0f, 1f);

        DecalProjector projector = slot.Projector;
        Vector3 dir = outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.up;
        Vector3 forward = -dir;
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, forward);
        if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(Vector3.forward, forward);
        float largest = Mathf.Max(width, height);
        float depth = Mathf.Clamp(largest * 0.45f, 1.5f, 8f);
        projector.transform.SetPositionAndRotation(centre - forward * (depth * 0.1f),
            Quaternion.AngleAxis(rollDegrees, forward) * Quaternion.LookRotation(forward, up));
        projector.size = new Vector3(width, height, depth);
        projector.drawDistance = isGround
            ? Mathf.Clamp(largest * 240f, 400f, 3400f)
            : HitEscalation.DecalDrawDistance(largest);
        projector.startAngleFade = isGround ? 180f : 75f;
        projector.endAngleFade = isGround ? 180f : 105f;
        projector.renderingLayerMask = ~0u;
        if (material != null) projector.material = material;
        projector.enabled = true;
        TrackOwner(slot.OwnerId, ownerId);
        slot.OwnerId = ownerId;
        slot.LocalPos = centre;
        if (slot.Fading) { slot.Fading = false; fading--; }
        projector.fadeFactor = fadeIn > 0f ? 0f : opacity;
        if (fadeIn > 0f) FadeTo(ref slot, opacity, fadeIn);
    }

    internal void ReleaseOwner(int ownerId)
    {
        if (ownerId == 0 || !ownerCounts.ContainsKey(ownerId)) return;
        ReleaseOwnerRing(main, ownerId);
        ReleaseOwnerRing(ground, ownerId);
        ReleaseOwnerRing(gun, ownerId);
        ownerCounts.Remove(ownerId);
    }

    private void TrackOwner(int oldOwner, int newOwner)
    {
        if (oldOwner == newOwner) return;
        if (oldOwner != 0 && ownerCounts.TryGetValue(oldOwner, out int prev))
        {
            if (prev <= 1) ownerCounts.Remove(oldOwner);
            else ownerCounts[oldOwner] = prev - 1;
        }
        if (newOwner != 0)
            ownerCounts[newOwner] = ownerCounts.TryGetValue(newOwner, out int cur) ? cur + 1 : 1;
    }

    private void ReleaseOwnerRing(Slot[] ring, int ownerId)
    {
        for (int i = 0; i < ring.Length; i++)
        {
            ref Slot slot = ref ring[i];
            if (slot.OwnerId != ownerId) continue;
            slot.OwnerId = 0;
            if (slot.Projector != null && slot.Projector.enabled)
                FadeTo(ref slot, 0f, 0.35f);
        }
    }

    private static bool Create(ref Slot slot)
    {
        if (GameAssets.i == null || GameAssets.i.scorchMarkDecal == null || Datum.origin == null) return false;
        GameObject mark = Object.Instantiate(GameAssets.i.scorchMarkDecal, Datum.origin, false);
        mark.name = "BoscaliSummer.BuildingDamageMark";
        if (mark.TryGetComponent(out MeshRenderer renderer)) renderer.enabled = false;
        if (!mark.TryGetComponent(out slot.Projector)) { Object.Destroy(mark); return false; }
        mark.SetActive(true);
        return true;
    }

    private void FadeTo(ref Slot slot, float to, float duration)
    {
        slot.From = slot.Projector.fadeFactor;
        slot.To = to;
        slot.Start = Time.timeSinceLevelLoad;
        slot.Duration = Mathf.Max(0.01f, duration);
        if (!slot.Fading) { slot.Fading = true; fading++; }
    }

    internal void Tick()
    {
        if (!warmed && ScorchDecalMaterialResolver.Step())
        {
            material = ScorchDecalMaterialResolver.Resolve();
            warmed = true;
            if (material != null)
            {
                ApplyMaterial(main, material);
                ApplyMaterial(ground, material);
                ApplyMaterial(gun, material);
            }
        }
        if (fading == 0) return;
        float now = Time.timeSinceLevelLoad;
        Advance(main, now);
        Advance(ground, now);
        Advance(gun, now);
    }

    private static void ApplyMaterial(Slot[] ring, Material mat)
    {
        for (int i = 0; i < ring.Length; i++)
            if (ring[i].Projector != null) ring[i].Projector.material = mat;
    }

    private void Advance(Slot[] ring, float now)
    {
        for (int i = 0; i < ring.Length; i++)
        {
            ref Slot slot = ref ring[i];
            if (!slot.Fading) continue;
            if (slot.Projector == null) { slot.Fading = false; fading--; continue; }
            float u = Mathf.Clamp01((now - slot.Start) / slot.Duration);
            slot.Projector.fadeFactor = Mathf.Lerp(slot.From, slot.To, u);
            if (u < 1f) continue;
            slot.Fading = false; fading--;
            if (slot.To <= 0f)
            {
                TrackOwner(slot.OwnerId, 0);
                slot.OwnerId = 0;
                slot.Projector.enabled = false;
            }
        }
    }

    internal void Clear()
    {
        Disable(main);
        Disable(ground);
        Disable(gun);
        ownerCounts.Clear();
        mainHead = groundHead = gunHead = fading = 0;
        placeFrame = -1;
        createsThisFrame = wallPlacesThisFrame = groundPlacesThisFrame = 0;
        prewarmMain = prewarmGround = 0;
        warmed = false;
        material = null;
    }

    internal void DestroyAll()
    {
        DestroyRing(main);
        DestroyRing(ground);
        DestroyRing(gun);
        ownerCounts.Clear();
        mainHead = groundHead = gunHead = fading = 0;
        placeFrame = -1;
        createsThisFrame = wallPlacesThisFrame = groundPlacesThisFrame = 0;
        prewarmMain = prewarmGround = 0;
        warmed = false;
        material = null;
    }

    private static void Disable(Slot[] ring)
    {
        for (int i = 0; i < ring.Length; i++)
        {
            if (ring[i].Projector != null) ring[i].Projector.enabled = false;
            ring[i].Fading = false;
            ring[i].OwnerId = 0;
        }
    }

    private static void DestroyRing(Slot[] ring)
    {
        for (int i = 0; i < ring.Length; i++)
        {
            if (ring[i].Projector != null) Object.Destroy(ring[i].Projector.gameObject);
            ring[i] = default;
        }
    }
}
