using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class SkylarkMaterials
{
    private const string SkinName = "BS_Skylark_Skin";
    private const string NativeShader = "Shader Graphs/AircraftSkin";
    private static Material nativeSkin;
    private static Texture damageBase, damageNormal;
    internal static string DamageSource { get; private set; }

    internal static Material Skin => nativeSkin;

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSet = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            Renderer r = t.GetComponent<Renderer>();
            if (r == null || r.sharedMaterial == null ||
                !r.sharedMaterial.name.StartsWith(SkinName, StringComparison.Ordinal) ||
                r.name.StartsWith("Fittings_", StringComparison.Ordinal) ||
                r.name.StartsWith("Rail_", StringComparison.Ordinal) ||
                r.name.StartsWith("Strobe_", StringComparison.Ordinal) ||
                r.name.StartsWith("GunCoil", StringComparison.Ordinal) ||
                r.name.StartsWith("GunGlow", StringComparison.Ordinal)) continue;
            if (skinSet.Add(r)) skinList.Add(r);
        }
        if (skinList.Count == 0) throw new InvalidOperationException("Skylark skin renderers are missing.");
        for (int i = 0; i < skinList.Count; i++)
            if (skinList[i].sharedMaterials.Length != 1)
                throw new InvalidOperationException("Skylark native damage expects one skin material per renderer.");
        Renderer[] skin = skinList.ToArray();
        if (nativeSkin == null)
        {
            Material source = skin[0].sharedMaterial;
            bool headless = GameManager.IsHeadless;
            Texture2D bsaBase = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.Basecolor.png", false, true);
            Texture2D bsaNorm = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.Normal.png", true, false);
            Texture2D bsaMetal = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.Metallic.png", true, false);
            Texture2D bsaAo = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.AO.png", true, true);
            bool hasBsaBaseSet = bsaBase != null && bsaNorm != null && bsaMetal != null && bsaAo != null;

            Texture color = hasBsaBaseSet ? bsaBase : SkylarkWingSkin.Patch(OwnTexture(source, "_BaseMap", "_Basecolor"));
            Texture normal = hasBsaBaseSet ? bsaNorm : OwnTexture(source, "_BumpMap", "_Normal");
            Texture metallic = hasBsaBaseSet ? bsaMetal : OwnTexture(source, "_MetallicGlossMap", "_Metallic");
            Texture ao = hasBsaBaseSet ? bsaAo : OwnTexture(source, "_OcclusionMap", "_AO");
            Material donor = null;
            foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
            {
                if (skinSet.Contains(r)) continue;
                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material cand = mats[m];
                    if (cand != null && cand.shader.name == NativeShader) { donor = cand; break; }
                }
                if (donor != null) break;
            }
            if (donor == null) throw new InvalidOperationException("Native AircraftSkin material is unavailable on the donor.");
            nativeSkin = new Material(donor) { name = SkinName + "_Native", hideFlags = HideFlags.DontUnloadUnusedAsset };
            Texture2D bsaDmgBase = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.BasecolorDmg.png", false, true);
            Texture2D bsaDmgNorm = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.NormalDmg.png", true, false);
            Texture2D bsaLivery = headless ? null : LoadSkinTex("BoscaliSummer.Skylark.Skin.Livery.png", false, true);
            damageBase = bsaDmgBase != null ? bsaDmgBase : SkylarkTemplate.LoadTexture("bs_skylark_skin_dmg_b.png");
            damageNormal = bsaDmgNorm != null ? bsaDmgNorm : SkylarkTemplate.LoadTexture("bs_skylark_skin_dmg_n.png");
            if (damageNormal == null) damageNormal = normal;
            DamageSource = bsaDmgBase != null
                ? "Skylark PBR 7-slot damage atlas"
                : damageBase != null ? "Skylark authored damage atlas" : "Skylark base atlas GPU fallback";
            if (damageBase == null) damageBase = FallbackDamage(color);
            Texture livery = bsaLivery != null ? bsaLivery : color;
            nativeSkin.SetTexture("_Basecolor", color);
            nativeSkin.SetTexture("_Normal", normal);
            nativeSkin.SetTexture("_Metallic", metallic);
            nativeSkin.SetTexture("_AO", ao);
            nativeSkin.SetTexture("_BasecolorDmg", damageBase);
            nativeSkin.SetTexture("_NormalDmg", damageNormal);
            nativeSkin.SetTexture("_Livery", livery);
            nativeSkin.SetFloat("_HitPoints", 100f);
        }
        foreach (Renderer renderer in skin) renderer.sharedMaterial = nativeSkin;

        foreach (string name in new[] { "Strobe_Top", "Strobe_Bottom", "GunGlow" })
            if (nodes.TryGetValue(name, out Transform strobe) && strobe.TryGetComponent(out Renderer lens)
                && lens.sharedMaterial != null && lens.sharedMaterial.name.StartsWith(SkinName, StringComparison.Ordinal))
                lens.sharedMaterial = nativeSkin;
        var ownedByPart = new Dictionary<UnitPart, List<Renderer>>();
        for (int i = 0; i < skin.Length; i++)
        {
            UnitPart owner = skin[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out List<Renderer> list))
                ownedByPart[owner] = list = new List<Renderer>();
            list.Add(skin[i]);
        }
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            List<Renderer> ownedList = ownedByPart.TryGetValue(part, out List<Renderer> found) ? found : new List<Renderer>();
            part.damageMaterial = new DamageMaterial
            {
                threshold = 100f, renderers = ownedList, indices = new byte[ownedList.Count]
            };
            SkylarkPartMaterials cleanup = part.gameObject.AddComponent<SkylarkPartMaterials>();
            cleanup.Configure(ownedList.ToArray());
        }
    }

    private static Texture2D LoadSkinTex(string logicalName, bool linear, bool compress)
    {
        Texture2D tex = AssetStore.Texture(logicalName, mipChain: true, linear: linear, maxBytes: 48 * 1024 * 1024, compress: compress);
        if (tex != null)
        {
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
        }
        return tex;
    }

    private static Texture OwnTexture(Material source, string imported, string native)
    {
        Texture texture = source.HasProperty(imported) ? source.GetTexture(imported) : source.GetTexture(native);
        if (texture == null) throw new InvalidOperationException("Skylark skin is missing " + imported + ".");
        return texture;
    }

    private static Texture2D FallbackDamage(Texture original)
    {
        const int size = 1024;
        RenderTexture previous = RenderTexture.active;
        RenderTexture temporary = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Texture2D texture = null;
        try
        {
            Graphics.Blit(original, temporary);
            RenderTexture.active = temporary;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = SkinName + "_Dmg_Fallback", hideFlags = HideFlags.DontUnloadUnusedAsset,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            texture.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            Color32[] pixels = texture.GetPixels32();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    Color32 c = pixels[i];
                    int hi = Math.Max(c.r, Math.Max(c.g, c.b)), lo = Math.Min(c.r, Math.Min(c.g, c.b));
                    if (hi - lo > 45 || hi < 35) continue;
                    float broad = Mathf.Sin(x * .019f + y * .008f) * Mathf.Sin(y * .024f - x * .011f);
                    float scorch = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((broad - .05f) * 2f));
                    float amount = scorch * .78f;
                    pixels[i] = new Color32((byte)Mathf.Lerp(c.r, 31, amount),
                        (byte)Mathf.Lerp(c.g, 24, amount), (byte)Mathf.Lerp(c.b, 20, amount), c.a);
                }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
        catch
        {
            if (texture != null) Object.Destroy(texture);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
        }
    }
}
[DefaultExecutionOrder(100)]

internal sealed class SkylarkPartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    private readonly HashSet<Material> owned = new HashSet<Material>();
    internal void Configure(Renderer[] value) => renderers = value;

    private void Awake()
    {
        UnitPart part = GetComponent<UnitPart>();
        DamageMaterial damage = part.damageMaterial;
        damage.renderers = new List<Renderer>(renderers);
        damage.indices = new byte[renderers.Length];
        foreach (Renderer renderer in renderers)
        {
            Material material = renderer.material;
            material.SetFloat(ShaderIds.HitPoints, part.hitPoints);
            owned.Add(material);
        }
    }

    internal void SyncHitPoints(float hp)
    {
        foreach (Material material in owned)
            if (material != null) material.SetFloat(ShaderIds.HitPoints, hp);
    }

    private void OnDestroy()
    {
        foreach (Material material in owned) if (material != null) Object.Destroy(material);
        owned.Clear();
    }
}

