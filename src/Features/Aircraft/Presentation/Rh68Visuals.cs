using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class Rh68Visuals
{
    internal const string BundleResource = "BoscaliSummer.RH68Sparrowhawk.rh68.bundle";
    private const string PrefabAsset = "BS_RH68Sparrowhawk";
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery"
    };

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return bodyPrefab != null;
        }
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(BundleResource, true);
        bodyPrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        Rh68Materials.Release();
        Rh68Lights.Release();
        Rh68StatusDisplay.Release();
        Rh68Synoptics.ResetStatic();
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        if (bundleTextures.TryGetValue(name, out Texture2D tex) && tex != null) return tex;
        string stem = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        return bundleTextures.TryGetValue(stem, out tex) && tex != null ? tex : null;
    }

    internal static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        return bundleMaterials.TryGetValue(name, out Material mat) ? mat : null;
    }

    private static void IndexMaterialTextures(Material mat)
    {
        if (mat == null) return;
        for (int i = 0; i < BundleTextureProperties.Length; i++)
        {
            string prop = BundleTextureProperties[i];
            if (!mat.HasTexture(prop)) continue;
            if (mat.GetTexture(prop) is Texture2D tex && !bundleTextures.ContainsKey(tex.name))
                bundleTextures[tex.name] = tex;
        }
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(BundleResource, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[RH68] rh68.bundle is not present in AssetStore.");
            return;
        }
        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            if (go == null) continue;
            AssetStore.UseGameShaders(go);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                    IndexMaterialTextures(r.sharedMaterials[i]);
            }
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal)) bodyPrefab = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;
        foreach (Material mat in bundle.LoadAllAssets<Material>())
        {
            if (mat == null) continue;
            AssetStore.UseGameShader(mat);
            IndexMaterialTextures(mat);
            if (!bundleMaterials.ContainsKey(mat.name)) bundleMaterials[mat.name] = mat;
        }

        if (bodyPrefab == null) bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null) AssetStore.UseGameShaders(bodyPrefab);
        Debug.Log("[RH68] Bundle loaded: prefab=" + (bodyPrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("RH-68 Sparrowhawk bundle prefab 'BS_RH68Sparrowhawk' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "Rh68Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;
        foreach (LODGroup lod in art.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_RH68_Radome", out Transform radome) && radome != null &&
            root.InverseTransformPoint(radome.position).z < 2f)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal) ||
                t.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                t.name == "BS_RH68_RotorBlur_L" ||
                t.name == "BS_RH68_RotorBlur_R")
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }
        return nodes;
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft)
    {
        if (aircraft == null) return null;
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && m.shader != null && string.Equals(m.shader.name, NativeSkinShader, StringComparison.Ordinal))
                    return m;
            }
        }
        return null;
    }
}

internal static class Rh68Materials
{
    private const string SkinMatPrefix = "RH68_Skin";

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    internal static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material fssOpticsMaterial;
    private static Material chineLedMaterial;

    internal static void Release()
    {
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        liveryTextures = null;
        if (fssOpticsMaterial != null) { Object.Destroy(fssOpticsMaterial); fssOpticsMaterial = null; }
        if (chineLedMaterial != null) { Object.Destroy(chineLedMaterial); chineLedMaterial = null; }
    }

    internal static Material GetLiveryMaterial(Rh68LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Rh68LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
    }

