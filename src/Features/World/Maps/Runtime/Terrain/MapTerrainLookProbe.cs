using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>
    /// R8.4.1 T4 measurements for the sim scenarios, never called by the game. The game's terrain look is a compiled shader
    /// graph, so it is measured as a black box: a flat quad facing up under the sun, drawn with a copy of the dressed ground
    /// material whose textures are swapped for solid colours (or a ramp, to read the detail tiling), rendered HDR and
    /// averaged. The same quad with URP Lit gives the lighting for a known albedo. Also reports the renderer's decal setup.
    /// </summary>
    internal static class MapTerrainLookProbe
    {
        // The renderer draws opaques of known layers only; the quad goes on the ground's own (the GPU terrain is paused).
        private static int Layer => PhysicsLayers.Statics;

        internal static void Donor(Dictionary<string, object> args, Dictionary<string, object> said, Func<string, string, string> text, Func<string, float, float> number)
        {
            MapEntry entry = MapCatalog.Loaded();
            Transform ground = entry?.Live != null ? entry.Live.transform.Find("Terrain") : null;
            Material dressed = ground != null ? ground.GetComponentsInChildren<Renderer>(true).Select(r => r.sharedMaterial)
                .FirstOrDefault(m => m != null && m.name.StartsWith("BoscaliMapTerrain", StringComparison.Ordinal)) : null;
            var made = new List<Object>();
            Texture2D Solid(string rgb, bool srgb)
            {
                float[] c = rgb.Split(' ').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, !srgb);
                var p = new Color32((byte)c[0], (byte)c[Math.Min(1, c.Length - 1)], (byte)c[Math.Min(2, c.Length - 1)], c.Length > 3 ? (byte)c[3] : (byte)255);
                t.SetPixels32(Enumerable.Repeat(p, 16).ToArray());
                t.Apply();
                made.Add(t);
                return t;
            }
            Texture2D Ramp()   // red rises along u, green along v, over one tile
            {
                var t = new Texture2D(256, 256, TextureFormat.RGBA32, true, false) { wrapMode = TextureWrapMode.Repeat };
                var p = new Color32[256 * 256];
                for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) p[y * 256 + x] = new Color32((byte)x, (byte)y, 64, 255);
                t.SetPixels32(p);
                t.Apply();
                made.Add(t);
                return t;
            }
            bool Has(string key) => args != null && args.ContainsKey(key);

            Material material;
            string mode = text("shader", "donor");
            if (mode == "lit")
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit == null) throw new InvalidOperationException("URP Lit is not in this build");
                material = new Material(lit);
                float[] c = text("macro", "128 128 128").Split(' ').Select(s => float.Parse(s, CultureInfo.InvariantCulture) / 255f).ToArray();
                material.SetColor("_BaseColor", new Color(c[0], c[1], c[2]));   // sRGB colour, as the inspector takes it
                material.SetFloat("_Smoothness", number("smooth", 0f));
                material.SetFloat("_Metallic", 0f);
            }
            else
            {
                if (dressed == null) throw new InvalidOperationException("no dressed ground material on the live map");
                material = new Material(dressed);
                if (Has("macro")) material.SetTexture("_macro_basecolor", Solid(text("macro", ""), true));
                string detail = text("detail", ""), slot = text("slot", ""), other = text("other", detail);
                bool flat = number("flat", 1f) > 0f;
                foreach (KeyValuePair<string, (string[] albedo, string[] normal)> s in MapGround.SkinSlots)
                {
                    string colour = s.Key == slot ? detail : other;
                    if (colour.Length > 0)
                        foreach (string id in s.Value.albedo)
                            material.SetTexture(MapGround.Sample + id + MapGround.SampleEnd, colour == "ramp" ? Ramp() : Solid(colour, true));
                    if (flat)
                        foreach (string id in s.Value.normal) material.SetTexture(MapGround.Sample + id + MapGround.SampleEnd, Texture2D.normalTexture);
                }
                if (flat) material.SetTexture("_macro_normal", Texture2D.normalTexture);
                foreach (string cover in new[] { "grass", "rock", "lush", "fields" })
                    if (Has(cover)) material.SetTexture("_splat_" + cover, Solid(text(cover, "0"), false));
                if (Has("ao")) material.SetTexture("_macro_ao", Solid(text("ao", "255"), false));
                if (Has("angle")) material.SetTexture(MapGround.Sample + MapGround.FieldsAngle + MapGround.SampleEnd, Solid(text("angle", "128"), false));
                if (Has("scale")) material.SetVector("_detail_scale", new Vector4(number("scale", 1f), number("scale", 1f), 0f, 0f));
            }
            made.Add(material);
            Texture blastBefore = Shader.GetGlobalTexture("_Global_BlastMap");
            if (Has("blast")) Shader.SetGlobalTexture("_Global_BlastMap", Solid(text("blast", "0"), false));

            var gpu = entry?.Live != null ? entry.Live.GetComponent<MapTerrain>() : null;
            bool gpuWas = gpu != null && gpu.enabled;
            if (gpu != null) gpu.enabled = false;
            float x = number("x", 0f), y = number("y", 5000f), z = number("z", 0f), size = number("size", 200f), dist = number("dist", 60f), fov = number("fov", 60f);
            int w = (int)number("w", 512f), h = w;
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.layer = Layer;
            quad.transform.SetPositionAndRotation(new GlobalPosition(x, y, z).ToLocalPosition(), Quaternion.Euler(90f + number("tilt", 0f), 0f, 0f));
            quad.transform.localScale = Vector3.one * size;
            quad.GetComponent<MeshRenderer>().sharedMaterial = material;
            quad.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            var go = new GameObject("TerrainLookProbeCamera");
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf);
            var read = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
            try
            {
                Camera camera = go.AddComponent<Camera>();
                if (Camera.main != null) camera.CopyFrom(Camera.main);
                camera.enabled = false;
                camera.allowHDR = true;
                camera.cullingMask = 1 << Layer;
                camera.layerCullDistances = new float[32];
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = rt;
                camera.fieldOfView = fov;
                camera.transform.SetPositionAndRotation(new GlobalPosition(x, y + dist, z).ToLocalPosition(), Quaternion.Euler(90f, number("heading", 0f), 0f));
                camera.Render();
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                RenderTexture.active = null;
                Color[] pixels = read.GetPixels();
                Color sum = Color.black;
                int n = 0;
                for (int j = h * 3 / 8; j < h * 5 / 8; j++)
                    for (int i = w * 3 / 8; i < w * 5 / 8; i++, n++) sum += pixels[j * w + i];
                said["r"] = sum.r / n;
                said["g"] = sum.g / n;
                said["b"] = sum.b / n;
                said["viewMetres"] = 2f * dist * Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
                // The ramp's period: count the wraps of red along the middle row and of green down the middle column.
                int Wraps(Func<int, float> at, int count)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int k = 0; k < count; k++) { lo = Math.Min(lo, at(k)); hi = Math.Max(hi, at(k)); }
                    int wraps = 0;
                    for (int k = 1; k < count; k++) if (at(k) < at(k - 1) - .4f * (hi - lo)) wraps++;
                    return wraps;
                }
                said["wrapsU"] = Wraps(k => pixels[(h / 2) * w + k].r, w);
                said["wrapsV"] = Wraps(k => pixels[k * w + w / 2].g, h);
                var png = new Texture2D(w, h, TextureFormat.RGBA32, false);
                png.SetPixels(pixels.Select(c => new Color(Mathf.Pow(Mathf.Clamp01(c.r), 1 / 2.2f), Mathf.Pow(Mathf.Clamp01(c.g), 1 / 2.2f), Mathf.Pow(Mathf.Clamp01(c.b), 1 / 2.2f), 1f)).ToArray());
                string folder = Path.Combine(BepInEx.Paths.GameRootPath, "terrain-probe");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, text("name", "donor") + ".png"), png.EncodeToPNG());
                Object.Destroy(png);
            }
            finally
            {
                Shader.SetGlobalTexture("_Global_BlastMap", blastBefore);
                if (gpu != null) gpu.enabled = gpuWas;
                // Now, not at the frame's end: the next probe of this frame puts its quad at the same place.
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(quad);
                rt.Release();
                Object.Destroy(rt);
                Object.Destroy(read);
                foreach (Object o in made) Object.Destroy(o);
            }
        }

        /// <summary>The URP renderer's features (decals: DBuffer or screen space, decal layers) and rendering mode.</summary>
        internal static void Renderer(Dictionary<string, object> said)
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) { said["urp"] = false; return; }
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var list = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", all)?.GetValue(asset) as ScriptableRendererData[];
            said["renderers"] = list?.Length ?? 0;
            said["lightLayers"] = asset.supportsLightLayers;
            int i = 0;
            foreach (ScriptableRendererData data in list ?? new ScriptableRendererData[0])
            {
                if (data == null) continue;
                string r = "r" + i++ + "_";
                said[r + "type"] = data.GetType().Name;
                said[r + "mode"] = Dump(data.GetType().GetField("m_RenderingMode", all)?.GetValue(data));
                said[r + "depthPriming"] = Dump(data.GetType().GetField("m_DepthPrimingMode", all)?.GetValue(data));
                said[r + "features"] = string.Join("; ", data.rendererFeatures.Where(f => f != null).Select(f => f.GetType().Name + (f.isActive ? "" : " (off)") +
                    (f.GetType().Name == "DecalRendererFeature" ?" " + Dump(f.GetType().GetField("m_Settings", all)?.GetValue(f)) : "")));
            }
        }

        private static string Dump(object value)
        {
            if (value == null) return "null";
            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string) return value.ToString();
            return "{" + string.Join(", ", type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(f => f.Name + "=" + Dump(f.GetValue(value)))) + "}";
        }

        /// <summary>A scorch decal (the game's own prefab) and a blast-map scar at map (x, z) on the ground the colliders see.</summary>
        internal static void Scorch(Dictionary<string, object> said, float x, float z, float size, float blast)
        {
            Vector3 top = new GlobalPosition(x, 9000f, z).ToLocalPosition();
            if (!Physics.Raycast(top, Vector3.down, out RaycastHit hit, 15000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                throw new InvalidOperationException("no ground under the scorch point");
            said["groundY"] = hit.point.y - Datum.LocalSeaY;
            if (size > 0f && GameAssets.i != null && GameAssets.i.scorchMarkDecal != null)
            {
                GameObject decal = Object.Instantiate(GameAssets.i.scorchMarkDecal, Datum.origin);
                var projector = decal.GetComponent<DecalProjector>();
                projector.size = new Vector3(size, size, size * .2f);
                decal.transform.SetPositionAndRotation(hit.point, Quaternion.LookRotation(-hit.normal));
                said["decal"] = projector.material != null ? projector.material.name + " layers " + projector.renderingLayerMask : "no material";
            }
            Camera main = Camera.main;
            if (main != null)   // where the scar lands on screen (pixels from the top left), for the before/after diff
            {
                Vector3 centre = main.WorldToScreenPoint(hit.point), edge = main.WorldToScreenPoint(hit.point + main.transform.right * size * .5f);
                said["screenX"] = centre.x;
                said["screenY"] = main.pixelHeight - centre.y;
                said["screenR"] = Vector2.Distance(centre, edge);
            }
            if (blast > 0f && NuclearOption.Effects.BlastManager.i != null)
                NuclearOption.Effects.BlastManager.i.AddBlast(new GlobalPosition(x, 0f, z), blast);
        }
    }
}