// The upper wings and cockpit stencils share the colour atlas. Leave the pack's BC5 normal,
// metal/gloss and AO maps intact, including the baked shadows under the formation lights.
internal static class SkylarkWingSkin
{
    internal static Texture Patch(Texture source)
    {
        if (GameManager.IsHeadless || source == null) return source;
        Texture2D patch = null, mask = null, cheeks = null, result = null;
        RenderTexture previous = RenderTexture.active;
        RenderTexture copy = null;
        try
        {
            patch = Load("BoscaliSummer.Skylark.WingBase.png", false);
            mask = Load("BoscaliSummer.Skylark.WingMask.png", true);
            if (patch == null || mask == null) return source;
            int width = patch.width, height = patch.height, stride = source.width;
            if (mask.width != width || mask.height != height ||
                width * 4096 != stride * 800 || height * 4096 != source.height * 836)
                throw new InvalidOperationException("Wing paint and skin atlas scales differ.");
            copy = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(source, copy);
            RenderTexture.active = copy;
            result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, false)
            {
                name = source.name + "_Wing", hideFlags = HideFlags.DontUnloadUnusedAsset,
                wrapMode = source.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(1, source.anisoLevel)
            };
            result.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
            // GetPixelData gives a view into the readable atlas. Only the small patch and mask need managed arrays.
            var pixels = result.GetPixelData<Color32>(0);
            Color32[] paint = patch.GetPixels32(), coverage = mask.GetPixels32();
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int p = y * width + x;
                    byte amount = coverage[p].r;
                    if (amount == 0) continue;
                    int i = y * stride + x;
                    pixels[i] = Color32.Lerp(pixels[i], paint[p], amount / 255f);
                }
            cheeks = Load("BoscaliSummer.Skylark.Cheeks.png", false);
            if (cheeks != null && cheeks.width == 384 && cheeks.height == 148 && stride == 4096 && source.height == 4096)
            {
                // wing_patch.py stacks two upright charts. The starboard UV island
                // is rotated clockwise, and Unity's texture rows start at the bottom.
                Color32[] marks = cheeks.GetPixels32();
                for (int y = 0; y < 74; y++)
                    for (int x = 0; x < 384; x++)
                    {
                        pixels[(4095 - 2584 - y) * stride + 700 + x] = marks[(147 - y) * 384 + x];
                        pixels[(4095 - 3696 - x) * stride + 1376 + 73 - y] = marks[(73 - y) * 384 + x];
                    }
            }
            result.Apply(true);
            result.Compress(true);
            result.Apply(false, true);
            return result;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[Skylark] wing paint skipped: " + error.Message);
            if (result != null) Object.Destroy(result);
            return source;
        }
        finally
        {
            RenderTexture.active = previous;
            if (copy != null) RenderTexture.ReleaseTemporary(copy);
            if (patch != null) Object.Destroy(patch);
            if (mask != null) Object.Destroy(mask);
            if (cheeks != null) Object.Destroy(cheeks);
        }
    }

    private static Texture2D Load(string resource, bool linear)
    {
        byte[] png = AssetStore.Bytes(resource, 4 * 1024 * 1024);
        if (png == null) return null;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { wrapMode = TextureWrapMode.Clamp };
        if (texture.LoadImage(png, false)) return texture;
        Object.Destroy(texture);
        return null;
    }
}

internal static class SkylarkMeshKit
{
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int ColorId = ShaderIds.Color;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int MetallicId = ShaderIds.Metallic;
    private static readonly int SmoothnessId = ShaderIds.Smoothness;
    private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
    private static readonly int BaseMapId = ShaderIds.BaseMap;
    private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
    private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");

    private static Material graphite, ceramic, darkAlloy, chrome, copperCoil, optical, hazardYellow, hvOrange, primerInterior, consoleDark, switchRed, lampBase;
    private static Material satinTitanium, ductLiner, ductExit, fanComposite, spinnerGrey;
    private static Material charredComposite, tornSpar;
    private static Material panelGrey, knobBlack, consoleWhite, dashTrim, dashFrame, handleWhite;

    internal static Material Graphite => graphite != null ? graphite : (graphite = Coat("Graphite", new Color(.32f, .34f, .36f), .18f, .36f));
    internal static Material Ceramic => ceramic != null ? ceramic : (ceramic = Coat("Ceramic", new Color(.18f, .20f, .23f), .04f, .32f));
    internal static Material DarkAlloy => darkAlloy != null ? darkAlloy : (darkAlloy = Coat("DarkAlloy", new Color(.23f, .25f, .28f), .65f, .48f));
    internal static Material Chrome => chrome != null ? chrome : (chrome = Coat("Chrome", new Color(.78f, .82f, .86f), .92f, .88f));
    internal static Material SatinTitanium => satinTitanium != null ? satinTitanium : (satinTitanium = Textured(Coat("SatinTitanium", new Color(.64f, .66f, .70f), .72f, .54f), "BoscaliSummer.Skylark.DuctExit.png", null, true));
    internal static Material DuctLiner => ductLiner != null ? ductLiner : (ductLiner = Textured(Coat("DuctLiner", new Color(.86f, .88f, .90f), .28f, .44f), "BoscaliSummer.Skylark.DuctLiner.png", null, true));
    internal static Material DuctExit => ductExit != null ? ductExit : (ductExit = Textured(Coat("DuctExit", new Color(.76f, .78f, .82f), .62f, .48f), "BoscaliSummer.Skylark.DuctExit.png", null, true));
    internal static Material FanComposite => fanComposite != null ? fanComposite : (fanComposite = Textured(Coat("FanComposite", new Color(.72f, .74f, .78f), .35f, .56f), "BoscaliSummer.Skylark.CarbonWeave.png", null, true));
    internal static Material SpinnerGrey => spinnerGrey != null ? spinnerGrey : (spinnerGrey = Textured(Coat("SpinnerGrey", new Color(.68f, .71f, .75f), .28f, .50f), "BoscaliSummer.Skylark.CarbonWeave.png", null, true));
    internal static Material CopperCoil
    {
        get
        {
            if (copperCoil != null) return copperCoil;
            // Never bind _BumpMap / _NORMALMAP alongside _EMISSION (URP stripped shader variant hazard).
            copperCoil = Textured(Coat("CopperCoil", new Color(.95f, .88f, .82f), .82f, .62f), "BoscaliSummer.Skylark.CopperCoil.png", null, true);
            if (copperCoil != null)
            {
                copperCoil.EnableKeyword("_EMISSION");
                if (copperCoil.HasProperty(EmissionColorId)) copperCoil.SetColor(EmissionColorId, Color.black);
            }
            return copperCoil;
        }
    }
    internal static Material Optical => optical != null ? optical : (optical = Coat("Optical", new Color(.12f, .23f, .25f), .48f, .76f));
    internal static Material HazardYellow => hazardYellow != null ? hazardYellow : (hazardYellow = Coat("HazardYellow", new Color(.83f, .64f, .11f), .12f, .35f));
    internal static Material HvOrange => hvOrange != null ? hvOrange : (hvOrange = Coat("HvOrange", new Color(.79f, .32f, .09f), .15f, .40f));
    internal static Material PrimerInterior => primerInterior != null ? primerInterior : (primerInterior = Coat("PrimerInterior", new Color(.20f, .24f, .22f), .10f, .25f));
    internal static Material CharredComposite => charredComposite != null ? charredComposite : (charredComposite = Coat("CharredComposite", new Color(.075f, .072f, .070f), .05f, .14f));
    internal static Material TornSpar => tornSpar != null ? tornSpar : (tornSpar = Coat("TornSpar", new Color(.46f, .48f, .51f), .78f, .52f));

    internal static Material ConsoleDark => consoleDark != null ? consoleDark : (consoleDark = Trimmed(Coat("ConsoleDark", new Color(.185f, .205f, .225f), .16f, .34f)));
    internal static Material PanelGrey => panelGrey != null ? panelGrey : (panelGrey = Trimmed(Coat("PanelGrey", new Color(.265f, .285f, .305f), .12f, .34f)));
    internal static Material KnobBlack => knobBlack != null ? knobBlack : (knobBlack = Coat("KnobBlack", new Color(.10f, .112f, .122f), .08f, .30f));
    internal static Material DashTrim => dashTrim != null ? dashTrim : (dashTrim = Trimmed(Coat("DashTrim", new Color(.310f, .330f, .350f), .16f, .36f)));
    // Untrimmed: bezels and frames carry their edges in geometry, and the 0..1 trim border would stretch across thin members.
    internal static Material DashFrame => dashFrame != null ? dashFrame : (dashFrame = Coat("DashFrame", new Color(.355f, .375f, .395f), .42f, .44f));
    internal static Material HandleWhite => handleWhite != null ? handleWhite : (handleWhite = Coat("HandleWhite", new Color(.55f, .55f, .53f), .02f, .30f));
    internal static Material ConsoleWhite =>consoleWhite != null ? consoleWhite : (consoleWhite = Coat("ConsoleWhite", new Color(.82f, .82f, .80f), .02f, .40f));
    internal static Material SwitchRed => switchRed != null ? switchRed : (switchRed = Coat("SwitchRed", new Color(.62f, .13f, .12f), .15f, .42f));
    internal static Material LampBase
    {
        get
        {
            if (lampBase != null) return lampBase;
            lampBase = Coat("LampBase", new Color(.08f, .09f, .10f), .08f, .45f);
            if (lampBase != null)
            {
                lampBase.EnableKeyword("_EMISSION");
                if (lampBase.HasProperty(EmissionColorId)) lampBase.SetColor(EmissionColorId, Color.black);
            }
            return lampBase;
        }
    }

