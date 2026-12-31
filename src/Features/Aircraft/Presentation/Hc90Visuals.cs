using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class Hc90Visuals
{
    internal const string BundleResource = "BoscaliSummer.HC90Albatross.hc90-albatross.bundle";
    private const string PrefabAsset = "BS_HC90Albatross";
    private const int MaxBundleBytes = 192 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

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
        AirframeInternals.ClearBundleAssetIndex(BundleResource);
        AssetStore.ReleaseBundle(BundleResource, true);
        bodyPrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        Hc90Materials.Release();
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleTexture(BundleResource, MaxBundleBytes, bundleTextures, name);
    }

    internal static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleMaterial(BundleResource, MaxBundleBytes, bundleMaterials, bundleTextures, name);
    }

    private static void EnsureLoaded()
    {
        if (loaded || !AssetStore.Has(BundleResource)) return;
        loaded = true;
        bodyPrefab = AirframeInternals.LoadBundlePrefab(
            BundleResource, MaxBundleBytes, PrefabAsset, bundleTextures, bundleMaterials);
        if (bodyPrefab == null)
        {
            Debug.LogWarning("[HC90] hc90-albatross.bundle is not present or missing prefab '" + PrefabAsset + "'.");
            return;
        }
        Debug.Log("[HC90] Bundle loaded: prefab=True, textures=" + bundleTextures.Count + ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("HC-90 Albatross bundle prefab 'BS_HC90Albatross' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "Hc90Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        // Verify bow (+Z forward in Unity): Hull_Fore_R sits forward of Hull_Aft_R.
        if (nodes.TryGetValue("Hull_Fore_R", out Transform fore) && fore != null &&
            nodes.TryGetValue("Hull_Aft_R", out Transform aft) && aft != null &&
            root.InverseTransformPoint(fore.position).z < root.InverseTransformPoint(aft.position).z)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }

        // Hide *_LOD, *_Blur initially and disable non-collider mesh colliders on imported art.
        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer cr) && cr != null) cr.enabled = false;
                continue;
            }
            if (t.TryGetComponent(out Collider c) && c != null) Object.DestroyImmediate(c);
            if (t.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                t.name.StartsWith("RotorBlur_", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }
        return nodes;
    }
}

internal static class Hc90Materials
{
    private const string SkinMatPrefix = "HC90_Skin";
    private static readonly (string matName, string texName, string outMatName)[] LiveryVariants =
    {
        ("HC90_Skin_BDF", "HC90_Skin_BDF_Basecolor", "HC90_Skin_BDF"),
        ("HC90_Skin_PALA", "HC90_Skin_PALA_Basecolor", "HC90_Skin_PALA"),
    };

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material extGlassMat;
    private static Material intGlassMat;
    private static Material cabinLitMat;
    private static Material panelMat;
    private static Material bridgeEmitMat;
    private static Material blurMat;
    private static Material screenMat;
    private static float cabinDay = -1f;

    internal static void Release()
    {
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        liveryTextures = null;
        if (extGlassMat != null) { Object.Destroy(extGlassMat); extGlassMat = null; }
        if (intGlassMat != null) { Object.Destroy(intGlassMat); intGlassMat = null; }
        if (cabinLitMat != null) { Object.Destroy(cabinLitMat); cabinLitMat = null; }
        if (panelMat != null) { Object.Destroy(panelMat); panelMat = null; }
        if (bridgeEmitMat != null) { Object.Destroy(bridgeEmitMat); bridgeEmitMat = null; }
        if (blurMat != null) { Object.Destroy(blurMat); blurMat = null; }
        if (screenMat != null) { Object.Destroy(screenMat); screenMat = null; }
        cabinDay = -1f;
    }

    /// <summary>Glow of the bridge screens, panel legends and lamps. The game brightens the picture at night, so all of it is turned down.</summary>
    internal static void SetCabinGlow(float day)
    {
        if (Mathf.Abs(day - cabinDay) < 0.01f) return;
        cabinDay = day;
        SetGlow(bridgeEmitMat, Mathf.Lerp(0.55f, 1.25f, day));
        SetGlow(panelMat, Mathf.Lerp(0.30f, 0.06f, day));
        SetGlow(cabinLitMat, Mathf.Lerp(0.30f, 2.2f, day));
    }

