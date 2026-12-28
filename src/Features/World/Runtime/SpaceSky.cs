using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// A map above Savra's air (map.json <c>space</c>): black sky, a hard white sun where SkySystem has it, no weather, haze or sea. AtmosphereSky
/// draws the bodies. The game goes on lighting its clear noon (SpaceLightPatch) and this is laid over it.
/// </summary>
internal sealed class SpaceSky : MonoBehaviour
{
    // Light from the sunlit ground of the moon, and from Savra, which is large in the sky of the elevator's end.
    private static readonly Color[] MoonFill = { new Color(.020f, .024f, .034f), new Color(.075f, .073f, .070f), new Color(.150f, .143f, .134f) };
    private static readonly Color[] OrbitFill = { new Color(.050f, .058f, .075f), new Color(.060f, .070f, .090f), new Color(.045f, .055f, .080f) };

    public string kind;                 // public: the map stands as a template first, and only this is copied with it
    private readonly Concealed nothing = new Concealed();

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
