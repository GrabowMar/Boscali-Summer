using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class Hx42Visuals
{
    internal const string BundleResource = Hx42Domain.BundleName;
    private const string PrefabAsset = Hx42Domain.AirframePrefabName;
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const string CoffinDomeShaderName = "Boscali/HX42/CoffinDome";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery",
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
        Hx42Materials.Release();
        Hx42Lights.Release();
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
            if (mat.GetTexture(prop) is Texture2D tex && tex != null && !bundleTextures.ContainsKey(tex.name))
                bundleTextures[tex.name] = tex;
        }
    }

    private static void RebindNonCustomShaders(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.sharedMaterials == null) continue;
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                RebindSingleMaterial(mats[i]);
        }
    }

    private static void RebindSingleMaterial(Material mat)
    {
        if (mat == null) return;
        if (mat.shader != null && string.Equals(mat.shader.name, CoffinDomeShaderName, StringComparison.Ordinal))
            return;
        AssetStore.UseGameShader(mat);
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(BundleResource, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[HX42] hx42-lingfeng.bundle is not present in AssetStore.");
            return;
        }

        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            if (go == null) continue;
            RebindNonCustomShaders(go);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                    IndexMaterialTextures(r.sharedMaterials[i]);
            }
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal))
                bodyPrefab = go;
        }

        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name))
                bundleTextures[tex.name] = tex;

        foreach (Material mat in bundle.LoadAllAssets<Material>())
        {
            if (mat == null) continue;
            RebindSingleMaterial(mat);
            IndexMaterialTextures(mat);
            if (!bundleMaterials.ContainsKey(mat.name))
                bundleMaterials[mat.name] = mat;
        }

        if (bodyPrefab == null) bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null) RebindNonCustomShaders(bodyPrefab);
        Debug.Log("[HX42] Bundle loaded: prefab=" + (bodyPrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("HX-42 Lingfeng bundle prefab '" + PrefabAsset + "' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "Hx42Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        // Remove bundle root LODGroup so per-part AeroPart LODGroups never register duplicate renderers.
        foreach (LODGroup lod in art.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_HX42_Fuselage_Radome", out Transform radome) && radome != null &&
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
                t.name.EndsWith("_LOD", StringComparison.Ordinal))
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

internal static class Hx42Materials
{
    private const string SkinMatPrefix = "HX42_Skin";

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    internal static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Texture[] liveryDamageTextures;
    private static Material coffinArmorMaterial;

    internal static readonly string[] LiveryDisplayNames =
    {
        "Hanhai Evaluation Pearl & Obsidian",
        "PALA Night Obsidian",
        "BDF Maritime Ghost",
        "Halyard Prototype Primer",
    };

    internal static void Release()
    {
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        liveryTextures = null;
        liveryDamageTextures = null;
        if (coffinArmorMaterial != null) { Object.Destroy(coffinArmorMaterial); coffinArmorMaterial = null; }
    }

    internal static Material GetLiveryMaterial(Hx42LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Hx42LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
    }

    internal static Texture GetLiveryDamageTexture(Hx42LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryDamageTextures != null && idx >= 0 && idx < liveryDamageTextures.Length ? liveryDamageTextures[idx] : null;
    }

    internal static int FindMaterialSlot(Renderer renderer, string prefix)
    {
        if (renderer == null) return -1;
        Material[] mats = renderer.sharedMaterials;
        if (mats == null) return -1;
        for (int i = 0; i < mats.Length; i++)
        {
            Material m = mats[i];
            if (m != null && m.name.StartsWith(prefix, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>(48);
        var skinSlots = new List<int>(48);
        var skinSet = new HashSet<Renderer>();
        Material firstSkinMat = null;
        foreach (Transform t in nodes.Values)
        {
            if (t == null || t.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
            if (!t.TryGetComponent(out Renderer r) || r == null) continue;
            int slot = FindMaterialSlot(r, SkinMatPrefix);
            if (slot < 0) continue;
            if (skinSet.Add(r))
            {
                skinList.Add(r);
                skinSlots.Add(slot);
                if (firstSkinMat == null) firstSkinMat = r.sharedMaterials[slot];
            }
        }

        if (skinList.Count > 0)
        {
            EnsureLiveryMaterials(aircraft, firstSkinMat);
            Material defaultSkin = GetLiveryMaterial(Hx42LiveryKind.HanhaiPearl);
            if (defaultSkin != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                    ReplaceMaterialSlot(skinList[i], SkinMatPrefix, defaultSkin);
            }
        }

        RefitSecondaryMaterials(nodes);

        var ownedByPart = new Dictionary<UnitPart, List<Renderer>>();
        var slotsByPart = new Dictionary<UnitPart, List<int>>();
        for (int i = 0; i < skinList.Count; i++)
        {
            UnitPart owner = skinList[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out List<Renderer> list))
            {
                ownedByPart[owner] = list = new List<Renderer>();
                slotsByPart[owner] = new List<int>();
            }
            list.Add(skinList[i]);
            slotsByPart[owner].Add(skinSlots[i]);
        }

        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            List<Renderer> ownedList = ownedByPart.TryGetValue(part, out List<Renderer> found) ? found : new List<Renderer>();
            List<int> ownedSlots = slotsByPart.TryGetValue(part, out List<int> foundSlots) ? foundSlots : new List<int>();
            var indices = new byte[ownedList.Count];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = i < ownedSlots.Count ? (byte)Mathf.Clamp(ownedSlots[i], 0, 255) : (byte)0;
            part.damageMaterial = new DamageMaterial
            {
                threshold = 100f,
                renderers = ownedList,
                indices = indices,
            };
            Hx42PartMaterials cleanup = part.gameObject.AddComponent<Hx42PartMaterials>();
            cleanup.Configure(ownedList.ToArray(), ownedSlots.ToArray());
        }

        Hx42LiverySwapper swapper = aircraft.gameObject.AddComponent<Hx42LiverySwapper>();
        swapper.Configure(skinList.ToArray());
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
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.90f);
        if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 1f);
        if (mat.HasProperty("_HitPoints")) mat.SetFloat("_HitPoints", 100f);
    }

    private static Texture ResolveAuthoredTexture(string texName, Material fallbackMat, string fallbackProp)
    {
        Texture2D found = Hx42Visuals.FindBundleTexture(texName);
        if (found != null) return found;
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackProp))
            return fallbackMat.GetTexture(fallbackProp);
        return null;
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        Material donor = Hx42Visuals.FindDonorAircraftSkin(aircraft);
        Material authoredSkin = Hx42Visuals.FindBundleMaterial("HX42_Skin");
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;
        Material palaMat = Hx42Visuals.FindBundleMaterial("HX42_Skin_PALA");
        Material bdfMat = Hx42Visuals.FindBundleMaterial("HX42_Skin_BDF");
        Material halMat = Hx42Visuals.FindBundleMaterial("HX42_Skin_Halyard");
        Material dmgMat = Hx42Visuals.FindBundleMaterial("HX42_Skin_Dmg");

        Texture baseTex = ResolveAuthoredTexture("HX42_Skin_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveAuthoredTexture("HX42_Skin_Basecolor", authoredSkin, "_Basecolor");
        Texture normalTex = ResolveAuthoredTexture("HX42_Skin_Normal", authoredSkin, "_BumpMap");
        Texture metalTex = ResolveAuthoredTexture("HX42_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture aoTex = ResolveAuthoredTexture("HX42_Skin_AO", authoredSkin, "_OcclusionMap");
        Texture dmgBase = ResolveAuthoredTexture("HX42_Skin_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = ResolveAuthoredTexture("HX42_Skin_NormalDmg", dmgMat, "_BumpMap");
        if (dmgNorm == null) dmgNorm = normalTex;

        if (baseTex == null || normalTex == null || metalTex == null || aoTex == null)
        {
            Debug.LogWarning("[HX42] Authored skin texture(s) missing: base=" + (baseTex != null) +
                             ", normal=" + (normalTex != null) +
                             ", metal=" + (metalTex != null) +
                             ", ao=" + (aoTex != null));
        }

        liveryTextures = new Texture2D[4];
        liveryTextures[(int)Hx42LiveryKind.HanhaiPearl] = baseTex as Texture2D;
        Texture2D palaTex = ResolveAuthoredTexture("HX42_Skin_PALA_Basecolor", palaMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Hx42LiveryKind.PalaNight] = palaTex != null ? palaTex : baseTex as Texture2D;
        Texture2D bdfTex = ResolveAuthoredTexture("HX42_Skin_BDF_Basecolor", bdfMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Hx42LiveryKind.BdfMaritime] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        Texture2D halTex = ResolveAuthoredTexture("HX42_Skin_Halyard_Basecolor", halMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Hx42LiveryKind.HalyardPrimer] = halTex != null ? halTex : baseTex as Texture2D;

        liveryDamageTextures = new Texture[4];
        liveryDamageTextures[(int)Hx42LiveryKind.HanhaiPearl] = dmgBase;
        liveryDamageTextures[(int)Hx42LiveryKind.PalaNight] = ResolveVariantDamage("PALA", dmgBase);
        liveryDamageTextures[(int)Hx42LiveryKind.BdfMaritime] = ResolveVariantDamage("BDF", dmgBase);
        liveryDamageTextures[(int)Hx42LiveryKind.HalyardPrimer] = ResolveVariantDamage("Halyard", dmgBase);

        liveryMaterials = new Material[4];
        string[] names = { "HX42_Skin_Hanhai", "HX42_Skin_PALA", "HX42_Skin_BDF", "HX42_Skin_Halyard" };
        Shader fallbackLit = Shader.Find("Universal Render Pipeline/Lit");

        for (int i = 0; i < 4; i++)
        {
            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat = template != null
                ? new Material(template) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(fallbackLit) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            Texture worn = liveryDamageTextures[i] != null ? liveryDamageTextures[i] : dmgBase;

            if (donor != null)
            {
                if (tex != null) { mat.SetTexture("_Basecolor", tex); mat.SetTexture("_Livery", tex); }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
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

    private static Texture ResolveVariantDamage(string variant, Texture fallback)
    {
        string key = "HX42_Skin_" + variant + "_BasecolorDmg";
        Material mat = Hx42Visuals.FindBundleMaterial(key);
        Texture found = ResolveAuthoredTexture(key, mat, "_BaseMap");
        return found != null ? found : fallback;
    }

    private static void RefitSecondaryMaterials(Dictionary<string, Transform> nodes)
    {
        if (nodes == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");

        // Opaque satin-obsidian FSS-RAM / sapphire optical bezels on EODAS apertures (never transparent from outside).
        if (coffinArmorMaterial == null && lit != null)
        {
            var mat = new Material(lit) { name = "HX42_CoffinArmor_Opaque", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var col = new Color(0.032f, 0.042f, 0.058f, 1f);
            mat.SetColor(BaseColorId, col);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, col);
            mat.SetFloat("_Metallic", 0.80f);
            mat.SetFloat(SmoothnessId, 0.86f);
            mat.renderQueue = (int)RenderQueue.Geometry;
            coffinArmorMaterial = mat;
        }
        if (coffinArmorMaterial != null && nodes.TryGetValue("EODAS_Apertures", out Transform eodas) && eodas != null &&
            eodas.TryGetComponent(out Renderer eodasRen) && eodasRen != null)
        {
            // Preserve secondary material slots (e.g. slot 1 HX42_Lights_Emit ruby COFFIN brow glint).
            ReplaceMaterialSlot(eodasRen, "HX42_CoffinArmor", coffinArmorMaterial);
        }
    }

    internal static void ReplaceMaterialSlot(Renderer renderer, string prefix, Material replacement)
    {
        if (renderer == null || replacement == null) return;
        Material[] current = renderer.sharedMaterials;
        if (current == null || current.Length <= 1)
        {
            renderer.sharedMaterial = replacement;
            return;
        }
        bool changed = false;
        var updated = new Material[current.Length];
        for (int i = 0; i < current.Length; i++)
        {
            Material m = current[i];
            if (m != null && m.name.StartsWith(prefix, StringComparison.Ordinal))
            {
                updated[i] = replacement;
                changed = true;
            }
            else
            {
                updated[i] = m;
            }
        }
        if (changed) renderer.sharedMaterials = updated;
    }
}

[DefaultExecutionOrder(100)]
internal sealed class Hx42PartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    [SerializeField] private int[] materialSlots;
    private readonly List<Material> owned = new List<Material>();
    private UnitPart part;
    private Texture2D cleanPaint;
    private Texture wornPaint;

    internal void Configure(Renderer[] value, int[] slots)
    {
        renderers = value;
        materialSlots = slots;
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        DamageMaterial dmg = part.damageMaterial;
        dmg.renderers = new List<Renderer>(renderers);
        var idx = new byte[renderers.Length];
        for (int i = 0; i < idx.Length; i++)
            idx[i] = materialSlots != null && i < materialSlots.Length ? (byte)Mathf.Clamp(materialSlots[i], 0, 255) : (byte)0;
        dmg.indices = idx;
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
            int slot = materialSlots != null && i < materialSlots.Length ? materialSlots[i] : 0;
            // Clone only the tracked skin material slot instead of reading r.materials (which leaks clones of every other slot).
            Material[] shared = r.sharedMaterials;
            if (shared == null || slot < 0 || slot >= shared.Length || shared[slot] == null) continue;
            var m = new Material(shared[slot]);
            Hx42Materials.ResetSkinScalars(m);
            if (m.HasProperty("_HitPoints")) m.SetFloat("_HitPoints", part.hitPoints);
            shared[slot] = m;
            r.sharedMaterials = shared;
            owned.Add(m);
        }
        if (cleanPaint != null) ApplyLiveryTexture(cleanPaint, wornPaint);
    }

    internal void ApplyLiveryTexture(Texture2D tex, Texture worn)
    {
        if (tex == null) return;
        cleanPaint = tex;
        wornPaint = worn;
        for (int i = 0; i < owned.Count; i++)
        {
            Material m = owned[i];
            if (m == null) continue;
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", tex);
            if (m.HasProperty("_Livery")) m.SetTexture("_Livery", tex);
            if (worn != null && m.HasTexture("_BasecolorDmg")) m.SetTexture("_BasecolorDmg", worn);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty(Hx42Materials.GlossinessId)) m.SetFloat(Hx42Materials.GlossinessId, 0f);
        }
    }

    private void ReleaseOwned()
    {
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
    }

    private void OnDestroy() => ReleaseOwned();
}

internal sealed class Hx42LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    private Aircraft aircraft;
    private Hx42PartMaterials[] partMaterials;
    private bool resolved;
    private LiveryKey lastAppliedKey;

    internal Hx42LiveryKind Current { get; private set; } = Hx42LiveryKind.HanhaiPearl;
    internal string CurrentName => Hx42Materials.LiveryDisplayNames[(int)Current];

    internal void Configure(Renderer[] renderers) => skinRenderers = renderers;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<Hx42PartMaterials>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update() => SyncFromNetworkKey();

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        if (resolved && key.Equals(lastAppliedKey)) return;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null
            ? aircraft.NetworkHQ.faction.factionName
            : null;
        string liveryName = ResolveSelectedLiveryName(key);
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return;
        Apply(Hx42Domain.ResolveLivery(factionName, liveryName));
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.AppData) return key.AppDataName;
        if (key.Type != LiveryKey.KeyType.Builtin || aircraft.definition == null || aircraft.definition.aircraftParameters == null)
            return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        return list != null && key.Index >= 0 && key.Index < list.Count ? list[key.Index].name : null;
    }

    // Public int overload for SimHooks / automation (`Hx42Automation.Setup`).
    public void Apply(int index)
    {
        int clamped = Mathf.Clamp(index, 0, (int)Hx42LiveryKind.HalyardPrimer);
        Apply((Hx42LiveryKind)clamped);
    }

    internal void Apply(Hx42LiveryKind kind)
    {
        if (aircraft != null)
        {
            lastAppliedKey = aircraft.NetworkLiveryKey;
            if (resolved && Current == kind) return;
            resolved = true;
        }
        Current = kind;
        Texture2D tex = Hx42Materials.GetLiveryTexture(kind);
        Texture worn = Hx42Materials.GetLiveryDamageTexture(kind);
        Material shared = Hx42Materials.GetLiveryMaterial(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex, worn);
            return;
        }
        if (shared != null && skinRenderers != null)
        {
            for (int i = 0; i < skinRenderers.Length; i++)
                if (skinRenderers[i] != null) Hx42Materials.ReplaceMaterialSlot(skinRenderers[i], "HX42_Skin", shared);
        }
    }
}

internal static class Hx42Lights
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

        global::Cockpit cockpitComp = aircraft.GetComponentInChildren<global::Cockpit>(true);
        int cockpitLayer = cockpitComp != null && cockpitComp.tacScreenRender != null
            ? cockpitComp.tacScreenRender.gameObject.layer
            : -1;
        int extLightMask = cockpitLayer >= 0 ? ~(1 << cockpitLayer) : ~0;

        NavLights.NavLight[] original = manager.navLights;
        NavLights.NavLight left = Find(original, "navlight_L") ?? original[0];
        NavLights.NavLight right = Find(original, "navlight_R") ?? original[0];
        NavLights.NavLight landing = Find(original, "gearLight") ?? original[0];

        foreach (NavLights.NavLight record in original)
        {
            if (record != null && record.objects != null)
            {
                for (int i = 0; i < record.objects.Length; i++)
                    if (record.objects[i] != null) record.objects[i].SetActive(false);
            }
        }

        Transform navL = EnsureAnchor(aircraft, nodes, "NavLight_Port", "BS_HX42_WingOuter_L", new Vector3(-7.85f, 1.25f, 2.10f));
        Transform navR = EnsureAnchor(aircraft, nodes, "NavLight_Stbd", "BS_HX42_WingOuter_R", new Vector3(7.85f, 1.25f, 2.10f));
        Transform navTail = EnsureAnchor(aircraft, nodes, "NavLight_Tail", "BS_HX42_Fuselage_Aft", new Vector3(0f, -0.12f, -7.90f));
        Transform strobeTop = EnsureAnchor(aircraft, nodes, "Strobe_Top", "BS_HX42_Fuselage_Cockpit", new Vector3(0f, 0.60f, 5.55f));
        Transform strobeBot = EnsureAnchor(aircraft, nodes, "Strobe_Bottom", "BS_HX42_Fuselage_Mid", new Vector3(0f, -0.66f, -1.20f));

        var records = new List<NavLights.NavLight>(6);
        if (navL != null) records.Add(Bind(aircraft, navL, left, "Port", new Color(1f, 0.08f, 0.04f), null, extLightMask));
        if (navR != null) records.Add(Bind(aircraft, navR, right, "Stbd", new Color(0.04f, 1f, 0.16f), null, extLightMask));
        if (navTail != null) records.Add(Bind(aircraft, navTail, landing, "Tail", new Color(1f, 0.94f, 0.84f), null, extLightMask));

        // Dual anti-collision red/white double-flash strobes (dorsal spine + ventral belly).
        var strobeLights = new List<Light>(2);
        var strobeLenses = new List<Renderer>(2);
        var strobeParts = new List<UnitPart>(2);
        if (strobeTop != null) CreateStrobe(aircraft, strobeTop, left, "Top", new Color(1f, 0.14f, 0.08f), +1f, extLightMask, strobeLights, strobeLenses, strobeParts);
        if (strobeBot != null) CreateStrobe(aircraft, strobeBot, left, "Bottom", new Color(1f, 0.14f, 0.08f), -1f, extLightMask, strobeLights, strobeLenses, strobeParts);
        if (strobeLights.Count > 0)
            aircraft.gameObject.AddComponent<Hx42StrobeBeacons>().Bind(aircraft, strobeLights.ToArray(), strobeLenses.ToArray(), strobeParts.ToArray());

        LandingGear noseGear = null;
        foreach (LandingGear g in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (g != null && g.steering) { noseGear = g; break; }
        if (noseGear != null && noseGear.gearHinge != null)
        {
            var lamp = new GameObject("Hx42LandingLight").transform;
            lamp.SetParent(noseGear.gearHinge, false);
            lamp.localPosition = new Vector3(0f, -0.35f, 0.14f);
            lamp.rotation = aircraft.transform.rotation;
            records.Add(Bind(aircraft, lamp, landing, "Landing", Color.white, noseGear, extLightMask));
        }

        if (records.Count > 0)
        {
            manager.aircraft = aircraft;
            manager.navLights = records.ToArray();
        }
    }

    private static Transform EnsureAnchor(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string key,
        string hostPartName,
        Vector3 localFallback)
    {
        if (nodes.TryGetValue(key, out Transform existing) && existing != null) return existing;
        Transform host = nodes.TryGetValue(hostPartName, out Transform h) && h != null ? h : aircraft.transform;
        var go = new GameObject(key) { layer = host.gameObject.layer };
        go.transform.SetParent(host, false);
        go.transform.position = aircraft.transform.TransformPoint(localFallback);
        go.transform.rotation = aircraft.transform.rotation;
        nodes[key] = go.transform;
        return go.transform;
    }

    private static NavLights.NavLight Find(NavLights.NavLight[] records, string name)
    {
        for (int i = 0; i < records.Length; i++)
            if (records[i] != null && records[i].renderer != null && records[i].renderer.name == name)
                return records[i];
        return null;
    }

    private static NavLights.NavLight Bind(
        Aircraft aircraft,
        Transform anchor,
        NavLights.NavLight donor,
        string suffix,
        Color color,
        LandingGear gear,
        int cullingMask)
    {
        var go = new GameObject("Hx42Lamp_" + suffix) { layer = anchor.gameObject.layer };
        go.transform.SetParent(anchor, false);
        go.transform.rotation = gear == null
            ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
            : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * 0.08f, aircraft.transform.up);
        go.transform.localScale = Vector3.one * (gear == null ? 0.020f : 0.018f);
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;

        var point = new GameObject("Hx42NavGlow_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = gear == null ? LightType.Point : LightType.Spot;
        if (gear != null)
        {
            point.transform.rotation = go.transform.rotation;
            light.spotAngle = 36f;
        }
        light.color = color;
        light.intensity = gear == null ? 0.42f : 1.75f;
        light.range = gear == null ? 1.5f : 48f;
        light.cullingMask = cullingMask;
        light.shadows = LightShadows.None;
        point.SetActive(false);

        return new NavLights.NavLight
        {
            renderer = lens,
            objects = new[] { point },
            litMaterial = donor.litMaterial,
            part = anchor.GetComponentInParent<UnitPart>(true),
            gear = gear,
            controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
        };
    }

    private static void CreateStrobe(
        Aircraft aircraft,
        Transform anchor,
        NavLights.NavLight donor,
        string suffix,
        Color color,
        float upSign,
        int cullingMask,
        List<Light> lightsOut,
        List<Renderer> lensesOut,
        List<UnitPart> partsOut)
    {
        var go = new GameObject("Hx42Strobe_" + suffix) { layer = anchor.gameObject.layer };
        go.transform.SetParent(anchor, false);
        go.transform.rotation = Quaternion.LookRotation(aircraft.transform.up * upSign, aircraft.transform.forward);
        go.transform.localScale = Vector3.one * 0.024f;
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor != null && donor.litMaterial != null) lens.sharedMaterial = donor.litMaterial;
        else if (donor != null && donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;
        lens.enabled = false;

        var point = new GameObject("Hx42StrobeLight_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = 1.65f;
        light.range = 4.2f;
        light.cullingMask = cullingMask;
        light.shadows = LightShadows.None;
        light.enabled = false;

        lightsOut.Add(light);
        lensesOut.Add(lens);
        partsOut.Add(anchor.GetComponentInParent<UnitPart>(true));
    }

    private static Mesh Lens()
    {
        if (lensMesh != null) return lensMesh;
        const int count = 12;
        var vertices = new Vector3[count + 1];
        var triangles = new int[count * 3];
        vertices[0] = new Vector3(0f, 0f, 0.40f);
        for (int i = 0; i < count; i++)
        {
            float a = i * Mathf.PI * 2f / count;
            vertices[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % count + 1;
        }
        lensMesh = new Mesh { name = "Hx42LightLens", vertices = vertices, triangles = triangles };
        lensMesh.RecalculateNormals();
        lensMesh.RecalculateBounds();
        return lensMesh;
    }
}

/// <summary>
/// Dual dorsal/ventral aviation anti-collision double-flash strobe controller for HX-42 «Lingfeng».
/// Zero allocations; shuts down cleanly when unpowered, disabled, or host AeroPart detaches.
/// </summary>
internal sealed class Hx42StrobeBeacons : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Light[] lights;
    [SerializeField] private Renderer[] lenses;
    [SerializeField] private UnitPart[] parts;
    private bool lastLit;

    internal void Bind(Aircraft ac, Light[] strobeLights, Renderer[] strobeLenses, UnitPart[] hostParts)
    {
        aircraft = ac;
        lights = strobeLights;
        lenses = strobeLenses;
        parts = hostParts;
        SetState(false, force: true);
    }

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        Renderer[] ext = aircraft.exteriorRenderers;
        bool hiddenInCockpit = ext != null && ext.Length > 0 && ext[0] != null && !ext[0].enabled;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        if (!powered || hiddenInCockpit)
        {
            if (lastLit) SetState(false, force: false);
            return;
        }
        // Crisp 1.35 s aviation double-flash cadence (two 55 ms bursts separated by 120 ms).
        float cycle = Mathf.Repeat(Time.time + (GetInstanceID() & 0xFF) * 0.011f, 1.35f);
        bool flash = (cycle < 0.055f) || (cycle >= 0.175f && cycle < 0.230f);
        if (flash != lastLit) SetState(flash, force: false);
    }

    private void SetState(bool lit, bool force)
    {
        lastLit = lit;
        for (int i = 0; i < lights.Length; i++)
        {
            bool intact = parts == null || i >= parts.Length || parts[i] == null || !parts[i].IsDetached();
            bool on = lit && intact;
            if (lights[i] != null && (force || lights[i].enabled != on)) lights[i].enabled = on;
            if (lenses != null && i < lenses.Length && lenses[i] != null && (force || lenses[i].enabled != on))
                lenses[i].enabled = on;
        }
    }
}
