using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;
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
        TextAsset seen = prefab != null ? bundle.LoadAsset<TextAsset>("seen") : null;
        if (seen == null) return;
        GameObject caves = UnityEngine.Object.Instantiate(prefab, root, false);
        caves.name = "Caves";
        foreach (Transform part in caves.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        caves.AddComponent<CaveView>().Table = seen;
        MapCatalog.Log?.LogInfo("[Maps] caves attached: " + caves.transform.childCount + " parts");
    }
}

/// <summary>What the caves cost and how they look to each camera: only the rock it can see is drawn, nothing of the outside where no daylight shows, and while it
/// renders from deep inside, the sun, the sky's light, the clouds and the fog are out. This client only.</summary>
internal sealed class CaveView : MonoBehaviour
{
    private const float Close = 700f, FromOutside = 9000f, Step = 40f, Adapted = 5f, AdaptedSky = 10f;
    private static readonly int From = Shader.PropertyToID("_BS_CaveFrom"), Sky = Shader.PropertyToID("_BS_CaveSky"),
        Sun = Shader.PropertyToID("_BS_CaveSun"), Lamp = Shader.PropertyToID("_BS_CaveLamp"),
        Fill = Shader.PropertyToID("_BS_CaveFill"), Doors = Shader.PropertyToID("_BS_CaveDoors"), DoorCount = Shader.PropertyToID("_BS_CaveDoorCount"), LandLight = Shader.PropertyToID("_BS_LandLight");
    private static CaveView loaded;
    /// <summary>Off, all rock is drawn and all of the outside: what a test compares with.</summary>
    internal static bool Sparing = true;
    private readonly CameraDark dark = new CameraDark();
    private readonly Concealed outside = new Concealed(), sea = new Concealed();
    private readonly List<int> openings = new List<int>();
    /// <summary>A public field, so that the map in play, a copy of the template, has it too.</summary>
    public TextAsset Table;
    private CaveSight sight;
    private TerrainField field;
    private Renderer[][] parts;
    private Vector3[] middle;
    private float[] reach;
    private bool[] near, always;
    private int shown = -2;
    private bool shownSparing;
    private Vector3 shownAt;
    private Func<Renderer, bool> keepBuried;

