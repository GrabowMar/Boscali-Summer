using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// Night over the North Pole for the pilot who is there, and nobody else: the level's sun and moon are switched off under a
// painted sky of stars with a moon, aurora curtains ripple overhead, a cold moonlight casts the shadows and a grade with
// film grain takes the colour down. LevelInfo rewrites the lighting every frame and ChristmasNightPatch lays this over it
// right after, so leaving only has to switch the level's lights back on and restore the fog switch.
internal static class NorthPoleNight
{
    private const float SkyRadius = 4500f;
    private static readonly Color Horizon = new Color(.115f, .155f, .225f), Zenith = new Color(.012f, .02f, .046f);
    internal static readonly Vector3 MoonAt = new Vector3(-.42f, .5f, .76f).normalized; // toward the moon, root space: over the arena
    // Ambient sky, equator, ground: moonlit snow outside; inside the workshop a dim lamp-warm fill, so the hall reads even
    // with the game's Max Lights option at None (no point lights at all).
    private static readonly Color[] Outdoor = { new Color(.15f, .175f, .225f), new Color(.11f, .13f, .17f), new Color(.075f, .085f, .105f) };
    private static readonly Color[] Indoor = { new Color(.27f, .21f, .165f), new Color(.23f, .18f, .135f), new Color(.14f, .11f, .085f) };

    private sealed class Curtain
    {
        internal Mesh Mesh;
        internal Vector3[] Base, Out, Along, Across;
        internal Color32[] Colors;
        internal float Seed;
    }

    private static readonly List<Curtain> curtains = new List<Curtain>();
    private static readonly List<Object> owned = new List<Object>();
    private static Transform root, sky;
    private static Light moonlight;
    private static VolumeProfile profile;
    private static Material aurora;
    private static LevelInfo darkened;
    private static bool fogSaved, savedFog;
    private static float indoor;
    private static FogMode savedFogMode;
    private static int fogScene;

    internal static void Build(Transform parent)
    {
        Clear();
        root = parent;
        // Unfogged: the sky and the aurora sit far past where the night fog closes in.
        Shader flat = FirstShader("Sprites/Default", "UI/Default", "Universal Render Pipeline/Particles/Unlit");

        var light = new GameObject("North Pole Moonlight");
        light.transform.SetParent(root, false);
        light.transform.localRotation = Quaternion.LookRotation(-MoonAt, Vector3.up);
        moonlight = light.AddComponent<Light>();
        moonlight.type = LightType.Directional;
        moonlight.color = new Color(.78f, .86f, 1f);
        moonlight.intensity = .8f;
        moonlight.shadows = LightShadows.Soft;
        moonlight.shadowStrength = .8f;

        var dome = new GameObject("North Pole Sky", typeof(MeshFilter), typeof(MeshRenderer));
        dome.transform.SetParent(root, false);
        sky = dome.transform;
        dome.GetComponent<MeshFilter>().sharedMesh = Own(Dome(SkyRadius, 64, 32));
        var skyMaterial = Own(new Material(flat) { name = "North Pole Sky", renderQueue = 2501 });
        skyMaterial.mainTexture = Own(Paint(2048, 1024));
        Quiet(dome.GetComponent<MeshRenderer>(), skyMaterial);

        aurora = Own(new Material(flat) { name = "North Pole Aurora", renderQueue = 2502 });
        aurora.mainTexture = Own(Rays(256, 64));
        curtains.Add(Hang(-35f, 95f, 3000f, 1300f, 2900f, 1.3f));
        curtains.Add(Hang(40f, 70f, 2600f, 1500f, 3100f, 4.1f));
        curtains.Add(Hang(150f, 80f, 3200f, 1200f, 2600f, 7.7f));

        BuildGrade();
    }

