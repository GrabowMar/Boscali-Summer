using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// What every aircraft carries besides its visible model: the structure inside its skin, the sills under the gaps round its doors, its
/// far meshes, its hit shapes and one damage map, plus shared donor skin discovery, livery material assembly, and livery swapping.
/// nomodkit's tools/AircraftStandard builds them into the aircraft's internals bundle (standard: aircraft/QUALITY.md there).
/// Template time only: the spawned copies inherit the result.
/// </summary>
internal static class AirframeInternals
{
    internal const string Structure = "_Struct", Sill = "_Sill", Far = "_LOD", Shape = "_Collider";
    internal const string NativeSkinShader = "Shader Graphs/AircraftSkin";

    private static readonly Dictionary<string, Material> stock = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static readonly int[] BundleTexturePropertyIds =
    {
        ShaderIds.BaseMap, ShaderIds.MainTex, ShaderIds.BumpMap, ShaderIds.MetallicGlossMap,
        ShaderIds.OcclusionMap, ShaderIds.EmissionMap, ShaderIds.Basecolor, ShaderIds.Normal,
        ShaderIds.Metallic, ShaderIds.AO, ShaderIds.BasecolorDmg, ShaderIds.NormalDmg, ShaderIds.Livery,
    };

    /// <summary>
    /// Hangs the bundle's meshes on the nodes they are named after (node_Struct, node_Sill, node_LOD, node_Collider) and adds them to <paramref name="nodes"/>.
    /// Call it once the model is instantiated and its nodes are indexed.
    /// </summary>
    /// <param name="turned">For art that looks forward in its own frame. Imported art looks backwards there, and so do the bundle's meshes.</param>
    internal static void Install(string bundle, string skinPrefix, Transform art, Dictionary<string, Transform> nodes, bool turned = false)
    {
        AssetBundle pack = AssetStore.Bundle(bundle);
        GameObject prefab = pack != null ? pack.LoadAsset<GameObject>("Internals") : null;
        if (prefab == null) throw new InvalidOperationException(bundle + " is missing, and with it everything this aircraft can be hit on.");
        foreach (string name in new List<string>(nodes.Keys))
        {
            if (!name.EndsWith(Far, StringComparison.Ordinal) && !name.EndsWith(Shape, StringComparison.Ordinal)) continue;
            Object.DestroyImmediate(nodes[name].gameObject);
            nodes.Remove(name);
        }
        Material skin = SkinOf(art.GetComponentsInChildren<Renderer>(true), skinPrefix);
        GameObject made = Object.Instantiate(prefab, art, false);
        if (turned) made.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        foreach (MeshFilter mesh in made.GetComponentsInChildren<MeshFilter>(true))
        {
            string name = mesh.name;
            if (!nodes.TryGetValue(name.Substring(0, name.LastIndexOf('_')), out Transform host)) continue;
            mesh.transform.SetParent(host, true);
            mesh.gameObject.layer = host.gameObject.layer;
            nodes[name] = mesh.transform;
            if (!mesh.TryGetComponent(out Renderer piece)) continue;                    // a hit shape: AirframeHitboxes makes it solid
            piece.sharedMaterials = Array.ConvertAll(piece.sharedMaterials, m => m == null ? null : m.name switch
            {
                "Skin" => skin,                                                 // glass wears it too: a dark spot of it, for the canopy is opaque far away
                "Interior" => Stock("aircraft_structure"),
                "Frames" => Stock("jet_mechanical"),
                _ => m,
            });
            if (name.EndsWith(Far, StringComparison.Ordinal)) continue;
            piece.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;      // the skin around it casts the shadow
            if (name.EndsWith(Structure, StringComparison.Ordinal)) piece.gameObject.SetActive(false);      // AirframeSkin shows it once there is a hole
        }
        Object.DestroyImmediate(made);
    }

    /// <summary>
    /// The bundle's sheets. "Damage" serves every livery: it darkens the paint and says where the skin opens. "NormalDmg" is the skin's own
    /// normal map with the dents and torn lips of those holes.
    /// </summary>
    internal static Texture2D Map(string bundle, string name)
    {
        AssetBundle pack = AssetStore.Bundle(bundle);
        return pack != null ? pack.LoadAsset<Texture2D>(name) : null;
    }

