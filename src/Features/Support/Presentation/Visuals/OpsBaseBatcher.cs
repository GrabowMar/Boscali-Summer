using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Merges all settled FOB field-kit props into at most TWO static combined meshes per FOB:
/// - <c>FOB_StaticHero</c> with zero-VRAM two-tier LOD shadow culling: LOD0 (1.0 -&gt; 0.045) casts shadows into the
///   sun shadow map; LOD1 (<c>FOB_StaticHero_Far</c>, 0.045 -&gt; 0.005) shares the exact same <see cref="Mesh"/> and
///   material array with <see cref="ShadowCastingMode.Off"/> so distant FOBs never pollute the shadow pass.
/// - <c>FOB_StaticDetail</c> (<see cref="ShadowCastingMode.Off"/>, culls at 0.028) for low ground clutter, wire,
///   sandbags, crates, tables, water points and rubble edges.
/// Collapses ~120+ GameObjects down to 3 active LOD-managed renderers (4 MeshRenderer components total with ground).
/// </summary>
internal static class OpsBaseBatcher
{
    internal const float HeroShadowCullHeight = OpsBaseLayout.HeroShadowCullHeight;
    internal const float HeroCullHeight = OpsBaseLayout.HeroCullHeight;
    internal const float DetailCullHeight = OpsBaseLayout.DetailCullHeight;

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
        public GameObject HeroFarGo;
        public GameObject DetailGo;
        public Mesh HeroMesh;
        public Mesh DetailMesh;

        public void Dispose()
        {
            if (HeroFarGo != null) { UnityEngine.Object.Destroy(HeroFarGo); HeroFarGo = null; }
            if (HeroGo != null) { UnityEngine.Object.Destroy(HeroGo); HeroGo = null; }
            if (DetailGo != null) { UnityEngine.Object.Destroy(DetailGo); DetailGo = null; }
            if (HeroMesh != null) { UnityEngine.Object.Destroy(HeroMesh); HeroMesh = null; }
            if (DetailMesh != null) { UnityEngine.Object.Destroy(DetailMesh); DetailMesh = null; }
        }
    }

    /// <summary>Low ground-hugging clutter &amp; field-hide edges that skip shadow passes and LOD-cull earlier.</summary>
    internal static bool IsDetailProp(OpsProp prop) => OpsBaseLayout.IsDetailProp(prop);

    private static readonly Dictionary<Material, List<CombineInstance>> heroBuckets = new Dictionary<Material, List<CombineInstance>>(16);
    private static readonly Dictionary<Material, List<CombineInstance>> detailBuckets = new Dictionary<Material, List<CombineInstance>>(16);
    private static readonly List<List<CombineInstance>> bucketListPool = new List<List<CombineInstance>>(32);
    private static readonly List<Material> matScratch = new List<Material>(16);
    private static readonly List<Mesh> tempMeshScratch = new List<Mesh>(16);
    private static readonly List<CombineInstance> finalCombineScratch = new List<CombineInstance>(16);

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
                    target[mat] = list = RentList();
                list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = xf });
            }
        }

        Vector3 originLocal = originGlobal.ToLocalPosition();
        var baked = new Baked();
        if (heroBuckets.Count > 0)
        {
            baked.HeroMesh = BuildCombinedMesh("FOB_Hero_" + baseId, heroBuckets, out Material[] heroMats);
            if (baked.HeroMesh != null)
                CreateHeroWithShadowLod(root, originLocal, baked.HeroMesh, heroMats, out baked.HeroGo, out baked.HeroFarGo);
        }
        if (detailBuckets.Count > 0)
        {
            baked.DetailMesh = BuildCombinedMesh("FOB_Detail_" + baseId, detailBuckets, out Material[] detailMats);
            if (baked.DetailMesh != null)
                baked.DetailGo = CreateDetailObject("FOB_StaticDetail", root, originLocal, baked.DetailMesh, detailMats, DetailCullHeight);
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
        matScratch.Clear();
        tempMeshScratch.Clear();
        finalCombineScratch.Clear();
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
                tempMeshScratch.Add(part);
                matScratch.Add(kv.Key);
                finalCombineScratch.Add(new CombineInstance { mesh = part, subMeshIndex = 0, transform = Matrix4x4.identity });
            }

            if (finalCombineScratch.Count == 0)
            {
                materials = Array.Empty<Material>();
                return null;
            }

            var merged = new Mesh
            {
                name = name,
                indexFormat = totalVerts <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
            };
            var finalArr = new CombineInstance[finalCombineScratch.Count];
            finalCombineScratch.CopyTo(finalArr);
            merged.CombineMeshes(finalArr, mergeSubMeshes: false, useMatrices: false, hasLightmapData: false);
            merged.RecalculateBounds();
            merged.UploadMeshData(markNoLongerReadable: true);
            materials = new Material[matScratch.Count];
            matScratch.CopyTo(materials);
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
            for (int i = 0; i < tempMeshScratch.Count; i++)
                if (tempMeshScratch[i] != null) UnityEngine.Object.Destroy(tempMeshScratch[i]);
            tempMeshScratch.Clear();
            matScratch.Clear();
            finalCombineScratch.Clear();
        }
    }

    private static void CreateHeroWithShadowLod(
        Transform root,
        Vector3 originLocal,
        Mesh mesh,
        Material[] materials,
        out GameObject nearGo,
        out GameObject farGo)
    {
        nearGo = new GameObject("FOB_StaticHero");
        nearGo.transform.SetParent(root, false);
        nearGo.transform.SetPositionAndRotation(originLocal, Quaternion.identity);
        nearGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mrNear = nearGo.AddComponent<MeshRenderer>();
        mrNear.sharedMaterials = materials;
        mrNear.shadowCastingMode = ShadowCastingMode.On;
        mrNear.receiveShadows = true;

        // Zero-VRAM shadow-free LOD1 sibling sharing the exact same HeroMesh and material array.
        farGo = new GameObject("FOB_StaticHero_Far");
        farGo.transform.SetParent(nearGo.transform, false);
        farGo.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        farGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mrFar = farGo.AddComponent<MeshRenderer>();
        mrFar.sharedMaterials = materials;
        mrFar.shadowCastingMode = ShadowCastingMode.Off;
        mrFar.receiveShadows = true;

        LODGroup lod = nearGo.AddComponent<LODGroup>();
        lod.SetLODs(new[]
        {
            new LOD(HeroShadowCullHeight, new Renderer[] { mrNear }),
            new LOD(HeroCullHeight, new Renderer[] { mrFar }),
        });
        lod.RecalculateBounds();
    }

    private static GameObject CreateDetailObject(
        string name,
        Transform root,
        Vector3 originLocal,
        Mesh mesh,
        Material[] materials,
        float cullHeight)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.SetPositionAndRotation(originLocal, Quaternion.identity);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = materials;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;
        LODGroup lod = go.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(cullHeight, new Renderer[] { mr }) });
        lod.RecalculateBounds();
        return go;
    }

    private static List<CombineInstance> RentList()
    {
        int last = bucketListPool.Count - 1;
        if (last >= 0)
        {
            List<CombineInstance> list = bucketListPool[last];
            bucketListPool.RemoveAt(last);
            return list;
        }
        return new List<CombineInstance>(32);
    }

    private static void ClearBuckets(Dictionary<Material, List<CombineInstance>> buckets)
    {
        foreach (List<CombineInstance> list in buckets.Values)
        {
            list.Clear();
            if (bucketListPool.Count < 64) bucketListPool.Add(list);
        }
        buckets.Clear();
    }
}