    private static int FindSkinSlot(Renderer r)
    {
        if (r == null) return -1;
        Material[] mats = r.sharedMaterials;
        if (mats == null) return -1;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] != null && mats[i].name.StartsWith(SkinMatPrefix, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    internal static void ReplaceSlot(Renderer r, int slot, Material mat)
    {
        if (r == null || mat == null) return;
        Material[] mats = r.sharedMaterials;
        if (mats == null || mats.Length == 0) return;
        if (mats.Length == 1 && slot == 0)
        {
            r.sharedMaterial = mat;
            return;
        }
        if (slot < 0 || slot >= mats.Length) return;
        mats[slot] = mat;
        r.sharedMaterials = mats;
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSlots = new List<byte>();
        var skinSet = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || t.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
            if (!t.TryGetComponent(out Renderer r) || r == null) continue;
            int slot = FindSkinSlot(r);
            if (slot < 0 || slot > byte.MaxValue) continue;
            if (skinSet.Add(r))
            {
                skinList.Add(r);
                skinSlots.Add((byte)slot);
            }
        }

        if (skinList.Count > 0)
        {
            Material[] firstMats = skinList[0].sharedMaterials;
            Material seedSkin = firstMats != null && skinSlots[0] < firstMats.Length ? firstMats[skinSlots[0]] : skinList[0].sharedMaterial;
            EnsureLiveryMaterials(aircraft, seedSkin);
            Material defaultSkin = GetLiveryMaterial(Rh68LiveryKind.ColumbianNightSlate);
            if (defaultSkin != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                    ReplaceSlot(skinList[i], skinSlots[i], defaultSkin);
            }
        }

        RefitSecondaryMaterials(nodes);

        var ownedByPart = new Dictionary<UnitPart, (List<Renderer> renderers, List<byte> slots)>();
        for (int i = 0; i < skinList.Count; i++)
        {
            UnitPart owner = skinList[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out var entry))
                ownedByPart[owner] = entry = (new List<Renderer>(), new List<byte>());
            entry.renderers.Add(skinList[i]);
            entry.slots.Add(skinSlots[i]);
        }

        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            List<Renderer> ownedList;
            byte[] ownedSlots;
            if (ownedByPart.TryGetValue(part, out var found))
            {
                ownedList = found.renderers;
                ownedSlots = found.slots.ToArray();
            }
            else
            {
                ownedList = new List<Renderer>();
                ownedSlots = Array.Empty<byte>();
            }
            part.damageMaterial = new DamageMaterial
            {
                threshold = 100f,
                renderers = ownedList,
                indices = ownedSlots,
            };
            Rh68PartMaterials cleanup = part.gameObject.AddComponent<Rh68PartMaterials>();
            cleanup.Configure(ownedList.ToArray(), ownedSlots);
        }

        Rh68LiverySwapper swapper = aircraft.gameObject.AddComponent<Rh68LiverySwapper>();
        swapper.Configure(skinList.ToArray(), skinSlots.ToArray());
    }

    private static Texture ResolveAuthoredTexture(string texName, Material fallbackMat, string fallbackProp)
    {
        Texture2D found = Rh68Visuals.FindBundleTexture(texName);
        if (found != null) return found;
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackProp))
            return fallbackMat.GetTexture(fallbackProp);
        return null;
    }

    internal static void ResetSkinScalars(Material mat)
    {
        if (mat == null) return;
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.white);
        if (mat.HasProperty(EmissionColorId)) mat.SetColor(EmissionColorId, Color.black);
        if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, 0f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
        if (!mat.HasTexture("_MetallicGlossMap") && mat.HasFloat(ShaderIds.Metallic))
        {
            mat.SetFloat(ShaderIds.Metallic, 0f);
            if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.5f);
        }
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);
        if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 1f);
        if (mat.HasProperty("_HitPoints")) mat.SetFloat("_HitPoints", 100f);
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        Material donor = Rh68Visuals.FindDonorAircraftSkin(aircraft);
        Material authoredSkin = Rh68Visuals.FindBundleMaterial("RH68_Skin");
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;
        Material bdfMat = Rh68Visuals.FindBundleMaterial("RH68_Skin_BDF");
        Material palaMat = Rh68Visuals.FindBundleMaterial("RH68_Skin_PALA");
        Material sereMat = Rh68Visuals.FindBundleMaterial("RH68_Skin_PALASere");
        Material halMat = Rh68Visuals.FindBundleMaterial("RH68_Skin_Halyard");
        Material dmgMat = Rh68Visuals.FindBundleMaterial("RH68_Skin_Dmg");

        Texture baseTex = ResolveAuthoredTexture("RH68_Skin_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveAuthoredTexture("RH68_Skin_Basecolor", authoredSkin, "_Basecolor");
        Texture normalTex = ResolveAuthoredTexture("RH68_Skin_Normal", authoredSkin, "_BumpMap");
        Texture metalTex = ResolveAuthoredTexture("RH68_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture aoTex = ResolveAuthoredTexture("RH68_Skin_AO", authoredSkin, "_OcclusionMap");
        Texture dmgBase = ResolveAuthoredTexture("RH68_Skin_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = ResolveAuthoredTexture("RH68_Skin_NormalDmg", dmgMat, "_BumpMap");
        if (dmgNorm == null) dmgNorm = normalTex;

        if (baseTex == null || normalTex == null || metalTex == null || aoTex == null)
        {
            Debug.LogWarning("[RH68] Authored skin texture(s) missing: base=" + (baseTex != null) +
                             ", normal=" + (normalTex != null) +
                             ", metal=" + (metalTex != null) +
                             ", ao=" + (aoTex != null));
        }

        liveryTextures = new Texture2D[5];
        liveryTextures[(int)Rh68LiveryKind.ColumbianNightSlate] = baseTex as Texture2D;
        Texture2D bdfTex = ResolveAuthoredTexture("RH68_Skin_BDF_Basecolor", bdfMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Rh68LiveryKind.BdfMaritimeGhostHex] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        Texture2D palaTex = ResolveAuthoredTexture("RH68_Skin_PALA_Basecolor", palaMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Rh68LiveryKind.PalaMatteObsidian] = palaTex != null ? palaTex : baseTex as Texture2D;
        Texture2D sereTex = ResolveAuthoredTexture("RH68_Skin_PALASere_Basecolor", sereMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Rh68LiveryKind.PalaSereDesertSplinter] = sereTex != null ? sereTex : baseTex as Texture2D;
        Texture2D halTex = ResolveAuthoredTexture("RH68_Skin_Halyard_Basecolor", halMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Rh68LiveryKind.HalyardOchreCharcoal] = halTex != null ? halTex : baseTex as Texture2D;

        liveryMaterials = new Material[5];
        string[] names =
        {
            "RH68_Skin_Columbian",
            "RH68_Skin_BDF",
            "RH68_Skin_PALA",
            "RH68_Skin_PALASere",
            "RH68_Skin_Halyard"
        };
        for (int i = 0; i < 5; i++)
        {
            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat = template != null
                ? new Material(template) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            if (donor != null)
            {
                if (tex != null) { mat.SetTexture("_Basecolor", tex); mat.SetTexture("_Livery", tex); }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                Texture worn = tex != null ? Rh68Visuals.FindBundleTexture(tex.name + "Dmg") : null;
                if (worn == null) worn = dmgBase;
                if (worn != null) mat.SetTexture("_BasecolorDmg", worn);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                ResetSkinScalars(mat);
            }
            else if (tex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
                if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.white);
            }
            liveryMaterials[i] = mat;
        }
    }

    private static void RefitSecondaryMaterials(Dictionary<string, Transform> nodes)
    {
        if (nodes == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (fssOpticsMaterial == null && lit != null)
        {
            var mat = new Material(lit) { name = "RH68_FssOptics_Runtime", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var col = new Color(0.045f, 0.058f, 0.078f, 1f);
            mat.SetColor(BaseColorId, col);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, col);
            mat.SetFloat("_Metallic", 0.78f);
            mat.SetFloat(SmoothnessId, 0.86f);
            fssOpticsMaterial = mat;
        }
        if (fssOpticsMaterial != null)
        {
            Assign(nodes, "Canopy_Frame", fssOpticsMaterial);
            Assign(nodes, "BS_RH68_DAS_Ports", fssOpticsMaterial);
        }

        // Cool ice-white / pale-cyan (#D8F4FF) stealth formation chine LED strip contrasting brushed-gold nose chine.
        if (chineLedMaterial == null && lit != null)
        {
            var mat = new Material(lit) { name = "RH68_ChineLEDs_Runtime", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var iceCyan = new Color(0.847f, 0.957f, 1.0f, 1f);
            mat.SetColor(BaseColorId, iceCyan);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, iceCyan);
            mat.SetColor(EmissionColorId, iceCyan * 1.85f);
            mat.EnableKeyword("_EMISSION");
            mat.SetFloat("_Metallic", 0.10f);
            mat.SetFloat(SmoothnessId, 0.85f);
            chineLedMaterial = mat;
        }
        if (chineLedMaterial != null)
            Assign(nodes, "BS_RH68_ChineLEDs", chineLedMaterial);
    }

    private static void Assign(Dictionary<string, Transform> nodes, string key, Material mat)
    {
        if (mat == null || !nodes.TryGetValue(key, out Transform tf) || tf == null) return;
        if (tf.TryGetComponent(out Renderer r) && r != null) r.sharedMaterial = mat;
    }
}

[DefaultExecutionOrder(100)]
internal sealed class Rh68PartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    [SerializeField] private byte[] skinSlots;
    private readonly List<Material> owned = new List<Material>();
    private readonly List<Material> skinOwned = new List<Material>();
    private UnitPart part;
    private Texture2D cleanPaint;
    private Texture wornPaint;

    internal void Configure(Renderer[] value, byte[] slots)
    {
        renderers = value;
        skinSlots = slots;
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        DamageMaterial dmg = part.damageMaterial;
        dmg.renderers = new List<Renderer>(renderers);
        dmg.indices = skinSlots != null && skinSlots.Length == renderers.Length
            ? (byte[])skinSlots.Clone()
            : new byte[renderers.Length];
        RebuildOwnedMaterials();
    }

    internal void RebuildOwnedMaterials()
    {
        ReleaseOwned();
        if (renderers == null || part == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            // Accessing r.materials instantiates all material slots on multi-material meshes;
            // track every slot in owned for clean teardown, and only mutate the skin slot!
            Material[] mats = r.materials;
            if (mats == null || mats.Length == 0) continue;
            int slot = skinSlots != null && i < skinSlots.Length ? skinSlots[i] : 0;
            if (slot < 0 || slot >= mats.Length) slot = 0;
            for (int mIdx = 0; mIdx < mats.Length; mIdx++)
                if (mats[mIdx] != null) owned.Add(mats[mIdx]);
            Material skin = mats[slot];
            if (skin != null)
            {
                Rh68Materials.ResetSkinScalars(skin);
                if (skin.HasProperty("_HitPoints")) skin.SetFloat("_HitPoints", part.hitPoints);
                skinOwned.Add(skin);
            }
        }
        if (cleanPaint != null) ApplyLiveryTexture(cleanPaint, wornPaint);
    }

    internal void ApplyLiveryTexture(Texture2D tex, Texture worn)
    {
        if (tex == null) return;
        cleanPaint = tex;
        wornPaint = worn;
        for (int i = 0; i < skinOwned.Count; i++)
        {
            Material m = skinOwned[i];
            if (m == null) continue;
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", tex);
            if (m.HasProperty("_Livery")) m.SetTexture("_Livery", tex);
            if (worn != null && m.HasTexture("_BasecolorDmg")) m.SetTexture("_BasecolorDmg", worn);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty(Rh68Materials.GlossinessId)) m.SetFloat(Rh68Materials.GlossinessId, 0f);
        }
    }

    private void ReleaseOwned()
    {
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
        skinOwned.Clear();
    }

    private void OnDestroy() => ReleaseOwned();
}

internal sealed class Rh68LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    [SerializeField] private byte[] skinSlots;
    private Aircraft aircraft;
    private Rh68PartMaterials[] partMaterials;
    private bool resolved;
    private LiveryKey lastAppliedKey;

    internal Rh68LiveryKind Current { get; private set; } = Rh68LiveryKind.ColumbianNightSlate;
    internal void Configure(Renderer[] renderers, byte[] slots)
    {
        skinRenderers = renderers;
        skinSlots = slots;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<Rh68PartMaterials>(true);
    }

    private void Start() => SyncFromNetworkKey();
    private void Update() => SyncFromNetworkKey();

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        if (resolved && key.Equals(lastAppliedKey)) return;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        string liveryName = ResolveSelectedLiveryName(key);
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return;
        Apply(Rh68LinkageMath.ResolveLivery(factionName, liveryName));
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.AppData) return key.AppDataName;
        if (key.Type != LiveryKey.KeyType.Builtin || aircraft.definition == null || aircraft.definition.aircraftParameters == null) return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        return list != null && key.Index >= 0 && key.Index < list.Count ? list[key.Index].name : null;
    }

    internal void Apply(Rh68LiveryKind kind)
    {
        if (aircraft != null)
        {
            lastAppliedKey = aircraft.NetworkLiveryKey;
            if (resolved && Current == kind) return;
            resolved = true;
        }
        Current = kind;
        Texture2D tex = Rh68Materials.GetLiveryTexture(kind);
        Material shared = Rh68Materials.GetLiveryMaterial(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            Texture worn = shared != null && shared.HasTexture("_BasecolorDmg") ? shared.GetTexture("_BasecolorDmg") : null;
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex, worn);
            return;
        }
        if (shared != null && skinRenderers != null)
        {
            for (int i = 0; i < skinRenderers.Length; i++)
            {
                int slot = skinSlots != null && i < skinSlots.Length ? skinSlots[i] : 0;
                Rh68Materials.ReplaceSlot(skinRenderers[i], slot, shared);
            }
        }
    }
}