    /// <summary>
    /// The stock arrangement: one group on the cockpit part, the whole near model in level 0, only the far meshes in level 1. Meshes whose
    /// name starts with one of <paramref name="always"/> stay out of it, like the rotor blades of the stock helicopters.
    /// Call it last: it replaces every group on the aircraft.
    /// </summary>
    internal static void GroupLods(Aircraft aircraft, params string[] always)
    {
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        Bounds span = default;
        bool any = false;
        Transform host = aircraft.cockpit != null ? aircraft.cockpit.transform : aircraft.transform;
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;      // particles and trails show at any distance
            if (!r.name.EndsWith(Far, StringComparison.Ordinal))
            {
                if (!Array.Exists(always, p => r.name.StartsWith(p, StringComparison.Ordinal))) near.Add(r);
                continue;
            }
            AirframeEffects.Grow(ref span, ref any, host, r.GetComponent<MeshFilter>());
            r.enabled = true;
            far.Add(r);
        }
        if (far.Count == 0) return;
        foreach (LODGroup old in aircraft.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        LODGroup group = host.gameObject.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(.05f, near.ToArray()), new LOD(.001f, far.ToArray()) });
        group.localReferencePoint = span.center;
        group.size = Mathf.Max(span.size.x, span.size.y, span.size.z);
    }

    private static Material SkinOf(Renderer[] art, string prefix)
    {
        foreach (Renderer r in art)
            foreach (Material m in r.sharedMaterials)
                if (m != null && m.name.StartsWith(prefix, StringComparison.Ordinal)) return m;
        return null;
    }

    /// <summary>One of the game's own materials, taken from the first stock aircraft that wears it.</summary>
    internal static Material Stock(string name)
    {
        if (stock.TryGetValue(name, out Material known) && known != null) return known;
        if (Encyclopedia.Lookup != null)
        {
            foreach (UnitDefinition definition in Encyclopedia.Lookup.Values)
            {
                if (!(definition is AircraftDefinition) || definition.unitPrefab == null) continue;
                foreach (Renderer r in definition.unitPrefab.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.name == name) return stock[name] = m;
            }
        }
        ModLog.WarnOnce("internals-" + name, "No stock aircraft wears " + name + ", so what should wear it here stays bare.");
        return null;
    }

    internal static void IndexMaterialTextures(Material mat, Dictionary<string, Texture2D> target)
    {
        if (mat == null || target == null) return;
        for (int i = 0; i < BundleTexturePropertyIds.Length; i++)
        {
            int propId = BundleTexturePropertyIds[i];
            if (!mat.HasTexture(propId)) continue;
            if (mat.GetTexture(propId) is Texture2D tex && tex != null && !target.ContainsKey(tex.name))
                target[tex.name] = tex;
        }
    }

    internal static Texture2D FindBundleTexture(Dictionary<string, Texture2D> textures, string name)
    {
        if (textures == null || string.IsNullOrEmpty(name)) return null;
        if (textures.TryGetValue(name, out Texture2D tex) && tex != null) return tex;
        string stem = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        return textures.TryGetValue(stem, out tex) && tex != null ? tex : null;
    }

    internal static Material FindDonorMaterialByShader(Aircraft aircraft, string shaderName, bool containsMatch = false, bool allowStockPrefabs = false)
    {
        if (aircraft != null)
        {
            Material found = FindMaterialByShaderInRoot(aircraft.gameObject, shaderName, containsMatch);
            if (found != null) return found;
        }
        if (allowStockPrefabs && Encyclopedia.Lookup != null)
        {
            foreach (UnitDefinition definition in Encyclopedia.Lookup.Values)
            {
                if (!(definition is AircraftDefinition) || definition.unitPrefab == null) continue;
                Material found = FindMaterialByShaderInRoot(definition.unitPrefab, shaderName, containsMatch);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static Material FindMaterialByShaderInRoot(GameObject root, string shaderName, bool containsMatch)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || m.shader == null || string.IsNullOrEmpty(m.shader.name)) continue;
                bool match = containsMatch
                    ? m.shader.name.IndexOf(shaderName, StringComparison.OrdinalIgnoreCase) >= 0
                    : string.Equals(m.shader.name, shaderName, StringComparison.Ordinal);
                if (match) return m;
            }
        }
        return null;
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft) =>
        FindDonorMaterialByShader(aircraft, NativeSkinShader, allowStockPrefabs: true);

    internal static void ResetSkinScalars(Material mat, float bumpScale = 1f)
    {
        if (mat == null) return;
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
        if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, Color.black);
        if (mat.HasProperty(ShaderIds.Glossiness)) mat.SetFloat(ShaderIds.Glossiness, 0f);
        if (mat.HasProperty(ShaderIds.GlossMapScale)) mat.SetFloat(ShaderIds.GlossMapScale, 0f);
        if (mat.HasProperty(ShaderIds.GlossyReflections)) mat.SetFloat(ShaderIds.GlossyReflections, 0f);
        if (!mat.HasTexture(ShaderIds.MetallicGlossMap) && mat.HasFloat(ShaderIds.Metallic))
        {
            mat.SetFloat(ShaderIds.Metallic, 0f);
            if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 0.5f);
        }
        if (mat.HasProperty(ShaderIds.BumpScale)) mat.SetFloat(ShaderIds.BumpScale, bumpScale);
        if (mat.HasProperty(ShaderIds.OcclusionStrength)) mat.SetFloat(ShaderIds.OcclusionStrength, 1f);
        if (mat.HasProperty(ShaderIds.Damage)) mat.SetFloat(ShaderIds.Damage, 0f);
        if (mat.HasProperty(ShaderIds.HitPoints)) mat.SetFloat(ShaderIds.HitPoints, 100f);
    }

    internal static void EnsureNonSkinPbrKeywords(Material mat)
    {
        if (mat == null) return;
        if (mat.HasTexture(ShaderIds.MetallicGlossMap) && mat.GetTexture(ShaderIds.MetallicGlossMap) != null)
        {
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 1f);
        }
        if (mat.HasTexture(ShaderIds.BumpMap) && mat.GetTexture(ShaderIds.BumpMap) != null)
            mat.EnableKeyword("_NORMALMAP");
        if (mat.HasTexture(ShaderIds.OcclusionMap) && mat.GetTexture(ShaderIds.OcclusionMap) != null)
            mat.EnableKeyword("_OCCLUSIONMAP");
    }

    internal static void DestroyMaterials(ref Material[] materials)
    {
        if (materials == null) return;
        for (int i = 0; i < materials.Length; i++)
            if (materials[i] != null) Object.Destroy(materials[i]);
        materials = null;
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
        for (int i = 0; i < current.Length; i++)
        {
            Material m = current[i];
            if (m != null && m.name.StartsWith(prefix, StringComparison.Ordinal))
            {
                current[i] = replacement;
                changed = true;
            }
        }
        if (changed) renderer.sharedMaterials = current;
    }

    internal static Texture ResolveAuthoredTexture(Func<string, Texture2D> findTexture, string texName, Material fallbackMat, int fallbackPropId)
    {
        if (findTexture != null && !string.IsNullOrEmpty(texName))
        {
            Texture2D found = findTexture(texName);
            if (found != null) return found;
        }
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackPropId))
            return fallbackMat.GetTexture(fallbackPropId);
        return null;
    }

    internal static void BuildLiveryMaterials(
        Aircraft aircraft,
        Material bundleSkin,
        string skinPrefix,
        string internalsBundle,
        Func<string, Texture2D> findTexture,
        Func<string, Material> findMaterial,
        (string matName, string texName, string outMatName)[] variants,
        out Material[] liveryMaterials,
        out Texture2D[] liveryTextures,
        float bumpScale = 1f,
        string logTag = null)
    {
        Material donor = FindDonorAircraftSkin(aircraft);
        Material authoredSkin = findMaterial != null ? findMaterial(skinPrefix) : null;
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;

        Texture baseTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_Basecolor", authoredSkin, ShaderIds.BaseMap);
        if (baseTex == null) baseTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_Basecolor", authoredSkin, ShaderIds.Basecolor);
        if (baseTex == null) baseTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_BDF_Basecolor", authoredSkin, ShaderIds.BaseMap);

        Texture normalTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_Normal", authoredSkin, ShaderIds.BumpMap);
        Texture metalTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_Metallic", authoredSkin, ShaderIds.MetallicGlossMap);
        Texture aoTex = ResolveAuthoredTexture(findTexture, skinPrefix + "_AO", authoredSkin, ShaderIds.OcclusionMap);
        Texture scars = !string.IsNullOrEmpty(internalsBundle) ? Map(internalsBundle, "Damage") : null;
        Texture dmgNorm = !string.IsNullOrEmpty(internalsBundle) ? Map(internalsBundle, "NormalDmg") : null;

        if (!string.IsNullOrEmpty(logTag) && (baseTex == null || normalTex == null || metalTex == null || aoTex == null))
        {
            Debug.LogWarning("[" + logTag + "] Authored skin texture(s) missing: base=" + (baseTex != null) +
                             ", normal=" + (normalTex != null) +
                             ", metal=" + (metalTex != null) +
                             ", ao=" + (aoTex != null));
        }

        int count = variants.Length;
        liveryTextures = new Texture2D[count];
        liveryMaterials = new Material[count];
        Shader fallbackLit = null;

        for (int i = 0; i < count; i++)
        {
            (string matName, string texName, string outMatName) = variants[i];
            Material livMat = !string.IsNullOrEmpty(matName) && findMaterial != null ? findMaterial(matName) : null;
            Texture2D clean = !string.IsNullOrEmpty(texName)
                ? ResolveAuthoredTexture(findTexture, texName, livMat, ShaderIds.BaseMap) as Texture2D
                : null;
            if (clean == null) clean = baseTex as Texture2D;
            liveryTextures[i] = clean;

            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat;
            if (template != null)
            {
                mat = new Material(template) { name = outMatName, hideFlags = HideFlags.DontUnloadUnusedAsset };
            }
            else
            {
                if (fallbackLit == null) fallbackLit = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(fallbackLit) { name = outMatName, hideFlags = HideFlags.DontUnloadUnusedAsset };
            }

            Texture tex = clean != null ? clean : baseTex;
            if (donor != null)
            {
                if (tex != null)
                {
                    mat.SetTexture(ShaderIds.Basecolor, tex);
                    mat.SetTexture(ShaderIds.Livery, tex);
                }
                if (normalTex != null) mat.SetTexture(ShaderIds.Normal, normalTex);
                if (metalTex != null) mat.SetTexture(ShaderIds.Metallic, metalTex);
                if (aoTex != null) mat.SetTexture(ShaderIds.AO, aoTex);
                if (scars != null) mat.SetTexture(ShaderIds.BasecolorDmg, scars);
                if (dmgNorm != null) mat.SetTexture(ShaderIds.NormalDmg, dmgNorm);
                ResetSkinScalars(mat, bumpScale);
            }
            else if (tex != null && mat.HasProperty(ShaderIds.BaseMap))
            {
                mat.SetTexture(ShaderIds.BaseMap, tex);
                if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
                if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
            }
            liveryMaterials[i] = mat;
        }
    }
}