    internal static void SetLamp(Renderer renderer, MaterialPropertyBlock block, Color baseColor, Color emissionColor)
    {
        if (renderer == null || block == null) return;
        renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, baseColor);
        block.SetColor(ColorId, baseColor);
        block.SetColor(EmissionColorId, emissionColor);
        renderer.SetPropertyBlock(block);
    }

    private static Shader LitShader()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        return shader != null ? shader : Shader.Find("Standard");
    }

    private static Texture2D trim;
    private static bool trimIsFallback;

    private static Texture2D LoadDetailTile(string logicalName, bool linear, bool repeat)
    {
        if (GameManager.IsHeadless || string.IsNullOrEmpty(logicalName)) return null;
        Texture2D tex = AssetStore.Texture(logicalName, mipChain: true, linear: linear, maxBytes: 16 * 1024 * 1024, compress: false);
        if (tex != null)
        {
            tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
        }
        return tex;
    }

    private static Material Textured(Material material, string baseLogicalName, string normalLogicalName, bool repeat, float bumpScale = 0.7f)
    {
        if (material == null) return null;
        Texture2D baseTex = LoadDetailTile(baseLogicalName, false, repeat);
        if (baseTex != null)
        {
            material.mainTexture = baseTex;
            if (material.HasProperty(BaseMapId)) material.SetTexture(BaseMapId, baseTex);
        }
        if (!string.IsNullOrEmpty(normalLogicalName))
        {
            Texture2D normTex = LoadDetailTile(normalLogicalName, true, repeat);
            if (normTex != null && material.HasProperty(BumpMapId))
            {
                material.SetTexture(BumpMapId, normTex);
                if (material.HasProperty(BumpScaleId)) material.SetFloat(BumpScaleId, bumpScale);
                material.EnableKeyword("_NORMALMAP");
            }
        }
        return material;
    }

    // Panel trim multiplied over the base colour: darker border, a lighter bevel line inside it, anti-glare stipple grain.
    // Box faces map 0..1, so every plate face gets its own frame while SolidUvs() samples the neutral (0.5, 0.5) interior.
    private static Material Trimmed(Material material)
    {
        if (material == null) return null;
        if (trim == null)
        {
            trim = LoadDetailTile("BoscaliSummer.Skylark.CockpitTrim.png", false, false);
            trimIsFallback = false;
        }
        if (trim == null)
        {
            trimIsFallback = true;
            const int n = 128;
            trim = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "BS_Skylark_PanelTrim", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
            var px = new Color32[n * n];
            var grain = new System.Random(7);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, y), Mathf.Min(n - 1 - x, n - 1 - y));
                    float v = edge < 4 ? .62f : edge == 5 ? 1.18f : 1f;
                    v *= .96f + (float)grain.NextDouble() * .06f;
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 216f), 0, 255);
                    px[y * n + x] = new Color32(b, b, b, 255);
                }
            trim.SetPixels32(px);
            trim.Apply(true, true);
        }
        // Only lift tint for the 216/255 procedural fallback; authored BSA trim is already neutral.
        Color tint = trimIsFallback ? material.color * (255f / 216f) : material.color;
        tint.a = 1f;
        // Do not bind _NORMALMAP on Trimmed panels: SolidUvs() maps bevels/skirts to (0.5, 0.5) zero-derivative UVs,
        // where RecalculateTangents yields zero vectors that evaluate to NaN normals and explode URP HDR bloom.
        material.mainTexture = trim;
        if (material.HasProperty(BaseMapId)) material.SetTexture(BaseMapId, trim);
        material.color = tint;
        if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, tint);
        return material;
    }

    private static Material Coat(string name, Color colour, float metallic, float smoothness)
    {
        Shader shader = LitShader();
        if (shader == null) return null;
        var material = new Material(shader) { name = "BS_Skylark_" + name, color = colour, hideFlags = HideFlags.DontUnloadUnusedAsset };
        // Explicitly initialize the full opaque URP/Lit state & white _BaseMap: bare new Material(Shader.Find("URP/Lit"))
        // leaves uninitialized HDR/reflection/blend state in Nuclear Option that blows out to 10,000-lumen bloom in cockpit view.
        material.SetOverrideTag("RenderType", "Opaque");
        material.renderQueue = (int)RenderQueue.Geometry;
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        if (material.HasProperty(BaseMapId)) material.SetTexture(BaseMapId, Texture2D.whiteTexture);
        material.mainTexture = Texture2D.whiteTexture;
        if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, colour);
        if (material.HasProperty(ColorId)) material.SetColor(ColorId, colour);
        if (material.HasProperty(EmissionColorId)) material.SetColor(EmissionColorId, Color.black);
        if (material.HasProperty(MetallicId)) material.SetFloat(MetallicId, metallic);
        if (material.HasProperty(SmoothnessId)) material.SetFloat(SmoothnessId, smoothness);
        else if (material.HasProperty(GlossinessId)) material.SetFloat(GlossinessId, smoothness);
        SetFloatIfPresent(material, "_Surface", 0f);
        SetFloatIfPresent(material, "_Blend", 0f);
        SetFloatIfPresent(material, "_AlphaClip", 0f);
        SetFloatIfPresent(material, "_SrcBlend", (float)BlendMode.One);
        SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.Zero);
        SetFloatIfPresent(material, "_ZWrite", 1f);
        SetFloatIfPresent(material, "_Cull", (float)CullMode.Back);
        SetFloatIfPresent(material, "_SmoothnessTextureChannel", 0f);
        SetFloatIfPresent(material, "_GlossMapScale", 1f);
        SetFloatIfPresent(material, "_OcclusionStrength", 1f);
        SetFloatIfPresent(material, "_BumpScale", 1f);
        SetFloatIfPresent(material, "_SpecularHighlights", 1f);
        SetFloatIfPresent(material, "_EnvironmentReflections", 0f);
        material.DisableKeyword("_EMISSION");
        material.DisableKeyword("_NORMALMAP");
        material.DisableKeyword("_METALLICSPECGLOSSMAP");
        material.DisableKeyword("_OCCLUSIONMAP");
        material.DisableKeyword("_DETAIL_MULX2");
        material.DisableKeyword("_DETAIL_SCALED");
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        return material;
    }

    private static void SetFloatIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property)) material.SetFloat(property, value);
    }

    internal static Transform Part(string name, Transform parent, Material material, int layer, Action<Builder> build, bool castShadows = true)
    {
        var builder = new Builder();
        build(builder);
        return builder.Attach(name, parent, Vector3.zero, Quaternion.identity, Vector3.one, material, layer, castShadows);
    }

    internal static Transform Part(string name, Transform parent, Vector3 localPosition, Quaternion localRotation, Vector3 localScale,
        Material material, int layer, Action<Builder> build, bool castShadows = true)
    {
        var builder = new Builder();
        build(builder);
        return builder.Attach(name, parent, localPosition, localRotation, localScale, material, layer, castShadows);
    }

    internal static Transform AircraftPart(string name, Transform aircraft, Transform parent, Vector3 worldOrigin,
        float size, Material material, Action<Builder> build, Dictionary<string, Transform> nodes = null, bool castShadows = true)
    {
        var builder = new Builder();
        build(builder);
        return builder.AttachInAircraftFrame(name, aircraft, parent, worldOrigin, size, material, nodes, castShadows);
    }

    internal sealed class Builder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> indices = new List<int>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();

        internal bool IsEmpty => vertices.Count == 0;

        internal Builder Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            int first = vertices.Count;
            Vector3 face = Vector3.Cross(b - a, c - a);
            bool forward = Vector3.Dot(face, outward) > 0f;
            face = (forward ? face : -face).normalized;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            normals.Add(face);
            normals.Add(face);
            normals.Add(face);
            uvs.Add(Planar(a, face));
            uvs.Add(Planar(b, face));
            uvs.Add(Planar(c, face));
            indices.Add(first);
            indices.Add(first + (forward ? 1 : 2));
            indices.Add(first + (forward ? 2 : 1));
            return this;
        }

        // Curved walls get per-vertex normals so they shade round; caps and boxes keep flat normals and hard edges.
        private void SmoothQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector3 outward)
        {
            int first = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            normals.Add(na);
            normals.Add(nb);
            normals.Add(nc);
            normals.Add(nd);
            Vector3 n = (na + nb + nc + nd).normalized;
            uvs.Add(Planar(a, n));
            uvs.Add(Planar(b, n));
            uvs.Add(Planar(c, n));
            uvs.Add(Planar(d, n));
            bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) > 0f;
            indices.Add(first);
            indices.Add(first + (forward ? 1 : 2));
            indices.Add(first + (forward ? 2 : 1));
            indices.Add(first);
            indices.Add(first + (forward ? 2 : 3));
            indices.Add(first + (forward ? 3 : 2));
        }

        internal Builder Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            Triangle(a, b, c, outward);
            Triangle(a, c, d, outward);
            return this;
        }

        // Planar projection on the two axes the normal is least aligned with; 1 UV = .25 m.
        private static Vector2 Planar(Vector3 p, Vector3 n)
        {
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            Vector2 uv = ax >= ay && ax >= az ? new Vector2(p.z, p.y) : ay >= az ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
            return uv * 4f;
        }

        // Box face a-b-c-d (counter-clockwise from bottom-left) mapped 0..1 so a trim frame fits each face.
        private void FaceQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            Quad(a, b, c, d, outward);
            int last = uvs.Count;
            uvs[last - 6] = new Vector2(0f, 0f); uvs[last - 5] = new Vector2(1f, 0f); uvs[last - 4] = new Vector2(1f, 1f);
            uvs[last - 3] = new Vector2(0f, 0f); uvs[last - 2] = new Vector2(1f, 1f); uvs[last - 1] = new Vector2(0f, 1f);
        }

        internal Builder Box(Vector3 center, Vector3 size) => Box(center, size, Quaternion.identity);

        internal Builder Box(Vector3 center, Vector3 size, Quaternion rotation)
        {
            Vector3 h = size * .5f;
            Vector3 P(float sx, float sy, float sz) => center + rotation * new Vector3(sx * h.x, sy * h.y, sz * h.z);
            Vector3 lbf = P(-1, -1, 1), rbf = P(1, -1, 1), rtf = P(1, 1, 1), ltf = P(-1, 1, 1);
            Vector3 lbb = P(-1, -1, -1), rbb = P(1, -1, -1), rtb = P(1, 1, -1), ltb = P(-1, 1, -1);
            FaceQuad(lbf, rbf, rtf, ltf, rotation * Vector3.forward);
            FaceQuad(rbb, lbb, ltb, rtb, rotation * Vector3.back);
            FaceQuad(ltf, rtf, rtb, ltb, rotation * Vector3.up);
            FaceQuad(lbb, rbb, rbf, lbf, rotation * Vector3.down);
            FaceQuad(lbb, lbf, ltf, ltb, rotation * Vector3.left);
            FaceQuad(rbf, rbb, rtb, rtf, rotation * Vector3.right);
            return this;
        }

        // Solid swept from face quad a-b-c-d by `depth`; every side faces away from the centre, so a-b-c-d may be any convex quad.
        internal Builder Slab(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 depth)
        {
            Vector3 centre = (a + b + c + d) * .25f + depth * .5f;
            Vector3 a2 = a + depth, b2 = b + depth, c2 = c + depth, d2 = d + depth;
            void Side(Vector3 p, Vector3 q, Vector3 r, Vector3 s) => Quad(p, q, r, s, (p + q + r + s) * .25f - centre);
            Side(a, b, c, d);
            Side(a2, b2, c2, d2);
            Side(a, b, b2, a2);
            Side(b, c, c2, b2);
            Side(c, d, d2, c2);
            Side(d, a, a2, d2);
            return this;
        }

        // Maps every quad 0..1 like Box faces, so a Trimmed material draws a panel border round each Slab facet.
        // Only for builders made of Box/Slab/Quad: those add vertices in groups of six (a b c, a c d).
        internal Builder FaceUvs()
        {
            for (int i = 0; i + 5 < uvs.Count; i += 6)
            {
                uvs[i] = new Vector2(0f, 0f); uvs[i + 1] = new Vector2(1f, 0f); uvs[i + 2] = new Vector2(1f, 1f);
                uvs[i + 3] = new Vector2(0f, 0f); uvs[i + 4] = new Vector2(1f, 1f); uvs[i + 5] = new Vector2(0f, 1f);
            }
            return this;
        }

        // Maps vertices inside the trim's flat neutral interior with non-zero UV span so tangent generation never yields zero vectors.
        internal Builder SolidUvs(int from = 0)
        {
            for (int i = from; i + 2 < uvs.Count; i += 3)
            {
                uvs[i] = new Vector2(.48f, .48f);
                uvs[i + 1] = new Vector2(.52f, .48f);
                uvs[i + 2] = new Vector2(.50f, .52f);
            }
            for (int i = from + ((uvs.Count - from) / 3) * 3; i < uvs.Count; i++)
                uvs[i] = new Vector2(.5f, .5f);
            return this;
        }

        internal Builder BevelBox(Vector3 center, Vector3 size, float bevel) => BevelBox(center, size, Quaternion.identity, bevel);

        // Box with every edge cut at 45 deg by `bevel`: 6 faces mapped 0..1 like Box, 12 edge strips and 8 corner triangles,
        // all flat-shaded. The cuts get the trim's plain interior so they catch light instead of the dark border.
        internal Builder BevelBox(Vector3 center, Vector3 size, Quaternion rotation, float bevel)
        {
            Vector3 h = size * .5f;
            float b = Mathf.Min(bevel, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * .9f);
            Vector3 inner = h - Vector3.one * b;
            // Corner of the facet on axis `full`: that axis at the outer extent, the other two at the inner one, signs from `s`.
            Vector3 P(int full, Vector3 s)
            {
                Vector3 p = Vector3.Scale(inner, s);
                p[full] = s[full] * h[full];
                return center + rotation * p;
            }
            for (int a = 0; a < 3; a++)
                for (float sa = -1f; sa <= 1f; sa += 2f)
                {
                    int u = (a + 1) % 3, v = (a + 2) % 3;
                    Vector3 S(float su, float sv)
                    {
                        Vector3 s = default;
                        s[a] = sa;
                        s[u] = su;
                        s[v] = sv;
                        return s;
                    }
                    Vector3 n = default;
                    n[a] = sa;
                    FaceQuad(P(a, S(-1f, -1f)), P(a, S(1f, -1f)), P(a, S(1f, 1f)), P(a, S(-1f, 1f)), rotation * n);
                    for (float su = -1f; su <= 1f; su += 2f)
                    {
                        Vector3 e = n;
                        e[u] = su;
                        int first = uvs.Count;
                        Quad(P(a, S(su, -1f)), P(a, S(su, 1f)), P(u, S(su, 1f)), P(u, S(su, -1f)), rotation * e);
                        SolidUvs(first);
                    }
                }
            for (int k = 0; k < 8; k++)
            {
                var s = new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f);
                int first = uvs.Count;
                Triangle(P(0, s), P(1, s), P(2, s), rotation * s);
                SolidUvs(first);
            }
            return this;
        }

        // Rectangular frame in the local XY plane, front toward -z: rounded outer corners (`arc` segments each, 1 = a straight cut),
        // a 45 deg chamfer round the front edge, a flat lip down to the opening and an inner wall; open at the back. Flat normals per facet.
        internal Builder Bezel(Vector3 center, Vector2 outer, Vector2 inner, float depth, float radius, float chamfer, int arc = 4)
        {
            arc = Mathf.Max(1, arc);
            float zBack = center.z + depth * .5f, zFront = center.z - depth * .5f;
            Vector3[] Ring(Vector2 half, float r, float z)
            {
                r = Mathf.Clamp(r, .0005f, Mathf.Min(half.x, half.y));
                var ring = new Vector3[4 * (arc + 1)];
                for (int k = 0, n = 0; k < 4; k++)
                {
                    var corner = new Vector2(k == 0 || k == 3 ? half.x - r : r - half.x, k < 2 ? half.y - r : r - half.y);
                    for (int s = 0; s <= arc; s++, n++)
                    {
                        float ang = (k + s / (float)arc) * Mathf.PI * .5f;
                        ring[n] = new Vector3(center.x + corner.x + Mathf.Cos(ang) * r, center.y + corner.y + Mathf.Sin(ang) * r, z);
                    }
                }
                return ring;
            }
            Vector2 ho = outer * .5f, hi = inner * .5f;
            float rIn = radius - (ho.x - hi.x);
            Vector3[] back = Ring(ho, radius, zBack), edge = Ring(ho, radius, zFront + chamfer);
            Vector3[] lip = Ring(ho - Vector2.one * chamfer, radius - chamfer, zFront);
            Vector3[] hole = Ring(hi, rIn, zFront), holeBack = Ring(hi, rIn, zBack);
            for (int p = 0; p < back.Length; p++)
            {
                int q = (p + 1) % back.Length;
                Vector3 radial = (back[p] + back[q]) * .5f - center;
                radial.z = 0f;
                radial.Normalize();
                Quad(back[p], back[q], edge[q], edge[p], radial);
                Quad(edge[p], edge[q], lip[q], lip[p], radial + Vector3.back);
                Quad(lip[p], lip[q], hole[q], hole[p], Vector3.back);
                Quad(hole[p], hole[q], holeBack[q], holeBack[p], -radial);
            }
            return this;
        }

        internal Builder Prism(Vector3 a, Vector3 b, float width, float height)
        {
            Vector3 span = b - a;
            float len = span.magnitude;
            if (len < .0001f) return this;
            Vector3 fwd = span / len;
            Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
            Quaternion rot = Quaternion.LookRotation(fwd, upHint);
            return Box((a + b) * .5f, new Vector3(width, height, len), rot);
        }

        internal Builder Cylinder(Vector3 a, Vector3 b, float radiusA, float radiusB, int sides = 10, bool capEnds = true)
        {
            Vector3 span = b - a;
            float len = span.magnitude;
            if (len < .0001f || sides < 3) return this;
            Vector3 fwd = span / len;
            Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(upHint, fwd).normalized;
            Vector3 up = Vector3.Cross(fwd, right);

            var ringA = new Vector3[sides];
            var ringB = new Vector3[sides];
            var wall = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float ang = i * Mathf.PI * 2f / sides;
                Vector3 radial = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                ringA[i] = a + radial * radiusA;
                ringB[i] = b + radial * radiusB;
                wall[i] = (radial * len + fwd * (radiusA - radiusB)).normalized;
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                Vector3 mid = ((ringA[i] + ringA[next] + ringB[i] + ringB[next]) * .25f) - ((a + b) * .5f);
                SmoothQuad(ringA[i], ringA[next], ringB[next], ringB[i], wall[i], wall[next], wall[next], wall[i], mid);
                if (capEnds)
                {
                    Triangle(a, ringA[next], ringA[i], -fwd);
                    Triangle(b, ringB[i], ringB[next], fwd);
                }
            }
            return this;
        }

        internal Builder HollowRing(Vector3 center, Vector3 axis, float innerRadius, float outerRadius, float length, int sides = 14)
        {
            Vector3 fwd = axis.normalized;
            Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(upHint, fwd).normalized;
            Vector3 up = Vector3.Cross(fwd, right);
            Vector3 half = fwd * (length * .5f);

            var inA = new Vector3[sides];
            var inB = new Vector3[sides];
            var outA = new Vector3[sides];
            var outB = new Vector3[sides];
            var radials = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float ang = i * Mathf.PI * 2f / sides;
                Vector3 radial = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                radials[i] = radial;
                inA[i] = center - half + radial * innerRadius;
                inB[i] = center + half + radial * innerRadius;
                outA[i] = center - half + radial * outerRadius;
                outB[i] = center + half + radial * outerRadius;
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                Vector3 midRadial = ((outA[i] + outA[next]) * .5f) - (center - half);
                SmoothQuad(outA[i], outA[next], outB[next], outB[i], radials[i], radials[next], radials[next], radials[i], midRadial);
                SmoothQuad(inB[i], inB[next], inA[next], inA[i], -radials[i], -radials[next], -radials[next], -radials[i], -midRadial);
                Quad(inA[i], inA[next], outA[next], outA[i], -fwd);
                Quad(outB[i], outB[next], inB[next], inB[i], fwd);
            }
            return this;
        }

        internal Mesh BuildMesh(string name)
        {
            for (int i = 0; i < normals.Count; i++)
            {
                Vector3 n = normals[i];
                float lenSq = n.sqrMagnitude;
                if (!(lenSq >= 1e-6f) || float.IsInfinity(lenSq)) normals[i] = Vector3.up;
                else if (Mathf.Abs(lenSq - 1f) > 1e-3f) normals[i] = n / Mathf.Sqrt(lenSq);
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            Vector4[] tangents = mesh.tangents;
            if (tangents != null && tangents.Length > 0)
            {
                bool fixedAny = false;
                for (int i = 0; i < tangents.Length; i++)
                {
                    Vector4 t = tangents[i];
                    float lenSq = t.x * t.x + t.y * t.y + t.z * t.z;
                    if (!(lenSq >= 1e-6f) || float.IsInfinity(lenSq))
                    {
                        Vector3 n = i < normals.Count ? normals[i] : Vector3.up;
                        float nLenSq = n.sqrMagnitude;
                        if (!(nLenSq >= 1e-6f) || float.IsInfinity(nLenSq)) n = Vector3.up;
                        Vector3 fallback = Mathf.Abs(n.y) < 0.9f ? Vector3.Cross(n, Vector3.up) : Vector3.Cross(n, Vector3.right);
                        fallback.Normalize();
                        tangents[i] = new Vector4(fallback.x, fallback.y, fallback.z, 1f);
                        fixedAny = true;
                    }
                }
                if (fixedAny) mesh.tangents = tangents;
            }
            return mesh;
        }

        internal Transform Attach(string name, Transform parent, Material material, int layer, bool castShadows = true) =>
            Attach(name, parent, Vector3.zero, Quaternion.identity, Vector3.one, material, layer, castShadows);

        internal Transform Attach(string name, Transform parent, Vector3 localPosition, Quaternion localRotation, Vector3 localScale,
            Material material, int layer, bool castShadows = true)
        {
            var go = new GameObject(name) { layer = layer };
            Transform t = go.transform;
            t.SetParent(parent, false);
            t.SetLocalPositionAndRotation(localPosition, localRotation);
            t.localScale = localScale;
            BindMesh(go, name, material, castShadows);
            return t;
        }

        internal Transform AttachInAircraftFrame(string name, Transform aircraft, Transform parent, Vector3 worldOrigin,
            float size, Material material, Dictionary<string, Transform> nodes = null, bool castShadows = true)
        {
            Transform t = SkylarkTemplate.Empty(name, parent, worldOrigin);
            t.rotation = aircraft.rotation;
            t.localScale = Vector3.one * size;
            t.gameObject.layer = parent.gameObject.layer;
            BindMesh(t.gameObject, name, material, castShadows);
            if (nodes != null) nodes[name] = t;
            return t;
        }

        private void BindMesh(GameObject go, string name, Material material, bool castShadows)
        {
            go.AddComponent<MeshFilter>().sharedMesh = BuildMesh(name);
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
        }
    }
}

