using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Skylark
{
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
            Renderer[] skin = nodes.Values.Select(t => t.GetComponent<Renderer>())
                .Where(r => r != null && r.sharedMaterial != null
                    && r.sharedMaterial.name.StartsWith(SkinName, StringComparison.Ordinal)
                    && !r.name.StartsWith("Fittings_", StringComparison.Ordinal)
                    && !r.name.StartsWith("Rail_", StringComparison.Ordinal)
                    && !r.name.StartsWith("Strobe_", StringComparison.Ordinal)
                    && !r.name.StartsWith("GunCoil", StringComparison.Ordinal)
                    && !r.name.StartsWith("GunGlow", StringComparison.Ordinal)).Distinct().ToArray();
            if (skin.Length == 0) throw new InvalidOperationException("Skylark skin renderers are missing.");
            if (skin.Any(r => r.sharedMaterials.Length != 1))
                throw new InvalidOperationException("Skylark native damage expects one skin material per renderer.");
            if (nativeSkin == null)
            {
                Material source = skin[0].sharedMaterial;
                Texture color = SkylarkWingSkin.Patch(OwnTexture(source, "_BaseMap", "_Basecolor"), "Base", false);
                Texture normal = SkylarkWingSkin.Patch(OwnTexture(source, "_BumpMap", "_Normal"), "Normal", true);
                Texture metallic = SkylarkWingSkin.Patch(OwnTexture(source, "_MetallicGlossMap", "_Metallic"), "Ms", true);
                Texture ao = SkylarkWingSkin.Patch(OwnTexture(source, "_OcclusionMap", "_AO"), "Ao", true);
                Material donor = aircraft.GetComponentsInChildren<Renderer>(true).Where(r => !skin.Contains(r))
                    .SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m != null && m.shader.name == NativeShader);
                if (donor == null) throw new InvalidOperationException("Native AircraftSkin material is unavailable on the donor.");
                nativeSkin = new Material(donor) { name = SkinName + "_Native", hideFlags = HideFlags.DontUnloadUnusedAsset };
                damageBase = SkylarkTemplate.LoadTexture("bs_skylark_skin_dmg_b.png");
                damageNormal = SkylarkTemplate.LoadTexture("bs_skylark_skin_dmg_n.png");
                if (damageNormal == null) damageNormal = normal;
                DamageSource = damageBase != null ? "Skylark authored damage atlas" : "Skylark base atlas GPU fallback";
                if (damageBase == null) damageBase = FallbackDamage(color);
                nativeSkin.SetTexture("_Basecolor", color);
                nativeSkin.SetTexture("_Normal", normal);
                nativeSkin.SetTexture("_Metallic", metallic);
                nativeSkin.SetTexture("_AO", ao);
                nativeSkin.SetTexture("_BasecolorDmg", damageBase);
                nativeSkin.SetTexture("_NormalDmg", damageNormal);
                nativeSkin.SetTexture("_Livery", color);
                nativeSkin.SetFloat("_HitPoints", 100f);
            }
            foreach (Renderer renderer in skin) renderer.sharedMaterial = nativeSkin;

            foreach (string name in new[] { "Strobe_Top", "Strobe_Bottom", "GunGlow" })
                if (nodes.TryGetValue(name, out Transform strobe) && strobe.TryGetComponent(out Renderer lens)
                    && lens.sharedMaterial != null && lens.sharedMaterial.name.StartsWith(SkinName, StringComparison.Ordinal))
                    lens.sharedMaterial = nativeSkin;
            foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
            {
                Renderer[] owned = skin.Where(r => r.GetComponentInParent<UnitPart>(true) == part).ToArray();
                part.damageMaterial = new DamageMaterial
                {
                    threshold = 100f, renderers = owned.ToList(), indices = new byte[owned.Length]
                };
                SkylarkPartMaterials cleanup = part.gameObject.AddComponent<SkylarkPartMaterials>();
                cleanup.Configure(owned);
            }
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
                material.SetFloat("_HitPoints", part.hitPoints);
                owned.Add(material);
            }
        }

        internal void SyncHitPoints(float hp)
        {
            foreach (Material material in owned)
                if (material != null) material.SetFloat("_HitPoints", hp);
        }

        private void OnDestroy()
        {
            foreach (Material material in owned) if (material != null) Object.Destroy(material);
            owned.Clear();
        }
    }

    [HarmonyPatch]
    internal static class SkylarkLiveryPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(UnitPart), nameof(UnitPart.SetLivery));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(UnitPart __instance)
        {
            try
            {
                return __instance == null || __instance.GetComponent<SkylarkPartMaterials>() == null;
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkLiveryPatch), error);
                return true;
            }
        }
    }
}