/// <summary>
/// One per part: owns the part's skin materials, keeps their damage in step with its hit points, and shows the structure behind the
/// skin once it is holed or a joint is torn. An undamaged aircraft draws none of it and runs no update.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed class AirframeSkin : MonoBehaviour
{
    private const float HolesBelow = 97f;      // the skin shader opens nothing above 96 hp

    [SerializeField] private Renderer[] skins = Array.Empty<Renderer>();
    [SerializeField] private byte[] slots = Array.Empty<byte>();
    [SerializeField] private Renderer[] structure = Array.Empty<Renderer>();
    private readonly List<Material> owned = new List<Material>(), painted = new List<Material>(), scarred = new List<Material>();
    private readonly List<UnitPart> torn = new List<UnitPart>();
    private UnitPart part;
    private float shown;

    /// <summary>
    /// Gives every part the skins (material slot per renderer, far meshes included) and the structure that hang under it.
    /// Call it once no refit moves art between parts any more and the cockpit view's lists are made.
    /// </summary>
    internal static void Wire(Aircraft aircraft, IReadOnlyList<Renderer> skins, IReadOnlyList<byte> slots)
    {
        Renderer[] structure = Array.FindAll(aircraft.GetComponentsInChildren<Renderer>(true),
            r => r.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal));
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            var mine = new List<Renderer>();
            var at = new List<byte>();
            for (int i = 0; i < skins.Count; i++)
            {
                if (skins[i].GetComponentInParent<UnitPart>(true) != part) continue;
                mine.Add(skins[i]);
                at.Add(slots[i]);
            }
            AirframeSkin skin = part.gameObject.AddComponent<AirframeSkin>();
            skin.skins = mine.ToArray();
            skin.slots = at.ToArray();
            skin.structure = Array.FindAll(structure, r => r.GetComponentInParent<UnitPart>(true) == part);
            part.damageMaterial = skin.Scorch();
        }
        // The cockpit view hides some skins, and with them what is behind them.
        var hidden = new List<Renderer>(aircraft.exteriorRenderers);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
            if ((r.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal) || r.name.EndsWith(AirframeInternals.Sill, StringComparison.Ordinal))
                && r.transform.parent.TryGetComponent(out Renderer host) && hidden.Contains(host)) hidden.Add(r);
        aircraft.exteriorRenderers = hidden.ToArray();
    }

    // The game's own list. Far meshes stay out of it: like the stock ones they show no damage, for nothing is behind their holes.
    private DamageMaterial Scorch() => new DamageMaterial
    {
        threshold = 100f,
        renderers = new List<Renderer>(Array.FindAll(skins, r => !IsFar(r))),
        indices = Array.Empty<byte>(),
    };

    private static bool IsFar(Renderer r) => r.name.EndsWith(AirframeInternals.Far, StringComparison.Ordinal);

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        part.damageMaterial = Scorch();
        for (int i = 0; i < skins.Length; i++)
        {
            Material[] mine = skins[i].materials;      // instances the renderer owns, so the game's own .material finds the same one
            owned.AddRange(mine);
            painted.Add(mine[slots[i]]);
            if (!IsFar(skins[i])) scarred.Add(mine[slots[i]]);
        }
        part.onApplyDamage += _ => enabled = true;
        part.OnDetach += Tear;
        Follow();
    }

    /// <summary>Puts a livery's paint on every skin of the part.</summary>
    internal void Paint(Texture paint)
    {
        foreach (Material m in painted)
        {
            m.SetTexture(ShaderIds.Basecolor, paint);
            m.SetTexture(ShaderIds.Livery, paint);
            m.SetFloat(ShaderIds.Glossiness, 0f);
        }
    }

    // OnDetach also fires when a part further up breaks. A torn joint is open on both its sides.
    private void Tear(UnitPart _)
    {
        if (!part.attachInfo.Broken) return;
        Open(part);
        if (part.attachInfo.ParentPart != null && part.attachInfo.ParentPart.TryGetComponent(out AirframeSkin other)) other.Open(part);
    }

    private void Open(UnitPart broken)
    {
        torn.Add(broken);
        shown = -1f;
        enabled = true;
    }

    // The game writes _HitPoints to a renderer's first material only, and not at all on repair.
    private void LateUpdate()
    {
        if (torn.RemoveAll(p => p != null && !p.attachInfo.Broken) > 0 || part.hitPoints != shown) Follow();
    }

    private void Follow()
    {
        shown = part.hitPoints;
        foreach (Material m in scarred) m.SetFloat(ShaderIds.HitPoints, shown);
        bool open = shown < HolesBelow || torn.Count > 0;
        foreach (Renderer r in structure)
            if (r != null) r.gameObject.SetActive(open);      // .enabled belongs to the cockpit view, forceRenderingOff to sleeping units
        enabled = open || shown < 100f;
    }

    private void OnDestroy()
    {
        foreach (Material m in owned) Destroy(m);
    }
}

