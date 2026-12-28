using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Presentation;

/// <summary>
/// Registers the Weather page on the MFD and, while it is open, gathers live weather, forecast, sun and moon data for its
/// view; its button opens the weather console.
/// </summary>
internal sealed class WeatherMfdPanel : MfdPage
{
    private readonly WeatherSettings settings;
    private readonly WeatherManager weather;
    private WeatherEnvView view;

    private readonly EnvData data = new EnvData();
    private readonly EnvData noMission = new EnvData
    {
        HasMission = false,
        Footer = MfdStrings.Weather.NoMission,
        FooterState = AvState.Inert,
    };
    private EnvForecastRow[] forecastRows;
    private int sunEventMinutes = int.MinValue;
    private string sunEventName;
    private int cachedNextKm = int.MinValue;
    private string cachedNextText;
    private string footerStory, footerText;
    private bool footerHeld, footerManual;

    public WeatherMfdPanel(WeatherSettings config, WeatherManager manager)
        : base(MfdSlots.Weather, MfdStrings.Weather.Title, "BoscaliWeather.Screen", false, MfdMount.Host | MfdMount.Wrap)
    {
        Rail = new MfdRailInfo(MfdStrings.Weather.Title, AvIcon.Cloud, MfdRailGroup.System, 1);
        settings = config;
        weather = manager;
    }

    public override bool Enabled => settings.Enabled.Value && MissionProfile.AllowsModule("weather");
    protected override float RefreshInterval => 0.75f;

    protected override void Clear()
    {
        view = null;
        data.Forecast = null;
        forecastRows = null;
        cachedNextKm = int.MinValue;
        cachedNextText = null;
        footerText = null;
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        view = new WeatherEnvView(host, Code, AvTokens.PanelWidth, height, OpenConsole);
        Console = view.Console;
        view.Finish();
        return null;
    }

    private void OpenConsole()
    {
        if (weather != null) weather.ToggleConsole();
    }