[DefaultExecutionOrder(-50)]
internal sealed class Rh68Animator : MonoBehaviour
{
    private const float FlankDoorOpenDeg = 88f;
    // Pure-horizontal 3-stage telescopic flank outrigger (1.12x baked scale; ZERO downward drop into stub wing!)
    private const float FlankSlideExtendM = 0.4032f;     // Stage 1: 0.36 m * 1.12
    private const float FlankArmExtendM = 0.3248f;       // Stage 2: 0.29 m * 1.12 (inboard rail -> +-1.277 m)
    private const float FlankArmOutExtendM = 0.2352f;    // Stage 3: 0.21 m * 1.12 (outboard rail -> +-1.736 m)
    private const float FlankArmFallbackExtendM = 0.7280f;
    private const float BellyDoorOpenDeg = 98f;
    private const float BellyTrapezeDropM = 0.269f;
    private const float NoseVlsSlideAftM = 1.098f;
    private const float NoseVlsSlideUpM = 0.291f;
    private const float ChinGunDoorOpenDeg = 85f;
    private const float ChinGunDropM = 0.269f;
    private const float EoirDropM = 0.090f;
    private const float CanopyHatchOpenDeg = 70f;
    private const float EvShutterOpenDeg = 24f;

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly Color ExhaustWarmColor = new Color(1.0f, 0.46f, 0.12f, 1f); // Shuriken glowing copper-amber oval diffuser
    private static readonly Color LockStripCyan = new Color(0.22f, 0.90f, 1.0f, 1f);
    private static readonly Color LockStripAmber = new Color(1.0f, 0.72f, 0.24f, 1f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Rh68Propulsion prop;
    [SerializeField] private Rh68WeaponBays bays;
    [SerializeField] private Rh68Damage damage;
    [SerializeField] private Turbofan engine;

    // Wingtip tilting nacelles & 3-blade OSTR proprotors (2 sides x 3 blades = 6 chains)
    [SerializeField] private Transform[] nacelles;
    [SerializeField] private Quaternion[] nacelleRest;
    [SerializeField] private Vector3[] nacelleAxes;

    [SerializeField] private Transform[] hubs;
    [SerializeField] private Quaternion[] hubRest;
    [SerializeField] private Vector3[] hubAxes;

    [SerializeField] private Transform[] cuffs;
    [SerializeField] private Quaternion[] cuffRest;
    [SerializeField] private Vector3[] cuffFeatherAxes;

    [SerializeField] private Transform[] foldHinges;
    [SerializeField] private Quaternion[] foldHingeRest;
    [SerializeField] private Vector3[] foldHingeAxes;

    [SerializeField] private Transform[] blades;
    [SerializeField] private Quaternion[] bladeRest;
    [SerializeField] private Vector3[] bladeStowAxes;
    [SerializeField] private Renderer[] bladeRenderers;

    [SerializeField] private Renderer[] rotorBlurs;
    [SerializeField] private Transform evShutter;
    [SerializeField] private Quaternion evShutterRest;
    [SerializeField] private Vector3 evShutterAxis;
    [SerializeField] private Renderer exhaustGlowRenderer;

    // Zone 1: Twin gull-flap flank bays + 3-stage pure-horizontal telescopic outrigger arms
    [SerializeField] private Transform[] flankDoors;
    [SerializeField] private Quaternion[] flankDoorRest;
    [SerializeField] private Vector3[] flankDoorAxes;
    [SerializeField] private Transform[] flankSlides;
    [SerializeField] private Vector3[] flankSlideRest;
    [SerializeField] private Vector3[] flankSlideOutDir;
    [SerializeField] private Transform[] flankArms;
    [SerializeField] private Vector3[] flankArmRest;
    [SerializeField] private Vector3[] flankArmOutDir;
    [SerializeField] private Transform[] flankArmsOut;
    [SerializeField] private Vector3[] flankArmOutRest;
    [SerializeField] private Vector3[] flankArmOutOutDir;

    // Zone 2: Ventral split doors + drop trapeze
    [SerializeField] private Transform[] bellyDoors;
    [SerializeField] private Quaternion[] bellyDoorRest;
    [SerializeField] private Vector3[] bellyDoorAxes;
    [SerializeField] private Transform bellyTrapeze;
    [SerializeField] private Vector3 bellyTrapezeRest;
    [SerializeField] private Vector3 bellyTrapezeDownDir;

    // Zone 3: Dorsal-nose micro-VLS sliding cover
    [SerializeField] private Transform noseVlsDoor;
    [SerializeField] private Vector3 noseVlsDoorRest;
    [SerializeField] private Vector3 noseVlsAftDir;

    // Zone 4: 180 deg retractable 20 mm chin rotary cannon + EO/IR gimbal
    [SerializeField] private Transform[] chinGunDoors;
    [SerializeField] private Quaternion[] chinGunDoorRest;
    [SerializeField] private Vector3[] chinGunDoorAxes;
    [SerializeField] private Transform chinGunDrop;
    [SerializeField] private Vector3 chinGunDropRest;
    [SerializeField] private Vector3 chinGunDropDownDir;
    [SerializeField] private Transform chinGunYoke;
    [SerializeField] private Quaternion chinGunYokeRest;
    [SerializeField] private Vector3 chinGunYokeAxis;
    [SerializeField] private Transform chinGunPitch;
    [SerializeField] private Quaternion chinGunPitchRest;
    [SerializeField] private Vector3 chinGunPitchAxis;
    [SerializeField] private Transform chinGunBarrels;
    [SerializeField] private Quaternion chinGunBarrelsRest;
    [SerializeField] private Vector3 chinGunBarrelsPosRest;
    [SerializeField] private Vector3 chinGunBarrelSpinAxis;
    [SerializeField] private Vector3 chinGunBarrelAftDir;
    [SerializeField] private Renderer[] chinGunRenderers;

    [SerializeField] private Transform eoirDrop;
    [SerializeField] private Vector3 eoirDropRest;
    [SerializeField] private Vector3 eoirDropDownDir;
    [SerializeField] private Transform eoirGimbal;
    [SerializeField] private Quaternion eoirGimbalRest;
    [SerializeField] private Vector3 eoirGimbalAxis;
    [SerializeField] private Transform eoirPitch;
    [SerializeField] private Quaternion eoirPitchRest;
    [SerializeField] private Vector3 eoirPitchAxis;

    // Ground 6-plate futuristic segmented mecha-iris canopy (with graceful single-hatch fallback)
    [SerializeField] private Transform canopyHatch;
    [SerializeField] private Quaternion canopyHatchRest;
    [SerializeField] private Vector3 canopyHatchAxis;

    [SerializeField] private bool hasSegmentedCanopy;
    [SerializeField] private Transform plateCrown;
    [SerializeField] private Vector3 plateCrownPosRest;
    [SerializeField] private Quaternion plateCrownRotRest;
    [SerializeField] private Vector3 plateCrownDelta;
    [SerializeField] private Vector3 plateCrownPitchAxis;

    [SerializeField] private Transform[] plateMid;
    [SerializeField] private Quaternion[] plateMidRotRest;
    [SerializeField] private Vector3[] plateMidRollAxes;

    [SerializeField] private Transform[] plateFwd;
    [SerializeField] private Quaternion[] plateFwdRotRest;
    [SerializeField] private Vector3[] plateFwdRollAxes;
    [SerializeField] private Vector3[] plateFwdYawAxes;
    [SerializeField] private Vector3[] plateFwdPitchAxes;

    [SerializeField] private Transform plateAft;
    [SerializeField] private Vector3 plateAftPosRest;
    [SerializeField] private Quaternion plateAftRotRest;
    [SerializeField] private Vector3 plateAftDelta;
    [SerializeField] private Vector3 plateAftPitchAxis;

    [SerializeField] private Renderer canopyLockStrip;

    private readonly float[] visualRpm = new float[2];
    private readonly float[] visualPhase = new float[2];
    private readonly float[] lastBlurAlpha = { -1f, -1f };
    private Color blurTint = Color.white;
    private AircraftThrustFx thrustFx;
    private MaterialPropertyBlock blurBlock;
    private MaterialPropertyBlock exhaustBlock;
    private MaterialPropertyBlock lockStripBlock;
    private float evShutterOpen01;
    private float lastExhaustGlow = -1f;
    private float lastLockStripLevel = -1f;
    private Turret liveChinTurret;
    private Gun liveChinGun;
    private int lastChinAmmo = -1;
    private float chinBarrelAngle;
    private float chinBarrelSpinVel;
    private float chinRecoil;
    private float nextChinSearch;
    private bool lastChinHidden;
    private bool chinVisInit;

    private global::Cockpit flightDeck;
    private readonly ControlInputs displayedLevers = new ControlInputs();

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (prop == null) prop = GetComponent<Rh68Propulsion>();
        if (bays == null) bays = GetComponent<Rh68WeaponBays>();
        if (damage == null) damage = GetComponent<Rh68Damage>();
        if (engine == null) engine = GetComponentInChildren<Turbofan>(true);
        flightDeck = GetComponentInChildren<global::Cockpit>(true);
        blurBlock = new MaterialPropertyBlock();
        exhaustBlock = new MaterialPropertyBlock();
        lockStripBlock = new MaterialPropertyBlock();
    }

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        aircraft = GetComponent<Aircraft>();
        prop = GetComponent<Rh68Propulsion>();
        bays = GetComponent<Rh68WeaponBays>();
        damage = GetComponent<Rh68Damage>();
        engine = GetComponentInChildren<Turbofan>(true);