    private void OnEnable()
    {
        keepBuried ??= KeepWhenBuried;
        sight ??= new CaveSight(Table.bytes);
        var doors = new Vector4[32];   // the size of MapCaves.shader's array
        int count = Mathf.Min(doors.Length, sight.Openings);
        for (int o = 0; o < count; o++)
        {
            var (x, y, z) = sight.Opening(o);
            doors[o] = new Vector4(x, y, z);
        }
        Shader.SetGlobalVectorArray(Doors, doors);
        Shader.SetGlobalFloat(DoorCount, count);
        int n = transform.childCount;
        parts = new Renderer[n][];
        middle = new Vector3[n];
        reach = new float[n];
        near = new bool[n];
        always = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Transform part = transform.GetChild(i);
            parts[i] = part.GetComponentsInChildren<Renderer>(true);
            Bounds size = part.GetComponent<MeshFilter>().sharedMesh.bounds;
            middle[i] = part.localPosition + size.center;
            reach[i] = size.extents.magnitude;
            near[i] = part.name == "near";
            always[i] = part.name == "outside";
        }
        loaded = this;
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
        WeatherState.AddCameraExclusion(Sheltered);
    }

    private void OnDisable()
    {
        if (loaded == this) loaded = null;
        WeatherState.RemoveCameraExclusion(Sheltered);
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        dark.Restore();
        Shader.SetGlobalVector(LandLight, Vector4.zero);
        outside.Show();
        sea.Show();
    }

    /// <summary>Whether a camera is where no daylight shows, nor any of `unless` (CaveSight's flags): then nothing of the outside need be drawn for it.</summary>
    internal static bool Buried(Camera view, int unless = 0)
    {
        if (loaded == null || view == null || !Sparing) return false;
        int cube = loaded.Cube(view.transform.position, out _, out _, out _);
        return cube >= 0 && !loaded.sight.Has(cube, CaveSight.Daylight | unless);
    }

    /// <summary>The cube of the caves a place in the scene is in, -1 outside; `depth` is 0 there and rises to 1 half a kilometre in from the nearest opening.</summary>
    private int Cube(Vector3 place, out Vector3 at, out float depth, out float day)
    {
        at = transform.InverseTransformPoint(place);
        depth = 0f;
        day = 1f;
        field ??= MapCatalog.Loaded()?.Field;
        // Under the ground is in a cave: there is no other way down there.
        if (sight == null || field == null || at.y >= field.Height(at.x, at.z)) return -1;
        return sight.At(at.x, at.y, at.z, out depth, out day);
    }

    private void Show(int cube, Vector3 at)
    {
        if (cube == shown && Sparing == shownSparing && (at - shownAt).sqrMagnitude < Step * Step) return;
        shown = cube;
        shownAt = at;
        shownSparing = Sparing;
        openings.Clear();
        for (int o = 0; cube < 0 && o < sight.Openings; o++)
            if (sight.Faces(o, at.x, at.y, at.z, FromOutside)) openings.Add(o);
        bool buried = Sparing && cube >= 0 && !sight.Has(cube, CaveSight.Daylight);
        for (int i = 0; i < parts.Length; i++)
        {
            bool on = always[i] ? !buried : cube < 0 ? Through(i) : !Sparing || sight.Sees(cube, i);
            if (on && near[i]) on = (middle[i] - at).magnitude - reach[i] - Step < Close;
            Renderer[] group = parts[i];
            if (group == null) continue;
            for (int r = 0; r < group.Length; r++)
            {
                Renderer renderer = group[r];
                if (renderer != null && renderer.forceRenderingOff == on) renderer.forceRenderingOff = !on;
            }
        }
        LevelInfo level = LevelInfo.i;
        if (buried) outside.Hide(transform.parent, transform, keepBuried); else outside.Show();
        if (buried && !sight.Has(cube, CaveSight.Sea) && level != null)
        {
            if (level.ocean != null) sea.Hide(level.ocean.transform, null);
            if (level.waterPlane != null) sea.Hide(level.waterPlane.transform, null);
        }
        else sea.Show();
    }

    private bool KeepWhenBuried(Renderer part)
    {
        Transform root = transform.parent;
        if (part == null || root == null) return false;
        Transform t = part.transform, sub = null;
        while (t != null && t.parent != root)
        {
            sub = t;
            t = t.parent;
        }
        if (t == null) return false;
        Vector3 mapPos = transform.InverseTransformPoint(part.bounds.center);
        float groundY = field != null ? field.Height(mapPos.x, mapPos.z) : float.NegativeInfinity;
        return CaveVisibilityFilter.KeepWhenBuried(t.name, sub != null ? sub.name : "", mapPos.y, groundY);
    }

    private bool Through(int part)
    {
        foreach (int o in openings) if (sight.SeenThrough(o, part)) return true;
        return false;
    }

    // Far enough in that cloud would only be drawn over the walls.
    private bool Sheltered(Camera view) => Cube(view.transform.position, out _, out float depth, out _) >= 0 && depth > .15f;

    // Around one camera's rendering, not per frame: the game and the weather keep writing these, each from what it last read.
    private void Begin(ScriptableRenderContext context, Camera view)
    {
        dark.Restore();
        LevelInfo level = LevelInfo.i;
        int cube = Cube(view.transform.position, out Vector3 at, out float within, out float day);
        if (sight != null && (view.cullingMask & (1 << PhysicsLayers.Statics)) != 0) Show(cube, at);
        if (level == null) return;
        Vector3 middleOfMap = transform.position;
        // Eyes get used to the dark: the deeper in, the brighter the sky's light and the lamps count. The sunbeams are bright as they are.
        float eyes = Mathf.Lerp(1f, Adapted, within);
        Color sky = RenderSettings.ambientSkyColor * (RenderSettings.ambientIntensity * Mathf.Lerp(1f, AdaptedSky, within)), sun = Color.black;
        if (level.sun != null) sun = level.sun.color * (level.sun.intensity * Mathf.Clamp01(-level.sun.transform.forward.y * 1.6f));
        Shader.SetGlobalVector(From, new Vector4(middleOfMap.x, middleOfMap.y, middleOfMap.z, within));
        Shader.SetGlobalVector(Sky, sky);
        Shader.SetGlobalVector(Sun, sun);
        Shader.SetGlobalVector(Lamp, new Vector4(1f, .78f, .52f, 0f) * eyes);
        Color fill = new Color(.15f, .15f, .16f) * within;
        Shader.SetGlobalVector(Fill, fill);
        Shader.SetGlobalVector(LandLight, RenderSettings.ambientEquatorColor.linear * (within * (1f - day)));
        if (within <= .001f) return;
        // What flies in here is lit by what lights the rock: a little lamp light, and the daylight that reaches the place.
        Color lit = sky * (day * .8f) + new Color(.10f, .085f, .065f) * (eyes / Adapted) + fill;
        // The land seen through an opening keeps its light; only where none shows do the sun and its shadows go.
        bool buried = cube >= 0 && !sight.Has(cube, CaveSight.Daylight);
        dark.Apply(level, within * (1f - day), buried ? 1f : 0f, within > .15f, lit, lit * .7f, lit * .45f, Mathf.Lerp(.1f, .6f, day), 3e-5f, lit * .25f);
    }

    private void End(ScriptableRenderContext context, Camera view) => dark.Restore();
}