internal interface IAirframeLiverySwapper
{
    void SyncFromNetworkKey();
}

/// <summary>
/// Base for an aircraft's paint switcher: repaints every part when the livery or faction the game has synced for that
/// aircraft changes; each airframe supplies its own liveries and textures.
/// </summary>
internal abstract class AirframeLiverySwapper<TKind> : MonoBehaviour, IAirframeLiverySwapper
{
    private Aircraft aircraft;
    private AirframeSkin[] parts;
    private LiveryKey lastAppliedKey;
    private FactionHQ lastAppliedHq;
    private bool hasApplied;

    internal TKind Current { get; private set; }

    protected virtual TKind InitialKind => default;
    protected virtual string[] FallbackLiveryNames => null;

    protected abstract TKind ResolveKind(string factionName, string liveryName);
    protected abstract Texture2D ResolveTexture(TKind kind);
    protected virtual void OnFallbackPaint(TKind kind) { }

    protected virtual void Awake()
    {
        Current = InitialKind;
        aircraft = GetComponent<Aircraft>();
        parts = GetComponentsInChildren<AirframeSkin>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update()
    {
        if (aircraft == null) return;
        if (!hasApplied || !aircraft.NetworkLiveryKey.Equals(lastAppliedKey) || aircraft.NetworkHQ != lastAppliedHq)
            SyncFromNetworkKey();
    }

    public void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        FactionHQ hq = aircraft.NetworkHQ;
        if (hasApplied && key.Equals(lastAppliedKey) && hq == lastAppliedHq) return;

        string factionName = hq != null && hq.faction != null ? hq.faction.factionName : null;
        string liveryName = AirframeHookRegistry.ResolveLiveryName(aircraft, key, FallbackLiveryNames);
        Apply(ResolveKind(factionName, liveryName));
    }

    internal void Apply(TKind kind)
    {
        bool sameKind = hasApplied && EqualityComparer<TKind>.Default.Equals(Current, kind);
        if (aircraft != null)
        {
            lastAppliedKey = aircraft.NetworkLiveryKey;
            lastAppliedHq = aircraft.NetworkHQ;
        }
        hasApplied = true;
        Current = kind;
        if (sameKind) return;

        Texture2D tex = ResolveTexture(kind);
        if (tex != null && parts != null && parts.Length > 0)
        {
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null) parts[i].Paint(tex);
            return;
        }
        OnFallbackPaint(kind);
    }
}