        Transform Opt(string name) => nodes.TryGetValue(name, out Transform t) ? t : null;
        string[] sides = { "L", "R" };

        nacelles = new[] { Opt("BS_RH68_Nacelle_L"), Opt("BS_RH68_Nacelle_R") };
        nacelleRest = new Quaternion[2];
        nacelleAxes = new Vector3[2];
        hubs = new[] { Opt("BS_RH68_RotorHub_L"), Opt("BS_RH68_RotorHub_R") };
        hubRest = new Quaternion[2];
        hubAxes = new Vector3[2];
        rotorBlurs = new[]
        {
            Opt("BS_RH68_RotorBlur_L") != null ? Opt("BS_RH68_RotorBlur_L").GetComponent<Renderer>() : null,
            Opt("BS_RH68_RotorBlur_R") != null ? Opt("BS_RH68_RotorBlur_R").GetComponent<Renderer>() : null,
        };
        for (int s = 0; s < 2; s++)
            if (rotorBlurs[s] != null) rotorBlurs[s].shadowCastingMode = ShadowCastingMode.Off;

        cuffs = new Transform[6];
        cuffRest = new Quaternion[6];
        cuffFeatherAxes = new Vector3[6];
        foldHinges = new Transform[6];
        foldHingeRest = new Quaternion[6];
        foldHingeAxes = new Vector3[6];
        blades = new Transform[6];
        bladeRest = new Quaternion[6];
        bladeStowAxes = new Vector3[6];
        bladeRenderers = new Renderer[6];

        for (int s = 0; s < 2; s++)
        {
            if (nacelles[s] != null)
            {
                nacelleRest[s] = nacelles[s].localRotation;
                nacelleAxes[s] = LocalAxis(nacelles[s].parent, transform.right);
            }
            if (hubs[s] != null)
            {
                hubRest[s] = hubs[s].localRotation;
                hubAxes[s] = LocalAxis(hubs[s].parent, transform.forward);
            }

            Vector3 hubWorld = hubs[s] != null ? hubs[s].position : Vector3.zero;
            for (int b = 0; b < 3; b++)
            {
                int slot = s * 3 + b;
                Transform cuff = Opt("BS_RH68_Cuff_" + sides[s] + "_" + b);
                Transform hinge = Opt("BS_RH68_FoldHinge_" + sides[s] + "_" + b);
                Transform blade = Opt("BS_RH68_Blade_" + sides[s] + "_" + b);
                cuffs[slot] = cuff;
                foldHinges[slot] = hinge;
                blades[slot] = blade;

                Vector3 rawRadial = hinge != null && (hinge.position - hubWorld).sqrMagnitude > 1e-4f
                    ? (hinge.position - hubWorld)
                    : (cuff != null ? cuff.position - hubWorld : transform.up);
                Vector3 radialWorld = Vector3.ProjectOnPlane(rawRadial, transform.forward).normalized;
                if (radialWorld.sqrMagnitude < 1e-4f) radialWorld = transform.up;
                Vector3 foldAxisWorld = Vector3.Cross(transform.forward, radialWorld).normalized;

                if (cuff != null)
                {
                    cuffRest[slot] = cuff.localRotation;
                    cuffFeatherAxes[slot] = LocalAxis(cuff.parent, radialWorld);
                }
                if (hinge != null)
                {
                    foldHingeRest[slot] = hinge.localRotation;
                    foldHingeAxes[slot] = LocalAxis(hinge.parent, foldAxisWorld);
                }
                if (blade != null)
                {
                    bladeRest[slot] = blade.localRotation;
                    bladeStowAxes[slot] = LocalAxis(blade.parent, radialWorld);
                    bladeRenderers[slot] = blade.GetComponent<Renderer>();
                }
            }
        }

        evShutter = Opt("BS_RH68_EvShutter");
        if (evShutter != null)
        {
            evShutterRest = evShutter.localRotation;
            evShutterAxis = LocalAxis(evShutter.parent, transform.right);
        }
        Transform glowTf = Opt("BS_RH68_ExhaustGlow");
        exhaustGlowRenderer = glowTf != null ? glowTf.GetComponent<Renderer>() : null;

