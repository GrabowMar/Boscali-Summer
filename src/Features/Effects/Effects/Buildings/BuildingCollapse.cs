using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Effects.Buildings
{
    // A dying building keeps being drawn from its own meshes (Graphics.DrawMesh, no GameObjects) while it
    // shudders, leans, sinks and pancakes into a rolling dust cloud; the vanilla rubble is revealed underneath.
    internal sealed class BuildingCollapse
    {
        internal struct Landing
        {
            internal GlobalPosition Center;
            internal Vector2 Half;
            internal float Width, LastHit;
            internal int Stage;
        }

        private struct Part
        {
            internal Mesh Mesh;
            internal Material[] Materials;
            internal Matrix4x4 Local;
            internal int Layer;
            internal MaterialPropertyBlock Block;
            internal bool HasBlock;
        }

        private sealed class Slot
        {
            internal readonly Part[] Parts = new Part[MaxParts];
            internal int Count, Stage;
            internal bool Busy, Ring, Landed, Shadows;
            internal float Start, Hold, Fall, Height, Width, LeanDegrees, NextGhost, LastHit;
            internal Vector3 Pivot, LeanAxis;
            internal GlobalPosition Center;
            internal Vector2 Half;
        }

        internal const int Slots = 4, MaxParts = 16;
        private const float ShadowMetres = 1000f;
        private static readonly List<MeshRenderer> renderers = new List<MeshRenderer>(32);
        private readonly Slot[] slots = new Slot[Slots];
        private readonly BuildingFxRig rig;
        private readonly Action<Landing> landed;

        internal BuildingCollapse(BuildingFxRig rig, Action<Landing> landed)
        {
            this.rig = rig;
            this.landed = landed;
            for (int i = 0; i < Slots; i++) slots[i] = new Slot();
        }

        internal int Active
        {
            get { int active = 0; foreach (Slot slot in slots) if (slot.Busy) active++; return active; }
        }

        internal bool TryBegin(MapBuilding building, GlobalPosition center, Vector2 half, Vector3 away, int stage, float lastHit)
        {
            if (Datum.origin == null) return false;
            Slot slot = null;
            foreach (Slot candidate in slots) if (!candidate.Busy) { slot = candidate; break; }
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
                renderers.Clear();
            }
            if (slot.Count == 0) return false;

            uint seed = Deterministic.Hash(Mathf.RoundToInt((float)center.x), Mathf.RoundToInt((float)center.y),
                Mathf.RoundToInt((float)center.z), 0x5ca1ab1e);
            Vector3 flat = new Vector3(away.x, 0f, away.z);
            if (flat.sqrMagnitude < 0.01f)
            {
                float angle = Deterministic.UnitFloat(seed) * Mathf.PI * 2f;
                flat = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            }
            slot.Busy = true;
            slot.Ring = slot.Landed = false;
            slot.Stage = stage;
            slot.LastHit = lastHit;
            slot.Center = center;
            slot.Half = half;
            slot.Height = Mathf.Max(3f, bounds.size.y);
            slot.Width = 2f * Mathf.Max(half.x, half.y);
            slot.Pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            slot.LeanAxis = Vector3.Cross(Vector3.up, flat.normalized);
            slot.LeanDegrees = Mathf.Clamp(4f + 0.1f * slot.Height, 4f, 12f);
            slot.Hold = HitEscalation.CollapseHold(slot.Height);
            slot.Fall = HitEscalation.CollapseFall(slot.Height);
            slot.Shadows = distance < ShadowMetres;
            slot.Start = Time.timeSinceLevelLoad;
            slot.NextGhost = slot.Start + slot.Hold;
            Blowout(slot, distance);
            return true;
        }

        private static void Add(Slot slot, MeshRenderer renderer, Matrix4x4 toOrigin, ref Bounds bounds, ref bool any)
        {
            if (slot.Count >= MaxParts || renderer == null || !renderer.gameObject.activeInHierarchy) return;
            if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return;
            Material[] materials = renderer.sharedMaterials;
            if (materials.Length == 0) return;
            ref Part part = ref slot.Parts[slot.Count++];
            part.Mesh = filter.sharedMesh;
            part.Materials = materials;
            part.Local = toOrigin * renderer.localToWorldMatrix;
            part.Layer = renderer.gameObject.layer;
            part.HasBlock = renderer.HasPropertyBlock();
            if (part.HasBlock)
            {
                if (part.Block == null) part.Block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(part.Block);
            }
            Bounds world = renderer.bounds;
            Bounds local = new Bounds(toOrigin.MultiplyPoint3x4(world.center), world.size);
            if (!any) { bounds = local; any = true; }
            else bounds.Encapsulate(local);
        }

        // Pressure blows dust out of the windows the instant the structure fails.
        private void Blowout(Slot slot, float distance)
        {
            int tier = HitEscalation.Tier(distance);
            if (tier > 2) return;
            float size = HitEscalation.TierSize(tier);
            float count = HitEscalation.TierCount(tier);
            Vector3 c = slot.Pivot;
            float hx = slot.Half.x, hz = slot.Half.y;
            int puffs = Mathf.Max(2, Mathf.RoundToInt(6 * count));
            for (int level = 1; level <= 3; level++)
            {
                float y = c.y + slot.Height * (0.1f + 0.2f * level);
                for (int i = 0; i < puffs; i++)
                {
                    float a = (i + 0.37f * level) / puffs * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 at = new Vector3(c.x + dir.x * hx, y, c.z + dir.z * hz);
                    rig.Emit(BuildingFxRig.Fx.Curtain, at, dir * UnityEngine.Random.Range(6f, 12f),
                        UnityEngine.Random.Range(5f, 9f) * size, UnityEngine.Random.Range(3f, 5f), new Color32(150, 140, 126, 230));
                }
            }
            if (tier > 0) return;
            int chunks = UnityEngine.Random.Range(20, 31);
            for (int i = 0; i < chunks; i++)
            {
                Vector3 dir = UnityEngine.Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.5f;
                Vector3 at = c + new Vector3(dir.x * hx, slot.Height * 0.5f, dir.z * hz);
                rig.Emit(BuildingFxRig.Fx.Chunks, at, dir * UnityEngine.Random.Range(8f, 20f),
                    UnityEngine.Random.Range(0.8f, 2.2f), UnityEngine.Random.Range(1.6f, 2.6f), BuildingFxRig.Debris());
            }
        }

        internal void Tick()
        {
            if (Datum.origin == null) return;
            float now = Time.timeSinceLevelLoad;
            foreach (Slot slot in slots)
            {
                if (!slot.Busy) continue;
                float t = now - slot.Start;
                float u = Mathf.Clamp01((t - slot.Hold) / slot.Fall);
                Vector3 centre = slot.Pivot;
                int tier = HitEscalation.Tier(WorldEffectCamera.DistanceTo(Datum.origin.TransformPoint(centre)));
                float size = HitEscalation.TierSize(tier), count = HitEscalation.TierCount(tier);
                float maxHalf = Mathf.Max(slot.Half.x, slot.Half.y);
                float spread = Mathf.Clamp(slot.Width / 30f, 0.6f, 2f);

                // Dust ghost: emitted at the falling roofline so the cloud keeps the building's silhouette.
                if (tier <= 2 && t > slot.Hold && u < 1f)
                {
                    float roof = centre.y + slot.Height * (1f - 0.4f * u) - 0.85f * slot.Height * u * u;
                    float step = tier == 2 ? 0.08f : 0.04f;
                    // After a hitch or a far stretch, drop missed ghosts instead of dumping them in one frame.
                    if (slot.NextGhost < now - step) slot.NextGhost = now - step;
                    while (now >= slot.NextGhost)
                    {
                        slot.NextGhost += step;
                        Vector3 at = new Vector3(centre.x + UnityEngine.Random.Range(-slot.Half.x, slot.Half.x), roof,
                            centre.z + UnityEngine.Random.Range(-slot.Half.y, slot.Half.y));
                        rig.Emit(BuildingFxRig.Fx.Plume, at, new Vector3(0f, UnityEngine.Random.Range(1f, 4f), 0f),
                            Mathf.Clamp(0.25f * slot.Width, 6f, 20f) * 0.5f * size, UnityEngine.Random.Range(12f, 20f),
                            new Color32(160, 150, 136, 220));
                    }
                }
                if (!slot.Ring && t >= slot.Hold + 0.45f * slot.Fall)
                {
                    slot.Ring = true;
                    if (tier <= 2) Roll(centre, maxHalf * 1.1f, 18f, 35f, 7f * spread * size, Mathf.RoundToInt(24 * count));
                }
                if (!slot.Landed && t >= slot.Hold + slot.Fall)
                {
                    slot.Landed = true;
                    if (tier <= 2)
                    {
                        Roll(centre, maxHalf * 1.1f, 8f, 14f, 8.5f * spread * size, Mathf.RoundToInt(24 * count));
                        Haze(centre, slot.Half, slot.Width, size, count);
                    }
                    landed(new Landing { Center = slot.Center, Half = slot.Half, Width = slot.Width, Stage = slot.Stage, LastHit = slot.LastHit });
                }
                if (t >= slot.Hold + slot.Fall + 0.2f) Free(slot);
            }
        }

        internal void Roll(Vector3 centre, float radius, float minSpeed, float maxSpeed, float size, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float a = (i + UnityEngine.Random.value * 0.6f) / Mathf.Max(1, count) * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                rig.Emit(BuildingFxRig.Fx.Roll, centre + dir * radius + Vector3.up * 3f,
                    dir * UnityEngine.Random.Range(minSpeed, maxSpeed) + Vector3.up * UnityEngine.Random.Range(0.5f, 2f),
                    size * UnityEngine.Random.Range(0.8f, 1.2f), UnityEngine.Random.Range(6f, 10f), new Color32(132, 120, 104, 235));
            }
        }

        internal void Haze(Vector3 centre, Vector2 half, float width, float size, float count)
        {
            int haze = Mathf.RoundToInt(20 * count), plume = Mathf.RoundToInt(12 * count);
            for (int i = 0; i < haze; i++)
            {
                Vector3 at = centre + new Vector3(UnityEngine.Random.Range(-half.x, half.x), UnityEngine.Random.Range(2f, 12f),
                    UnityEngine.Random.Range(-half.y, half.y));
                rig.Emit(BuildingFxRig.Fx.Curtain, at, UnityEngine.Random.insideUnitSphere * 2f,
                    UnityEngine.Random.Range(8f, 14f) * size, UnityEngine.Random.Range(4f, 7f), new Color32(150, 140, 126, 200));
            }
            for (int i = 0; i < plume; i++)
            {
                Vector3 at = centre + new Vector3(UnityEngine.Random.Range(-half.x, half.x) * 0.6f, 4f,
                    UnityEngine.Random.Range(-half.y, half.y) * 0.6f);
                rig.Emit(BuildingFxRig.Fx.Plume, at, new Vector3(0f, UnityEngine.Random.Range(8f, 14f), 0f) + UnityEngine.Random.insideUnitSphere * 2f,
                    Mathf.Clamp(0.8f * width, 10f, 40f) * 0.5f * size, UnityEngine.Random.Range(14f, 22f), new Color32(140, 130, 118, 230));
            }
        }

        internal void Draw()
        {
            if (Datum.origin == null) return;
            float now = Time.timeSinceLevelLoad;
            Matrix4x4 originToWorld = Datum.origin.localToWorldMatrix;
            foreach (Slot slot in slots)
            {
                if (!slot.Busy || slot.Landed) continue;
                float t = now - slot.Start;
                float u = Mathf.Clamp01((t - slot.Hold) / slot.Fall);
                float sink = 0.85f * slot.Height * u * u;
                float squash = 1f - 0.4f * u;
                Vector3 shake = Vector3.zero;
                if (t < slot.Hold)
                {
                    float fade = 0.15f * (1f - t / slot.Hold);
                    shake = new Vector3(Mathf.Sin(t * Mathf.PI * 56f), 0f, Mathf.Cos(t * Mathf.PI * 46f)) * fade;
                }
                Matrix4x4 pose = Matrix4x4.Translate(slot.Pivot + shake + new Vector3(0f, -sink, 0f)) *
                    Matrix4x4.Rotate(Quaternion.AngleAxis(slot.LeanDegrees * u * u, slot.LeanAxis)) *
                    Matrix4x4.Scale(new Vector3(1f, squash, 1f)) * Matrix4x4.Translate(-slot.Pivot);
                Matrix4x4 frame = originToWorld * pose;
                ShadowCastingMode shadows = slot.Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                for (int p = 0; p < slot.Count; p++)
                {
                    ref Part part = ref slot.Parts[p];
                    if (part.Mesh == null) continue;
                    Matrix4x4 matrix = frame * part.Local;
                    int last = part.Materials.Length - 1;
                    for (int s = 0; s < part.Mesh.subMeshCount; s++)
                    {
                        Material material = part.Materials[Mathf.Min(s, last)];
                        if (material != null)
                            Graphics.DrawMesh(part.Mesh, matrix, material, part.Layer, null, s,
                                part.HasBlock ? part.Block : null, shadows, true);
                    }
                }
            }
        }

        private static void Free(Slot slot)
        {
            slot.Busy = false;
            for (int i = 0; i < slot.Count; i++)
            {
                slot.Parts[i].Mesh = null;
                slot.Parts[i].Materials = null;
                slot.Parts[i].HasBlock = false;
            }
            slot.Count = 0;
        }

        internal void Clear()
        {
            foreach (Slot slot in slots) Free(slot);
        }
    }
}
