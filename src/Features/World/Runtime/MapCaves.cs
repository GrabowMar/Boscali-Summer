using System;
using System.Globalization;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>A map's caves (Hollin): their rock comes in a bundle of its own beside the map's, the prefab "Caves", already in its place, with its light baked in.</summary>
internal static class MapCaves
{
    /// <summary>The map's cave bundle, or null for a map without caves. BuildCaveBundle.cs refuses to build a bigger one.</summary>
    public static AssetBundle Rock(string mapId) => AssetStore.Bundle(MapCatalog.Prefix + mapId + ".caves.bundle", 96 * 1024 * 1024);

    public static void Attach(Transform root, string mapId)
    {
        AssetBundle bundle = Rock(mapId);
        GameObject prefab = bundle != null ? bundle.LoadAsset<GameObject>("Caves") : null;
        TextAsset ways = prefab != null ? bundle.LoadAsset<TextAsset>("ways") : null;
        if (ways == null) return;
        GameObject caves = UnityEngine.Object.Instantiate(prefab, root, false);
        caves.name = "Caves";
        foreach (Transform part in caves.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        caves.AddComponent<CaveView>().Read(ways.text);
        MapCatalog.Log?.LogInfo("[Maps] caves attached: " + caves.transform.childCount + " parts");
    }
}

/// <summary>What the caves cost and how they look to each camera: from outside only the rock near an opening is drawn, inside only what is near enough to be seen, and
/// while a camera renders from deep inside, the sun, the sky's light, the clouds and the fog are out. This client only.</summary>
internal sealed class CaveView : MonoBehaviour
{
    private const int Fields = 6;                                   // a point of the way: x, floor, z, width, height (0 in the open), daylight 0..1
    private const float Seen = 4500f, Close = 700f, FromOutside = 9000f, Step = 40f;
    private static readonly int From = Shader.PropertyToID("_BS_CaveFrom"), Sky = Shader.PropertyToID("_BS_CaveSky"),
        Sun = Shader.PropertyToID("_BS_CaveSun"), Lamp = Shader.PropertyToID("_BS_CaveLamp");
    private readonly CameraDark dark = new CameraDark();
    private float[] ways = Array.Empty<float>(), open = Array.Empty<float>();
    private Renderer[] parts;
    private Vector3[] middle;
    private float[] reach;
    private bool[] near, mouth, always;
    private Vector3 last = new Vector3(float.NaN, 0f, 0f);

    internal void Read(string text)
    {
        ways = Array.ConvertAll(text.Split(' '), v => float.Parse(v, CultureInfo.InvariantCulture));
        open = new float[ways.Length / Fields];
        for (int n = 0; n < open.Length; n++)
        {
            open[n] = float.MaxValue;
            for (int k = 0; k < open.Length; k++)
                if (ways[k * Fields + 4] <= 0f) open[n] = Mathf.Min(open[n], (Point(n) - Point(k)).magnitude);
        }
    }

    private Vector3 Point(int n) => new Vector3(ways[n * Fields], ways[n * Fields + 1], ways[n * Fields + 2]);

    private void OnEnable()
    {
        int n = transform.childCount;
        parts = new Renderer[n];
        middle = new Vector3[n];
        reach = new float[n];
        near = new bool[n];
        mouth = new bool[n];
        always = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Transform part = transform.GetChild(i);
            parts[i] = part.GetComponent<Renderer>();
            Bounds size = part.GetComponent<MeshFilter>().sharedMesh.bounds;
            middle[i] = part.localPosition + size.center;
            reach[i] = size.extents.magnitude;
            near[i] = part.name.EndsWith("near", StringComparison.Ordinal);
            mouth[i] = part.name.StartsWith("mouth", StringComparison.Ordinal);
            always[i] = part.name.EndsWith("outside", StringComparison.Ordinal);
        }
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
        WeatherState.AddCameraExclusion(Sheltered);
    }

    private void OnDisable()
    {
        WeatherState.RemoveCameraExclusion(Sheltered);
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        dark.Restore();
    }

    private void LateUpdate()
    {
        Camera view = WorldEffectCamera.Main;
        if (view == null) return;
        Vector3 at = transform.InverseTransformPoint(view.transform.position);
        if ((at - last).sqrMagnitude < Step * Step) return;         // NaN at first: never true, so the first frame goes through
        last = at;
        bool inside = Deep(at, out _) > 0f;
        for (int i = 0; i < parts.Length; i++)
        {
            float gap = (middle[i] - at).magnitude - reach[i] - Step;
            bool shown = always[i] || (near[i] ? gap < Close && (inside || mouth[i]) : inside ? gap < Seen : mouth[i] && gap < FromOutside);
            if (parts[i].enabled != shown) parts[i].enabled = shown;
        }
    }