        // Zone 1: Flank bays (88 deg gull-flap + 3-stage pure-horizontal telescopic outrigger, ZERO vertical drop!)
        flankDoors = new[] { Opt("BayFlankDoor_L"), Opt("BayFlankDoor_R") };
        flankDoorRest = new Quaternion[2];
        flankDoorAxes = new Vector3[2];
        flankSlides = new[] { Opt("BayFlankSlide_L"), Opt("BayFlankSlide_R") };
        flankSlideRest = new Vector3[2];
        flankSlideOutDir = new Vector3[2];
        flankArms = new[] { Opt("BayFlankArm_L"), Opt("BayFlankArm_R") };
        flankArmRest = new Vector3[2];
        flankArmOutDir = new Vector3[2];
        flankArmsOut = new[] { Opt("BayFlankArmOut_L"), Opt("BayFlankArmOut_R") };
        flankArmOutRest = new Vector3[2];
        flankArmOutOutDir = new Vector3[2];
        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (flankDoors[s] != null)
            {
                flankDoorRest[s] = flankDoors[s].localRotation;
                flankDoorAxes[s] = LocalAxis(flankDoors[s].parent, transform.forward);
            }
            if (flankSlides[s] != null)
            {
                flankSlideRest[s] = flankSlides[s].localPosition;
                flankSlideOutDir[s] = LocalVector(flankSlides[s].parent, sideSign * FlankSlideExtendM * transform.right);
            }
            if (flankArms[s] != null)
            {
                float armSpan = flankSlides[s] != null ? FlankArmExtendM : FlankArmFallbackExtendM;
                flankArmRest[s] = flankArms[s].localPosition;
                flankArmOutDir[s] = LocalVector(flankArms[s].parent, sideSign * armSpan * transform.right);
            }
            if (flankArmsOut[s] != null)
            {
                flankArmOutRest[s] = flankArmsOut[s].localPosition;
                flankArmOutOutDir[s] = LocalVector(flankArmsOut[s].parent, sideSign * FlankArmOutExtendM * transform.right);
            }
        }

        // Zone 2: Ventral bay
        bellyDoors = new[] { Opt("BayBellyDoor_L"), Opt("BayBellyDoor_R") };
        bellyDoorRest = new Quaternion[2];
        bellyDoorAxes = new Vector3[2];
        for (int s = 0; s < 2; s++)
        {
            if (bellyDoors[s] != null)
            {
                bellyDoorRest[s] = bellyDoors[s].localRotation;
                bellyDoorAxes[s] = LocalAxis(bellyDoors[s].parent, transform.forward);
            }
        }
        bellyTrapeze = Opt("BayBellyTrapeze");
        if (bellyTrapeze != null)
        {
            bellyTrapezeRest = bellyTrapeze.localPosition;
            bellyTrapezeDownDir = LocalAxis(bellyTrapeze.parent, -transform.up);
        }

        // Zone 3: Dorsal-nose micro-VLS cover (slides aft & up along rising nose deck slope)
        noseVlsDoor = Opt("NoseVlsDoor");
        if (noseVlsDoor != null)
        {
            noseVlsDoorRest = noseVlsDoor.localPosition;
            noseVlsAftDir = LocalVector(noseVlsDoor.parent, -NoseVlsSlideAftM * transform.forward + NoseVlsSlideUpM * transform.up);
        }

        // Zone 4: Retractable 20 mm chin rotary gun + EO/IR ball
        chinGunDoors = new[] { Opt("ChinGunDoor_L"), Opt("ChinGunDoor_R") };
        chinGunDoorRest = new Quaternion[2];
        chinGunDoorAxes = new Vector3[2];
        for (int s = 0; s < 2; s++)
        {
            if (chinGunDoors[s] != null)
            {
                chinGunDoorRest[s] = chinGunDoors[s].localRotation;
                chinGunDoorAxes[s] = LocalAxis(chinGunDoors[s].parent, transform.forward);
            }
        }
        chinGunDrop = Opt("ChinGunDrop");
        if (chinGunDrop != null)
        {
            chinGunDropRest = chinGunDrop.localPosition;
            chinGunDropDownDir = LocalAxis(chinGunDrop.parent, -transform.up);
        }
        chinGunYoke = Opt("ChinGunYoke");
        if (chinGunYoke != null)
        {
            chinGunYokeRest = chinGunYoke.localRotation;
            chinGunYokeAxis = LocalAxis(chinGunYoke.parent, transform.up);
            chinGunRenderers = chinGunYoke.GetComponentsInChildren<Renderer>(true);
        }
        chinGunPitch = Opt("ChinGunPitch");
        if (chinGunPitch != null)
        {
            chinGunPitchRest = chinGunPitch.localRotation;
            chinGunPitchAxis = LocalAxis(chinGunPitch.parent, transform.right);
        }
        chinGunBarrels = Opt("ChinGunBarrels");
        if (chinGunBarrels != null)
        {
            chinGunBarrelsRest = chinGunBarrels.localRotation;
            chinGunBarrelsPosRest = chinGunBarrels.localPosition;
            chinGunBarrelSpinAxis = LocalAxis(chinGunBarrels.parent, transform.forward);
            chinGunBarrelAftDir = LocalAxis(chinGunBarrels.parent, -transform.forward);
        }

        eoirDrop = Opt("EoIrDrop");
        if (eoirDrop != null)
        {
            eoirDropRest = eoirDrop.localPosition;
            eoirDropDownDir = LocalAxis(eoirDrop.parent, -transform.up);
        }
        eoirGimbal = Opt("EoIrGimbal");
        if (eoirGimbal != null)
        {
            eoirGimbalRest = eoirGimbal.localRotation;
            eoirGimbalAxis = LocalAxis(eoirGimbal.parent, transform.up);
        }
        eoirPitch = Opt("EoIrPitch");
        if (eoirPitch != null)
        {
            eoirPitchRest = eoirPitch.localRotation;
            eoirPitchAxis = LocalAxis(eoirPitch.parent, transform.right);
        }

        canopyHatch = Opt("Canopy");
        if (canopyHatch != null)
        {
            canopyHatchRest = canopyHatch.localRotation;
            canopyHatchAxis = LocalAxis(canopyHatch.parent, transform.right);
        }

        plateCrown = Opt("CanopyPlate_Crown");
        if (plateCrown != null)
        {
            plateCrownPosRest = plateCrown.localPosition;
            plateCrownRotRest = plateCrown.localRotation;
            plateCrownDelta = LocalVector(plateCrown.parent, 0.146f * transform.up - 0.179f * transform.forward);
            plateCrownPitchAxis = LocalAxis(plateCrown.parent, transform.right);
        }

        plateMid = new[] { Opt("CanopyPlate_Mid_L"), Opt("CanopyPlate_Mid_R") };
        plateMidRotRest = new Quaternion[2];
        plateMidRollAxes = new Vector3[2];
        plateFwd = new[] { Opt("CanopyPlate_Fwd_L"), Opt("CanopyPlate_Fwd_R") };
        plateFwdRotRest = new Quaternion[2];
        plateFwdRollAxes = new Vector3[2];
        plateFwdYawAxes = new Vector3[2];
        plateFwdPitchAxes = new Vector3[2];
        for (int s = 0; s < 2; s++)
        {
            if (plateMid[s] != null)
            {
                plateMidRotRest[s] = plateMid[s].localRotation;
                plateMidRollAxes[s] = LocalAxis(plateMid[s].parent, transform.forward);
            }
            if (plateFwd[s] != null)
            {
                plateFwdRotRest[s] = plateFwd[s].localRotation;
                plateFwdRollAxes[s] = LocalAxis(plateFwd[s].parent, transform.forward);
                plateFwdYawAxes[s] = LocalAxis(plateFwd[s].parent, transform.up);
                plateFwdPitchAxes[s] = LocalAxis(plateFwd[s].parent, transform.right);
            }
        }

        plateAft = Opt("CanopyPlate_Aft");
        if (plateAft != null)
        {
            plateAftPosRest = plateAft.localPosition;
            plateAftRotRest = plateAft.localRotation;
            plateAftDelta = LocalVector(plateAft.parent, 0.067f * transform.up - 0.202f * transform.forward);
            plateAftPitchAxis = LocalAxis(plateAft.parent, transform.right);
        }

        Transform lockStripTf = Opt("Canopy_LockStrip");
        canopyLockStrip = lockStripTf != null ? lockStripTf.GetComponent<Renderer>() : null;

        hasSegmentedCanopy = plateCrown != null || plateAft != null ||
                             plateMid[0] != null || plateMid[1] != null ||
                             plateFwd[0] != null || plateFwd[1] != null;

        blurBlock = new MaterialPropertyBlock();
        exhaustBlock = new MaterialPropertyBlock();
        lockStripBlock = new MaterialPropertyBlock();
        lastBlurAlpha[0] = -1f;
        lastBlurAlpha[1] = -1f;
        lastLockStripLevel = -1f;
    }

    private void InstallThrustFx()
    {
        if (aircraft == null) return;
        // Buried dorsal IR diffuser glow is driven directly by exhaustGlowRenderer; AircraftThrustFx drives OSTR rotor wash rings only.
        AircraftThrustProfile washProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.HybridElectricTiltrotor)
            .WithPlumeEnabled(core: false, outer: false, glow: false, shimmer: false)
            .WithWashRing(true, 1.35f);

        var specs = new List<AircraftThrustEmitterSpec>(2);
        for (int s = 0; s < 2; s++)
        {
            Transform nac = nacelles != null && s < nacelles.Length ? nacelles[s] : null;
            Transform hub = hubs != null && s < hubs.Length ? hubs[s] : null;
            Transform anchor = nac != null ? nac : hub;
            if (anchor == null) continue;
            Vector3 offset = (nac != null && hub != null) ? nac.InverseTransformPoint(hub.position) : Vector3.zero;
            Vector3 localAft = LocalAxis(anchor, -transform.forward);
            Quaternion localRot = Quaternion.FromToRotation(Vector3.back, localAft);
            specs.Add(AircraftThrustEmitterSpec.Create(anchor, washProfile, groupId: s, scale: 1f, localOffset: offset, localRotation: localRot));
        }
        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    private void Start()
    {
        if (!Application.isBatchMode && !GameManager.IsHeadless)
            InstallThrustFx();
        if (prop != null) UpdateRotors();
        if (bays != null) UpdateWeaponZones();
    }

    private static Vector3 LocalAxis(Transform parent, Vector3 worldAxis)
    {
        if (parent == null) return worldAxis.normalized;
        Vector3 local = parent.InverseTransformDirection(worldAxis);
        return local.sqrMagnitude > 1e-6f ? local.normalized : Vector3.right;
    }

    private static Vector3 LocalVector(Transform parent, Vector3 worldDelta) =>
        parent != null ? parent.InverseTransformVector(worldDelta) : worldDelta;

    private void Update()
    {
        if (flightDeck == null || aircraft == null) return;
        if (!flightDeck.isActiveAndEnabled || aircraft.disabled || prop == null ||
            !prop.HasPlayerCommand || !GameManager.IsLocalAircraft(aircraft))
        {
            RestoreCockpitInputs();
            return;
        }

        Vector3 request = prop.PilotLevers;
        float blend = flightDeck.inputs == displayedLevers ? 1f - Mathf.Exp(-35f * Time.deltaTime) : 1f;
        displayedLevers.pitch = Mathf.Lerp(displayedLevers.pitch, request.x, blend);
        displayedLevers.roll = Mathf.Lerp(displayedLevers.roll, request.y, blend);
        displayedLevers.throttle = Mathf.Lerp(displayedLevers.throttle, request.z, blend);
        flightDeck.inputs = displayedLevers;
    }

    private void OnDisable() => RestoreCockpitInputs();

    private void RestoreCockpitInputs()
    {
        if (flightDeck != null && aircraft != null && flightDeck.inputs == displayedLevers)
            flightDeck.inputs = aircraft.GetInputs();
    }

    private void LateUpdate()
    {
        if (aircraft == null || prop == null) return;
        UpdateRotors();
        UpdateEvExhaustAndThrustFx();
        UpdateWeaponZones();
        UpdateEoirGimbal();
        UpdateCanopyHatch();
    }

    private void UpdateRotors()
    {
        float tilt = prop.TiltDeg;
        float fold = prop.FoldDeg;
        float stow = prop.StowDeg;
        float phaseFromIndex = prop.RotorPhaseDeg - Rh68TiltRotorState.BladeIndexOffsetDeg;
        float dt = Time.deltaTime;
        bool foldingOrStopped = prop.Phase == Rh68TiltPhase.DeckFolded ||
                                prop.RequestMode == Rh68FlightRequestMode.DeckFold ||
                                fold > 0.1f || stow > 0.1f ||
                                prop.RotorRpmRatio < 0.08f;

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            bool detached = damage != null && damage.IsNacelleDetached(s);
            bool driven = !detached && !aircraft.disabled && aircraft.Ignition && !foldingOrStopped;
            float rpm;
            if (detached)
                rpm = visualRpm[s] = Mathf.MoveTowards(visualRpm[s], 0f, Rh68TiltRotorState.RpmBrakePerSec * dt);
            else if (foldingOrStopped)
                rpm = visualRpm[s] = Mathf.MoveTowards(visualRpm[s], prop.RotorRpmRatio, Rh68TiltRotorState.RpmBrakePerSec * dt);
            else if (driven)
                rpm = visualRpm[s] = Mathf.Min(prop.RotorRpmRatio, visualRpm[s] + Rh68TiltRotorState.RpmSpoolPerSec * dt);
            else
                rpm = visualRpm[s] = Mathf.MoveTowards(visualRpm[s], 0f, Rh68TiltRotorState.RpmBrakePerSec * dt);

            bool hideBlades = rpm > 0.45f;
            visualPhase[s] = !detached && (foldingOrStopped || (driven && (hideBlades || rpm >= prop.RotorRpmRatio - 0.001f)))
                ? phaseFromIndex
                : Mathf.Repeat(visualPhase[s] + rpm * Rh68TiltRotorState.NominalSpinDegPerSec * dt, 360f);

            if (!detached && nacelles[s] != null)
                nacelles[s].localRotation = Quaternion.AngleAxis(-tilt, nacelleAxes[s]) * nacelleRest[s];

            if (hubs[s] != null)
                hubs[s].localRotation = Quaternion.AngleAxis(-sideSign * visualPhase[s], hubAxes[s]) * hubRest[s];

            if (rotorBlurs[s] != null)
            {
                bool blurOn = rpm > 0.30f;
                if (rotorBlurs[s].enabled != blurOn) rotorBlurs[s].enabled = blurOn;
                if (blurOn && blurBlock != null)
                {
                    float blurAlpha = Mathf.Lerp(0.40f, 0.88f, Mathf.InverseLerp(0.30f, 1f, rpm))
                                      * Mathf.InverseLerp(0.30f, 0.45f, rpm);
                    if (Mathf.Abs(blurAlpha - lastBlurAlpha[s]) > 0.004f)
                    {
                        lastBlurAlpha[s] = blurAlpha;
                        blurTint.a = blurAlpha;
                        blurBlock.SetColor(BaseColorId, blurTint);
                        rotorBlurs[s].SetPropertyBlock(blurBlock);
                    }
                }
                else
                {
                    lastBlurAlpha[s] = -1f;
                }
            }

            for (int b = 0; b < 3; b++)
            {
                int slot = s * 3 + b;
                Renderer br = bladeRenderers[slot];
                if (br != null && br.enabled == hideBlades)
                    br.enabled = !hideBlades;
                if (detached) continue;

                if (cuffs[slot] != null)
                {
                    // Collective pitch cue: 14 deg in hover -> 46 deg in high-speed airplane cruise;
                    // strictly 0 during deck-fold / stopped so foldHingeAxes stay 100% in-plane (parallel aft fold).
                    float pitchBlend = Mathf.Clamp01(1f - tilt / 90f)
                                     * (1f - Mathf.Clamp01(Mathf.Max(fold, stow) / 15f))
                                     * Mathf.Clamp01(rpm / 0.20f);
                    float pitchCue = foldingOrStopped ? 0f : Mathf.Lerp(0f, -18f, pitchBlend);
                    cuffs[slot].localRotation = Quaternion.AngleAxis(sideSign * pitchCue, cuffFeatherAxes[slot]) * cuffRest[slot];
                }
                if (foldHinges[slot] != null)
                    foldHinges[slot].localRotation = Quaternion.AngleAxis(fold, foldHingeAxes[slot]) * foldHingeRest[slot];
                if (blades[slot] != null)
                    blades[slot].localRotation = Quaternion.AngleAxis(sideSign * stow, bladeStowAxes[slot]) * bladeRest[slot];
            }
        }
    }

    private void UpdateEvExhaustAndThrustFx()
    {
        float dt = Time.deltaTime;
        bool louversOpen = prop.DorsalLouversOpen && !aircraft.disabled && aircraft.Ignition && (damage == null || !damage.TailDetached);
        evShutterOpen01 = Mathf.MoveTowards(evShutterOpen01, louversOpen ? 1f : 0f, dt * 1.4f);
        if (evShutter != null)
            evShutter.localRotation = Quaternion.AngleAxis(EvShutterOpenDeg * evShutterOpen01, evShutterAxis) * evShutterRest;

        float tgPower01 = louversOpen ? Mathf.Clamp01(prop.CurrentTgPowerKw / Rh68HybridPowertrainState.TgMaxKw) : 0f;
        float boostGain = prop.BoostActive ? 1.35f : 1.0f;
        float glow = louversOpen ? Mathf.Lerp(0.22f, 1.38f, tgPower01) * boostGain * evShutterOpen01 : 0f;
        if (exhaustGlowRenderer != null)
        {
            bool glowOn = glow > 0.02f;
            if (exhaustGlowRenderer.enabled != glowOn) exhaustGlowRenderer.enabled = glowOn;
            if (glowOn && exhaustBlock != null && Mathf.Abs(glow - lastExhaustGlow) > 0.01f)
            {
                lastExhaustGlow = glow;
                exhaustBlock.SetColor(EmissionColorId, ExhaustWarmColor * glow);
                exhaustGlowRenderer.SetPropertyBlock(exhaustBlock);
            }
            else if (!glowOn)
            {
                lastExhaustGlow = 0f;
            }
        }

        if (thrustFx == null) return;
        float throttle = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        float audioSup = Mathf.Clamp01(prop.LiveAudioScale);

        for (int s = 0; s < 2; s++)
        {
            bool detached = damage != null && damage.IsNacelleDetached(s);
            float health = damage != null ? Mathf.Clamp01(damage.NacelleHealth(s)) : 1f;
            float rpm = visualRpm[s];
            float washLoad = Mathf.Clamp01(rpm * Mathf.Lerp(0.32f, 1.0f, throttle)) * health;
            var washInput = new AircraftThrustInput(
                throttle: washLoad,
                afterburner: 0f,
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: audioSup,
                powerFactor: washLoad,
                isShutDown: detached || !powered || rpm < 0.15f);
            thrustFx.SetGroup(s, in washInput);
        }
    }

    private void UpdateWeaponZones()
    {
        if (bays == null) return;

        // Zone 1: Flank gull-flap doors (88 deg) + 3-stage pure-horizontal telescopic outrigger (ZERO downward drop!)
        float flankDoor = bays.FlankDoor01;
        float flankArm = Mathf.SmoothStep(0f, 1f, bays.FlankArm01);
        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (flankDoors[s] != null)
                flankDoors[s].localRotation = Quaternion.AngleAxis(sideSign * FlankDoorOpenDeg * flankDoor, flankDoorAxes[s]) * flankDoorRest[s];
            if (flankSlides != null && s < flankSlides.Length && flankSlides[s] != null)
                flankSlides[s].localPosition = flankSlideRest[s] + flankSlideOutDir[s] * flankArm;
            if (flankArms[s] != null)
                flankArms[s].localPosition = flankArmRest[s] + flankArmOutDir[s] * flankArm;
            if (flankArmsOut != null && s < flankArmsOut.Length && flankArmsOut[s] != null)
                flankArmsOut[s].localPosition = flankArmOutRest[s] + flankArmOutOutDir[s] * flankArm;
        }

        // Zone 2: Ventral split doors (98 deg) + drop trapeze (-0.24 m)
        float bellyDoor = bays.BellyDoor01;
        float bellyRack = bays.BellyRack01;
        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (bellyDoors[s] != null)
                bellyDoors[s].localRotation = Quaternion.AngleAxis(sideSign * BellyDoorOpenDeg * bellyDoor, bellyDoorAxes[s]) * bellyDoorRest[s];
        }
        if (bellyTrapeze != null)
            bellyTrapeze.localPosition = bellyTrapezeRest + bellyTrapezeDownDir * (BellyTrapezeDropM * bellyRack);

        // Zone 3: Dorsal-nose micro-VLS sliding cover (-0.98 m aft, +0.26 m up along nose slope)
        if (noseVlsDoor != null)
            noseVlsDoor.localPosition = noseVlsDoorRest + noseVlsAftDir * bays.NoseVlsDoor01;

        // Zone 4: Comanche 180 deg retractable 20 mm chin rotary cannon
        float gunAmt = bays.ChinGun01;
        float gunDoors = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.35f, gunAmt));
        float gunDrop = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.72f, gunAmt));
        float gunUnfold = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.58f, 1.0f, gunAmt));

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (chinGunDoors[s] != null)
                chinGunDoors[s].localRotation = Quaternion.AngleAxis(sideSign * ChinGunDoorOpenDeg * gunDoors, chinGunDoorAxes[s]) * chinGunDoorRest[s];
        }
        if (chinGunDrop != null)
            chinGunDrop.localPosition = chinGunDropRest + chinGunDropDownDir * (ChinGunDropM * gunDrop);

        bool hideGun = gunAmt < 0.04f;
        if (chinGunRenderers != null && (!chinVisInit || hideGun != lastChinHidden))
        {
            chinVisInit = true;
            lastChinHidden = hideGun;
            for (int i = 0; i < chinGunRenderers.Length; i++)
                if (chinGunRenderers[i] != null) chinGunRenderers[i].forceRenderingOff = hideGun;
        }

        UpdateChinTurretAim(gunUnfold);
    }

    private void UpdateChinTurretAim(float unfold01)
    {
        if (chinGunYoke == null || chinGunPitch == null) return;
        if (liveChinTurret == null && Time.unscaledTime >= nextChinSearch)
        {
            nextChinSearch = Time.unscaledTime + 0.5f;
            liveChinTurret = Rh68WeaponStores.FindChinTurret(aircraft);
            liveChinGun = liveChinTurret != null ? liveChinTurret.GetComponentInChildren<Gun>(true) : null;
            if (liveChinGun != null) lastChinAmmo = liveChinGun.ammo;
        }

        float targetYaw = 0f;
        float targetPitch = 0f;
        if (unfold01 > 0.25f && liveChinTurret != null)
        {
            Transform elev = liveChinTurret.elevationTransform != null ? liveChinTurret.elevationTransform : liveChinTurret.transform;
            Vector3 localAim = transform.InverseTransformDirection(elev.forward);
            targetYaw = Mathf.Clamp(Mathf.Atan2(localAim.x, localAim.z) * Mathf.Rad2Deg, -110f, 110f);
            targetPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localAim.y, -1f, 1f)) * Mathf.Rad2Deg, -55f, 12f);
        }

        // Stowed Comanche 180 deg aft rotation blends smoothly to live firing yaw once dropped below belly.
        float yawDeg = Mathf.Lerp(180f, targetYaw, unfold01);
        float pitchDeg = Mathf.Lerp(0f, targetPitch, unfold01);
        chinGunYoke.localRotation = Quaternion.AngleAxis(yawDeg, chinGunYokeAxis) * chinGunYokeRest;
        chinGunPitch.localRotation = Quaternion.AngleAxis(pitchDeg, chinGunPitchAxis) * chinGunPitchRest;

        if (chinGunBarrels != null)
        {
            float dt = Time.deltaTime;
            if (liveChinGun != null)
            {
                if (lastChinAmmo >= 0 && liveChinGun.ammo < lastChinAmmo)
                {
                    chinRecoil = 0.025f;
                    chinBarrelSpinVel = 1800f;
                }
                lastChinAmmo = liveChinGun.ammo;
            }
            chinRecoil = Mathf.MoveTowards(chinRecoil, 0f, 0.35f * dt);
            chinBarrelSpinVel = Mathf.MoveTowards(chinBarrelSpinVel, 0f, 3600f * dt);
            chinBarrelAngle = Mathf.Repeat(chinBarrelAngle + chinBarrelSpinVel * dt, 360f);
            chinGunBarrels.localRotation = Quaternion.AngleAxis(chinBarrelAngle, chinGunBarrelSpinAxis) * chinGunBarrelsRest;
            chinGunBarrels.localPosition = chinGunBarrelsPosRest + chinGunBarrelAftDir * chinRecoil;
        }
    }

    private void UpdateEoirGimbal()
    {
        float eoirAmt = bays != null ? bays.Eoir01 : 0f;
        if (eoirDrop != null)
            eoirDrop.localPosition = eoirDropRest + eoirDropDownDir * (EoirDropM * eoirAmt);

        if (eoirGimbal == null || eoirPitch == null) return;
        Vector3 lookDir = transform.forward;
        if (eoirAmt > 0.30f && aircraft.weaponManager != null)
        {
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets != null && targets.Count > 0 && targets[0] != null)
                lookDir = (targets[0].transform.position - eoirGimbal.position).normalized;
        }
        Vector3 localDir = transform.InverseTransformDirection(lookDir);
        float yawDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -110f, 110f) * eoirAmt;
        // Unity +X (right) rotation pitches nose DOWN when positive, so ground targets (localDir.y < 0) need +70 deg!
        float pitchDeg = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -18f, 70f) * eoirAmt;
        eoirGimbal.localRotation = Quaternion.AngleAxis(yawDeg, eoirGimbalAxis) * eoirGimbalRest;
        eoirPitch.localRotation = Quaternion.AngleAxis(pitchDeg, eoirPitchAxis) * eoirPitchRest;
    }

    private void UpdateCanopyHatch()
    {
        if (canopyHatch == null || bays == null) return;
        // Never fight an ejected canopy shell! Under complex physics the cockpit UnitPart detaches
        // from aircraft.transform into its own joint-linked Rigidbody, so check aircraft.cockpit too.
        Transform cockpitTf = aircraft.cockpit != null ? aircraft.cockpit.transform : null;
        if (canopyHatch.parent == null ||
            (!canopyHatch.IsChildOf(transform) && (cockpitTf == null || !canopyHatch.IsChildOf(cockpitTf))))
            return;

        float open01 = bays.CockpitHatch01;
        if (!hasSegmentedCanopy)
        {
            canopyHatch.localRotation = Quaternion.AngleAxis(-CanopyHatchOpenDeg * open01, canopyHatchAxis) * canopyHatchRest;
            return;
        }

        // Keep Canopy root flush at rest while its 6 interlocking stealth armor plates unfurl in staggered sequence (#66).
        canopyHatch.localRotation = canopyHatchRest;

        // 1) Crown spine plate (t = 0.00..0.38): lifts +0.13 m Y, slides -0.16 m aft, tilts +26 deg nose-up
        if (plateCrown != null)
        {
            float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.00f, 0.38f, open01));
            plateCrown.localPosition = plateCrownPosRest + plateCrownDelta * u;
            plateCrown.localRotation = Quaternion.AngleAxis(-26f * u, plateCrownPitchAxis) * plateCrownRotRest;
        }

        // 2) Main port/starboard gull-wing armor petals (t = 0.14..0.76): swing outward & upward +-78 deg on outer chine hinges
        if (plateMid != null)
        {
            float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.14f, 0.76f, open01));
            for (int s = 0; s < 2 && s < plateMid.Length; s++)
            {
                if (plateMid[s] == null) continue;
                float sideSign = s == 0 ? -1f : 1f;
                plateMid[s].localRotation = Quaternion.AngleAxis(-sideSign * 78f * u, plateMidRollAxes[s]) * plateMidRotRest[s];
            }
        }

        // 3) Forward port/starboard brow/visor petals (t = 0.28..0.92): exact RH->LH conversion of rig_and_lods.py XYZ (-18, +-64, +-12)
        if (plateFwd != null)
        {
            float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.92f, open01));
            for (int s = 0; s < 2 && s < plateFwd.Length; s++)
            {
                if (plateFwd[s] == null) continue;
                float sideSign = s == 0 ? -1f : 1f;
                Quaternion rot = Quaternion.AngleAxis(-sideSign * 12f * u, plateFwdYawAxes[s])
                               * Quaternion.AngleAxis(-sideSign * 64f * u, plateFwdRollAxes[s])
                               * Quaternion.AngleAxis(18f * u, plateFwdPitchAxes[s]);
                plateFwd[s].localRotation = rot * plateFwdRotRest[s];
            }
        }

        // 4) Rear spine shroud collar plate (t = 0.36..1.00): slides -0.18 m aft, lifts +0.06 m Y, tilts +20 deg nose-up
        if (plateAft != null)
        {
            float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.36f, 1.00f, open01));
            plateAft.localPosition = plateAftPosRest + plateAftDelta * u;
            plateAft.localRotation = Quaternion.AngleAxis(-20f * u, plateAftPitchAxis) * plateAftRotRest;
        }

        // Recessed futuristic coaming seam lock-strip glow (pulses cyan -> warm amber while plates unfurl)
        if (canopyLockStrip != null && lockStripBlock != null)
        {
            float level = (!aircraft.disabled && aircraft.Ignition) ? open01 : 0f;
            if (Mathf.Abs(level - lastLockStripLevel) > 0.01f)
            {
                lastLockStripLevel = level;
                Color seamColor = level > 0.02f
                    ? Color.Lerp(LockStripCyan, LockStripAmber, level) * (1.85f * Mathf.Clamp01(0.35f + level * 0.65f))
                    : Color.black;
                lockStripBlock.SetColor(EmissionColorId, seamColor);
                canopyLockStrip.SetPropertyBlock(lockStripBlock);
            }
        }
    }
}

