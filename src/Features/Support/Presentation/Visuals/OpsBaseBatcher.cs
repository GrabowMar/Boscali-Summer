using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Merges all settled FOB field-kit props into at most TWO static multi-submesh objects per FOB (one shadow-casting
/// hero mesh for walls, bunkers, tents, masts &amp; structures, and one shadow-free detail mesh for low ground curbs,
/// wire, sandbags &amp; small clutter). Collapses ~320 GameObjects / ~1,200 draw calls down to 2 renderers / ~20 draw calls.
/// </summary>
internal static class OpsBaseBatcher
{
    private const float HeroCullHeight = 0.005f;
    private const float DetailCullHeight = 0.022f;

    internal readonly struct SettledSpec
    {
        public readonly long Key;
        public readonly OpsProp Prop;
        public readonly GlobalPosition GlobalPos;
        public readonly Quaternion WorldRot;

        public SettledSpec(long key, OpsProp prop, GlobalPosition globalPos, Quaternion worldRot)
        {
            Key = key;
            Prop = prop;
            GlobalPos = globalPos;
            WorldRot = worldRot;
        }
    }

    internal sealed class Baked
    {
        public GameObject HeroGo;
        public GameObject DetailGo;
        public Mesh HeroMesh;
        public Mesh DetailMesh;

        public void Dispose()
        {
            if (HeroGo != null) { UnityEngine.Object.Destroy(HeroGo); HeroGo = null; }
            if (DetailGo != null) { UnityEngine.Object.Destroy(DetailGo); DetailGo = null; }
            if (HeroMesh != null) { UnityEngine.Object.Destroy(HeroMesh); HeroMesh = null; }
            if (DetailMesh != null) { UnityEngine.Object.Destroy(DetailMesh); DetailMesh = null; }
        }
    }

    /// <summary>Low ground-hugging clutter &amp; field-hide edges that skip distant shadow passes and LOD-cull earlier.</summary>
    internal static bool IsDetailProp(OpsProp prop) => prop switch
    {
        OpsProp.PlotApron or OpsProp.HubPad or OpsProp.HelipadMat or OpsProp.LzPanels or
            OpsProp.Sandbag2 or OpsProp.Sandbag4 or OpsProp.SandbagCorner or OpsProp.SandbagArc or
            OpsProp.Wire6 or OpsProp.JerseyBarrier6 or OpsProp.ScrapBarricade or
            OpsProp.CratesS or OpsProp.Pallets or OpsProp.Drums or OpsProp.GearPile or
            OpsProp.Jerrycans or OpsProp.CableDrums or OpsProp.TableRadio or OpsProp.FieldTable or
            OpsProp.WaterPoint or OpsProp.AimingCircle or OpsProp.WreckedWall => true,
        _ => false,
    };

    private static readonly Dictionary<Material, List<CombineInstance>> heroBuckets = new Dictionary<Material, List<CombineInstance>>(16);
    private static readonly Dictionary<Material, List<CombineInstance>> detailBuckets = new Dictionary<Material, List<CombineInstance>>(16);

    /// <summary>
    /// Merges <paramref name="specs"/> into up to two static batched meshes parented under <paramref name="root"/>.
    /// Any prop whose prefab mesh is not readable is appended to <paramref name="unbatched"/> so it still renders.
    /// </summary>
    internal static Baked Bake(
        int baseId,
        Transform root,
        GlobalPosition originGlobal,
        IReadOnlyList<SettledSpec> specs,
        List<SettledSpec> unbatched)
    {
        ClearBuckets(heroBuckets);
        ClearBuckets(detailBuckets);
        unbatched.Clear();

        if (specs == null || specs.Count == 0 || root == null) return null;

        for (int i = 0; i < specs.Count; i++)
        {
            SettledSpec spec = specs[i];
            if (!SpaceBundleCache.TryGetPropMesh(OpsBaseLayout.PrefabName(spec.Prop), out Mesh mesh, out Material[] mats, out Vector3 scale) ||
                mesh == null || mats == null || mats.Length == 0 || !mesh.isReadable)
            {
                unbatched.Add(spec);
                continue;
            }

            Dictionary<Material, List<CombineInstance>> target = IsDetailProp(spec.Prop) ? detailBuckets : heroBuckets;
            var rel = new Vector3(
                spec.GlobalPos.x - originGlobal.x,
                spec.GlobalPos.y - originGlobal.y,
                spec.GlobalPos.z - originGlobal.z);
            Matrix4x4 xf = Matrix4x4.TRS(rel, spec.WorldRot, scale);
            int subCount = Math.Min(mesh.subMeshCount, mats.Length);
            for (int s = 0; s < subCount; s++)
            {
                Material mat = mats[s];
                if (mat == null) continue;
                if (!target.TryGetValue(mat, out List<CombineInstance> list))
                    target[mat] = list = new List<CombineInstance>(32);
                list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = xf });
            }
        }

        Vector3 originLocal = originGlobal.ToLocalPosition();
        var baked = new Baked();
        if (heroBuckets.Count > 0)
        {
            baked.HeroMesh = BuildCombinedMesh("FOB_Hero_" + baseId, heroBuckets, out Material[] heroMats);
            if (baked.HeroMesh != null)
                baked.HeroGo = CreateObject("FOB_StaticHero", root, originLocal, baked.HeroMesh, heroMats, ShadowCastingMode.On, HeroCullHeight);
        }
        if (detailBuckets.Count > 0)
        {
            baked.DetailMesh = BuildCombinedMesh("FOB_Detail_" + baseId, detailBuckets, out Material[] detailMats);
            if (baked.DetailMesh != null)
                baked.DetailGo = CreateObject("FOB_StaticDetail", root, originLocal, baked.DetailMesh, detailMats, ShadowCastingMode.Off, DetailCullHeight);
        }

        ClearBuckets(heroBuckets);
        ClearBuckets(detailBuckets);
        return baked;
    }

    private static Mesh BuildCombinedMesh(
        string name,
        Dictionary<Material, List<CombineInstance>> buckets,
        out Material[] materials)
    {
        var matList = new List<Material>(buckets.Count);
        var tempMeshes = new List<Mesh>(buckets.Count);
        var finalCombines = new List<CombineInstance>(buckets.Count);
        int totalVerts = 0;

        try
        {
            foreach (KeyValuePair<Material, List<CombineInstance>> kv in buckets)
            {
                List<CombineInstance> list = kv.Value;
                if (list.Count == 0) continue;
                var part = new Mesh { indexFormat = IndexFormat.UInt16 };
                var bucketArr = new CombineInstance[list.Count];
                list.CopyTo(bucketArr);
                int estVerts = 0;
                for (int k = 0; k < bucketArr.Length; k++)
                    if (bucketArr[k].mesh != null) estVerts += bucketArr[k].mesh.vertexCount;
                if (estVerts > ushort.MaxValue) part.indexFormat = IndexFormat.UInt32;
                part.CombineMeshes(bucketArr, mergeSubMeshes: true, useMatrices: true, hasLightmapData: false);
                if (part.vertexCount == 0)
                {
                    UnityEngine.Object.Destroy(part);
                    continue;
                }
                totalVerts += part.vertexCount;
                tempMeshes.Add(part);
                matList.Add(kv.Key);
                finalCombines.Add(new CombineInstance { mesh = part, subMeshIndex = 0, transform = Matrix4x4.identity });
            }

            if (finalCombines.Count == 0)
            {
                materials = Array.Empty<Material>();
                return null;
            }

            var merged = new Mesh
            {
                name = name,
                indexFormat = totalVerts <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
            };
            var finalArr = new CombineInstance[finalCombines.Count];
            finalCombines.CopyTo(finalArr);
            merged.CombineMeshes(finalArr, mergeSubMeshes: false, useMatrices: false, hasLightmapData: false);
            merged.RecalculateBounds();
            merged.UploadMeshData(markNoLongerReadable: true);
            materials = new Material[matList.Count];
            matList.CopyTo(materials);
            return merged;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("OpsBaseBatcher.BuildCombinedMesh", ex);
            materials = Array.Empty<Material>();
            return null;
        }
        finally
        {
            for (int i = 0; i < tempMeshes.Count; i++)
                if (tempMeshes[i] != null) UnityEngine.Object.Destroy(tempMeshes[i]);
        }
    }

    private static GameObject CreateObject(
        string name,
        Transform root,
        Vector3 originLocal,
        Mesh mesh,
        Material[] materials,
        ShadowCastingMode shadows,
        float cullHeight)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.SetPositionAndRotation(originLocal, Quaternion.identity);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = materials;
        mr.shadowCastingMode = shadows;
        mr.receiveShadows = true;
        LODGroup lod = go.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(cullHeight, new Renderer[] { mr }) });
        lod.RecalculateBounds();
        return go;
    }

    private static void ClearBuckets(Dictionary<Material, List<CombineInstance>> buckets)
    {
        foreach (List<CombineInstance> list in buckets.Values) list.Clear();
        buckets.Clear();
    }
}