    /// <summary>0 in the open, rising to 1 half a kilometre in from the nearest opening; `day` is the daylight that reaches the place.</summary>
    private float Deep(Vector3 at, out float day)
    {
        float best = 0f, deep = 0f;
        day = 1f;
        for (int n = 0, k = 0; n < open.Length; n++, k += Fields)
        {
            float high = ways[k + 4], up = at.y - ways[k + 1];
            if (high <= 0f || up < -30f || up > high + 40f) continue;
            float x = at.x - ways[k], z = at.z - ways[k + 2], within = Mathf.Max(ways[k + 3] * .5f, 90f) + 30f, room = 1f - (x * x + z * z) / (within * within);
            if (room <= best) continue;
            best = room;
            day = ways[k + 5];
            deep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 500f, open[n]));
        }
        return best > 0f ? Mathf.Max(deep, .001f) : 0f;
    }

    // Far enough in that cloud would only be drawn over the walls.
    private bool Sheltered(Camera view) => Deep(transform.InverseTransformPoint(view.transform.position), out _) > .15f;

    // Around one camera's rendering, not per frame: the game and the weather keep writing these, each from what it last read.
    private void Begin(ScriptableRenderContext context, Camera view)
    {
        dark.Restore();
        LevelInfo level = LevelInfo.i;
        if (level == null) return;
        float within = Deep(transform.InverseTransformPoint(view.transform.position), out float day);
        Vector3 middleOfMap = transform.position;
        Color sky = RenderSettings.ambientSkyColor * RenderSettings.ambientIntensity, sun = Color.black;
        if (level.sun != null) sun = level.sun.color * (level.sun.intensity * Mathf.Clamp01(-level.sun.transform.forward.y * 1.6f));
        Shader.SetGlobalVector(From, new Vector4(middleOfMap.x, middleOfMap.y, middleOfMap.z, within));
        Shader.SetGlobalVector(Sky, sky);
        Shader.SetGlobalVector(Sun, sun);
        Shader.SetGlobalVector(Lamp, new Vector4(1f, .78f, .52f, 0f));
        if (within <= .001f) return;
        // What flies in here is lit by what lights the rock: a little lamp light, and the daylight that reaches the place.
        Color lit = sky * (day * .8f) + new Color(.10f, .085f, .065f);
        dark.Apply(level, within, within > .15f, lit, lit * .7f, lit * .45f, Mathf.Lerp(.1f, .6f, day), 3e-5f, lit * .25f);
    }

    private void End(ScriptableRenderContext context, Camera view) => dark.Restore();
}

/// <summary>Takes the sun, the sky's light, the clouds and the fog away while one camera renders from under ground, and puts them back.</summary>
internal sealed class CameraDark
{
    private bool dimmed, sunOn, clouds;
    private float sun, moon, ambient, reflection, fog;
    private Color sky, equator, ground, fogColour;

    internal void Apply(LevelInfo level, float dark, bool noClouds, Color skyTo, Color equatorTo, Color groundTo, float reflectionTo, float fogTo, Color fogColourTo)
    {
        dimmed = true;
        clouds = level.useVolumetricClouds;
        if (noClouds) level.useVolumetricClouds = false;
        sunOn = level.sun != null;
        if (sunOn) { sun = level.sun.intensity; level.sun.intensity = sun * (1f - dark); }
        if (level.moon != null) { moon = level.moon.intensity; level.moon.intensity = moon * (1f - dark); }
        sky = RenderSettings.ambientSkyColor; equator = RenderSettings.ambientEquatorColor; ground = RenderSettings.ambientGroundColor;
        ambient = RenderSettings.ambientIntensity; reflection = RenderSettings.reflectionIntensity;
        fog = RenderSettings.fogDensity; fogColour = RenderSettings.fogColor;
        RenderSettings.ambientSkyColor = Color.Lerp(sky, skyTo, dark);
        RenderSettings.ambientEquatorColor = Color.Lerp(equator, equatorTo, dark);
        RenderSettings.ambientGroundColor = Color.Lerp(ground, groundTo, dark);
        RenderSettings.ambientIntensity = Mathf.Lerp(ambient, 1f, dark);
        RenderSettings.reflectionIntensity = Mathf.Lerp(reflection, reflectionTo, dark);
        RenderSettings.fogDensity = Mathf.Lerp(fog, fogTo, dark);
        RenderSettings.fogColor = Color.Lerp(fogColour, fogColourTo, dark);
    }

    internal void Restore()
    {
        if (!dimmed) return;
        dimmed = false;
        LevelInfo level = LevelInfo.i;
        if (level != null) level.useVolumetricClouds = clouds;
        if (level != null && sunOn && level.sun != null) level.sun.intensity = sun;
        if (level != null && level.moon != null) level.moon.intensity = moon;
        RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = equator; RenderSettings.ambientGroundColor = ground;
        RenderSettings.ambientIntensity = ambient; RenderSettings.reflectionIntensity = reflection;
        RenderSettings.fogDensity = fog; RenderSettings.fogColor = fogColour;
    }
}
