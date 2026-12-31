using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// Plays the visible fall of a destroyed map building: copies its meshes, shakes, tilts and sinks them amid dust and
/// debris, and hides the game's own ruin until partway through the fall.
/// </summary>
internal sealed class BuildingCollapse
{
    internal struct Landing
    {
        internal GlobalPosition Center;
        internal Vector2 Half;
        internal float Width, Height, LastHit;
        internal int Stage;
        internal uint Seed;
    }

    private struct Part
    {
        internal Mesh Mesh;
        internal List<Material> Materials;
        internal Matrix4x4 Local;
        internal int Layer;
        internal MaterialPropertyBlock Block;
        internal bool HasBlock;
    }

    private sealed class Slot
    {
        internal readonly Part[] Parts = new Part[MaxParts];
        internal readonly List<Renderer> HiddenRuins = new List<Renderer>(16);
        internal int Count, Stage, OwnerId, PulseCount, NextPulse;
        internal uint Seed;
        internal CollapseArchetype Archetype;
        internal bool Busy, Ring, Landed, Shadows, FlashDone, RuinsRevealed;
        internal float Start, Hold, Fall, Height, Width, LeanDegrees, NextGhost, LastHit;
        internal Vector3 Pivot, LeanAxis, FallDir;
        internal GlobalPosition Center;
        internal Vector2 Half;
    }

    internal const int Slots = 8, MaxParts = 16;
    private const float ShadowMetres = 1000f;
    private static readonly Color32 DustPale = new Color32(168, 158, 144, 232);
    private static readonly Color32 DustWarm = new Color32(142, 130, 114, 238);
    private static readonly Color32 SootDark = new Color32(44, 40, 38, 220);
    private static readonly Color32 FlashCol = new Color32(255, 200, 120, 255);
    private static readonly Color32 FireCol = new Color32(255, 138, 42, 230);
    private static readonly Color32 SparkCol = new Color32(255, 205, 125, 255);
    private static readonly Color32 RingCol = new Color32(182, 166, 142, 210);
    private static readonly List<MeshRenderer> renderers = new List<MeshRenderer>(32);

    private readonly Slot[] slots = new Slot[Slots];
    private readonly BuildingFxRig rig;
    private readonly BuildingDebrisRenderer debris;
    private readonly Action<Landing> landed;

    internal BuildingCollapse(BuildingFxRig rig, BuildingDebrisRenderer debris, Action<Landing> landed)
    {
        this.rig = rig;
        this.debris = debris;
        this.landed = landed;
        for (int i = 0; i < Slots; i++) slots[i] = new Slot();
    }

    internal int Active
    {
        get { int active = 0; foreach (Slot slot in slots) if (slot.Busy) active++; return active; }
    }

    internal bool HasFreeSlot(BuildingFxBudget budget)
    {
        int limit = Mathf.Clamp(budget.CollapseSlots, 2, Slots);
        for (int i = 0; i < limit; i++) if (!slots[i].Busy) return true;
        return false;
    }

