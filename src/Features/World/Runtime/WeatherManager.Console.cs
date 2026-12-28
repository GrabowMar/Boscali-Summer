using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// The part of the weather manager that answers questions: forecast, briefing, sun and moon data, whether cloud hides a
/// target, and how far rain shortens radar range.
/// </summary>
internal sealed partial class WeatherManager
{
    internal WeatherKey LiveKey => fieldKey;

    internal bool TryMissionSeconds(out float seconds) => MissionTimeSource.TryNow(out seconds);

    public ForecastStep[] GetForecastTimeline()
    {
        float now = Time.unscaledTime;
        if (cachedForecast != null && now - lastForecastSampleTime < 5.0f) return cachedForecast;

        if (!MissionTimeSource.TryNow(out float missionTime)) return cachedForecast ?? Array.Empty<ForecastStep>();
        lastForecastSampleTime = now;
        int[] offsets = WeatherForecast.DefaultOffsetsMinutes;
        if (cachedForecast == null || cachedForecast.Length != offsets.Length) cachedForecast = new ForecastStep[offsets.Length];

        if (fieldKey == null)
        {
            for (int i = 0; i < offsets.Length; i++)
                cachedForecast[i] = WeatherForecast.SampleForecast(currentConditions,
                    currentCloudHeight > 0f ? currentCloudHeight : 3000f,
                    missionSeed, missionTime, offsets[i]);
            return cachedForecast;
        }

        Vector2 at = AircraftPosition();
        EnvForecast.Fill(cachedForecast, forecastField, fieldKey, missionTime, fieldSpan.x * 0.5f, fieldSpan.y * 0.5f,
            LevelInfo.i != null ? LevelInfo.i.timeOfDay : 12f, offsets, at.x, at.y, field.IsBuilt && field.Moving && fieldKey.Dynamic, forcedRainIntensity);
        return cachedForecast;
    }

    internal bool TryBriefing(out EnvBriefing briefing)
    {
        briefing = default;
        WeatherField f = Field;
        if (f == null || f.TapeSource == null) return false;
        Vector2 at = AircraftPosition();
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Aircraft aircraft = cameras != null ? cameras.followingUnit as Aircraft : null;
        Vector3 v = aircraft != null && aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        float groundSpeed = new Vector2(v.x, v.z).magnitude;
        briefing = EnvBriefings.Build(f.TapeSource, f.Frame, f.Sample(at.x, at.y), at.x, at.y, groundSpeed, f.Moving && f.Key.Dynamic);
        return true;
    }

    public SolarData GetSolarData()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || level.sun == null) return new SolarData(0f, 0f, -1f, -1f, false, false, -1f, "---");

        Vector3 lightForward = level.sun.transform.forward;
        Vector3 worldAxis = level.worldAxis != null ? level.worldAxis.transform.forward : Vector3.forward;
        float tod = level.timeOfDay;

        return WeatherForecast.SolarFromLight(lightForward.x, lightForward.y, lightForward.z, worldAxis.x, worldAxis.y, worldAxis.z, tod);
    }

    public LunarData GetLunarData()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null) return new LunarData("---", 0f, 0f, true);
        float phase = level.moonPhase.GetValueOrDefault(0.5f);
        return WeatherForecast.ComputeLunarData(phase);
    }

    internal const float RadarRangeFloor = 0.6f;
    private const float RadarCellMetres = 2000f, RadarSampleSeconds = 5f;
    private readonly Dictionary<long, (float Until, WeatherPoint Point)> radarRain = new Dictionary<long, (float, WeatherPoint)>();
    private WeatherKey radarRainKey;

    internal bool CloudBetween(GlobalPosition from, GlobalPosition to)
    {
        float dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
        int taps = Mathf.Clamp((int)(Mathf.Sqrt(dx * dx + dy * dy + dz * dz) / 500f) + 1, 1, 8);
        for (int i = 1; i <= taps; i++)
        {
            float t = i == taps ? 1f : (i - UnityEngine.Random.value) / taps;
            if (InCloudAt(new GlobalPosition(from.x + dx * t, from.y + dy * t, from.z + dz * t))) return true;
        }
        return false;
    }

    internal float RadarRange(GlobalPosition from, GlobalPosition to)
    {
        WeatherField built = Field;
        float dx = to.x - from.x, dy = to.y - from.y, dz = to.z - from.z;
        float length = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        if (!IsEnabled || built == null || !(length > 2000f)) return 1f;
        int taps = Mathf.Clamp((int)(length / 5000f), 2, 8);
        if (!ReferenceEquals(radarRainKey, built.Key) || radarRain.Count > 4096)
        {
            radarRain.Clear();
            radarRainKey = built.Key;
        }
        float rain = 0f;
        for (int i = 0; i < taps; i++)
        {
            float t = (i + 0.5f) / taps;
            WeatherPoint point = RadarSample(built, from.x + dx * t, from.z + dz * t);
            rain += point.RainRate * FlightWeatherAirMass.VerticalRain(point, from.y + dy * t);
        }
        return Mathf.Max(RadarRangeFloor, Mathf.Exp(-0.0005f * (rain / taps) * (length / 1000f)));
    }

    // A full field sample per tap costs thousands a second in a battle, so returns share one per cell for a few seconds.
    private WeatherPoint RadarSample(WeatherField built, float x, float z)
    {
        long cell = Deterministic.CellKey(x, z, RadarCellMetres);
        if (radarRain.TryGetValue(cell, out var held) && Time.time < held.Until) return held.Point;
        WeatherPoint point = built.Sample((Mathf.Floor(x / RadarCellMetres) + 0.5f) * RadarCellMetres,
            (Mathf.Floor(z / RadarCellMetres) + 0.5f) * RadarCellMetres);
        radarRain[cell] = (Time.time + RadarSampleSeconds, point);
        return point;
    }
}
