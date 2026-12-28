using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Savra's air as three small pictures (Boscali/SkyAir): the light that gets through it, the light it throws back and forth, and what it
/// shows in every direction. The sky, the haze over land and sea and the planet below a high camera all take their colours from them.
/// They are drawn again only when something they show has changed. A fourth, tiny one comes back from the card: the haze's colours.
/// </summary>
internal sealed class SkyAir
{
    private const float Step = 0.004f;      // a change this small, as a share, does not show
    private const int Through = 0, Bounce = 1, View = 2, Haze = 3, HazeTurns = 32, HazeUps = 8;
    private static readonly int MixId = Shader.PropertyToID("_SkyAirMix");
    private static readonly int EyeId = Shader.PropertyToID("_SkyAirEye");
    private static readonly int SunId = Shader.PropertyToID("_SkyAirSun");
    private static readonly int MoonId = Shader.PropertyToID("_SkyAirMoon");
    private static readonly int AmberId = Shader.PropertyToID("_SkyAirAmber");
    private static readonly int SeaId = Shader.PropertyToID("_SkyAirSea");
    private static readonly (int Id, int Width, int Height)[] Sizes =
    {
        (Shader.PropertyToID("_SkyAirThroughTex"), 256, 64), (Shader.PropertyToID("_SkyAirBounceTex"), 32, 32),
        (Shader.PropertyToID("_SkyAirViewTex"), 256, 160),
    };

    internal struct Light
    {
        internal Vector4 Mix, Eye, Sun, Moon, Amber, Sea;     // as in SkyAir.hlsl
    }

    private readonly RenderTexture[] pictures = new RenderTexture[Sizes.Length];
    private readonly Vector3[] ways = new Vector3[HazeTurns * HazeUps], hazes = new Vector3[HazeTurns * HazeUps];
    private RenderTexture hazePicture;
    private Material material;
    private Light shown;
    private Vector3 darkest;
    private bool drawn, unread, asked, known;

    internal void Draw(Shader shader, in Light now)
    {
        if (material == null) material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        bool lost = !drawn;
        for (int i = 0; i < pictures.Length; i++)
        {
            RenderTexture picture = pictures[i];
            if (picture == null)
            {
                pictures[i] = picture = new RenderTexture(Sizes[i].Width, Sizes[i].Height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "Boscali Air " + i, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, useMipMap = false,
                    wrapModeU = i == View ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                };
            }
            if (!picture.IsCreated()) { picture.Create(); lost = true; }
        }
        bool air = lost || Differ(now.Mix, shown.Mix);
        if (air || Differ(now.Eye, shown.Eye) || Differ(now.Sun, shown.Sun) || Differ(now.Moon, shown.Moon) ||
            Differ(now.Amber, shown.Amber) || Differ(now.Sea, shown.Sea)) Redraw(in now, air);
        if (!unread || asked) return;
        unread = false;
        asked = true;
        AsyncGPUReadback.Request(hazePicture, 0, OnHaze);
    }

    private void Redraw(in Light now, bool air)
    {
        shown = now;
        drawn = true;
        Shader.SetGlobalVector(MixId, now.Mix);
        Shader.SetGlobalVector(EyeId, now.Eye);
        Shader.SetGlobalVector(SunId, now.Sun);
        Shader.SetGlobalVector(MoonId, now.Moon);
        Shader.SetGlobalVector(AmberId, now.Amber);
        Shader.SetGlobalVector(SeaId, now.Sea);
        RenderTexture before = RenderTexture.active;
        for (int i = air ? Through : View; i < pictures.Length; i++)
        {
            Graphics.Blit(null, pictures[i], material, i);
            Shader.SetGlobalTexture(Sizes[i].Id, pictures[i]);
        }
        if (SystemInfo.supportsAsyncGPUReadback)
        {
            if (hazePicture == null) hazePicture = new RenderTexture(HazeTurns, HazeUps, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                { name = "Boscali Air Haze", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            Graphics.Blit(null, hazePicture, material, Haze);
            unread = true;
        }
        RenderTexture.active = before;
    }

    private void OnHaze(AsyncGPUReadbackRequest request)
    {
        asked = false;
        if (request.hasError || !drawn) return;
        NativeArray<Color> data = request.GetData<Color>();
        if (data.Length < ways.Length) return;
        darkest = Vector3.positiveInfinity;
        for (int i = 0; i < ways.Length; i++)
        {
            float turn = (i % HazeTurns + 0.5f) / HazeTurns * 2f * Mathf.PI, up = data[i].a, flat = Mathf.Sqrt(Mathf.Max(0f, 1f - up * up));
            ways[i] = new Vector3(flat * Mathf.Sin(turn), up, flat * Mathf.Cos(turn));
            hazes[i] = new Vector3(data[i].r, data[i].g, data[i].b);
            darkest = Vector3.Min(darkest, hazes[i]);
        }
        known = true;
    }

    /// <summary>The darkest haze in this camera's view, colour by colour, linear. False until the first picture has come back.</summary>
    internal bool Darkest(Camera camera, out Vector3 haze)
    {
        haze = Vector3.positiveInfinity;
        if (!known) return false;
        float side = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float inView = Mathf.Cos(Mathf.Atan(side * Mathf.Sqrt(1f + camera.aspect * camera.aspect)) + 10f * Mathf.Deg2Rad);
        Vector3 ahead = camera.transform.forward;
        for (int i = 0; i < ways.Length; i++)
            if (Vector3.Dot(ways[i], ahead) >= inView) haze = Vector3.Min(haze, hazes[i]);
        if (float.IsInfinity(haze.x)) haze = darkest;       // looking straight up
        return true;
    }

    // By the largest number in it: a sun of light 24 and a direction of length 1 are judged each by its own size.
    private static bool Differ(Vector4 a, Vector4 b)
    {
        Vector4 gap = a - b;
        float place = Mathf.Max(Mathf.Abs(gap.x), Mathf.Max(Mathf.Abs(gap.y), Mathf.Abs(gap.z)));
        float size = Mathf.Max(Mathf.Abs(b.x), Mathf.Max(Mathf.Abs(b.y), Mathf.Abs(b.z)));
        return place > Step * 0.1f * size + 1e-6f || Mathf.Abs(gap.w) > Step * Mathf.Abs(b.w) + 1e-6f;
    }

    internal void Release()
    {
        for (int i = 0; i < pictures.Length; i++)
        {
            if (pictures[i] == null) continue;
            pictures[i].Release();
            Object.Destroy(pictures[i]);
            pictures[i] = null;
        }
        if (hazePicture != null) { hazePicture.Release(); Object.Destroy(hazePicture); }
        hazePicture = null;
        if (material != null) Object.Destroy(material);
        material = null;
        drawn = unread = known = false;
    }
}
