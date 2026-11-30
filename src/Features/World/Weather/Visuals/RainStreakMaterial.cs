using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal static class RainStreakMaterial
    {
        internal static Texture2D CreateTexture()
        {
            const int width = 8, height = 32;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = "ProceduralRainStreak",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = y / (float)(height - 1);
                float alpha = Mathf.Max(0f, Mathf.Sin(v * Mathf.PI));
                alpha = Mathf.Pow(alpha, 1.3f);
                byte a = (byte)(alpha * 255f);

                for (int x = 0; x < width; x++)
                {
                    float crossFade = Mathf.Max(0f, Mathf.Sin(x / (float)(width - 1) * Mathf.PI));
                    byte finalA = (byte)(a * crossFade);
                    pixels[y * width + x] = new Color32(240, 248, 255, finalA);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        internal static Texture2D CreateFlakeTexture()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "ProceduralSnowFlake",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    // A faint six-lobed edge so a close flake reads as a crystal, not a dot.
                    float r = Mathf.Sqrt(dx * dx + dy * dy) * (1f - 0.15f * Mathf.Cos(6f * Mathf.Atan2(dy, dx)));
                    float t = Mathf.Clamp01((1f - r) / 0.8f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(t * t * (3f - 2f * t) * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        internal static Material CreateMaterial(Texture2D tex, bool additive = false, bool cameraFade = true)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            if (shader == null || !shader.isSupported) return null;

            var mat = new Material(shader) { name = "ProceduralRainStreakMat" };
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;

            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend",
                (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

            if (shader.name == "Particles/Standard Unlit") mat.EnableKeyword("_ALPHABLEND_ON");
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            if (mat.HasProperty("_CameraFadingEnabled")) mat.SetFloat("_CameraFadingEnabled", cameraFade ? 1f : 0f);
            if (mat.HasProperty("_CameraNearFadeDistance")) mat.SetFloat("_CameraNearFadeDistance", 0.7f);
            if (mat.HasProperty("_CameraFarFadeDistance")) mat.SetFloat("_CameraFarFadeDistance", 2.5f);
            if (mat.HasProperty("_CameraFadeParams")) mat.SetVector("_CameraFadeParams", new Vector4(0.7f, 1f / 1.8f, 0f, 0f));
            if (cameraFade) mat.EnableKeyword("_FADING_ON");

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            return mat;
        }
    }
}