[DefaultExecutionOrder(-50)]
internal sealed class Rh68GearRig : MonoBehaviour
{
    internal const float MaxSteerDeg = 48f;
    private const float WheelbaseM = Rh68Specs.WheelbaseM;

    [SerializeField] private LandingGear gear;
    [SerializeField] private Transform mount, brace;
    [SerializeField] private Vector3 braceTip, hingeAxis;
    [SerializeField] private float braceLength;
    [SerializeField] private Light landingBeam;
    [SerializeField] private Renderer landingLens;
    [SerializeField] private Renderer[] legRenderers;
    [SerializeField] private int side;
    private bool hidden;
    private bool resumeAfterSelfContact;

    internal void Configure(LandingGear leg, int sideSign, string tag, Dictionary<string, Transform> nodes)
    {
        gear = leg;
        side = sideSign;
        mount = transform.parent;
        hingeAxis = transform.InverseTransformDirection(leg.transform.right);

        Transform arm = null;
        if (nodes != null && nodes.TryGetValue("LG_" + tag + "_Brace", out arm) && arm != null)
        {
            Vector3 tip = leg.transform.InverseTransformPoint(leg.axle.position) * 0.44f;
            braceTip = transform.InverseTransformPoint(leg.transform.TransformPoint(tip));
            brace = new GameObject("Rh68DragPin_" + tag) { layer = arm.gameObject.layer }.transform;
            brace.SetParent(mount, false);
            brace.position = arm.position;
            Vector3 span = transform.localPosition + transform.localRotation * braceTip - brace.localPosition;
            braceLength = span.magnitude;
            if (braceLength > 0.001f) brace.localRotation = Quaternion.LookRotation(span, hingeAxis);
            arm.SetParent(brace, true);
        }

        var visible = new List<Renderer>();
        foreach (Renderer r in GetComponentsInChildren<MeshRenderer>(true))
            if (r != null && r.enabled) visible.Add(r);
        if (arm != null && arm.TryGetComponent(out Renderer braceRenderer) && braceRenderer != null)
            visible.Add(braceRenderer);
        legRenderers = visible.ToArray();
        if (isActiveAndEnabled && gear != null) gear.onGearBreak += OnBreak;
    }