[DefaultExecutionOrder(-100)]
internal sealed class SkylarkAnimation : MonoBehaviour
{
    private static readonly int BaseColor = ShaderIds.BaseColor;
    private const float BlurStart = .10f, BlurFull = .28f;
    [SerializeField] private Transform[] ducts, ductArt, rotors, vanes, airbrakes, airbrakePistons, airbrakeLugs, flaps;
    [SerializeField] private Transform[] canopyBarrels, canopyRods, canopyBasePins, canopyBowPins;
    [SerializeField] private Transform canopyHinge;
    [SerializeField] private Renderer[] rotorMeshes, rotorBlur;
    [SerializeField] private Material fadingBlades;
    [SerializeField] private UnitPart airbrakePart;
    [SerializeField] private UnitPart[] fanParts, flapParts;
    private Quaternion[] ductRest, rotorRest, vaneRest, airbrakeRest;
    private SkylarkHinge[] flapHinges;
    private Canopy primaryCanopy;
    private DuctedThrustSystem propulsion;
    private Aircraft aircraft;
    private SkylarkDamage damage;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    private ControlsFilter.FlyByWire flyByWire;
    private readonly float[] fanRpm = new float[4];
    private readonly float[] fanPhase = new float[4];
    private readonly float[] hoverProportion = { .2403f, .2403f, .2597f, .2597f };
    private readonly float[] cruiseProportion = { .2900f, .2900f, .2100f, .2100f };
    private float alphaLimiter;
    private float airbrakeAmount;
    private float shownTilt = 90f;
    private MaterialPropertyBlock blurProperties;
    private Color bladeTint;
    private bool balanced;

