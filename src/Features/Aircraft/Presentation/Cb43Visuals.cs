using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal enum Cb43LiveryKind
{
    BdfTacticalSlate = 0,
    PalaObsidianRam = 1,
    PalaDesertOchre = 2,
    ColumbiaMaritime = 3,
    HalyardPrototype = 4,
}

internal static class Cb43Visuals
{
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private const int LiveryCount = 5;

    private static GameObject airframePrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Texture2D[] liveryDamageTextures;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery",
    };

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Cb43Domain.BundleName, true);
        airframePrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        liveryTextures = null;
        liveryDamageTextures = null;
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
    }

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return airframePrefab != null;
        }
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        if (bundleTextures.TryGetValue(name, out Texture2D tex) && tex != null) return tex;
        string stem = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        if (bundleTextures.TryGetValue(stem, out tex) && tex != null) return tex;
        return null;
    }

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Cb43Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Cb43Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Cb43Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        if (cachedAirframeDiagram != null) cachedAirframeDiagram.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedAirframeDiagram;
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
        AssetBundle bundle = AssetStore.Bundle(Cb43Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[CB43] cb43-petrel.bundle is not present in AssetStore.");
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
            if (string.Equals(go.name, Cb43Domain.AirframePrefabName, StringComparison.Ordinal))
                airframePrefab = go;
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

        if (airframePrefab == null) airframePrefab = bundle.LoadAsset<GameObject>(Cb43Domain.AirframePrefabName);
        if (airframePrefab != null) AssetStore.UseGameShaders(airframePrefab);

        Debug.Log("[CB43] Bundle loaded: airframe=" + (airframePrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (airframePrefab == null)
            throw new InvalidOperationException("CB-43 Petrel bundle prefab 'BS_CB43Petrel' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(airframePrefab, root, false);
        art.name = "CB43Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (LODGroup artLod in art.GetComponents<LODGroup>())
            if (artLod != null) Object.DestroyImmediate(artLod);

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.StartsWith("Break_", StringComparison.Ordinal))
            {
                t.gameObject.SetActive(false);
                continue;
            }
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal) ||
                t.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                t.name.EndsWith("_LOD1", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }

        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>(48);
        var skinSet = new HashSet<Renderer>();
        var pbrNonSkinSet = new HashSet<Material>();

        foreach (Transform t in nodes.Values)
        {
            if (t == null || t.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
            if (!t.TryGetComponent(out Renderer r) || r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                if (m.name.StartsWith("CB43_Skin", StringComparison.Ordinal))
                {
                    if (skinSet.Add(r)) skinList.Add(r);
                }
                else if (m.name.StartsWith("CB43_Cockpit", StringComparison.Ordinal) ||
                         m.name.StartsWith("CB43_Mech", StringComparison.Ordinal))
                {
                    pbrNonSkinSet.Add(m);
                }
            }
        }

        // Ensure matte-satin PBR keywords are active on CB43_Cockpit and CB43_Mech after shader rebinding.
        foreach (Material m in pbrNonSkinSet)
            EnsureNonSkinPbrKeywords(m);

        if (skinList.Count == 0)
        {
            Debug.LogWarning("[CB43] No CB43_Skin renderers found on bundle prefab.");
            return;
        }

        EnsureLiveryMaterials(aircraft, skinList[0].sharedMaterial);

        Material defaultSkin = GetLiveryMaterial(Cb43LiveryKind.BdfTacticalSlate);
        if (defaultSkin != null)
        {
            for (int i = 0; i < skinList.Count; i++)
                ReplaceSkinSlot(skinList[i], defaultSkin);
        }

        var ownedByPart = new Dictionary<UnitPart, List<Renderer>>();
        for (int i = 0; i < skinList.Count; i++)
        {
            UnitPart owner = skinList[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out List<Renderer> list))
                ownedByPart[owner] = list = new List<Renderer>();
            list.Add(skinList[i]);
        }

        var partMatsList = new List<Cb43PartMaterials>(40);
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            List<Renderer> ownedList = ownedByPart.TryGetValue(part, out List<Renderer> found) ? found : new List<Renderer>();
            part.damageMaterial = new DamageMaterial
            {
                threshold = 100f,
                renderers = ownedList,
                indices = new byte[ownedList.Count],
            };
            Cb43PartMaterials cleanup = part.gameObject.AddComponent<Cb43PartMaterials>();
            cleanup.Configure(ownedList.ToArray());
            partMatsList.Add(cleanup);
        }

        Cb43LiverySwapper swapper = aircraft.gameObject.AddComponent<Cb43LiverySwapper>();
        swapper.Configure(skinList.ToArray(), partMatsList.ToArray());
    }

    private static void ReplaceSkinSlot(Renderer r, Material skinMat)
    {
        Material[] mats = r.sharedMaterials;
        if (mats == null || mats.Length <= 1)
        {
            r.sharedMaterial = skinMat;
            return;
        }
        bool changed = false;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] != null && mats[i].name.StartsWith("CB43_Skin", StringComparison.Ordinal))
            {
                mats[i] = skinMat;
                changed = true;
            }
        }
        if (changed) r.sharedMaterials = mats;
    }

    private static void EnsureNonSkinPbrKeywords(Material mat)
    {
        if (mat == null) return;
        if (mat.HasTexture("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null)
        {
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 1f);
        }
        if (mat.HasTexture("_BumpMap") && mat.GetTexture("_BumpMap") != null)
            mat.EnableKeyword("_NORMALMAP");
        if (mat.HasTexture("_OcclusionMap") && mat.GetTexture("_OcclusionMap") != null)
            mat.EnableKeyword("_OCCLUSIONMAP");
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft)
    {
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && m.shader != null && m.shader.name == NativeSkinShader) return m;
            }
        }
        return null;
    }

    internal static Material GetLiveryMaterial(Cb43LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Cb43LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static Texture2D GetDistressedPaint(Cb43LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryDamageTextures != null && idx >= 0 && idx < liveryDamageTextures.Length && liveryDamageTextures[idx] != null)
            return liveryDamageTextures[idx];
        Texture2D fall = FindBundleTexture("CB43_Skin_BDF_BasecolorDmg");
        return fall != null ? fall : FindBundleTexture("CB43_Skin_BasecolorDmg");
    }

    private static Texture2D ResolveTexture(string texName, Material fallbackMat, string fallbackProp)
    {
        Texture2D found = FindBundleTexture(texName);
        if (found != null) return found;
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackProp))
            return fallbackMat.GetTexture(fallbackProp) as Texture2D;
        return null;
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        EnsureLoaded();
        Material donor = FindDonorAircraftSkin(aircraft);
        bundleMaterials.TryGetValue("CB43_Skin", out Material authoredSkin);
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;
        bundleMaterials.TryGetValue("CB43_Skin_Dmg", out Material dmgMat);

        Texture2D baseTex = ResolveTexture("CB43_Skin_BDF_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveTexture("CB43_Skin_Basecolor", authoredSkin, "_BaseMap");
        Texture2D normalTex = ResolveTexture("CB43_Skin_Normal", authoredSkin, "_BumpMap");
        Texture2D metalTex = ResolveTexture("CB43_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture2D aoTex = ResolveTexture("CB43_Skin_AO", authoredSkin, "_OcclusionMap");
        Texture2D dmgBase = ResolveTexture("CB43_Skin_BDF_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = ResolveTexture("CB43_Skin_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = baseTex;
        Texture2D dmgNorm = ResolveTexture("CB43_Skin_NormalDmg", dmgMat, "_BumpMap");
        if (dmgNorm == null) dmgNorm = normalTex;

        liveryTextures = new Texture2D[LiveryCount];
        liveryDamageTextures = new Texture2D[LiveryCount];
        liveryMaterials = new Material[LiveryCount];

        for (int i = 0; i < LiveryCount; i++)
        {
            string key = Cb43Domain.LiveryKeys[i];
            bundleMaterials.TryGetValue("CB43_Skin_" + key, out Material livMat);
            bundleMaterials.TryGetValue("CB43_Skin_" + key + "_BasecolorDmg", out Material livDmgMat);

            Texture2D clean = ResolveTexture("CB43_Skin_" + key + "_Basecolor", livMat, "_BaseMap");
            if (clean == null) clean = baseTex;
            Texture2D damaged = ResolveTexture("CB43_Skin_" + key + "_BasecolorDmg", livDmgMat, "_BaseMap");
            if (damaged == null) damaged = dmgBase;
            liveryTextures[i] = clean;
            liveryDamageTextures[i] = damaged;

            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat = template != null
                ? new Material(template) { name = "CB43_Skin_" + key, hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "CB43_Skin_" + key, hideFlags = HideFlags.DontUnloadUnusedAsset };

            if (donor != null)
            {
                if (clean != null)
                {
                    mat.SetTexture("_Basecolor", clean);
                    mat.SetTexture(ShaderIds.Livery, clean);
                }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                if (damaged != null) mat.SetTexture("_BasecolorDmg", damaged);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                ResetSkinScalars(mat);
            }
            else if (clean != null && mat.HasProperty(ShaderIds.BaseMap))
            {
                mat.SetTexture(ShaderIds.BaseMap, clean);
                if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
                if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
            }
            liveryMaterials[i] = mat;
        }
    }

    internal static void ResetSkinScalars(Material mat)
    {
        if (mat == null) return;
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
        if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, Color.black);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
        if (mat.HasProperty(ShaderIds.BumpScale)) mat.SetFloat(ShaderIds.BumpScale, 1f);
        if (mat.HasProperty(ShaderIds.OcclusionStrength)) mat.SetFloat(ShaderIds.OcclusionStrength, 1f);
        if (mat.HasProperty("_Damage")) mat.SetFloat("_Damage", 0f);
        if (mat.HasProperty(ShaderIds.HitPoints)) mat.SetFloat(ShaderIds.HitPoints, 100f);
    }

    internal static Cb43LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("Desert", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaDesertOchre;
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaObsidianRam;
            if (liveryName.IndexOf("Columbia", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.ColumbiaMaritime;
            if (liveryName.IndexOf("Halyard", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.HalyardPrototype;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.BdfTacticalSlate;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaObsidianRam;
            if (factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.BdfTacticalSlate;
        }
        return Cb43LiveryKind.BdfTacticalSlate;
    }
}

[DefaultExecutionOrder(100)]
internal sealed class Cb43PartMaterials : MonoBehaviour
{
    private const float ExposedSkinHp = 55f;
    [SerializeField] private Renderer[] renderers;
    private readonly List<Material> owned = new List<Material>();
    private UnitPart part;
    private Texture2D cleanPaint;
    private Texture2D distressedPaint;
    private bool exposed;

    internal void Configure(Renderer[] value) => renderers = value;

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        DamageMaterial damage = part.damageMaterial;
        damage.renderers = new List<Renderer>(renderers);
        damage.indices = new byte[renderers.Length];
        RebuildOwnedMaterials();
        part.onApplyDamage += OnDamage;
        part.OnDetach += OnSeparation;
        enabled = false;
    }

    internal void RebuildOwnedMaterials()
    {
        ReleaseOwned();
        if (renderers == null || part == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Material[] mats = r.materials;
            if (mats == null) continue;
            for (int j = 0; j < mats.Length; j++)
            {
                Material m = mats[j];
                if (m == null || !m.name.StartsWith("CB43_Skin", StringComparison.Ordinal)) continue;
                if (m.HasProperty(ShaderIds.HitPoints)) m.SetFloat(ShaderIds.HitPoints, part.hitPoints);
                owned.Add(m);
            }
        }
        if (cleanPaint != null) ApplyFinish();
    }

    internal void ApplyLiveryTexture(Texture2D clean, Texture2D distressed)
    {
        if (clean == null) return;
        cleanPaint = clean;
        distressedPaint = distressed;
        ApplyFinish();
    }

    private void ApplyFinish()
    {
        if (part == null || cleanPaint == null) return;
        exposed = part.hitPoints <= ExposedSkinHp || part.IsDetached();
        Texture2D tex = exposed && distressedPaint != null ? distressedPaint : cleanPaint;
        Texture2D normal = Cb43Visuals.FindBundleTexture(exposed ? "CB43_Skin_NormalDmg" : "CB43_Skin_Normal");
        for (int i = 0; i < owned.Count; i++)
        {
            Material m = owned[i];
            if (m == null) continue;
            if (m.HasProperty(ShaderIds.HitPoints)) m.SetFloat(ShaderIds.HitPoints, part.hitPoints);
            if (normal != null && m.HasProperty("_Normal")) m.SetTexture("_Normal", normal);
            if (distressedPaint != null && m.HasProperty("_BasecolorDmg")) m.SetTexture("_BasecolorDmg", distressedPaint);
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", tex);
            if (m.HasProperty(ShaderIds.Livery)) m.SetTexture(ShaderIds.Livery, tex);
            if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
            Cb43Visuals.ResetSkinScalars(m);
            if (m.HasProperty(ShaderIds.HitPoints)) m.SetFloat(ShaderIds.HitPoints, part.hitPoints);
        }
    }

    private void OnDamage(UnitPart.OnApplyDamage hit)
    {
        if (!exposed && hit.hitPoints <= ExposedSkinHp) ApplyFinish();
        enabled = !hit.detached && hit.hitPoints < 100f;
    }

    private void OnSeparation(UnitPart detached)
    {
        if (part == null || !part.attachInfo.Broken) return;
        if (!exposed) ApplyFinish();
        enabled = false;
    }

    private void LateUpdate()
    {
        if (part == null || part.IsDetached()) { enabled = false; return; }
        if (part.hitPoints < 100f) return;
        ApplyFinish();
        enabled = false;
    }

    private void ReleaseOwned()
    {
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
    }

    private void OnDestroy()
    {
        if (part != null)
        {
            part.onApplyDamage -= OnDamage;
            part.OnDetach -= OnSeparation;
        }
        ReleaseOwned();
    }
}

internal sealed class Cb43LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    [SerializeField] private Cb43PartMaterials[] partMaterials;
    private Aircraft aircraft;
    private LiveryKey lastAppliedKey;
    private bool hasApplied;

    internal Cb43LiveryKind Current { get; private set; } = Cb43LiveryKind.BdfTacticalSlate;

    internal void Configure(Renderer[] renderers, Cb43PartMaterials[] parts)
    {
        skinRenderers = renderers;
        partMaterials = parts;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        if (partMaterials == null || partMaterials.Length == 0)
            partMaterials = GetComponentsInChildren<Cb43PartMaterials>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update()
    {
        if (aircraft == null) return;
        LiveryKey currentKey = aircraft.NetworkLiveryKey;
        if (!hasApplied || !currentKey.Equals(lastAppliedKey))
            SyncFromNetworkKey();
    }

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null
            ? aircraft.NetworkHQ.faction.factionName
            : null;
        string liveryName = ResolveSelectedLiveryName(key);
        Cb43LiveryKind kind = Cb43Visuals.ResolveLivery(factionName, liveryName);

        lastAppliedKey = key;
        hasApplied = true;
        Current = kind;

        Texture2D clean = Cb43Visuals.GetLiveryTexture(kind);
        Texture2D damaged = Cb43Visuals.GetDistressedPaint(kind);
        if (partMaterials != null && partMaterials.Length > 0 && clean != null)
        {
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(clean, damaged);
        }
        else if (skinRenderers != null)
        {
            Material mat = Cb43Visuals.GetLiveryMaterial(kind);
            if (mat != null)
            {
                for (int i = 0; i < skinRenderers.Length; i++)
                    if (skinRenderers[i] != null) skinRenderers[i].sharedMaterial = mat;
            }
        }
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.Builtin)
        {
            if (aircraft != null && aircraft.definition != null && aircraft.definition.aircraftParameters != null)
            {
                List<AircraftParameters.Livery> list = aircraft.definition.aircraftParameters.liveries;
                if (list != null && key.Index >= 0 && key.Index < list.Count && !string.IsNullOrEmpty(list[key.Index].name))
                    return list[key.Index].name;
            }
            if (key.Index >= 0 && key.Index < Cb43Domain.LiveryKeys.Length)
                return Cb43Domain.LiveryKeys[key.Index];
        }
        else if (key.Type == LiveryKey.KeyType.AppData && !string.IsNullOrEmpty(key.AppDataName))
        {
            return key.AppDataName;
        }
        return null;
    }
}

internal sealed class Cb43ThrustFxDriver : MonoBehaviour
{
    private const float FallbackAbThreshold = 0.92f;

    [SerializeField] private Transform[] exhaustAnchors;
    [SerializeField] private Turbofan[] engines;
    [SerializeField] private JetNozzle[] nozzles;
    private Aircraft aircraft;
    private AircraftThrustFx thrustFx;

    internal void Bind(Transform[] anchors, Turbofan[] fans = null, JetNozzle[] engineNozzles = null)
    {
        exhaustAnchors = anchors;
        engines = fans;
        nozzles = engineNozzles;
    }

    private void Start()
    {
        if (exhaustAnchors == null || exhaustAnchors.Length == 0 || Application.isBatchMode || GameManager.IsHeadless) return;
        aircraft = GetComponent<Aircraft>();
        if (aircraft == null) return;

        AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.SuperHeavyPlume);
        var specs = new AircraftThrustEmitterSpec[exhaustAnchors.Length];
        for (int i = 0; i < exhaustAnchors.Length; i++)
            specs[i] = AircraftThrustEmitterSpec.Create(exhaustAnchors[i], profile, groupId: i, scale: 0.58f);
        thrustFx = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
    }

    private void LateUpdate()
    {
        if (thrustFx == null || aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool dead = aircraft.disabled || !aircraft.Ignition;

        for (int i = 0; i < exhaustAnchors.Length; i++)
        {
            Turbofan fan = engines != null && i < engines.Length ? engines[i] : null;
            JetNozzle nozzle = nozzles != null && i < nozzles.Length ? nozzles[i] : null;
            bool alive = fan == null || (fan.isActiveAndEnabled && fan.gameObject.activeInHierarchy);
            float rpm = fan != null && alive ? Mathf.Clamp01(fan.GetRPMRatio()) : (dead ? 0f : throttle);
            float ab = 0f;
            if (!dead && alive)
            {
                float nativeAb = AircraftThrustFx.ReadNativeAfterburner(nozzle, out bool hasNativeStage);
                if (hasNativeStage)
                    ab = nativeAb;
                else if (rpm > 0.85f && throttle > FallbackAbThreshold)
                    ab = Mathf.Clamp01((throttle - FallbackAbThreshold) / (1f - FallbackAbThreshold));
            }
            thrustFx.SetGroup(i, new AircraftThrustInput(
                throttle: alive ? throttle : 0f,
                afterburner: ab,
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: 1f,
                powerFactor: !dead && alive ? 1f : 0f,
                isShutDown: dead || !alive));
        }
    }
}