    internal void BindLandingLight(Renderer lens, Light beam)
    {
        landingLens = lens;
        landingBeam = beam;
    }

    internal void IgnoreSelfContact()
    {
        if (gear == null) return;
        gear.contactCollider = null;
        gear.compressionDistance = 0f;
        resumeAfterSelfContact = true;
    }

    private void OnEnable()
    {
        if (gear != null) gear.onGearBreak += OnBreak;
    }

    private void OnDisable()
    {
        if (gear != null) gear.onGearBreak -= OnBreak;
    }

    private void OnBreak(LandingGear leg)
    {
        if (brace != null) brace.SetParent(transform, true);
        if (landingBeam != null) landingBeam.enabled = false;
        SetHidden(false);
        enabled = false;
    }

    private void FixedUpdate()
    {
        if (gear == null) return;
        if (resumeAfterSelfContact)
        {
            resumeAfterSelfContact = false;
            Aircraft aircraft = gear.aircraft;
            if (aircraft != null && !(aircraft.remoteSim && aircraft.NetId != 0) &&
                aircraft.gearState != LandingGear.GearState.LockedRetracted &&
                gear.attachedPart != null && !gear.attachedPart.IsDetached())
                gear.enabled = true;
        }
        if (side != 0 || !gear.enabled) return;
        if (!gear.WeightOnWheel(0.01f))
        {
            gear.steeringLock = 0f;
            return;
        }
        float speed = gear.groundSpeed;
        float limit = Mathf.Atan2(4.9f * WheelbaseM, speed * speed) * Mathf.Rad2Deg;
        gear.steeringLock = Mathf.Min(MaxSteerDeg, limit) * (1f - Mathf.Clamp01(gear.foldAmount * 5f));
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        LandingGear.GearState gearState = gear.aircraft != null ? gear.aircraft.gearState : LandingGear.GearState.LockedExtended;
        bool stowed = gearState == LandingGear.GearState.LockedRetracted;
        float fold = Mathf.Clamp01(gear.foldAmount);
        // Hide legs cleanly once fully tucked inside the hull wells while doors finish sealing so zero tire edge clips.
        bool hideLeg = stowed || (gearState == LandingGear.GearState.Retracting && fold >= 0.88f);
        if (hidden && hideLeg) return;
        if (brace != null && braceLength > 0.001f)
        {
            Vector3 reach = transform.localPosition + transform.localRotation * braceTip - brace.localPosition;
            if (reach.sqrMagnitude > 1e-6f)
            {
                brace.localRotation = Quaternion.LookRotation(reach, hingeAxis);
                brace.localScale = new Vector3(1f, 1f, reach.magnitude / braceLength);
            }
        }
        if (landingBeam != null) landingBeam.enabled = !hideLeg && fold < 0.02f;
        if (landingLens != null) landingLens.forceRenderingOff = hideLeg || fold >= 0.02f;
        SetHidden(hideLeg);
    }