    internal float AirbrakeAngle => airbrakeAmount * 42f;
    internal float FlapAngle => flapHinges != null && flapHinges.Length > 0 && flapHinges[0] != null ? flapHinges[0].Amount * 24f : 0f;

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        string[] suffixes = { "FL", "FR", "RL", "RR" };
        ducts = new Transform[4]; ductArt = new Transform[4]; rotors = new Transform[4]; vanes = new Transform[8];
        rotorMeshes = new Renderer[4]; rotorBlur = new Renderer[4];
        fanParts = new UnitPart[4];
        for (int i = 0; i < 4; i++)
        {
            ducts[i] = nodes["Duct_" + suffixes[i]];
            ductArt[i] = nodes["DuctArt_" + suffixes[i]];
            fanParts[i] = ducts[i].GetComponentInParent<UnitPart>(true);
            rotors[i] = nodes["Rotor_" + suffixes[i]];
            rotorMeshes[i] = rotors[i].GetComponent<Renderer>();
            rotorBlur[i] = nodes["Rotor_" + suffixes[i] + "_Blur"].GetComponent<Renderer>();
            rotorMeshes[i].enabled = true;
            rotorBlur[i].enabled = false;
            vanes[i * 2] = nodes["ExitVane_" + suffixes[i] + "_A"];
            vanes[i * 2 + 1] = nodes["ExitVane_" + suffixes[i] + "_B"];
        }
        // Share one transparent version across all four fans and all aircraft. Stopped blades
        // keep the normal opaque material, depth writes and shadows.
        Material blur = rotorBlur[0].sharedMaterial;
        Material blades = SkylarkMeshKit.FanComposite;
        if (blur != null && blur.HasProperty(BaseColor) && blades != null && blades.HasProperty(BaseColor))
        {
            fadingBlades = new Material(blur)
            {
                name = "BS_Skylark_FadingBlades", hideFlags = HideFlags.DontUnloadUnusedAsset,
                renderQueue = blur.renderQueue - 1
            };
            fadingBlades.SetTexture(ShaderIds.BaseMap, Texture2D.whiteTexture);
            fadingBlades.SetFloat(ShaderIds.Metallic, blades.GetFloat(ShaderIds.Metallic));
            fadingBlades.SetFloat(ShaderIds.Smoothness, blades.GetFloat(ShaderIds.Smoothness));
            fadingBlades.SetFloat("_Cull", (float)CullMode.Back);
            fadingBlades.SetShaderPassEnabled("ShadowCaster", false);
        }
        Transform FindOpt(string k) => nodes.TryGetValue(k, out Transform t) ? t : null;
        airbrakes = new[] { FindOpt("Airbrake_L"), FindOpt("Airbrake_R") };
        airbrakePart = airbrakes[0] != null ? airbrakes[0].GetComponentInParent<UnitPart>(true) : null;
        airbrakePistons = new[] { FindOpt("AirbrakePiston_L"), FindOpt("AirbrakePiston_R") };
        airbrakeLugs = new[] { FindOpt("AirbrakeLug_L"), FindOpt("AirbrakeLug_R") };
        flaps = new[] { FindOpt("Flap_L"), FindOpt("Flap_R") };
        flapParts = new[]
        {
            flaps[0] != null ? flaps[0].GetComponentInParent<UnitPart>(true) : null,
            flaps[1] != null ? flaps[1].GetComponentInParent<UnitPart>(true) : null
        };
        canopyHinge = nodes["SkylarkCanopyHinge"];
        canopyBarrels = new[] { FindOpt("CanopyStrutBarrel_L"), FindOpt("CanopyStrutBarrel_R") };
        canopyRods = new[] { FindOpt("CanopyStrutRod_L"), FindOpt("CanopyStrutRod_R") };
        canopyBasePins = new[] { FindOpt("CanopyStrutBasePin_L"), FindOpt("CanopyStrutBasePin_R") };
        canopyBowPins = new[] { FindOpt("CanopyStrutBowPin_L"), FindOpt("CanopyStrutBowPin_R") };
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        damage = GetComponent<SkylarkDamage>();
        propulsion = GetComponent<DuctedThrustSystem>();
        nozzles = propulsion.nozzles;
        flyByWire = GetComponentInChildren<ControlsFilter>().flyByWire;
        alphaLimiter = flyByWire.alphaLimiterStrength;
        engine = GetComponentInChildren<Turbofan>();
        if (fadingBlades != null)
        {
            blurProperties = new MaterialPropertyBlock();
            bladeTint = SkylarkMeshKit.FanComposite.GetColor(BaseColor);
        }
        ductRest = new Quaternion[4]; rotorRest = new Quaternion[4]; vaneRest = new Quaternion[8];
        for (int i = 0; i < 4; i++) { ductRest[i] = ducts[i].localRotation; rotorRest[i] = rotors[i].localRotation; }
        for (int i = 0; i < 8; i++) vaneRest[i] = vanes[i].localRotation;
        airbrakeRest = new Quaternion[airbrakes != null ? airbrakes.Length : 0];
        for (int i = 0; i < airbrakeRest.Length; i++) if (airbrakes[i] != null) airbrakeRest[i] = airbrakes[i].localRotation;
        flapHinges = new SkylarkHinge[flaps != null ? flaps.Length : 0];
        for (int i = 0; i < flapHinges.Length; i++)
            if (flaps[i] != null) flapHinges[i] = new SkylarkHinge(transform, flaps[i], Vector3.right, -24f);
        Canopy[] canopies = aircraft.canopies;
        if (canopies != null && canopies.Length > 0) primaryCanopy = canopies[0];
    }

    private void FixedUpdate()
    {
        float authority = .17f * Mathf.Sin(propulsion.angle * Mathf.Deg2Rad);
        float hoverBlend = Mathf.Pow(Mathf.Sin(propulsion.angle * Mathf.Deg2Rad), 2f)
            * (1f - Mathf.InverseLerp(35f, 70f, aircraft.speed));

        flyByWire.alphaLimiterStrength = alphaLimiter * (1f - hoverBlend);
        for (int i = 0; i < nozzles.Length; i++)
            if (nozzles[i] != null)
            {
                if (damage != null && damage.FanHealth(i) <= 0f)
                {
                    nozzles[i].pitchThrust = 0f;
                    nozzles[i].rollThrust = 0f;
                    nozzles[i].thrustProportion = 0f;
                    continue;
                }
                float health = damage != null ? damage.FanHealth(i) : 1f;
                nozzles[i].pitchThrust = (i < 2 ? -authority : authority) * health;
                nozzles[i].rollThrust = (i % 2 == 0 ? authority : -authority) * health;
                // In hover (90 deg), hold exact longitudinal z-moment balance around PhysicsCenter;
                // as ducts tilt toward forward cruise (0 deg), shift thrust modestly forward (58/42) to lower the
                // cruise thrust line closer to CoM (+0.686 m -> +0.58 m) and unload the high rear fans in front-fan wake.
                if (balanced)
                {
                    float cruiseBlend = Mathf.Clamp01(Mathf.Cos(propulsion.angle * Mathf.Deg2Rad));
                    nozzles[i].thrustProportion = Mathf.Lerp(hoverProportion[i], cruiseProportion[i], cruiseBlend);
                }
            }
    }

    private void LateUpdate()
    {
        if (!balanced && aircraft.partLookup.Count > 0)
        {
            Vector3 center = aircraft.transform.InverseTransformPoint(PhysicsCenter(aircraft));
            Vector3 front = aircraft.transform.InverseTransformPoint(ducts[0].position);
            Vector3 rear = aircraft.transform.InverseTransformPoint(ducts[2].position);
            float forwardShare = Mathf.Clamp((center.z - rear.z) / (front.z - rear.z), .2f, .8f);
            for (int i = 0; i < 4; i++)
            {
                float halfSpan = Mathf.Abs(i < 2 ? front.x : rear.x);
                float rightShare = Mathf.Clamp01(.5f + center.x / (2f * halfSpan));
                float lateral = i % 2 == 0 ? 1f - rightShare : rightShare;
                float proportion = (i < 2 ? forwardShare : 1f - forwardShare) * lateral;
                hoverProportion[i] = proportion;
                cruiseProportion[i] = (i < 2 ? .58f : .42f) * lateral;
                nozzles[i].thrustProportion = damage != null && damage.FanHealth(i) <= 0f ? 0f : proportion;
            }
            balanced = true;
        }
        float rpm = engine != null ? engine.GetRPMRatio() : 0f;
        ControlInputs inputs = aircraft.GetInputs();
        // The donor starts at zero and the local flight mode can seed 90 degrees in one tick.
        // Take up the difference at the swivel rate, including across long spawn frames.
        float dt = Time.deltaTime;
        shownTilt = Mathf.MoveTowards(shownTilt, propulsion.angle, Mathf.Min(270f * dt, 9f));
        Quaternion tilt = Quaternion.AngleAxis(propulsion.angle - 90f, Vector3.right);
        Quaternion correction = Quaternion.AngleAxis(shownTilt - propulsion.angle, Vector3.right);
        for (int i = 0; i < 4; i++)
        {
            if (ducts[i] == null || rotors[i] == null) continue;
            bool detached = fanParts != null && i < fanParts.Length && fanParts[i] != null && fanParts[i].IsDetached();
            bool fanDead = detached || (damage != null && damage.FanHealth(i) <= 0f);
            SpinFan(i, rpm, fanDead, dt);
            if (!detached)
            {
                ducts[i].localRotation = ductRest[i] * tilt;
                ductArt[i].localRotation = correction;
                float vane = Mathf.Clamp(inputs.yaw * (i % 2 == 0 ? -15f : 15f), -15f, 15f);
                if (vanes[i * 2] != null) vanes[i * 2].localRotation = vaneRest[i * 2] * Quaternion.AngleAxis(vane, Vector3.right);
                if (vanes[i * 2 + 1] != null) vanes[i * 2 + 1].localRotation = vaneRest[i * 2 + 1] * Quaternion.AngleAxis(vane, Vector3.right);
            }
        }

        if (airbrakePart == null || !airbrakePart.IsDetached())
        {
            bool brakeTarget = !aircraft.disabled && (aircraft.speed > 18f && inputs.throttle <= .02f
                || aircraft.radarAlt < 1.5f && aircraft.speed > 4f && inputs.brake > .2f);
            float nextBrake = Mathf.MoveTowards(airbrakeAmount, brakeTarget ? 1f : 0f, Time.deltaTime * 3.2f);
            if (nextBrake != airbrakeAmount || airbrakeAmount > 0f)
            {
                airbrakeAmount = nextBrake;
                for (int i = 0; i < airbrakes.Length; i++)
                {
                    if (airbrakes[i] != null) airbrakes[i].localRotation = airbrakeRest[i] * Quaternion.AngleAxis(42f * airbrakeAmount, Vector3.right);
                    if (airbrakePistons[i] != null && airbrakeLugs[i] != null)
                        SkylarkExterior.SeatPiston(airbrakePistons[i], airbrakeLugs[i], aircraft.transform.up);
                }
            }
        }

        if (flapHinges != null)
        {
            bool flapTarget = !aircraft.disabled && (aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending);
            for (int i = 0; i < flapHinges.Length; i++)
                if (flapHinges[i] != null && (flapParts == null || i >= flapParts.Length || flapParts[i] == null || !flapParts[i].IsDetached()))
                    flapHinges[i].Step(flapTarget ? 1f : 0f, 1.4f, Time.deltaTime);
        }

        if (canopyBarrels != null)
        {
            bool showStruts = primaryCanopy != null && canopyHinge != null && primaryCanopy.ejectionTransform != null
                && primaryCanopy.ejectionTransform.IsChildOf(canopyHinge);
            if (showStruts)
                canopyHinge.localRotation = Quaternion.AngleAxis(-38f * Mathf.SmoothStep(0f, 1f, primaryCanopy.openAmount), Vector3.right);
            for (int i = 0; i < canopyBarrels.Length; i++)
            {
                if (canopyBarrels[i] != null)
                {
                    if (canopyBarrels[i].gameObject.activeSelf != showStruts) canopyBarrels[i].gameObject.SetActive(showStruts);
                    if (showStruts && canopyBowPins[i] != null) canopyBarrels[i].LookAt(canopyBowPins[i].position, aircraft.transform.up);
                }
                if (canopyRods[i] != null)
                {
                    if (canopyRods[i].gameObject.activeSelf != showStruts) canopyRods[i].gameObject.SetActive(showStruts);
                    if (showStruts && canopyBasePins[i] != null) canopyRods[i].LookAt(canopyBasePins[i].position, aircraft.transform.up);
                }
            }
        }
    }

    private void SpinFan(int i, float target, bool dead, float dt)
    {
        float previous = fanRpm[i];
        float rpm = fanRpm[i] = Mathf.MoveTowards(previous, dead ? 0f : target, Mathf.Min((dead ? .45f : 1.6f) * dt, .03f));
        // Beyond half a blade spacing per rendered frame, the nearest blade appears to
        // move backwards. Bound the visible step even during a hitch or a slow spool-down.
        const float maxStep = .4f * 360f / SkylarkDucts.Blades;
        float advance = Mathf.Min(maxStep, .5f * (previous + rpm) * 5400f * dt);
        fanPhase[i] = (fanPhase[i] + advance) % 360f;
        rotors[i].localRotation = rotorRest[i] * Quaternion.AngleAxis(fanPhase[i] * (i == 0 || i == 3 ? 1f : -1f), Vector3.forward);
        if (rpm == previous) return;

        Renderer blades = rotorMeshes[i], disc = rotorBlur[i];
        if (blades == null || disc == null) return;
        bool fade = blurProperties != null && rpm > BlurStart && rpm < BlurFull;
        bool wasFading = blurProperties != null && previous > BlurStart && previous < BlurFull;
        if (fade != wasFading) blades.sharedMaterial = fade ? fadingBlades : SkylarkMeshKit.FanComposite;
        blades.enabled = rpm < BlurFull;
        disc.enabled = fade || rpm >= BlurFull;
        if (blurProperties == null) return;

        float mix = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlurStart, BlurFull, rpm));
        if (fade || wasFading)
        {
            Color tint = bladeTint;
            if (fade) tint.a = 1f - mix;
            blades.GetPropertyBlock(blurProperties);
            blurProperties.SetColor(BaseColor, tint);
            blades.SetPropertyBlock(blurProperties);
        }
        if (mix > 0f)
        {
            float opacity = Mathf.Lerp(.68f, .94f, Mathf.InverseLerp(BlurFull, 1f, rpm));
            disc.GetPropertyBlock(blurProperties);
            blurProperties.SetColor(BaseColor, new Color(.68f, .70f, .74f, opacity * mix));
            disc.SetPropertyBlock(blurProperties);
        }
    }

    internal static Vector3 PhysicsCenter(Aircraft aircraft)
    {
        var seen = new HashSet<Rigidbody>();
        float mass = 0f;
        Vector3 moment = Vector3.zero;
        List<UnitPart> lookup = aircraft.partLookup;
        for (int i = 0; i < lookup.Count; i++)
        {
            UnitPart part = lookup[i];
            if (part == null || part.IsDetached() || part.rb == null || !seen.Add(part.rb)) continue;
            float m = part.rb.mass;
            mass += m;
            moment += part.rb.transform.TransformPoint(part.rb.centerOfMass) * m;
        }
        return mass > 0f ? moment / mass : aircraft.rb.worldCenterOfMass;
    }
}