    internal bool TryBegin(
        MapBuilding building, GlobalPosition center, Vector2 half, Vector3 away,
        int stage, float lastHit, int ownerId, BuildingFxBudget budget)
    {
        if (building == null || Datum.origin == null) return false;
        int limit = Mathf.Clamp(budget.CollapseSlots, 2, Slots);
        Slot slot = null;
        for (int i = 0; i < limit; i++)
        {
            if (!slots[i].Busy) { slot = slots[i]; break; }
        }
        if (slot == null) return false;

        float distance = WorldEffectCamera.DistanceTo(center.ToLocalPosition());
        slot.Count = 0;
        Matrix4x4 toOrigin = Datum.origin.worldToLocalMatrix;
        Bounds bounds = default;
        bool any = false;
        LODGroup lods = building.GetComponent<LODGroup>();
        if (lods != null)
        {
            LOD[] levels = lods.GetLODs();
            if (levels != null && levels.Length > 0)
            {
                Renderer[] chosen = levels[distance < ShadowMetres ? 0 : levels.Length - 1].renderers;
                if (chosen != null)
                {
                    foreach (Renderer renderer in chosen)
                        if (renderer is MeshRenderer mesh) Add(slot, mesh, toOrigin, ref bounds, ref any);
                }
            }
        }
        if (slot.Count == 0)
        {
            renderers.Clear();
            try
            {
                building.GetComponentsInChildren(false, renderers);
                foreach (MeshRenderer renderer in renderers)
                {
                    if (renderer == null || !renderer.enabled) continue;
                    string name = renderer.name;
                    if (name.IndexOf("colmesh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("_lod1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("_lod2", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("_lod3", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    Add(slot, renderer, toOrigin, ref bounds, ref any);
                }
            }
            finally
            {
                renderers.Clear();
            }
        }
        if (slot.Count == 0) return false;
        if (!Scalar.IsFinite(bounds.center.x) || !Scalar.IsFinite(bounds.center.y) ||
            !Scalar.IsFinite(bounds.center.z) || !Scalar.IsFinite(bounds.size.y))
        {
            slot.Count = 0;
            return false;
        }

        uint seed = Deterministic.Hash(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y),
            Mathf.RoundToInt(center.z), 0x5ca1ab1e);
        Vector3 flat = new Vector3(away.x, 0f, away.z);
        if (flat.sqrMagnitude < 0.01f)
        {
            float angle = Deterministic.UnitFloat(seed) * Mathf.PI * 2f;
            flat = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }
        else
        {
            flat.Normalize();
        }

        Vector2 clampedHalf = new Vector2(Mathf.Clamp(half.x, 2f, 45f), Mathf.Clamp(half.y, 2f, 45f));
        float height = Mathf.Clamp(bounds.size.y, 3f, 180f);
        float width = 2f * Mathf.Max(clampedHalf.x, clampedHalf.y);
        CollapseArchetype archetype = CollapseKinematics.Classify(height, width);
        float fallScale = archetype == CollapseArchetype.ToppleShear ? 1.18f :
            archetype == CollapseArchetype.RoofCaveIn ? 0.84f : 1f;

        slot.Busy = true;
        slot.Ring = slot.Landed = slot.FlashDone = slot.RuinsRevealed = false;
        slot.HiddenRuins.Clear();
        slot.Stage = stage;
        slot.OwnerId = ownerId;
        slot.Seed = seed;
        slot.Archetype = archetype;
        slot.LastHit = lastHit;
        slot.Center = center;
        slot.Half = clampedHalf;
        slot.Height = height;
        slot.Width = width;
        slot.Pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        slot.FallDir = flat;
        slot.LeanAxis = Vector3.Cross(Vector3.up, flat);
        slot.LeanDegrees = CollapseKinematics.MaxLeanDegrees(archetype, height, width, seed);
        slot.Hold = HitEscalation.CollapseHold(height) + HitEscalation.CollapseDelayJitter(seed);
        slot.Fall = HitEscalation.CollapseFall(height) * fallScale;
        slot.PulseCount = CollapseKinematics.FloorPulseCount(archetype, height);
        slot.NextPulse = 0;
        slot.Shadows = distance < ShadowMetres;
        slot.Start = Time.timeSinceLevelLoad;
        slot.NextGhost = slot.Start + slot.Hold;

        Blowout(slot, distance, budget);
        return true;
    }

    internal void DeferRuinVisual(int ownerId, Transform ruinRoot)
    {
        if (ownerId == 0 || ruinRoot == null || ruinRoot.parent != null) return;
        Slot target = null;
        for (int i = 0; i < Slots; i++)
        {
            Slot slot = slots[i];
            if (slot.Busy && slot.OwnerId == ownerId && !slot.RuinsRevealed) { target = slot; break; }
        }
        if (target == null) return;
        if (ruinRoot.GetComponent<MapBuilding>() != null || ruinRoot.GetComponent<Unit>() != null) return;
        target.HiddenRuins.Clear();
        ruinRoot.GetComponentsInChildren(false, target.HiddenRuins);
        for (int r = target.HiddenRuins.Count - 1; r >= 0; r--)
        {
            Renderer rend = target.HiddenRuins[r];
            if (rend == null || !rend.enabled || rend is ParticleSystemRenderer)
                target.HiddenRuins.RemoveAt(r);
            else
                rend.enabled = false;
        }
    }

    private static void RevealRuins(Slot slot)
    {
        if (slot.RuinsRevealed) return;
        slot.RuinsRevealed = true;
        for (int i = 0; i < slot.HiddenRuins.Count; i++)
        {
            Renderer rend = slot.HiddenRuins[i];
            if (rend != null) rend.enabled = true;
        }
        slot.HiddenRuins.Clear();
    }

    private static void Add(Slot slot, MeshRenderer renderer, Matrix4x4 toOrigin, ref Bounds bounds, ref bool any)
    {
        if (slot.Count >= MaxParts || renderer == null || !renderer.gameObject.activeInHierarchy) return;
        if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return;
        ref Part candidate = ref slot.Parts[slot.Count];
        if (candidate.Materials == null) candidate.Materials = new List<Material>(4);
        candidate.Materials.Clear();
        renderer.GetSharedMaterials(candidate.Materials);
        if (candidate.Materials.Count == 0) return;
        slot.Count++;
        candidate.Mesh = filter.sharedMesh;
        candidate.Local = toOrigin * renderer.localToWorldMatrix;
        candidate.Layer = renderer.gameObject.layer;
        candidate.HasBlock = renderer.HasPropertyBlock();
        if (candidate.HasBlock)
        {
            if (candidate.Block == null) candidate.Block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(candidate.Block);
        }
        Bounds world = renderer.bounds;
        Bounds local = new Bounds(toOrigin.MultiplyPoint3x4(world.center), world.size);
        if (!any) { bounds = local; any = true; }
        else bounds.Encapsulate(local);
    }

    private void Blowout(Slot slot, float distance, BuildingFxBudget budget)
    {
        int tier = HitEscalation.Tier(distance);
        if (tier > 2) return;
        float load = Mathf.Max(0.35f, BuildingFxBudget.ParticleLoadScale(rig.Live, budget.MaxLiveParticles));
        float size = HitEscalation.TierSize(tier);
        float count = HitEscalation.TierCount(tier) * load;
        Vector3 c = slot.Pivot;
        float hx = slot.Half.x, hz = slot.Half.y;

        if (slot.Archetype == CollapseArchetype.ToppleShear)
        {
            float shearY = c.y + slot.Height * 0.36f;
            EmitFloorJets(c, hx, hz, shearY, Mathf.Max(3, Mathf.RoundToInt(8 * count)), 10f, 20f, size, DustPale);
            EmitFloorJets(c, hx, hz, c.y + slot.Height * 0.12f, Mathf.Max(2, Mathf.RoundToInt(6 * count)), 8f, 16f, size, DustWarm);
        }
        else
        {
            int puffs = Mathf.Max(2, Mathf.RoundToInt(6 * count));
            int levels = slot.Archetype == CollapseArchetype.RoofCaveIn ? 2 : 3;
            for (int level = 1; level <= levels; level++)
            {
                float y = c.y + slot.Height * (0.12f + 0.24f * level);
                EmitFloorJets(c, hx, hz, y, puffs, 7f, 15f, size, DustPale);
            }
        }

        Vector3 core = new Vector3(c.x, c.y + slot.Height * 0.35f, c.z);
        if (tier <= 1)
        {
            float flashSize = Mathf.Clamp(slot.Width * 0.9f, 10f, 34f);
            rig.Emit(BuildingFxRig.Fx.Flash, core, Vector3.zero, flashSize, 0.26f, FlashCol);
            debris.AddTransientGlow(core, flashSize * 0.55f, flashSize * 1.15f, 0.65f, new Color(1f, 0.58f, 0.18f, 0.85f));
            if (slot.Stage >= 3)
            {
                for (int f = 0; f < 3; f++)
                    rig.Emit(BuildingFxRig.Fx.Fireball, core + UnityEngine.Random.insideUnitSphere * (slot.Width * 0.22f),
                        Vector3.up * UnityEngine.Random.Range(4f, 10f) + UnityEngine.Random.insideUnitSphere * 4f,
                        Mathf.Clamp(slot.Width * 0.45f, 6f, 18f), UnityEngine.Random.Range(1.2f, 2.2f), FireCol);
            }
        }

        if (tier <= 1)
        {
            int slabs = tier == 0 ? Mathf.Clamp(Mathf.RoundToInt(slot.Height * 0.35f), 5, 12) : 4;
            debris.SpawnDebrisBurst(core, slot.FallDir + Vector3.up * 0.3f, c.y, slabs, 10f, 26f,
                Mathf.Clamp(slot.Width / 24f, 0.7f, 1.45f), slot.Height >= 14f, budget);
        }

        if (tier > 0) return;
        int chunks = UnityEngine.Random.Range(16, 26);
        for (int i = 0; i < chunks; i++)
        {
            Vector3 dir = UnityEngine.Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.55f;
            Vector3 at = c + new Vector3(dir.x * hx, slot.Height * UnityEngine.Random.Range(0.25f, 0.75f), dir.z * hz);
            rig.Emit(BuildingFxRig.Fx.Chunks, at, dir * UnityEngine.Random.Range(9f, 24f),
                UnityEngine.Random.Range(0.9f, 2.4f), UnityEngine.Random.Range(1.6f, 2.8f), BuildingFxRig.Debris());
        }
        for (int s = 0; s < 8; s++)
        {
            Vector3 dir = UnityEngine.Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.4f;
            rig.Emit(BuildingFxRig.Fx.Sparks, core, dir * UnityEngine.Random.Range(14f, 32f), 0.28f, 0.65f, SparkCol);
        }
    }

    private void EmitFloorJets(
        Vector3 c, float hx, float hz, float y, int count,
        float minSpeed, float maxSpeed, float sizeScale, Color32 color)
    {
        for (int i = 0; i < count; i++)
        {
            float a = (i + UnityEngine.Random.value * 0.45f) / Mathf.Max(1, count) * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 at = new Vector3(c.x + dir.x * hx, y, c.z + dir.z * hz);
            rig.Emit(BuildingFxRig.Fx.Curtain, at, dir * UnityEngine.Random.Range(minSpeed, maxSpeed) + Vector3.up * UnityEngine.Random.Range(-1f, 2.5f),
                UnityEngine.Random.Range(5.2f, 9.6f) * sizeScale, UnityEngine.Random.Range(2.8f, 4.8f), color);
        }
    }

    internal void Tick(BuildingFxBudget budget)
    {
        if (Datum.origin == null) return;
        float now = Time.timeSinceLevelLoad;
        float load = Mathf.Max(0.35f, BuildingFxBudget.ParticleLoadScale(rig.Live, budget.MaxLiveParticles));
        foreach (Slot slot in slots)
        {
            if (!slot.Busy) continue;
            float t = now - slot.Start;
            CollapsePose pose = CollapseKinematics.Evaluate(
                slot.Archetype, slot.Height, slot.Width, t, slot.Hold, slot.Fall, slot.LeanDegrees);
            float u = pose.ProgressU;
            Vector3 centre = slot.Pivot + slot.FallDir * (pose.LateralShift * 0.5f);
            float distance = WorldEffectCamera.DistanceTo(Datum.origin.TransformPoint(centre));
            int tier = HitEscalation.Tier(distance);
            float size = HitEscalation.TierSize(tier), count = HitEscalation.TierCount(tier) * load;
            float maxHalf = Mathf.Max(slot.Half.x, slot.Half.y);
            float spread = Mathf.Clamp(slot.Width / 28f, 0.7f, 2.0f);

            // Progressive floor-by-floor failure pulses while falling.
            while (slot.NextPulse < slot.PulseCount && u >= CollapseKinematics.FloorPulseProgress(slot.NextPulse, slot.PulseCount))
            {
                int pulseIdx = slot.NextPulse++;
                if (tier <= 2)
                {
                    float pulseY = slot.Pivot.y + Mathf.Max(2f, pose.RoofY * 0.58f);
                    int jetCount = Mathf.Max(2, Mathf.RoundToInt(6 * count));
                    EmitFloorJets(centre, slot.Half.x, slot.Half.y, pulseY, jetCount, 10f, 22f, size, DustPale);
                    if (tier == 0)
                    {
                        debris.SpawnDebrisBurst(new Vector3(centre.x, pulseY, centre.z),
                            slot.FallDir + Vector3.up * 0.2f, slot.Pivot.y, 4, 8f, 20f,
                            Mathf.Clamp(slot.Width / 26f, 0.65f, 1.3f), slot.Archetype == CollapseArchetype.ToppleShear, budget);
                    }
                    if (!slot.FlashDone && (pulseIdx == 0 && (slot.Stage >= 3 || slot.Archetype == CollapseArchetype.ToppleShear)))
                    {
                        slot.FlashDone = true;
                        Vector3 burstAt = new Vector3(centre.x, pulseY, centre.z);
                        rig.Emit(BuildingFxRig.Fx.Fireball, burstAt, Vector3.up * 5f + slot.FallDir * 4f,
                            Mathf.Clamp(slot.Width * 0.45f, 6f, 18f), 1.4f, FireCol);
                        debris.AddTransientGlow(burstAt, 8f, 22f, 0.9f, new Color(1f, 0.52f, 0.14f, 0.78f));
                    }
                }
            }

            // Rising dust curtain enveloping the falling silhouette (short-lived so ruins clear quickly).
            if (tier <= 2 && t > slot.Hold && u < 1f)
            {
                float roof = slot.Pivot.y + pose.RoofY;
                float step = (tier == 2 ? 0.11f : 0.068f) / Mathf.Max(0.45f, load);
                if (slot.NextGhost < now - step) slot.NextGhost = now - step;
                while (now >= slot.NextGhost)
                {
                    slot.NextGhost += step;
                    Vector3 at = new Vector3(centre.x + UnityEngine.Random.Range(-slot.Half.x, slot.Half.x), roof,
                        centre.z + UnityEngine.Random.Range(-slot.Half.y, slot.Half.y));
                    rig.Emit(BuildingFxRig.Fx.Plume, at, new Vector3(0f, UnityEngine.Random.Range(2f, 5.5f), 0f),
                        Mathf.Clamp(0.30f * slot.Width, 6.5f, 20f) * 0.5f * size, UnityEngine.Random.Range(9f, 15f), DustPale);
                    if (slot.Stage >= 3)
                        rig.Emit(BuildingFxRig.Fx.Dark, at, Vector3.up * UnityEngine.Random.Range(4.2f, 6.8f),
                            Mathf.Clamp(0.36f * slot.Width, 7.5f, 20f) * 0.5f * size, UnityEngine.Random.Range(9f, 14f), SootDark);
                }
            }

            // Mid-fall pyroclastic street-canyon base surge.
            if (!slot.Ring && u >= 0.42f)
            {
                slot.Ring = true;
                if (tier <= 2)
                {
                    BaseSurge(centre, maxHalf * 1.05f, 22f, 40f, 8.8f * spread * size, Mathf.Max(4, Mathf.RoundToInt(16 * count)));
                    Roll(centre, maxHalf * 1.1f, 14f, 30f, 7.6f * spread * size, Mathf.Max(4, Mathf.RoundToInt(14 * count)));
                }
            }

            // Reveal the vanilla gutted ruin skeleton once the falling facade is buried in dust.
            if (!slot.RuinsRevealed && u >= 0.60f)
                RevealRuins(slot);

            // Impact landing: expanding shock ring, billowing dust cloud, 3D debris scatter & handoff to persistent rubble.
            if (!slot.Landed && t >= slot.Hold + slot.Fall)
            {
                slot.Landed = true;
                RevealRuins(slot);
                if (tier <= 2)
                {
                    BaseSurge(centre, maxHalf * 1.15f, 14f, 28f, 10f * spread * size, Mathf.Max(4, Mathf.RoundToInt(18 * count)));
                    Roll(centre, maxHalf * 1.15f, 8f, 17f, 8.8f * spread * size, Mathf.Max(4, Mathf.RoundToInt(16 * count)));
                    rig.Emit(BuildingFxRig.Fx.ShockRing, centre + Vector3.up * 1.6f, Vector3.zero,
                        Mathf.Clamp(slot.Width * 2.8f + slot.Height * 0.9f, 36f, 140f), 1.35f, RingCol);
                    Haze(centre, slot.Half, slot.Width, slot.Height, size, count);
                    if (tier <= 1)
                    {
                        int endSlabs = tier == 0 ? 10 : 5;
                        debris.SpawnDebrisBurst(centre + Vector3.up * 2.5f, slot.FallDir + Vector3.up * 0.4f, slot.Pivot.y,
                            endSlabs, 12f, 28f, Mathf.Clamp(slot.Width / 22f, 0.7f, 1.5f), true, budget);
                    }
                    if (slot.Stage >= 2)
                    {
                        debris.AddTransientGlow(centre + Vector3.up * 3f, 8f, Mathf.Clamp(slot.Width * 0.9f, 12f, 28f),
                            2.2f, new Color(1f, 0.46f, 0.12f, 0.65f));
                    }
                }
                landed(new Landing
                {
                    Center = slot.Center,
                    Half = slot.Half,
                    Width = slot.Width,
                    Height = slot.Height,
                    Stage = slot.Stage,
                    LastHit = slot.LastHit,
                    Seed = slot.Seed
                });
            }
            if (t >= slot.Hold + slot.Fall + 0.2f) Free(slot);
        }
    }

    internal void BaseSurge(Vector3 centre, float radius, float minSpeed, float maxSpeed, float size, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float a = (i + UnityEngine.Random.value * 0.6f) / Mathf.Max(1, count) * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            rig.Emit(BuildingFxRig.Fx.BaseSurge, centre + dir * radius + Vector3.up * 2.4f,
                dir * UnityEngine.Random.Range(minSpeed, maxSpeed) + Vector3.up * UnityEngine.Random.Range(0.4f, 2.0f),
                size * UnityEngine.Random.Range(0.85f, 1.2f), UnityEngine.Random.Range(5.5f, 9.5f), DustPale);
        }
    }

    internal void Roll(Vector3 centre, float radius, float minSpeed, float maxSpeed, float size, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float a = (i + UnityEngine.Random.value * 0.6f) / Mathf.Max(1, count) * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            rig.Emit(BuildingFxRig.Fx.Roll, centre + dir * radius + Vector3.up * 3.0f,
                dir * UnityEngine.Random.Range(minSpeed, maxSpeed) + Vector3.up * UnityEngine.Random.Range(0.6f, 2.2f),
                size * UnityEngine.Random.Range(0.85f, 1.2f), UnityEngine.Random.Range(5.5f, 9.0f), DustWarm);
        }
    }

    internal void Haze(Vector3 centre, Vector2 half, float width, float height, float size, float count)
    {
        int haze = Mathf.Max(3, Mathf.RoundToInt(14 * count));
        int plume = Mathf.Max(3, Mathf.RoundToInt(10 * count));
        float maxH = Mathf.Clamp(height * 0.50f, 7f, 22f);
        for (int i = 0; i < haze; i++)
        {
            Vector3 at = centre + new Vector3(UnityEngine.Random.Range(-half.x, half.x) * 1.1f,
                UnityEngine.Random.Range(2f, maxH), UnityEngine.Random.Range(-half.y, half.y) * 1.1f);
            rig.Emit(BuildingFxRig.Fx.Curtain, at, UnityEngine.Random.insideUnitSphere * 3f + Vector3.up * 1.4f,
                UnityEngine.Random.Range(8.5f, 14f) * size, UnityEngine.Random.Range(4.0f, 7.0f), DustPale);
        }
        for (int i = 0; i < plume; i++)
        {
            Vector3 at = centre + new Vector3(UnityEngine.Random.Range(-half.x, half.x) * 0.65f, 4f,
                UnityEngine.Random.Range(-half.y, half.y) * 0.65f);
            rig.Emit(BuildingFxRig.Fx.Plume, at, new Vector3(0f, UnityEngine.Random.Range(8f, 14f), 0f) + UnityEngine.Random.insideUnitSphere * 2.5f,
                Mathf.Clamp(0.85f * width, 11f, 38f) * 0.5f * size, UnityEngine.Random.Range(10f, 16f), DustWarm);
        }
    }

    internal void Draw()
    {
        if (Datum.origin == null) return;
        float now = Time.timeSinceLevelLoad;
        Matrix4x4 originToWorld = Datum.origin.localToWorldMatrix;
        float night = LightPoints.NightLevel();
        float fireLightIntensity = 12f + night * 46f;

        foreach (Slot slot in slots)
        {
            if (!slot.Busy || slot.Landed) continue;
            float t = now - slot.Start;
            CollapsePose pose = CollapseKinematics.Evaluate(
                slot.Archetype, slot.Height, slot.Width, t, slot.Hold, slot.Fall, slot.LeanDegrees);
            Vector3 shake = pose.ShakeAmp > 0.001f
                ? new Vector3(Mathf.Sin(t * Mathf.PI * 56f), 0f, Mathf.Cos(t * Mathf.PI * 46f)) * pose.ShakeAmp
                : Vector3.zero;
            Vector3 shift = slot.FallDir * pose.LateralShift;
            Matrix4x4 poseMatrix = Matrix4x4.Translate(slot.Pivot + shake + shift + new Vector3(0f, -pose.Sink, 0f)) *
                Matrix4x4.Rotate(Quaternion.AngleAxis(pose.TiltDeg, slot.LeanAxis)) *
                Matrix4x4.Scale(new Vector3(1f, pose.SquashY, 1f)) * Matrix4x4.Translate(-slot.Pivot);
            Matrix4x4 frame = originToWorld * poseMatrix;
            ShadowCastingMode shadows = slot.Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            for (int p = 0; p < slot.Count; p++)
            {
                ref Part part = ref slot.Parts[p];
                if (part.Mesh == null || part.Materials == null || part.Materials.Count == 0) continue;
                Matrix4x4 matrix = frame * part.Local;
                int last = part.Materials.Count - 1;
                for (int s = 0; s < part.Mesh.subMeshCount; s++)
                {
                    Material material = part.Materials[Mathf.Min(s, last)];
                    if (material != null)
                        Graphics.DrawMesh(part.Mesh, matrix, material, part.Layer, null, s,
                            part.HasBlock ? part.Block : null, shadows, true);
                }
            }

            if (slot.Stage >= 3)
            {
                Vector3 localFire = originToWorld.MultiplyPoint3x4(slot.Pivot + shift + Vector3.up * Mathf.Max(2f, pose.RoofY * 0.55f));
                debris.PushGlow(localFire, Mathf.Clamp(slot.Width * 0.72f, 8f, 20f),
                    new Color(1f, 0.45f, 0.12f, 0.36f * (1f - pose.ProgressU * 0.5f)));
                if (night > 0.08f)
                    debris.OfferLight(localFire, Mathf.Clamp(slot.Width * 2.5f, 45f, 85f),
                        fireLightIntensity, new Color(1f, 0.44f, 0.10f), 1.8f);
            }
        }
    }

    private static void Free(Slot slot)
    {
        RevealRuins(slot);
        slot.Busy = false;
        for (int i = 0; i < slot.Count; i++)
        {
            slot.Parts[i].Mesh = null;
            slot.Parts[i].Materials?.Clear();
            slot.Parts[i].HasBlock = false;
            if (slot.Parts[i].Block != null) slot.Parts[i].Block.Clear();
        }
        slot.Count = 0;
    }

    internal void Clear()
    {
        foreach (Slot slot in slots) Free(slot);
    }
}