    private void SetHidden(bool stowed)
    {
        if (hidden == stowed) return;
        hidden = stowed;
        if (legRenderers == null) return;
        for (int i = 0; i < legRenderers.Length; i++)
            if (legRenderers[i] != null) legRenderers[i].forceRenderingOff = hidden;
    }
}

internal static class Rh68Lights
{
    private static Mesh lensMesh;

    internal static void Release()
    {
        if (lensMesh != null)
        {
            Object.Destroy(lensMesh);
            lensMesh = null;
        }
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        if (manager == null || manager.navLights == null || manager.navLights.Length == 0) return;

        NavLights.NavLight[] original = manager.navLights;
        NavLights.NavLight left = Find(original, "navlight_L") ?? original[0];
        NavLights.NavLight right = Find(original, "navlight_R") ?? original[0];
        NavLights.NavLight landing = Find(original, "gearLight") ?? original[0];

        foreach (NavLights.NavLight record in original)
            if (record != null && record.objects != null)
                foreach (GameObject effect in record.objects)
                    if (effect != null) effect.SetActive(false);

        var records = new List<NavLights.NavLight>(4);
        if (nodes.TryGetValue("NavLight_Port", out Transform navL) && navL != null)
            records.Add(Bind(aircraft, navL, left, "Port", new Color(1f, 0.05f, 0.02f), null));
        if (nodes.TryGetValue("NavLight_Stbd", out Transform navR) && navR != null)
            records.Add(Bind(aircraft, navR, right, "Stbd", new Color(0.02f, 1f, 0.12f), null));
        if (nodes.TryGetValue("NavLight_Tail", out Transform navTail) && navTail != null)
            records.Add(Bind(aircraft, navTail, landing, "Tail", new Color(1f, 0.94f, 0.83f), null));

        LandingGear noseGear = null;
        foreach (LandingGear g in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (g != null && g.steering) { noseGear = g; break; }
        if (noseGear != null && noseGear.gearHinge != null)
        {
            var lamp = new GameObject("Rh68LandingLight").transform;
            lamp.SetParent(noseGear.gearHinge, false);
            lamp.localPosition = new Vector3(0f, -0.16f, 0.08f);
            lamp.rotation = aircraft.transform.rotation;
            records.Add(Bind(aircraft, lamp, landing, "Landing", Color.white, noseGear));
        }

        if (records.Count > 0)
        {
            manager.aircraft = aircraft;
            manager.navLights = records.ToArray();
        }
    }

    private static NavLights.NavLight Find(NavLights.NavLight[] records, string name)
    {
        for (int i = 0; i < records.Length; i++)
            if (records[i] != null && records[i].renderer != null && records[i].renderer.name == name) return records[i];
        return null;
    }

    private static NavLights.NavLight Bind(Aircraft aircraft, Transform anchor, NavLights.NavLight donor, string suffix, Color color, LandingGear gear)
    {
        var go = new GameObject("Rh68Lamp_" + suffix) { layer = anchor.gameObject.layer };
        go.transform.SetParent(anchor, false);
        go.transform.rotation = gear == null
            ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
            : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * 0.08f, aircraft.transform.up);
        go.transform.localScale = Vector3.one * (gear == null ? 0.020f : 0.015f);
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor != null && donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;

        var point = new GameObject("Rh68NavGlow_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = gear == null ? LightType.Point : LightType.Spot;
        if (gear != null)
        {
            point.transform.rotation = go.transform.rotation;
            light.spotAngle = 38f;
            if (gear.gearHinge != null && gear.gearHinge.TryGetComponent(out Rh68GearRig rig)) rig.BindLandingLight(lens, light);
        }
        light.color = color;
        light.intensity = gear == null ? 0.42f : 1.55f;
        light.range = gear == null ? 1.5f : 42f;
        light.shadows = LightShadows.None;
        point.SetActive(false);

        return new NavLights.NavLight
        {
            renderer = lens,
            objects = new[] { point },
            litMaterial = donor != null ? donor.litMaterial : null,
            part = anchor.GetComponentInParent<UnitPart>(true),
            gear = gear,
            controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
        };
    }

    private static Mesh Lens()
    {
        if (lensMesh != null) return lensMesh;
        const int count = 12;
        var vertices = new Vector3[count + 1];
        var triangles = new int[count * 3];
        vertices[0] = new Vector3(0f, 0f, 0.42f);
        for (int i = 0; i < count; i++)
        {
            float a = i * Mathf.PI * 2f / count;
            vertices[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % count + 1;
        }
        lensMesh = new Mesh { name = "Rh68LightLens", vertices = vertices, triangles = triangles };
        lensMesh.RecalculateNormals();
        lensMesh.RecalculateBounds();
        return lensMesh;
    }
}