internal static class SkylarkLights
{
    private static Mesh lensMesh;

    internal static Material WhiteLit { get; private set; }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        if (manager == null) throw new InvalidOperationException("Skylark requires native NavLights.");
        NavLights.NavLight[] original = manager.navLights;
        NavLights.NavLight left = Find(original, "navlight_L"), right = Find(original, "navlight_R");
        NavLights.NavLight landing = Find(original, "gearLight");
        WhiteLit = landing.litMaterial;
        foreach (NavLights.NavLight record in original)
            foreach (GameObject effect in record.objects)
                if (effect != null) effect.SetActive(false);

        var records = new NavLights.NavLight[4];
        records[0] = Bind(manager, aircraft, nodes["NavLight_L"], left, "L", new Color(1f, .04f, .015f), null);
        records[1] = Bind(manager, aircraft, nodes["NavLight_R"], right, "R", new Color(.02f, 1f, .10f), null);
        // The small rectangular housing faces aft, just below the exhaust lip.
        Transform tail = nodes["NavLight_Tail"];
        tail.position += aircraft.transform.TransformVector(new Vector3(0f, -.009f, -.027f) * (SkylarkTemplate.Scale / 1.15f));
        records[2] = Bind(manager, aircraft, tail, landing, "Tail", new Color(1f, .94f, .83f), null, false);