    internal static void Frame(float now)
    {
        if (root == null) return;
        Camera cam = WorldEffectCamera.Main;
        if (sky != null && cam != null) sky.position = cam.transform.position; // stars at infinity: no parallax while walking
        bool inHall = cam != null && NorthPoleWorkshop.InHall(root.InverseTransformPoint(cam.transform.position));
        indoor = Mathf.MoveTowards(indoor, inHall ? 1f : 0f, Time.deltaTime * 2.5f);
        foreach (Curtain c in curtains)
        {
            int columns = c.Along.Length;
            for (int i = 0; i < columns; i++)
            {
                float f = i / (float)(columns - 1);
                float sway = Mathf.Sin(i * .21f + now * .17f + c.Seed) * 140f + Mathf.Sin(i * .77f - now * .31f + c.Seed * 2f) * 45f;
                float fold = Mathf.Sin(i * .43f - now * .23f + c.Seed * 3f) * 120f;
                Vector3 push = c.Along[i] * sway + c.Across[i] * fold;
                c.Out[i * 2] = c.Base[i * 2] + push;
                c.Out[i * 2 + 1] = c.Base[i * 2 + 1] + push * 1.4f + Vector3.up * (Mathf.Sin(i * .5f + now * .6f + c.Seed) * 110f);
                float glow = Mathf.Clamp01(.5f + .5f * Mathf.Sin(i * .17f + now * .29f + c.Seed * 5f)) * Edge(f);
                c.Colors[i * 2] = new Color32(70, 255, 150, (byte)(glow * 190f));
                c.Colors[i * 2 + 1] = new Color32(150, 80, 255, (byte)(glow * 70f));
            }
            c.Mesh.SetVertices(c.Out);
            c.Mesh.SetColors(c.Colors);
        }
        if (aurora != null) aurora.mainTextureOffset = new Vector2(now * .011f, 0f);
    }

