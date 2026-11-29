using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Weather.Configuration;
using BoscaliSummer.Features.Weather.Domain;
using BoscaliSummer.Features.Weather.Runtime;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Weather.Presentation
{
    internal sealed class WeatherMfdPanel : MfdPage
    {
        private readonly WeatherSettings settings;
        private readonly WeatherManager weather;
        private WeatherEnvView view;

        private readonly EnvData data = new EnvData();
        private readonly EnvData noMission = new EnvData
        {
            HasMission = false,
            Footer = "NO MISSION",
            FooterState = AvState.Inert,
        };
        private EnvForecastRow[] forecastRows;
        private int sunEventMinutes = int.MinValue;
        private string sunEventName;
        private string footerStory, footerText;
        private bool footerHeld, footerManual;

        public WeatherMfdPanel(WeatherSettings config, WeatherManager manager)
            : base(MfdSlots.Weather, "WEATHER", "BoscaliWeather.Screen", false, MfdMount.Host)
        {
            Rail = new MfdRailInfo("WEATHER", AvIcon.Cloud, MfdRailGroup.System, 1);
            settings = config;
            weather = manager;
        }

        public override bool Enabled => settings.Enabled.Value;

        protected override void Clear()
        {
            view = null;
            data.Forecast = null;
            forecastRows = null;
        }

        protected override RectTransform Build(RectTransform host, float height)
        {
            view = new WeatherEnvView(host, Code, AvTokens.PanelWidth, height);
            view.Finish();
            return null;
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
            float deck = built ? localPoint.CloudBase : weather.CurrentCloudHeight;
            float cloudTop = built ? localPoint.CloudTop : deck + 1500f;
            cloudTop = Mathf.Max(deck + 500f, cloudTop);

            if (built) { deck = localPoint.NativeDeck; cloudTop = Mathf.Max(deck + 500f, localPoint.NativeDeckTop); }

            Domain.WeatherForecast.FormatWind(weather.CurrentWindVelocity.x, weather.CurrentWindVelocity.z,
                out float kts, out int towards, out int from);

            CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameraState != null ? cameraState.mainCamera : null;
            float cameraAltitude = camera != null ? camera.transform.GlobalPosition().y : 0f;
            bool hasViewAir = weather.TryGet(out var viewAir);
            SolarData solar = weather.GetSolarData();
            LunarData lunar = weather.GetLunarData();

            bool held = !hasBrief || brief.Held;
            string nextText = held ? "HELD" : brief.NextKm >= 0f ? AvNum.Fixed(brief.NextKm, 0) + " KM" : "CLEAR";
            float nextFrac = held || brief.NextKm < 0f ? 0f : Mathf.Clamp01(1f - brief.NextKm / 150f);
            string story = hasBrief ? brief.Story : null;
            bool manual = weather.IsManualOverride;
            string footerKey = manual ? regime.Name : story;
            if (footerText == null || footerHeld != held || footerManual != manual || footerStory != footerKey)
            {
                footerHeld = held; footerManual = manual; footerStory = footerKey;
                footerText = manual ? "HELD // CTRL+O // " + regime.Name : held ? "HELD // TAPE" : "TAPE // " + story.ToUpperInvariant();
            }
            string footer = footerText;

            data.Next = nextText;
            data.NextFrac = nextFrac;
            data.Footer = footer;
            data.FooterState = AvState.Info;
            data.Regime = regime.Type;
            data.Code = regime.Code;
            data.Name = skyName;
            data.Metar = hasBrief ? brief.Metar : (built ? WeatherMetar.Line(localPoint) : "");
            data.Story = hasBrief ? brief.Story : "";
            data.Role = hasBrief ? brief.Role : "";
            data.NextMarker = hasBrief ? brief.NextMarker : "";
            data.ForecastHeld = hasBrief && brief.Held;
            data.AtPosition = hasBrief && brief.AtPosition;
            data.Briefing = regime.TacticalBriefing;
            data.Cover = built ? localPoint.SkyCover : cond;
            data.Deck = deck;
            data.Top = cloudTop;
            data.VisibilityKm = built ? localPoint.VisibilityKm : -1f;
            data.Rain = weather.LocalRainIntensity;
            data.Snow = built && WeatherClimate.Snow(localPoint.Temperature) >= 0.5f;
            data.Turbulence = weather.CurrentTurbulence;
            data.WindKts = kts;
            data.WindFrom = from;
            data.WindTo = towards;
            data.HasCamera = camera != null;
            data.CameraAlt = cameraAltitude;
            data.HasViewAir = hasViewAir;
            data.ViewCloud = hasViewAir ? viewAir.CloudDensity01 : 0f;
            data.ViewRain = hasViewAir ? viewAir.Precipitation01 : 0f;
            data.ViewMoisture = hasViewAir ? viewAir.Condensation01 : 0f;
            data.ViewTemperature = hasViewAir ? viewAir.TemperatureC : 0f;
            data.SunElevation = solar.ElevationDegrees;
            data.SunAzimuth = solar.AzimuthDegrees;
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
                data.SunEvent = solar.NextEventName + " in " + AvNum.Fixed(solar.TimeToNextEventMinutes, 0) + " min.";
            }
            data.MoonPhase = lunar.PhaseName;
            data.MoonLit = lunar.IlluminationFraction;
            data.MoonGlow = lunar.MoonlightIntensity;
            data.MoonWaxing = lunar.PhaseName.StartsWith("Waxing", StringComparison.Ordinal) ||
                             lunar.PhaseName.StartsWith("First", StringComparison.Ordinal);
            data.Moonless = lunar.IsMoonless;

            ForecastStep[] steps = weather.GetForecastTimeline();
            data.Forecast = null;
            if (steps != null && !(hasBrief && brief.Held))
            {
                int[] offsets = Domain.WeatherForecast.DefaultOffsetsMinutes;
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
}