        LandingGear gear = null;
        foreach (LandingGear g in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (g.steering) { gear = g; break; }
        Transform lamp = new GameObject("SkylarkLandingLightAnchor").transform;
        if (nodes.TryGetValue("LandingLight_Steer", out Transform steerLamp))
        {
            lamp.SetParent(steerLamp, false);
            lamp.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }
        else
        {
            lamp.SetParent(nodes["Gear_F"], false);
            lamp.SetPositionAndRotation(nodes["Wheel_F"].position + aircraft.transform.up * .29f
                + aircraft.transform.forward * .08f, aircraft.transform.rotation);
        }
        records[3] = Bind(manager, aircraft, lamp, landing, "Landing", Color.white, gear);
        manager.aircraft = aircraft;
        manager.navLights = records;
        var strobeList = new List<Renderer>(2);
        foreach (string strobeName in new[] { "Strobe_Top", "Strobe_Bottom" })
            if (nodes.TryGetValue(strobeName, out Transform strobeNode) && strobeNode.TryGetComponent(out Renderer sr))
                strobeList.Add(sr);
        if (strobeList.Count > 0)
        {
            Renderer[] strobes = strobeList.ToArray();
            SkylarkStrobe strobe = aircraft.gameObject.AddComponent<SkylarkStrobe>();
            strobe.strobes = strobes;
            strobe.strobeParts = new UnitPart[strobes.Length];
            strobe.glows = new Light[strobes.Length];
            for (int i = 0; i < strobes.Length; i++)
            {
                strobe.strobeParts[i] = strobes[i].GetComponentInParent<UnitPart>(true);
                var point = new GameObject("SkylarkStrobeGlow");
                point.transform.SetParent(strobes[i].transform, false);
                Light light = point.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, .08f, .04f);
                light.intensity = 1.6f;
                light.range = 3f * SkylarkTemplate.Scale;
                light.shadows = LightShadows.None;
                light.enabled = false;
                strobe.glows[i] = light;
            }
            strobe.lit = left.litMaterial;
            strobe.dark = SkylarkMaterials.Skin;
            strobe.navLenses = new[] { records[0].renderer, records[1].renderer, records[2].renderer };
            strobe.navLitMaterials = new[] { left.litMaterial, right.litMaterial, landing.litMaterial };
            strobe.navParts = new[] { records[0].part, records[1].part, records[2].part };
        }
    }

    private static NavLights.NavLight Find(NavLights.NavLight[] records, string name)
    {
        foreach (NavLights.NavLight record in records)
        {
            Renderer renderer = record.renderer;
            if (renderer != null && renderer.name == name) return record;
        }
        throw new InvalidOperationException("Native light donor is absent: " + name);
    }

    private static NavLights.NavLight Bind(NavLights manager, Aircraft aircraft, Transform anchor,
        NavLights.NavLight donor, string suffix, Color color, LandingGear gear, bool reuseEffects = true)
    {
        var go = new GameObject("SkylarkLamp_" + suffix);
        go.layer = anchor.gameObject.layer;
        go.transform.SetParent(anchor, false);
        go.transform.rotation = gear == null
            ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
            : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * .08f, aircraft.transform.up);
        go.transform.localScale = Vector3.one * (gear == null ? .019f : .035f);
        bool tailLens = suffix == "Tail";
        if (tailLens)
        {
            go.transform.rotation = Quaternion.LookRotation(-aircraft.transform.forward, aircraft.transform.up);
            go.transform.localScale = new Vector3(.031f, .010f, .014f);
        }
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lens.receiveShadows = false;
        var effects = new List<GameObject>();
        if (reuseEffects)
        {
            foreach (GameObject effect in donor.objects)
            {
                if (effect == null) continue;
                effect.transform.SetParent(anchor, false);
                effect.transform.localPosition = Vector3.zero;
                effect.transform.rotation = aircraft.transform.rotation;

                foreach (Renderer renderer in effect.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
                foreach (Light light in effect.GetComponentsInChildren<Light>(true))
                {
                    light.shadows = LightShadows.None;
                    light.range = Mathf.Min(light.range, gear == null ? 3f : 70f);
                }
                effects.Add(effect);
            }
        }
        if (gear == null)
        {
            // The navigation lenses are open underneath. Seat their rims in
            // shallow, tapered bezels that follow the same detachable parts.
            SkylarkMeshKit.AircraftPart("Fittings_NavBezel_" + suffix, aircraft.transform, anchor, anchor.position,
                SkylarkTemplate.Scale / 1.15f, SkylarkMeshKit.DarkAlloy, b =>
                {
                    if (tailLens) b.BevelBox(Vector3.forward * .0035f, new Vector3(.081f, .029f, .007f), .0015f);
                    else b.Cylinder(Vector3.down * .012f, Vector3.zero, .026f, .021f, 16);
                }, castShadows: false);
            var point = new GameObject("SkylarkNavGlow_" + suffix);
            point.transform.SetParent(anchor, false);
            Light light = point.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = .45f;
            light.range = 1.5f;
            light.shadows = LightShadows.None;
            effects.Add(point);
        }
        foreach (GameObject effect in effects) effect.SetActive(false);
        var result = new NavLights.NavLight
        {
            renderer = lens,
            objects = effects.ToArray(),
            litMaterial = donor.litMaterial,
            part = anchor.GetComponentInParent<UnitPart>(true),
            gear = gear,
            controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
        };
        SkylarkLampMaterial cleanup = go.AddComponent<SkylarkLampMaterial>();
        cleanup.manager = manager;
        cleanup.lens = lens;
        return result;
    }

    private static Mesh Lens()
    {
        if (lensMesh != null) return lensMesh;
        const int count = 12;
        var vertices = new Vector3[count + 1];
        var triangles = new int[count * 3];
        vertices[0] = new Vector3(0, 0, .42f);
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2 / count;
            vertices[i + 1] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % count + 1;
        }
        lensMesh = new Mesh { name = "SkylarkLightLens", vertices = vertices, triangles = triangles };
        lensMesh.RecalculateNormals();
        lensMesh.RecalculateBounds();
        return lensMesh;
    }
}