/// <summary>What is not drawn for now; brings back only what it took away itself.</summary>
internal sealed class Concealed
{
    private static readonly List<Renderer> scan = new List<Renderer>();
    private readonly List<Renderer> taken = new List<Renderer>();
    private readonly HashSet<Transform> done = new HashSet<Transform>();

    internal void Hide(Transform root, Transform except, Func<Renderer, bool> keep = null, bool inactive = false)
    {
        if (root == null || !done.Add(root)) return;
        root.GetComponentsInChildren(inactive, scan);
        foreach (Renderer part in scan)
        {
            if (part == null || part.forceRenderingOff || (except != null && part.transform.IsChildOf(except)) || (keep != null && keep(part))) continue;
            part.forceRenderingOff = true;
            taken.Add(part);
        }
        scan.Clear();
    }

    internal void Show()
    {
        foreach (Renderer part in taken) if (part != null) part.forceRenderingOff = false;
        taken.Clear();
        done.Clear();
    }
}

/// <summary>Takes the sun, the sky's light, the clouds and the fog away while one camera renders from under ground, and puts them back.</summary>
internal sealed class CameraDark
{
    private bool dimmed, sunOn, clouds;
    private float sun, moon, ambient, reflection, fog;
    private Color sky, equator, ground, fogColour;
    private LightShadows sunCasts, moonCasts;

    internal void Apply(LevelInfo level, float dark, float noSun, bool noClouds, Color skyTo, Color equatorTo, Color groundTo, float reflectionTo, float fogTo, Color fogColourTo)
    {
        dimmed = true;
        clouds = level.useVolumetricClouds;
        if (noClouds) level.useVolumetricClouds = false;
        sunOn = level.sun != null;
        if (sunOn) { sun = level.sun.intensity; sunCasts = level.sun.shadows; level.sun.intensity = sun * (1f - noSun); }
        if (level.moon != null) { moon = level.moon.intensity; moonCasts = level.moon.shadows; level.moon.intensity = moon * (1f - noSun); }
        if (noSun >= 1f)          // no light, no shadows to draw
        {
            if (sunOn) level.sun.shadows = LightShadows.None;
            if (level.moon != null) level.moon.shadows = LightShadows.None;
        }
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
        if (level != null && sunOn && level.sun != null) { level.sun.intensity = sun; level.sun.shadows = sunCasts; }
        if (level != null && level.moon != null) { level.moon.intensity = moon; level.moon.shadows = moonCasts; }
        RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = equator; RenderSettings.ambientGroundColor = ground;
        RenderSettings.ambientIntensity = ambient; RenderSettings.reflectionIntensity = reflection;
        RenderSettings.fogDensity = fog; RenderSettings.fogColor = fogColour;
    }
}