    internal static void Apply(LevelInfo level)
    {
        if (moonlight == null || level == null) return;
        darkened = level;
        if (level.sun != null) level.sun.enabled = false;
        if (level.moon != null) level.moon.enabled = false;
        RenderSettings.ambientSkyColor = Color.Lerp(Outdoor[0], Indoor[0], indoor);
        RenderSettings.ambientEquatorColor = Color.Lerp(Outdoor[1], Indoor[1], indoor);
        RenderSettings.ambientGroundColor = Color.Lerp(Outdoor[2], Indoor[2], indoor);
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.reflectionIntensity = .15f;
        if (!fogSaved)
        {
            fogSaved = true;
            fogScene = SceneManager.GetActiveScene().handle;
            savedFog = RenderSettings.fog;
            savedFogMode = RenderSettings.fogMode;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = Horizon;
        RenderSettings.fogDensity = .0013f;
    }

    internal static void Clear()
    {
        if (darkened != null)
        {
            if (darkened.sun != null) darkened.sun.enabled = true;
            if (darkened.moon != null) darkened.moon.enabled = true;
        }
        darkened = null;
        if (fogSaved)
        {
            fogSaved = false;
            if (fogScene == SceneManager.GetActiveScene().handle)
            {
                RenderSettings.fog = savedFog;
                RenderSettings.fogMode = savedFogMode;
            }
        }
        if (profile != null)
        {
            foreach (VolumeComponent component in profile.components) if (component != null) Object.Destroy(component);
            Object.Destroy(profile);
        }
        profile = null;
        foreach (Object o in owned) if (o != null) Object.Destroy(o);
        owned.Clear();
        curtains.Clear();
        indoor = 0f;
        root = sky = null;
        moonlight = null;
        aurora = null;
    }

    private static T Own<T>(T thing) where T : Object
    {
        owned.Add(thing);
        return thing;
    }

    private static Shader FirstShader(params string[] names)
    {
        foreach (string name in names)
        {
            Shader shader = Shader.Find(name);
            if (shader != null && shader.isSupported) return shader;
        }
        return Shader.Find("Universal Render Pipeline/Unlit");
    }

    private static void Quiet(MeshRenderer renderer, Material material)
    {
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private static void BuildGrade()
    {
        Volume native = LevelInfo.i != null ? LevelInfo.i.PostProcessing : null;
        var holder = new GameObject("North Pole Grade");
        holder.transform.SetParent(root, false);
        if (native != null) holder.layer = native.gameObject.layer;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.hideFlags = HideFlags.DontSave;
        ColorAdjustments color = profile.Add<ColorAdjustments>();
        color.colorFilter.Override(new Color(.96f, .99f, 1.05f));
        color.contrast.Override(14f);
        color.saturation.Override(-12f);
        Vignette vignette = profile.Add<Vignette>();
        vignette.color.Override(new Color(.01f, .015f, .04f));
        vignette.intensity.Override(.34f);
        vignette.smoothness.Override(.5f);
        FilmGrain grain = profile.Add<FilmGrain>();
        grain.type.Override(FilmGrainLookup.Medium3);
        grain.intensity.Override(.42f);
        grain.response.Override(.7f);
        Bloom bloom = profile.Add<Bloom>();
        bloom.intensity.Override(.9f);
        bloom.threshold.Override(.85f);
        bloom.scatter.Override(.65f);
        ChromaticAberration fringe = profile.Add<ChromaticAberration>();
        fringe.intensity.Override(.12f);
        Volume volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 2f;
        volume.weight = 1f;
        volume.sharedProfile = profile;
    }

    // One aurora curtain on an arc around the pocket: bearing and span in degrees, base and crest heights in metres.
    private static Curtain Hang(float bearing, float span, float distance, float bottom, float top, float seed)
    {
        const int columns = 56;
        var c = new Curtain
        {
            Seed = seed, Base = new Vector3[columns * 2], Out = new Vector3[columns * 2], Along = new Vector3[columns], Across = new Vector3[columns],
            Colors = new Color32[columns * 2]
        };
        var uv = new Vector2[columns * 2];
        var triangles = new int[(columns - 1) * 6];
        for (int i = 0; i < columns; i++)
        {
            float f = i / (float)(columns - 1);
            float a = (bearing + (f - .5f) * span) * Mathf.Deg2Rad;
            Vector3 out_ = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            float d = distance * (1f + .1f * Mathf.Sin(f * 5.3f + seed));
            float crest = top + (Mathf.PerlinNoise(f * 3.7f, seed) - .5f) * 800f;
            c.Base[i * 2] = out_ * d + Vector3.up * bottom;
            c.Base[i * 2 + 1] = out_ * (d * 1.05f) + Vector3.up * crest;
            c.Along[i] = new Vector3(out_.z, 0f, -out_.x);
            c.Across[i] = out_;
            uv[i * 2] = new Vector2(f * 7f, 0f);
            uv[i * 2 + 1] = new Vector2(f * 7f, 1f);
        }
        for (int i = 0; i < columns - 1; i++)
        {
            int k = i * 6, v = i * 2;
            triangles[k] = v; triangles[k + 1] = v + 1; triangles[k + 2] = v + 2;
            triangles[k + 3] = v + 2; triangles[k + 4] = v + 1; triangles[k + 5] = v + 3;
        }
        System.Array.Copy(c.Base, c.Out, c.Base.Length);
        var mesh = new Mesh { name = "North Pole Aurora" };
        mesh.MarkDynamic();
        mesh.SetVertices(c.Out);
        mesh.SetUVs(0, uv);
        mesh.SetColors(c.Colors);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.up * top * .5f, new Vector3(distance * 2.8f, top * 2.5f, distance * 2.8f)); // fixed: the ripples never leave it
        c.Mesh = Own(mesh);
        var go = new GameObject("North Pole Aurora", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(root, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        Quiet(go.GetComponent<MeshRenderer>(), aurora);
        return c;
    }

    private static float Edge(float f) => Mathf.SmoothStep(0f, 1f, f / .15f) * Mathf.SmoothStep(0f, 1f, (1f - f) / .15f);

    private static Vector3 Direction(float lon, float elevation) =>
        new Vector3(Mathf.Cos(elevation) * Mathf.Sin(lon), Mathf.Sin(elevation), Mathf.Cos(elevation) * Mathf.Cos(lon));

    // UV sphere around the camera: u is longitude from +z toward +x, v elevation from the nadir; the painted sky uses the same.
    private static Mesh Dome(float radius, int slices, int stacks)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var colors = new List<Color32>();
        var triangles = new List<int>();
        for (int j = 0; j <= stacks; j++)
        {
            float v = j / (float)stacks, elevation = (v - .5f) * Mathf.PI;
            for (int i = 0; i <= slices; i++)
            {
                float u = i / (float)slices;
                vertices.Add(Direction(u * Mathf.PI * 2f, elevation) * radius);
                uv.Add(new Vector2(u, v));
                colors.Add(new Color32(255, 255, 255, 255));
            }
        }
        for (int j = 0; j < stacks; j++)
            for (int i = 0; i < slices; i++)
            {
                int a = j * (slices + 1) + i, b = a + slices + 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
            }
        var mesh = new Mesh { name = "North Pole Sky" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * radius * 2f);
        return mesh;
    }

    // The night sky as an equirectangular picture: gradient, a faint Milky Way, stars thinning to the horizon, the moon.
    private static Texture2D Paint(int w, int h)
    {
        var px = new Color32[w * h]; // 8 MB at 2048 x 1024; float colours would be 32
        var sinLon = new float[w];
        var cosLon = new float[w];
        for (int x = 0; x < w; x++)
        {
            float lon = (x + .5f) / w * Mathf.PI * 2f;
            sinLon[x] = Mathf.Sin(lon);
            cosLon[x] = Mathf.Cos(lon);
        }
        Vector3 band = new Vector3(.35f, .62f, -.7f).normalized;
        for (int y = 0; y < h; y++)
        {
            float e = ((y + .5f) / h - .5f) * Mathf.PI, se = Mathf.Sin(e), ce = Mathf.Cos(e);
            Color row = se <= 0f ? Horizon * Mathf.Max(.35f, 1f + se * 1.5f) : Color.Lerp(Horizon, Zenith, Mathf.Pow(se, .42f));
            row += new Color(.02f, .05f, .055f) * Mathf.Exp(-Mathf.Abs(se) * 14f);
            for (int x = 0; x < w; x++)
            {
                Color c = row;
                float across = ce * sinLon[x] * band.x + se * band.y + ce * cosLon[x] * band.z;
                float k = across * across * 30f;
                if (k < 6f && se > 0f)
                {
                    float milky = Mathf.Exp(-k) * (.35f + .65f * Mathf.PerlinNoise(x * .021f, y * .021f)) * .04f * Mathf.Clamp01(se * 4f);
                    c += new Color(milky * .8f, milky * .86f, milky);
                }
                px[y * w + x] = c;
            }
        }


        var rng = new System.Random(1224);
        for (int i = 0; i < 6000; i++)
        {
            float z = (float)rng.NextDouble(), lon = (float)rng.NextDouble() * Mathf.PI * 2f;
            if (z < .04f) continue;
            float e = Mathf.Asin(z), m = Mathf.Pow((float)rng.NextDouble(), 7f);
            float bright = (.16f + m * 1.1f) * Mathf.SmoothStep(0f, 1f, (z - .04f) / .3f);
            Color tint = Color.Lerp(new Color(1f, .87f, .72f), new Color(.76f, .86f, 1f), (float)rng.NextDouble()) * bright;
            int x = Mathf.Clamp((int)(lon / (Mathf.PI * 2f) * w), 0, w - 1), y = Mathf.Clamp((int)((e / Mathf.PI + .5f) * h), 0, h - 1);
            Add(px, y * w + x, tint);
            if (m <= .3f) continue;
            Color glow = tint * .3f;
            Add(px, y * w + (x + 1) % w, glow);
            Add(px, y * w + (x + w - 1) % w, glow);
            if (y + 1 < h) Add(px, (y + 1) * w + x, glow);
            if (y > 0) Add(px, (y - 1) * w + x, glow);
        }

        // The moon, drawn large, with a halo, where the moonlight comes from.
        float moonE = Mathf.Asin(MoonAt.y), moonLon = Mathf.Atan2(MoonAt.x, MoonAt.z);
        const float disc = 1.8f * Mathf.Deg2Rad, halo = 11f * Mathf.Deg2Rad;
        int y0 = Mathf.Max(0, (int)(((moonE - halo) / Mathf.PI + .5f) * h)), y1 = Mathf.Min(h - 1, (int)(((moonE + halo) / Mathf.PI + .5f) * h) + 1);
        for (int y = y0; y <= y1; y++)
        {
            float e = ((y + .5f) / h - .5f) * Mathf.PI;
            float spread = halo / Mathf.Max(Mathf.Cos(e), .1f);
            int x0 = (int)((moonLon - spread) / (Mathf.PI * 2f) * w) - 1, x1 = (int)((moonLon + spread) / (Mathf.PI * 2f) * w) + 1;
            for (int xi = x0; xi <= x1; xi++)
            {
                int x = ((xi % w) + w) % w;
                float lon = (x + .5f) / w * Mathf.PI * 2f;
                float angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(Direction(lon, e), MoonAt), -1f, 1f));
                Color add = new Color(.16f, .2f, .3f) * (Mathf.Exp(-angle / halo * angle / halo * 4f) * .55f);
                float inside = Mathf.SmoothStep(0f, 1f, (disc - angle) / (disc * .08f));
                if (inside > 0f)
                {
                    float limb = Mathf.Sqrt(Mathf.Max(0f, 1f - angle / disc * (angle / disc)));
                    float maria = Mathf.PerlinNoise(xi * .31f + 5f, y * .31f + 9f);
                    add += new Color(.95f, .94f, .87f) * ((.72f + .28f * limb) * (.8f + .2f * maria) * inside);
                }
                Add(px, y * w + x, add);
            }
        }

        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
            { name = "North Pole Sky", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        texture.SetPixels32(px);
        texture.Apply(false, true);
        return texture;
    }

    private static void Add(Color32[] px, int i, Color add)
    {
        Color32 c = px[i];
        px[i] = new Color32((byte)Mathf.Min(255f, c.r + add.r * 255f), (byte)Mathf.Min(255f, c.g + add.g * 255f), (byte)Mathf.Min(255f, c.b + add.b * 255f), 255);
    }

    // Aurora rays: bright streaks across u, a sharp lower edge fading up v.
    private static Texture2D Rays(int w, int h)
    {
        var px = new Color32[w * h];
        var ray = new float[w];
        for (int x = 0; x < w; x++)
        {
            float t = x / (float)w * Mathf.PI * 2f;
            float r = .5f + .25f * Mathf.Sin(t * 3f + 1.1f) + .15f * Mathf.Sin(t * 11f + 2.3f) + .1f * Mathf.Sin(t * 29f + .4f) + .06f * Mathf.Sin(t * 53f + 4.2f);
            ray[x] = Mathf.Pow(Mathf.Clamp01(r), 1.6f);
        }
        for (int y = 0; y < h; y++)
        {
            float v = y / (float)(h - 1);
            float profile = Mathf.SmoothStep(0f, 1f, v / .06f) * Mathf.Exp(-v * 2.4f);
            for (int x = 0; x < w; x++) px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(ray[x] * profile * 1.4f) * 255f));
        }
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, true)
            { name = "North Pole Aurora", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        texture.SetPixels32(px);
        texture.Apply(true, true);
        return texture;
    }
}
