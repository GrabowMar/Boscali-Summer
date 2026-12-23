using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Domain;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>A map's own air (map.json <c>mission.haze</c> and <c>mission.air</c>): how thick the game's haze lies over it and how its colour leans. The game's own values come back when the map goes.</summary>
internal sealed class MapAir : MonoBehaviour
{
    private static readonly AccessTools.FieldRef<object, LevelInfo.SkyAnimData> Sky = Reflect.FieldRef<LevelInfo.SkyAnimData>(typeof(LevelInfo), "skyAnimData");

    public float haze = 1f;             // public: the map stands as a template first, and only these are copied with it
    public Color tint = Color.white;

    private LevelInfo.SkyAnimData sky;
    private float had;
    private Gradient ground, altitude;

    public static void Attach(GameObject root, MapManifest.MissionWeather weather)
    {
        if (weather == null || (weather.haze == 1f && weather.air == null)) return;
        var air = root.AddComponent<MapAir>();
        air.haze = Mathf.Clamp(weather.haze, .1f, 3f);
        if (weather.air != null && weather.air.Length == 3) air.tint = new Color(weather.air[0], weather.air[1], weather.air[2]);
    }

    private void Start()
    {
        LevelInfo level = LevelInfo.i;
        sky = level != null && Sky != null ? Sky(level) : null;
        if (sky == null) return;
        had = sky.hazeAmount; ground = sky.fogColorGround; altitude = sky.fogColorAltitude;
        sky.hazeAmount = had * haze;
        sky.fogColorGround = Tinted(ground);
        sky.fogColorAltitude = Tinted(altitude);
        MapCatalog.Log?.LogInfo("[Maps] the map's own air: haze " + had.ToString("0.00") + " -> " + sky.hazeAmount.ToString("0.00") + ", at noon " + ground?.Evaluate(.5f) + " -> " + sky.fogColorGround?.Evaluate(.5f));
    }

    private void OnDestroy()
    {
        if (sky == null) return;
        sky.hazeAmount = had; sky.fogColorGround = ground; sky.fogColorAltitude = altitude;
    }

    private Gradient Tinted(Gradient from)
    {
        if (from == null) return null;
        GradientColorKey[] keys = from.colorKeys;
        for (int n = 0; n < keys.Length; n++) keys[n].color *= tint;
        var to = new Gradient { mode = from.mode };
        to.SetKeys(keys, from.alphaKeys);
        return to;
    }
}