    public override void Refresh()
    {
        if (view == null) return;
        LevelInfo level = LevelInfo.i;
        if (level == null)
        {
            view.Apply(noMission);
            return;
        }

        float cond = weather.CurrentConditions;
        RegimeSnapshot regime = weather.CurrentRegime;
        WeatherField localField = weather.Field;
        WeatherPoint localPoint = weather.LocalWeather;
        bool built = localField != null && localField.IsBuilt;
        if (built)
            regime = RegimeSnapshot.FromType(localField.Key.SkyPin < SkyLibrary.Count
                ? SkyLibrary.ClassOf(localField.Key.SkyPin)
                : SkyMath.ClassOf(localField.RowAt(weather.FieldPosition.x, weather.FieldPosition.y)));

        bool hasBrief = weather.TryBriefing(out EnvBriefing brief);
        string skyName = hasBrief ? brief.SkyName : regime.Name;
        float deck = built ? localPoint.NativeDeck : weather.CurrentCloudHeight;
        float cloudTop = Mathf.Max(deck + 500f, built ? localPoint.NativeDeckTop : deck + 1500f);

        WeatherForecast.FormatWind(weather.CurrentWindVelocity.x, weather.CurrentWindVelocity.z,
            out float kts, out _, out int from);

        CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameraState != null ? cameraState.mainCamera : null;
        float cameraAltitude = camera != null ? camera.transform.GlobalPosition().y : 0f;
        bool hasViewAir = weather.TryGet(out FlightEnvironmentSnapshot viewAir);
        SolarData solar = weather.GetSolarData();
        LunarData lunar = weather.GetLunarData();

        bool held = !hasBrief || brief.Held;
        int nextKmKey = held ? -2 : brief.NextKm >= 0f ? Mathf.RoundToInt(brief.NextKm) : -1;
        if (cachedNextKm != nextKmKey || cachedNextText == null)
        {
            cachedNextKm = nextKmKey;
            cachedNextText = nextKmKey == -2 ? MfdStrings.Weather.Held
                : nextKmKey >= 0 ? MfdStrings.Weather.KmFormat2(AvNum.Fixed(nextKmKey, 0))
                : MfdStrings.Weather.ClearUpper;
        }
        float nextFrac = held || brief.NextKm < 0f ? 0f : Mathf.Clamp01(1f - brief.NextKm / 150f);
        string story = hasBrief ? brief.Story : null;
        bool manual = weather.IsManualOverride;
        string footerKey = manual ? regime.Name : story;
        if (footerText == null || footerHeld != held || footerManual != manual || footerStory != footerKey)
        {
            footerHeld = held; footerManual = manual; footerStory = footerKey;
            footerText = manual ? MfdStrings.Weather.HeldCtrlO(regime.Name)
                : held ? string.Empty
                : MfdStrings.Weather.Tape(story);
        }

        data.Next = cachedNextText;
        data.NextFrac = nextFrac;
        data.Footer = footerText;
        data.FooterState = manual ? AvState.Caution : AvState.Info;
        data.Regime = regime.Type;
        data.Code = regime.Code;
        data.Name = skyName;
        data.Story = hasBrief ? brief.Story : "";
        data.NextMarker = hasBrief ? brief.NextMarker : "";
        data.ForecastHeld = hasBrief && brief.Held;
        data.AtPosition = hasBrief && brief.AtPosition;
        data.Cover = built ? localPoint.SkyCover : cond;
        data.Deck = deck;
        data.Top = cloudTop;
        data.VisibilityKm = built ? localPoint.VisibilityKm : -1f;
        data.Rain = weather.LocalRainIntensity;
        data.Snow = built && WeatherClimate.Snow(localPoint.Temperature) >= 0.5f;
        data.Turbulence = weather.CurrentTurbulence;
        data.WindKts = kts;
        data.WindFrom = from;
        data.HasCamera = camera != null;
        data.CameraAlt = cameraAltitude;
        data.AirDensity = LevelInfo.GetAirDensity(cameraAltitude);
        data.HasViewAir = hasViewAir;
        data.ViewCloud = hasViewAir ? viewAir.CloudDensity01 : 0f;
        data.ViewRain = hasViewAir ? viewAir.Precipitation01 : 0f;
        data.ViewMoisture = hasViewAir ? viewAir.Condensation01 : 0f;
        data.ViewTemperature = hasViewAir ? viewAir.TemperatureC : 0f;
        data.SunElevation = solar.ElevationDegrees;
        data.TimeOfDay = level.timeOfDay;
        data.Sunrise = solar.SunriseHour;
        data.Sunset = solar.SunsetHour;
        data.PolarDay = solar.PolarDay;
        data.PolarNight = solar.PolarNight;
        int eventMinutes = Mathf.RoundToInt(solar.TimeToNextEventMinutes);
        if (eventMinutes != sunEventMinutes || solar.NextEventName != sunEventName)
        {
            sunEventMinutes = eventMinutes;
            sunEventName = solar.NextEventName;
            data.SunEvent = MfdStrings.Weather.SunEventIn(solar.NextEventName, AvNum.Fixed(solar.TimeToNextEventMinutes, 0));
        }
        data.MoonPhase = lunar.PhaseName;
        data.MoonLit = lunar.IlluminationFraction;
        data.MoonWaxing = lunar.PhaseName.StartsWith("Waxing", StringComparison.Ordinal) ||
                         lunar.PhaseName.StartsWith("First", StringComparison.Ordinal);
        data.Moonless = lunar.IsMoonless;

        ForecastStep[] steps = weather.GetForecastTimeline();
        data.Forecast = null;
        if (steps != null && !(hasBrief && brief.Held))
        {
            int[] offsets = WeatherForecast.DefaultOffsetsMinutes;
            if (forecastRows == null || forecastRows.Length != steps.Length)
            {
                forecastRows = new EnvForecastRow[steps.Length];
                for (int i = 0; i < forecastRows.Length; i++) forecastRows[i] = new EnvForecastRow();
            }
            for (int i = 0; i < steps.Length; i++)
            {
                EnvForecastRow row = forecastRows[i];
                row.OffsetMinutes = i < offsets.Length ? offsets[i] : 0;
                row.Regime = steps[i].Regime.Type;
                row.Code = steps[i].Regime.Code;
                row.Rain = steps[i].RainProbability;
            }
            data.Forecast = forecastRows;
        }

        view.Apply(data);
    }
}