internal sealed class SkylarkStrobe : MonoBehaviour
{
    private const float Period = 1.2f, Flash = .06f, Gap = .1f;
    [SerializeField] internal Renderer[] strobes;
    [SerializeField] internal UnitPart[] strobeParts;
    [SerializeField] internal Light[] glows;
    [SerializeField] internal Material lit, dark;
    [SerializeField] internal Renderer[] navLenses;
    [SerializeField] internal Material[] navLitMaterials;
    [SerializeField] internal UnitPart[] navParts;
    private Aircraft aircraft;
    private bool[] shown;

    internal int Flashes { get; private set; }
    internal float LastFlash { get; private set; } = -100f;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        shown = new bool[strobes != null ? strobes.Length : 0];
    }

    private bool AnyNavLit()
    {
        if (navLenses == null || navLitMaterials == null) return false;
        for (int i = 0; i < navLenses.Length && i < navLitMaterials.Length; i++)
        {
            if (navLenses[i] == null) continue;
            if (navParts != null && i < navParts.Length && navParts[i] != null && navParts[i].IsDetached()) continue;
            if (navLenses[i].sharedMaterial == navLitMaterials[i]) return true;
        }
        return false;
    }

    private void LateUpdate()
    {
        if (strobes == null || shown == null) return;
        float t = Time.time % Period;
        bool pulse = !aircraft.disabled && AnyNavLit() && (t < Flash || t > Flash + Gap && t < 2f * Flash + Gap);
        bool counted = false;
        for (int i = 0; i < strobes.Length; i++)
        {
            bool attached = strobeParts == null || i >= strobeParts.Length || strobeParts[i] == null || !strobeParts[i].IsDetached();
            bool on = pulse && attached;
            if (on == shown[i]) continue;
            shown[i] = on;
            if (on && !counted) { counted = true; Flashes++; LastFlash = Time.time; }
            if (strobes[i] != null) strobes[i].sharedMaterial = on ? lit : dark;
            if (glows != null && i < glows.Length && glows[i] != null) glows[i].enabled = on;
        }
    }
}

[DefaultExecutionOrder(100)]
internal sealed class SkylarkLampMaterial : MonoBehaviour
{
    [SerializeField] internal NavLights manager;
    [SerializeField] internal Renderer lens;
    private Material owned;
    private void Awake()
    {
        foreach (NavLights.NavLight record in manager.navLights)
            if (record.renderer == lens)
                owned = record.baseMaterial;
    }
    private void OnDestroy() { if (owned != null) Object.Destroy(owned); }
}