    private static void SetGlow(Material material, float gain)
    {
        if (material != null && material.HasProperty(ShaderIds.EmissionColor))
            material.SetColor(ShaderIds.EmissionColor, Color.white * gain);
    }

    private static Material CabinCopy(string source, string name)
    {
        Material src = Hc90Visuals.FindBundleMaterial(source);
        return src != null ? new Material(src) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset } : null;
    }

    internal static Material GetLiveryMaterial(Hc90LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Hc90LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSlots = new List<byte>();
        var skinSet = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r) || r == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
            Material[] ms = r.sharedMaterials;
            if (ms == null) continue;
            int slot = Array.FindIndex(ms, m => m != null && m.name.StartsWith(SkinMatPrefix, StringComparison.Ordinal));
            if (slot < 0 || !skinSet.Add(r)) continue;
            skinList.Add(r);
            skinSlots.Add((byte)slot);
        }

        if (skinList.Count > 0)
        {
            if (liveryMaterials == null || liveryMaterials[0] == null)
            {
                AirframeInternals.BuildLiveryMaterials(
                    aircraft,
                    skinList[0].sharedMaterials[skinSlots[0]],
                    SkinMatPrefix,
                    internalsBundle: null,
                    Hc90Visuals.FindBundleTexture,
                    Hc90Visuals.FindBundleMaterial,
                    LiveryVariants,
                    out liveryMaterials,
                    out liveryTextures,
                    logTag: "HC90");

                // Wire HC-90 damage maps directly from hc90-albatross.bundle
                Texture2D dmgCol = Hc90Visuals.FindBundleTexture("HC90_Skin_BasecolorDmg");
                Texture2D dmgNrm = Hc90Visuals.FindBundleTexture("HC90_Skin_NormalDmg");
                for (int i = 0; i < liveryMaterials.Length; i++)
                {
                    Material lm = liveryMaterials[i];
                    if (lm == null) continue;
                    if (dmgCol != null && lm.HasProperty(ShaderIds.BasecolorDmg)) lm.SetTexture(ShaderIds.BasecolorDmg, dmgCol);
                    if (dmgNrm != null && lm.HasProperty(ShaderIds.NormalDmg)) lm.SetTexture(ShaderIds.NormalDmg, dmgNrm);
                }
            }
            Material defSkin = GetLiveryMaterial(Hc90LiveryKind.Bdf);
            if (defSkin != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                {
                    Material[] mats = skinList[i].sharedMaterials;
                    mats[skinSlots[i]] = defSkin;
                    skinList[i].sharedMaterials = mats;
                }
            }
        }

        RefitSpecialMaterials(nodes);
        AirframeSkin.Wire(aircraft, skinList, skinSlots);
        aircraft.gameObject.AddComponent<Hc90LiverySwapper>();
    }

    private static Material MakeTransparent(string name, Color col, float metallic, float smoothness, Texture tex, bool doubleSided)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return null;
        var m = new Material(lit) { name = name, renderQueue = 3000, hideFlags = HideFlags.DontUnloadUnusedAsset };
        m.SetFloat(ShaderIds.Surface, 1f);
        m.SetFloat(ShaderIds.Blend, 0f);
        m.SetInt(ShaderIds.SrcBlend, (int)BlendMode.SrcAlpha);
        m.SetInt(ShaderIds.DstBlend, (int)BlendMode.OneMinusSrcAlpha);
        m.SetInt(ShaderIds.ZWrite, 0);
        m.SetInt(ShaderIds.Cull, doubleSided ? 0 : 2);
        m.SetFloat(ShaderIds.AlphaClip, 0f);
        m.SetFloat(ShaderIds.ReceiveShadows, 0f);
        m.DisableKeyword("_ALPHATEST_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
        if (tex != null && m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
        m.SetColor(ShaderIds.BaseColor, col);
        m.SetFloat(ShaderIds.Metallic, metallic);
        m.SetFloat(ShaderIds.Smoothness, smoothness);
        return m;
    }

    private static void RefitSpecialMaterials(Dictionary<string, Transform> nodes)
    {
        if (extGlassMat == null)
            extGlassMat = MakeTransparent("HC90_Glass_RT", new Color(0.10f, 0.16f, 0.20f, 0.32f), 0.25f, 0.94f, null, false);
        if (intGlassMat == null)
        {
            intGlassMat = MakeTransparent("HC90_Glass_Int_RT", new Color(0.14f, 0.22f, 0.24f, 0.08f), 0.0f, 0.18f, null, false);
            if (intGlassMat != null)
            {
                intGlassMat.SetFloat(ShaderIds.SpecularHighlights, 0f);
                intGlassMat.SetFloat(ShaderIds.EnvironmentReflections, 0f);
                intGlassMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                intGlassMat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
        }
        if (cabinLitMat == null) cabinLitMat = CabinCopy("HC90_Lit", "HC90_CabinLit_RT");
        if (panelMat == null) panelMat = CabinCopy("HC90_Panels", "HC90_Panels_RT");
        if (bridgeEmitMat == null)
        {
            Material src = Hc90Visuals.FindBundleMaterial("HC90_Bridge_Emit");
            if (src != null)
            {
                bridgeEmitMat = new Material(src) { name = "HC90_Bridge_Emit_RT", hideFlags = HideFlags.DontUnloadUnusedAsset };
                bridgeEmitMat.DisableKeyword("_NORMALMAP");
                bridgeEmitMat.DisableKeyword("_OCCLUSIONMAP");
                bridgeEmitMat.DisableKeyword("_METALLICSPECGLOSSMAP");
                bridgeEmitMat.EnableKeyword("_EMISSION");
                Texture emitTex = bridgeEmitMat.HasProperty(ShaderIds.EmissionMap) ? bridgeEmitMat.GetTexture(ShaderIds.EmissionMap) : null;
                if (emitTex == null && bridgeEmitMat.HasProperty(ShaderIds.BaseMap))
                    emitTex = bridgeEmitMat.GetTexture(ShaderIds.BaseMap);
                if (emitTex == null)
                    emitTex = Hc90Visuals.FindBundleTexture("HC90_Bridge_Emit");
                if (emitTex != null && bridgeEmitMat.HasProperty(ShaderIds.EmissionMap))
                    bridgeEmitMat.SetTexture(ShaderIds.EmissionMap, emitTex);
                if (bridgeEmitMat.HasProperty(ShaderIds.Metallic)) bridgeEmitMat.SetFloat(ShaderIds.Metallic, 0f);
                if (bridgeEmitMat.HasProperty(ShaderIds.Smoothness)) bridgeEmitMat.SetFloat(ShaderIds.Smoothness, 0.15f);
            }
        }
        if (blurMat == null)
            blurMat = MakeTransparent("HC90_RotorBlur_RT", new Color(1f, 1f, 1f, 0.80f), 0.05f, 0.40f,
                Hc90Visuals.FindBundleTexture("HC90_RotorBlur_Basecolor"), true);
        if (screenMat == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit != null)
            {
                screenMat = new Material(lit) { name = "HC90_Screen_RT", hideFlags = HideFlags.DontUnloadUnusedAsset };
                screenMat.SetColor(ShaderIds.BaseColor, new Color(0.014f, 0.020f, 0.026f, 1f));
                screenMat.SetFloat(ShaderIds.Metallic, 0.05f);
                screenMat.SetFloat(ShaderIds.Smoothness, 0.88f);
            }
        }

        SetCabinGlow(1f);
        nodes.TryGetValue("Bridge_Interior", out Transform cabin);

        foreach (KeyValuePair<string, Transform> kv in nodes)
        {
            Transform t = kv.Value;
            if (t == null || !t.TryGetComponent(out Renderer r) || r == null) continue;
            string n = kv.Key;
            if (n == "Glass_Bridge" && extGlassMat != null)
            {
                r.sharedMaterial = extGlassMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            else if ((n == "Glass_Bridge_Int" || n == "Glass_Bridge_InternalView") && intGlassMat != null)
            {
                r.sharedMaterial = intGlassMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            else if (n.StartsWith("RotorBlur_", StringComparison.Ordinal) && blurMat != null)
            {
                r.sharedMaterial = blurMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            else if (n.StartsWith("Screen_", StringComparison.Ordinal) && screenMat != null)
            {
                r.sharedMaterial = screenMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            else if (r.sharedMaterials != null)
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                bool inCabin = cabin != null && t.IsChildOf(cabin);
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    string mn = m.name;
                    if (mn.StartsWith("HC90_Bridge_Emit", StringComparison.Ordinal))
                    {
                        if (bridgeEmitMat != null)
                        {
                            mats[i] = bridgeEmitMat;
                            changed = true;
                        }
                        continue;
                    }
                    if (inCabin && cabinLitMat != null && mn.StartsWith("HC90_Lit", StringComparison.Ordinal))
                    {
                        mats[i] = cabinLitMat;
                        changed = true;
                        continue;
                    }
                    if (panelMat != null && mn.StartsWith("HC90_Panels", StringComparison.Ordinal))
                    {
                        mats[i] = panelMat;
                        changed = true;
                        continue;
                    }
                    if (mn.StartsWith("HC90_Mech", StringComparison.Ordinal) ||
                        mn.StartsWith("HC90_Bridge", StringComparison.Ordinal) ||
                        mn.StartsWith("HC90_Flat", StringComparison.Ordinal))
                    {
                        AirframeInternals.EnsureNonSkinPbrKeywords(m);
                    }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }
    }
}

internal sealed class Hc90LiverySwapper : AirframeLiverySwapper<Hc90LiveryKind>
{
    protected override Hc90LiveryKind InitialKind => Hc90LiveryKind.Bdf;
    protected override Hc90LiveryKind ResolveKind(string factionName, string liveryName) => Hc90Domain.ResolveLivery(factionName, liveryName);
    protected override Texture2D ResolveTexture(Hc90LiveryKind kind) => Hc90Materials.GetLiveryTexture(kind);
}

/// <summary>Animates 8 tilting nacelles, 16 hydraulic tilt rams, 16 per-pod coaxial rotors, spinning blur disks, bay doors, trapezes &amp; ramps.</summary>
[DefaultExecutionOrder(-40)]
internal sealed class Hc90Animator : MonoBehaviour
{
    private static readonly string[] PodIds = { "L1", "L2", "L3", "L4", "R1", "R2", "R3", "R4" };
    private static readonly string[] RamSuffixes = { "a", "b" };

    private struct TiltRam
    {
        public Transform Cyl;
        public Transform Rod;
        public Quaternion CylRestLocal;
        public Quaternion RodRestLocal;
        public Vector3 CylLocalDir;
        public Vector3 RodLocalDir;
    }

    private Aircraft aircraft;
    private Hc90Flight flight;
    private Hc90Legs legs;

    private Transform[] nacelles = Array.Empty<Transform>();
    private Quaternion[] nacelleRest = Array.Empty<Quaternion>();
    private Vector3[] nacelleTiltAxes = Array.Empty<Vector3>();

    private Transform[] rotorsUp = Array.Empty<Transform>();
    private Transform[] rotorsLo = Array.Empty<Transform>();
    private Quaternion[] rotorUpRest = Array.Empty<Quaternion>();
    private Quaternion[] rotorLoRest = Array.Empty<Quaternion>();
    private Vector3[] rotorUpAxes = Array.Empty<Vector3>();
    private Vector3[] rotorLoAxes = Array.Empty<Vector3>();

    private Transform[] blurUpT = Array.Empty<Transform>();
    private Transform[] blurLoT = Array.Empty<Transform>();
    private Renderer[] blurUpR = Array.Empty<Renderer>();
    private Renderer[] blurLoR = Array.Empty<Renderer>();
    private Quaternion[] blurUpRest = Array.Empty<Quaternion>();
    private Quaternion[] blurLoRest = Array.Empty<Quaternion>();
    private Vector3[] blurUpAxes = Array.Empty<Vector3>();
    private Vector3[] blurLoAxes = Array.Empty<Vector3>();

    private readonly float[] podRpm = new float[8];
    private readonly float[] podPhase = new float[8];
    private readonly bool[] podBlurShown = new bool[8];
    private TiltRam[] tiltRams = Array.Empty<TiltRam>();
    private readonly List<(Transform car, Vector3 from, Vector3 run)> shuttles = new List<(Transform, Vector3, Vector3)>();

    private Transform doorL, doorR;
    private Quaternion doorLRest, doorRRest;
    private Vector3 doorLAxis, doorRAxis;

    private Transform trapL, trapR;
    private Transform trapLHull, trapRHull;
    private Vector3 trapLRest, trapRRest;

    private Transform[] rampsFwd = Array.Empty<Transform>();
    private Transform[] rampsAft = Array.Empty<Transform>();
    private Quaternion[] rampsFwdRest = Array.Empty<Quaternion>();
    private Quaternion[] rampsAftRest = Array.Empty<Quaternion>();
    private Vector3[] rampsFwdAxes = Array.Empty<Vector3>();
    private Vector3[] rampsAftAxes = Array.Empty<Vector3>();


    private int blurCount;
    private bool rpmSeeded;
    private float lastRamTilt = float.NaN;

    internal int BlurCount => blurCount;
    internal bool BlurVisible
    {
        get
        {
            for (int i = 0; i < podBlurShown.Length; i++)
                if (podBlurShown[i]) return true;
            return false;
        }
    }

    private static Vector3 LocalAxis(Transform parent, Vector3 worldAxis)
    {
        if (parent == null) return worldAxis.normalized;
        Vector3 local = parent.InverseTransformDirection(worldAxis);
        return local.sqrMagnitude > 1e-6f ? local.normalized : Vector3.right;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (flight == null) flight = GetComponent<Hc90Flight>();
        legs = GetComponent<Hc90Legs>();

        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t != null && !nodes.ContainsKey(t.name)) nodes.Add(t.name, t);

        Transform Opt(string n) => nodes.TryGetValue(n, out Transform t) ? t : null;
        nacelles = new Transform[8];
        nacelleRest = new Quaternion[8];
        nacelleTiltAxes = new Vector3[8];
        rotorsUp = new Transform[8];
        rotorsLo = new Transform[8];
        rotorUpRest = new Quaternion[8];
        rotorLoRest = new Quaternion[8];
        rotorUpAxes = new Vector3[8];
        rotorLoAxes = new Vector3[8];
        blurUpT = new Transform[8];
        blurLoT = new Transform[8];
        blurUpR = new Renderer[8];
        blurLoR = new Renderer[8];
        blurUpRest = new Quaternion[8];
        blurLoRest = new Quaternion[8];
        blurUpAxes = new Vector3[8];
        blurLoAxes = new Vector3[8];
        var rams = new List<TiltRam>(16);
        blurCount = 0;

        for (int i = 0; i < 8; i++)
        {
            string id = PodIds[i];
            Transform nac = Opt("Nacelle_" + id);
            nacelles[i] = nac;
            if (nac != null)
            {
                nacelleRest[i] = nac.localRotation;
                nacelleTiltAxes[i] = LocalAxis(nac.parent, transform.right);
            }
            Transform up = Opt("Rotor_Up_" + id);
            Transform lo = Opt("Rotor_Lo_" + id);
            rotorsUp[i] = up;
            rotorsLo[i] = lo;
            if (up != null) { rotorUpRest[i] = up.localRotation; rotorUpAxes[i] = LocalAxis(up.parent, transform.up); }
            if (lo != null) { rotorLoRest[i] = lo.localRotation; rotorLoAxes[i] = LocalAxis(lo.parent, transform.up); }

            Transform bu = Opt("RotorBlur_Up_" + id);
            if (bu != null && bu.TryGetComponent(out Renderer bur) && bur != null)
            {
                blurUpT[i] = bu;
                blurUpR[i] = bur;
                blurUpRest[i] = bu.localRotation;
                blurUpAxes[i] = LocalAxis(bu.parent, transform.up);
                blurCount++;
            }
            Transform bl = Opt("RotorBlur_Lo_" + id);
            if (bl != null && bl.TryGetComponent(out Renderer blr) && blr != null)
            {
                blurLoT[i] = bl;
                blurLoR[i] = blr;
                blurLoRest[i] = bl.localRotation;
                blurLoAxes[i] = LocalAxis(bl.parent, transform.up);
                blurCount++;
            }

            for (int r = 0; r < RamSuffixes.Length; r++)
            {
                string stem = "tilt_ram_" + id + RamSuffixes[r];
                Transform cyl = Opt(stem + "_cyl");
                Transform rod = Opt(stem + "_rod");
                if (cyl == null || rod == null) continue;
                Vector3 delta = rod.position - cyl.position;
                if (delta.sqrMagnitude < 1e-4f) continue;
                rams.Add(new TiltRam
                {
                    Cyl = cyl,
                    Rod = rod,
                    CylRestLocal = cyl.localRotation,
                    RodRestLocal = rod.localRotation,
                    CylLocalDir = cyl.InverseTransformDirection(delta).normalized,
                    RodLocalDir = rod.InverseTransformDirection(-delta).normalized,
                });
            }
        }
        tiltRams = rams.ToArray();

        doorL = Opt("VentralDoor_L");
        doorR = Opt("VentralDoor_R");
        if (doorL != null) { doorLRest = doorL.localRotation; doorLAxis = LocalAxis(doorL.parent, transform.forward); }
        if (doorR != null) { doorRRest = doorR.localRotation; doorRAxis = LocalAxis(doorR.parent, transform.forward); }

        trapL = Opt("Trapeze_L");
        trapR = Opt("Trapeze_R");
        if (trapL != null) { trapLRest = trapL.localPosition; trapLHull = trapL.parent; }
        if (trapR != null) { trapRRest = trapR.localPosition; trapRHull = trapR.parent; }

        rampsFwd = new[] { Opt("BoardingRamp_Fwd_L"), Opt("BoardingRamp_Fwd_R") };
        rampsAft = new[] { Opt("BoardingRamp_Aft_L"), Opt("BoardingRamp_Aft_R") };
        rampsFwdRest = new Quaternion[2];
        rampsAftRest = new Quaternion[2];
        rampsFwdAxes = new Vector3[2];
        rampsAftAxes = new Vector3[2];
        for (int i = 0; i < 2; i++)
        {
            if (rampsFwd[i] != null) { rampsFwdRest[i] = rampsFwd[i].localRotation; rampsFwdAxes[i] = LocalAxis(rampsFwd[i].parent, transform.right); }
            if (rampsAft[i] != null) { rampsAftRest[i] = rampsAft[i].localRotation; rampsAftAxes[i] = LocalAxis(rampsAft[i].parent, transform.right); }
        }

        for (int i = 1; Opt("DeckShuttle_" + i) is Transform car && Opt("DeckShuttleEnd_" + i) is Transform end; i++)
            shuttles.Add((car, car.localPosition, car.parent.InverseTransformPoint(end.position) - car.localPosition));
    }

    private void LateUpdate()
    {
        if (flight == null || nacelles.Length < 8 || rotorsUp.Length < 8 || rotorsLo.Length < 8) return;
        float tilt = flight.TiltDeg;
        float baseRpm = flight.RotorRpmRatio;
        float dt = Time.deltaTime;
        for (int i = 0; i < shuttles.Count; i++)
        {
            (Transform car, Vector3 from, Vector3 run) = shuttles[i];
            if (car != null) car.localPosition = from + run.normalized * Hc90Domain.ShuttleAt(Time.timeSinceLevelLoad, run.magnitude, i);
        }
        if (!rpmSeeded)
        {
            rpmSeeded = true;
            for (int i = 0; i < 8; i++)
                podRpm[i] = flight.PodHealth(i) > 0.05f ? baseRpm : 0f;
        }

        for (int i = 0; i < 8; i++)
        {
            if (nacelles[i] != null)
                nacelles[i].localRotation = Quaternion.AngleAxis(tilt, nacelleTiltAxes[i]) * nacelleRest[i];

            float health = flight.PodHealth(i);
            bool alive = health > 0.05f;
            float targetRpm = alive ? baseRpm * Mathf.Lerp(0.55f, 1.0f, health) : 0f;
            float rate = targetRpm > podRpm[i] ? 0.8f : 0.35f;
            podRpm[i] = Mathf.MoveTowards(podRpm[i], targetRpm, dt * rate);
            podPhase[i] = Mathf.Repeat(podPhase[i] + dt * podRpm[i] * 720f, 360f);

            float sign = (i & 1) == 0 ? 1f : -1f;
            if (rotorsUp[i] != null)
                rotorsUp[i].localRotation = Quaternion.AngleAxis(sign * podPhase[i], rotorUpAxes[i]) * rotorUpRest[i];
            if (rotorsLo[i] != null)
                rotorsLo[i].localRotation = Quaternion.AngleAxis(-sign * podPhase[i], rotorLoAxes[i]) * rotorLoRest[i];

            bool showBlur = alive && podRpm[i] > 0.35f;
            if (showBlur != podBlurShown[i])
            {
                podBlurShown[i] = showBlur;
                if (blurUpR[i] != null) blurUpR[i].enabled = showBlur;
                if (blurLoR[i] != null) blurLoR[i].enabled = showBlur;
            }
            if (showBlur)
            {
                float blurSpin = podPhase[i] * 0.25f;
                if (blurUpT[i] != null)
                    blurUpT[i].localRotation = Quaternion.AngleAxis(sign * blurSpin, blurUpAxes[i]) * blurUpRest[i];
                if (blurLoT[i] != null)
                    blurLoT[i].localRotation = Quaternion.AngleAxis(-sign * blurSpin, blurLoAxes[i]) * blurLoRest[i];
            }
        }

        if (tiltRams.Length > 0 && (float.IsNaN(lastRamTilt) || Mathf.Abs(tilt - lastRamTilt) > 0.02f))
        {
            lastRamTilt = tilt;
            for (int i = 0; i < tiltRams.Length; i++)
            {
                ref TiltRam ram = ref tiltRams[i];
                if (ram.Cyl == null || ram.Rod == null || ram.Cyl.parent == null || ram.Rod.parent == null) continue;
                Vector3 delta = ram.Rod.position - ram.Cyl.position;
                if (delta.sqrMagnitude < 1e-4f) continue;
                Quaternion cylBase = ram.Cyl.parent.rotation * ram.CylRestLocal;
                ram.Cyl.rotation = Quaternion.FromToRotation(cylBase * ram.CylLocalDir, delta) * cylBase;
                Quaternion rodBase = ram.Rod.parent.rotation * ram.RodRestLocal;
                ram.Rod.rotation = Quaternion.FromToRotation(rodBase * ram.RodLocalDir, -delta) * rodBase;
            }
        }

        float bayDeg = flight.BayOpen * 90f;
        if (doorL != null) doorL.localRotation = Quaternion.AngleAxis(-bayDeg, doorLAxis) * doorLRest;
        if (doorR != null) doorR.localRotation = Quaternion.AngleAxis(bayDeg, doorRAxis) * doorRRest;

        // Straight up into the hull with their colliders, clear of the ground under a kneeling ship. One shot off stays where it is.
        Vector3 trapUp = transform.up * ((1f - flight.TrapezeExtended) * Hc90Domain.TrapezeTravelM);
        if (trapL != null && trapL.parent == trapLHull) trapL.localPosition = trapLRest + trapLHull.InverseTransformVector(trapUp);
        if (trapR != null && trapR.parent == trapRHull) trapR.localPosition = trapRRest + trapRHull.InverseTransformVector(trapUp);

        // On the ground only the bow ramps open, down onto it; the stern doors sit too high to reach
        bool onGround = legs != null && legs.OnGround;
        float bowDeg = flight.RampsOpen * (onGround ? Hc90Domain.BowRampDeg(legs.BowGroundM) : 65f), sternDeg = onGround ? 0f : flight.RampsOpen * 65f;
        for (int i = 0; i < 2 && i < rampsFwd.Length && i < rampsAft.Length; i++)
        {
            if (rampsFwd[i] != null) rampsFwd[i].localRotation = Quaternion.AngleAxis(bowDeg, rampsFwdAxes[i]) * rampsFwdRest[i];
            if (rampsAft[i] != null) rampsAft[i].localRotation = Quaternion.AngleAxis(-sternDeg, rampsAftAxes[i]) * rampsAftRest[i];
        }

    }
}
