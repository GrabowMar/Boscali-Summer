using System;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed partial class WeatherManager
{
    internal WeatherKey LiveKey => fieldKey;
    internal WeatherSettings Settings => settings;
    internal Vector2 TheaterHalfSpan => fieldSpan * 0.5f;

    internal bool TryMissionSeconds(out float seconds) => MissionTimeSource.TryNow(out seconds);

    internal bool SetTapeMoves(bool moves)
    {
        if (!CanCommand || fieldKey == null || !TryMissionSeconds(out float now)) return false;
        TapeSwitchPlan plan = TapeSwitch.Plan(fieldKey, moves, now, TapePace.Speed(settings.Pace.Value, baselineWindSpeed));
        settings.TapeMoves.Value = plan.TapeMoves;
        consoleAuto = plan.ConsoleAuto;
        isManualOverride = plan.ManualOverride;
        fieldKey = TapeSwitch.Held(fieldKey, plan.Key);
        RekeyAndSync(now);
        NotifyPlayer(moves ? "TAPE RUNNING" : "TAPE HELD", forcedRainIntensity);
        return true;
    }

    internal bool SetPace(int pace)
    {
        if (!CanCommand || fieldKey == null || !TryMissionSeconds(out float now)) return false;
        pace = TapeSwitch.Step(pace, 0);
        settings.Pace.Value = pace;
        fieldKey = TapeSwitch.Held(fieldKey, TapeSwitch.Pace(fieldKey, now, TapePace.Speed(pace, baselineWindSpeed)));
        RekeyAndSync(now);
        NotifyPlayer("PACE " + pace, forcedRainIntensity);
        return true;
    }

    public bool Hold(string setPiece) => IsEnabled && setPiece switch
    {
        "storm" => ApplyScenario(WeatherScenario.SquallAssault),
        "hurricane" => ApplyScenario(WeatherScenario.HurricaneEye),
        "front" => ApplyScenario(WeatherScenario.FrontalPassage),
        "fog" => ApplyScenario(WeatherScenario.SeaFog),
        "wave" => ApplyScenario(WeatherScenario.MountainWave),
        _ => false,
    };

    public void Resume()
    {
        if (IsEnabled) ApplyScenario(WeatherScenario.ResetAll);
    }

    public void OpenConsole()
    {
        if (IsEnabled && (console == null || !console.IsOpen)) ToggleConsole();
    }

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
        Vector3 v = aircraft != null && aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
        float groundSpeed = new Vector2(v.x, v.z).magnitude;
        briefing = EnvBriefings.Build(f.TapeSource, f.Frame, f.Sample(at.x, at.y), at.x, at.y, groundSpeed, f.Moving && f.Key.Dynamic);
        return true;
    }

    public SolarData GetSolarData()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || level.sun == null) return new SolarData(0f, 0f, -1f, -1f, false, false, -1f, "---");

        Vector3 sunDir = level.sun.transform.forward;
        Vector3 worldAxis = level.worldAxis != null ? level.worldAxis.transform.forward : Vector3.up;
        float tod = level.timeOfDay;

        return WeatherForecast.ComputeSolarData(sunDir.x, sunDir.y, sunDir.z, worldAxis.x, worldAxis.y, worldAxis.z, tod);
    }

    public LunarData GetLunarData()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null) return new LunarData("---", 0f, 0f, true);
        float phase = level.moonPhase.GetValueOrDefault(0.5f);
        return WeatherForecast.ComputeLunarData(phase);
    }

    internal const float RadarRangeFloor = 0.6f;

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
        float rain = 0f;
        for (int i = 0; i < taps; i++)
        {
            float t = (i + 0.5f) / taps;
            WeatherPoint point = built.Sample(from.x + dx * t, from.z + dz * t);
            rain += point.RainRate * FlightWeatherAirMass.VerticalRain(point, from.y + dy * t);
        }
        return Mathf.Max(RadarRangeFloor, Mathf.Exp(-0.0005f * (rain / taps) * (length / 1000f)));
    }
}
