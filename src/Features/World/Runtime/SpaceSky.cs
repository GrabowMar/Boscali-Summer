using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// A map above Savra's air (map.json <c>space</c>): black sky, a hard white sun where SkySystem has it, no weather, haze or sea. AtmosphereSky
/// draws the bodies. The game goes on lighting its clear noon (SpaceLightPatch) and this is laid over it.
/// </summary>
internal sealed class SpaceSky : MonoBehaviour
{
    // Light from the sunlit ground of the moon, and from Savra, which is large in the sky of the elevator's end.
    private static readonly Color[] MoonFill = { new Color(.020f, .024f, .034f), new Color(.075f, .073f, .070f), new Color(.150f, .143f, .134f) };
    private const float ShadeEyes = .55f;
    private static readonly Color[] OrbitFill = { new Color(.050f, .058f, .075f), new Color(.060f, .070f, .090f), new Color(.045f, .055f, .080f) };

    private const float Dimmest = .03f;         // of the sun, for what is in the land's shadow
    private const float Disc = .0047f;          // half the sun's width, as a slope
    private static readonly int SunMore = Shader.PropertyToID("_BS_SunMore");

    public string kind;                 // public: the map stands as a template first, and only this is copied with it
    private readonly Concealed nothing = new Concealed();
    private readonly CameraDark shade = new CameraDark();
    private TerrainField field;
    private float eyes = 1f;
    private int looked;

    internal static SpaceSky Here { get; private set; }

    public static void Attach(GameObject root, string space)
    {
        if (!string.IsNullOrEmpty(space)) root.AddComponent<SpaceSky>().kind = space;
    }

    private void Awake()
    {
        Here = this;
        WeatherState.Airless = true;
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        shade.Restore();
        Shader.SetGlobalFloat(SunMore, 0f);
    }

    /// <summary>What the eyes take the day's light for (LevelInfo.GetAmbientLight): in the moon's shadows they open.</summary>
    internal float Seen(float ambient)
    {
        Camera view = kind == SkySystem.OnVela && looked != Time.frameCount ? WorldEffectCamera.Main : null;
        looked = Time.frameCount;
        if (view != null) eyes = Sunlit(view.transform.position);
        return ambient * Mathf.Lerp(ShadeEyes, 1f, eyes);
    }

    /// <summary>How much of the sun's disc a place in the scene sees past the map's land: 0 in its shadow. The game's own shadows end a few kilometres off.</summary>
    internal float Sunlit(Vector3 place)
    {
        field ??= MapCatalog.Loaded()?.Field;
        if (field == null) return 1f;
        Vector3 at = transform.InverseTransformPoint(place), sun = SkySystem.Above(kind, 12f).Sun;
        float level = Mathf.Sqrt(sun.x * sun.x + sun.z * sun.z), x = sun.x / level, z = sun.z / level, climb = sun.y / level, clear = 1f, half = field.Res * field.Cell * .5f;
        for (float s = 25f; at.y + s * climb < field.Floor + field.Span; s += Mathf.Max(20f, s * .012f))
        {
            float u = at.x + x * s, v = at.z + z * s;
            if (Mathf.Abs(u) > half || Mathf.Abs(v) > half) break;
            clear = Mathf.Min(clear, (at.y + s * climb - field.Height(u, v)) / (s * Disc));
            if (clear <= -1f) return 0f;
        }
        return .5f + .5f * clear;
    }

    // Around one camera's rendering, as the caves do it: what is near the camera lies in the land's shadow with it, so the scene's sun goes down to Dimmest
    // for it. The land and what is built on it carry their shadows themselves and get the rest of the sun back (_BS_SunMore).
    private void Begin(ScriptableRenderContext context, Camera view)
    {
        shade.Restore();
        LevelInfo level = LevelInfo.i;
        if (kind != SkySystem.OnVela || level == null) return;
        float left = Mathf.Max(Dimmest, Sunlit(view.transform.position));
        Shader.SetGlobalFloat(SunMore, 1f / left - 1f);
        if (left < 1f) shade.Apply(level, 0f, 1f - left, false, Color.black, Color.black, Color.black, 0f, 0f, Color.black);
    }

    private void End(ScriptableRenderContext context, Camera view) => shade.Restore();

    private void OnDestroy()
    {
        if (Here != this) return;
        Here = null;
        WeatherState.Airless = false;
        nothing.Show();
    }

    internal void Light(LevelInfo level)
    {
        if (level.ocean != null) nothing.Hide(level.ocean.transform, null);
        if (level.waterPlane != null) nothing.Hide(level.waterPlane.transform, null);
        // The whole layer: the game switches it on in place of its volumetric clouds, after the first look round, and then lights the scene anew.
        if (level.cloudLayer != null && level.cloudLayer.gameObject.activeSelf) level.cloudLayer.gameObject.SetActive(false);
        if (level.sunObject.activeSelf) level.sunObject.SetActive(false);       // the sky has its own, behind Savra and the ring
        level.sun.transform.rotation = Quaternion.LookRotation(-SkySystem.Above(kind, level.timeOfDay).Sun, Vector3.up);
        level.sun.color = Color.white;
        Color[] fill = kind == SkySystem.OnVela ? MoonFill : OrbitFill;
        RenderSettings.ambientSkyColor = fill[0];
        RenderSettings.ambientEquatorColor = fill[1];
        RenderSettings.ambientGroundColor = fill[2];
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.fogColor = Color.black;
        RenderSettings.fogDensity = 0f;
    }
}
