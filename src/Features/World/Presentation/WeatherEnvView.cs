using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Presentation;

internal sealed class EnvForecastRow
{
    public int OffsetMinutes;
    public WeatherRegimeType Regime;
    public string Code = "";
    public float Rain;
}

internal sealed class EnvData
{
    public bool HasMission = true;
    public string Footer = "", Next = "";
    public AvState FooterState = AvState.Info;
    public float NextFrac;
    public WeatherRegimeType Regime;
    public string Code = "", Name = "";
    public string Story = "", NextMarker = "";
    public bool ForecastHeld, AtPosition;
    public float Cover, Deck, Top, VisibilityKm = -1f, Rain, Turbulence;
    public bool Snow;
    public float WindKts;
    public int WindFrom;
    public bool HasCamera;
    public float CameraAlt, AirDensity;
    public bool HasViewAir;
    public float ViewCloud, ViewRain, ViewMoisture, ViewTemperature;
    public float SunElevation, TimeOfDay, Sunrise, Sunset;
    public bool PolarDay, PolarNight;
    public string SunEvent = "";
    public string MoonPhase = "";
    public float MoonLit;
    public bool MoonWaxing = true, Moonless;
    public EnvForecastRow[] Forecast;
}

/// <summary>
/// Lays out the Weather page and turns its data into what is shown: flight category, hazards, storm risk, outlook, cloud
/// profile, sun, moon and wind, redrawing only what changed.
/// </summary>
internal sealed class WeatherEnvView
{
    private readonly List<AvPart> parts = new List<AvPart>(16);
    private AvRow emptyRow;
    private EnvFlightCatCard card;
    private EnvKvTile visTile, rainTile;
    private AvKeyValueRow nextTile;
    private AvSection stormHead, profileHead, outlookHead;
    private EnvStormRiskBar stormBar;
    private EnvProfile profile;
    private EnvOutlookStrip outlook;
    private EnvKvTile sunTile, moonTile, windTile, densityTile;
    private EnvCameraAirStrip viewAirRow;

    private const string OutlookAtPosHelp =
        "Forecast over your current position. Times are minutes from now.";
    private const string OutlookMovingHelp =
        "Forecast across the theater. Times are minutes from now.";

    private string tileNext;
    private long viewKey = long.MinValue, tileKey = long.MinValue;
    private int cardKey, profileKey, sunKey, moonKey, windKey, stormKey, outlookKey, densityKey;
    private bool cardSeen, profileSeen, sunSeen, moonSeen, windSeen, stormSeen, outlookSeen, densitySeen;
    private bool empty;

    private static bool Moved(ref int last, ref bool seen, int now)
    {
        if (seen && last == now) return false;
        last = now; seen = true;
        return true;
    }

    public AvConsole Console { get; }

    public WeatherEnvView(RectTransform root, string id, float width, float height, Action onOpenConsole = null)
    {
        Console = AvConsole.Build(root, id, MfdStrings.Weather.Title, 1, width, height);
        Console.SetEyebrow(MfdStrings.Weather.System);
        if (onOpenConsole != null)
        {
            var launcher = new ConsoleHeaderPart(Console.Root, onOpenConsole);
            AvTip.Set(launcher.Button.Rect, MfdStrings.Weather.OpenConsoleTip);
            Console.HeaderRight(launcher, 108f);
        }
        BuildPage(Console.Page(0));
    }

    public void Finish() => Console.Finish();

    private T Track<T>(T part) where T : AvPart { parts.Add(part); return part; }

    private void BuildPage(AvFlow p)
    {
        card = Track(p.Add(new EnvFlightCatCard(p.Content)));

        visTile = new EnvKvTile(p.Content, MfdStrings.Weather.Visibility, hasBar: true, icon: AvIcon.None, kpiStyle: true);
        rainTile = new EnvKvTile(p.Content, MfdStrings.Weather.Rain, hasBar: true, icon: AvIcon.None, kpiStyle: true);
        windTile = new EnvKvTile(p.Content, MfdStrings.Weather.Wind, hasBar: false, icon: AvIcon.None, windRose: true);
        p.Row(Track(visTile), Track(windTile), Track(rainTile));

        stormHead = Track(p.Section(AvIcon.Bolt, MfdStrings.Weather.StormRisk, MfdStrings.Weather.Low0));
        stormBar = Track(p.Add(new EnvStormRiskBar(p.Content)));

        outlookHead = Track(p.Section(AvIcon.Clock, MfdStrings.Weather.Outlook, string.Empty));
        nextTile = Track(p.Add(new AvKeyValueRow(p.Content, MfdStrings.Weather.NextChange, withMeter: true, height: 36f)));
        outlook = Track(p.Add(new EnvOutlookStrip(p.Content, 5)));

        profileHead = Track(p.Section(AvIcon.Cloud, MfdStrings.Weather.CloudProfile, string.Empty));
        profile = Track(p.Add(new EnvProfile(p.Content)));

        sunTile = new EnvKvTile(p.Content, MfdStrings.Weather.Sun, hasBar: false, icon: AvIcon.None, compact: true);
        moonTile = new EnvKvTile(p.Content, MfdStrings.Weather.Moon, hasBar: false, icon: AvIcon.None, compact: true);
        densityTile = new EnvKvTile(p.Content, MfdStrings.Weather.AirDensity, hasBar: false, icon: AvIcon.None, compact: true);
        p.Row(Track(sunTile), Track(moonTile), Track(densityTile));

        viewAirRow = Track(p.Add(new EnvCameraAirStrip(p.Content)));

        AvTip.Set(card.Rect, "Flight category uses visibility and cloud ceiling. Active weather hazards appear here.");
        AvTip.Set(visTile.Rect, "Horizontal visibility in kilometers.");
        AvTip.Set(windTile.Rect, "Wind speed in knots and the direction it comes from.");
        AvTip.Set(rainTile.Rect, "Current precipitation intensity. The outlook shows the chance of precipitation later.");
        AvTip.Set(stormBar.Rect, "Estimated risk from precipitation, turbulence and upcoming storms.");
        AvTip.Set(densityTile.Rect, "Air density as a percentage of standard sea-level density.");

        emptyRow = p.Add(new AvRow(p.Content));
        emptyRow.Set(MfdStrings.Weather.NoMissionLoaded, "", "", AvState.Inert);
        emptyRow.SetShown(false);
    }

    public void Apply(EnvData d)
    {
        if (d == null) return;
        SetEmpty(!d.HasMission);
        Console.Footer.Set(d.Footer, d.FooterState);
        if (!d.HasMission) return;
        ApplyWeather(d);
        ApplySky(d);
    }

    private void SetEmpty(bool value)
    {
        if (value == empty) return;
        empty = value;
        cardSeen = profileSeen = sunSeen = moonSeen = windSeen = stormSeen = outlookSeen = densitySeen = false;
        viewKey = tileKey = long.MinValue;
        foreach (AvPart part in parts) part.SetShown(!value);
        emptyRow.SetShown(value);
    }

    private void ApplyWeather(EnvData d)
    {
        float rain = Mathf.Clamp01(d.Rain);
        FlightCat(d, out string cat, out AvState catState);

        bool gusts = d.WindKts >= 18f;
        bool icing = d.ViewTemperature <= 0f && (d.Cover > 0.2f || rain > 0.05f || d.ViewMoisture > 0.2f);
        bool shear = d.Turbulence >= 0.35f;
        bool lightning = d.Regime == WeatherRegimeType.Storm;
        bool fog = d.VisibilityKm >= 0f && d.VisibilityKm < 5f;

        if (Moved(ref cardKey, ref cardSeen, HashCode.Combine(d.Code, d.Name, (int)d.Regime, Mathf.RoundToInt(d.Deck), Mathf.RoundToInt(d.VisibilityKm * 10f), cat, (int)catState, HashCode.Combine(gusts, icing, shear, lightning, fog))))
        {
            string visStr = d.VisibilityKm < 0f ? MfdStrings.Weather.VisibilityNA : MfdStrings.Weather.VisibilityKm(AvNum.Fixed(d.VisibilityKm, d.VisibilityKm >= 10f ? 0 : 1));
            string skyWord = d.Cover < 0.1f ? MfdStrings.Weather.Clear : d.Cover < 0.35f ? MfdStrings.Weather.Few : d.Cover < 0.6f ? MfdStrings.Weather.Scattered : d.Cover < 0.85f ? MfdStrings.Weather.Broken : MfdStrings.Weather.Overcast;
            string summary = MfdStrings.Weather.CeilingSummary(AvNum.Fixed(d.Deck, 0), skyWord, visStr);
            card.Set(cat, catState, summary, gusts, icing, shear, lightning, fog);
        }
        float vis = d.VisibilityKm;
        long tiles = (vis < 0f ? -1L : Mathf.RoundToInt(vis * 10f)) * 1000000L + Mathf.RoundToInt(rain * 100f) * 1000L + Mathf.RoundToInt(Mathf.Clamp01(d.NextFrac) * 100f);
        if (tiles != tileKey || tileNext != d.Next)
        {
            tileKey = tiles; tileNext = d.Next;
            visTile.Set(vis < 0f ? "—" : AvNum.Fixed(vis, vis >= 10f ? 0 : 1), vis < 0f ? "" : "km",
                "", vis < 0f ? 0f : Mathf.Clamp01(vis / 25f),
                vis < 0f ? AvState.Inert : vis < 1.5f ? AvState.Danger : vis < 5f ? AvState.Caution : AvState.Ready);
            AvState rainState = rain > 0.6f ? AvState.Danger : rain > 0.15f ? AvState.Caution : AvState.Ready;
            string rainSub = rain <= 0.02f ? MfdStrings.Weather.RainDry : d.Snow ? MfdStrings.Weather.SnowNow : rain > 0.6f ? MfdStrings.Weather.HeavyRainNow : MfdStrings.Weather.ShowersNow;
            rainTile.Set(AvNum.Fixed(rain * 100f, 0), "%", rainSub, rain, rainState);

            string nextVal = string.IsNullOrEmpty(d.Next) ? "—"
                : d.Next.StartsWith("NEXT ", StringComparison.OrdinalIgnoreCase) ? d.Next.Substring(5) : d.Next;
            string nextSub = d.ForecastHeld ? MfdStrings.Weather.TapePaused : d.NextMarker.Length > 0 ? d.NextMarker : d.Story;
            nextTile.Set(MfdStrings.Weather.NextChange, MfdStrings.Weather.NextTransition(nextVal,
                string.IsNullOrEmpty(nextSub) ? MfdStrings.Weather.Steady : nextSub),
                d.ForecastHeld ? AvState.Caution : AvState.Info, d.NextFrac);
        }

        EnvForecastRow[] rows = d.Forecast;
        int stormAt = -1;
        float stormChance = d.Regime == WeatherRegimeType.Storm ? 0.9f : Mathf.Clamp01(rain * 0.65f + d.Turbulence * 0.35f);
        if (rows != null)
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Regime == WeatherRegimeType.Storm) { stormAt = rows[i].OffsetMinutes; stormChance = Mathf.Max(stormChance, 0.72f); break; }
        int pct = Mathf.RoundToInt(stormChance * 100f);
        int stormKeyVal = (d.Regime == WeatherRegimeType.Storm ? -2 : stormAt) * 200 + pct;
        if (Moved(ref stormKey, ref stormSeen, stormKeyVal))
        {
            AvState riskState = pct >= EnvStormRiskBar.High || d.Regime == WeatherRegimeType.Storm ? AvState.Danger
                : pct >= EnvStormRiskBar.Moderate || stormAt >= 0 ? AvState.Caution : AvState.Ready;
            string word = riskState == AvState.Danger ? "High" : riskState == AvState.Caution ? "Moderate" : "Low";
            stormHead.SetCaption(word + " · " + pct + "%");
            stormBar.Set(pct, riskState);
        }

        string status; AvState statusState;
        if (!d.HasCamera) { status = "Camera unavailable"; statusState = AvState.Inert; }
        else if (d.CameraAlt < d.Deck - 50f) { status = string.Empty; statusState = AvState.Info; }
        else if (d.CameraAlt < d.Top - 50f) { status = "In cloud layer"; statusState = AvState.Caution; }
        else { status = "Above cloud top"; statusState = AvState.Ready; }
        if (Moved(ref profileKey, ref profileSeen, HashCode.Combine(Mathf.RoundToInt(d.Deck / 5f), Mathf.RoundToInt(d.Top / 5f),
                Mathf.RoundToInt(d.CameraAlt / 5f), d.HasCamera, (int)statusState, d.Code)))
        {
            profileHead.SetCaption(status);
            AvTip.Set(profile.Rect, d.Name + " · Cloud base and top relative to your camera altitude.");
            profile.Set(new EnvProfileData
            {
                Base = d.Deck, Top = d.Top, CameraAlt = d.CameraAlt, HasCamera = d.HasCamera,
                State = statusState,
            });
        }

        viewAirRow.SetShown(d.HasViewAir);
        if (d.HasViewAir)
        {
            int cloudPct = Mathf.RoundToInt(Mathf.Clamp01(d.ViewCloud) * 100f), rainPct = Mathf.RoundToInt(Mathf.Clamp01(d.ViewRain) * 100f);
            int moistPct = Mathf.RoundToInt(Mathf.Clamp01(d.ViewMoisture) * 100f), temp = Mathf.RoundToInt(d.ViewTemperature);
            long key = (((cloudPct * 101L + rainPct) * 101L + moistPct) * 1000L + temp + 500L) * 4L
                + (d.ViewCloud > 0.08f ? 1 : 0) + (d.ViewRain > 0.02f ? 2 : 0);
            if (key != viewKey)
            {
                viewKey = key;
                bool cloud = d.ViewCloud > 0.08f;
                bool wet = d.ViewRain > 0.02f;
                bool coldWet = d.ViewTemperature < 0f && Mathf.Max(d.ViewRain, d.ViewMoisture) > 0.02f;
                string fall = WeatherClimate.Snow(d.ViewTemperature) >= 0.5f ? MfdStrings.Weather.Snow : MfdStrings.Weather.RainLabel;
                string air = wet ? fall : coldWet ? "Cold moisture" : cloud ? "In cloud" : "Clear air";
                AvTip.Set(viewAirRow.Rect, MfdStrings.Weather.CloudMoisture(AvNum.Percent(d.ViewCloud), fall,
                    AvNum.Percent(d.ViewRain), AvNum.Percent(d.ViewMoisture)));
                viewAirRow.Set(MfdStrings.Weather.AirAtCamera(air),
                    MfdStrings.Weather.C(AvNum.Fixed(d.ViewTemperature, 0)), coldWet ? AvState.Caution : AvState.Info);
            }
        }

        float rho = d.AirDensity > 0f ? d.AirDensity : 1.225f;
        int slPct = Mathf.RoundToInt(rho / 1.225f * 100f);
        if (Moved(ref densityKey, ref densitySeen, slPct))
        {
            densityTile.Set(AvNum.Fixed(slPct, 0), "%", MfdStrings.Weather.KgM3(AvNum.Fixed(rho, 2)),
                Mathf.Clamp01(slPct / 120f), slPct < 55 ? AvState.Caution : AvState.Ready);
            AvTip.Set(densityTile.Rect, MfdStrings.Weather.SlKgM(slPct, AvNum.Fixed(rho, 2)));
        }

        bool hasForecast = !d.ForecastHeld && rows != null && rows.Length > 0;
        outlookHead.SetShown(!d.ForecastHeld);
        AvTip.Set(outlook.Rect, d.AtPosition ? OutlookAtPosHelp : OutlookMovingHelp);
        outlook.SetShown(hasForecast);
        // The footer already explains a weather hold. A stopped clock has no transition to meter.
        nextTile.SetShown(!d.ForecastHeld);
        if (!hasForecast)
        {
            outlookHead.SetCaption(MfdStrings.Weather.Unavailable);
            return;
        }

        outlookHead.SetCaption(d.Snow ? MfdStrings.Weather.ChanceOfSnow : MfdStrings.Weather.ChanceOfRain);
        int cellCount = Mathf.Min(5, rows.Length);
        int nextOutlookKey = HashCode.Combine(cellCount, d.Snow);
        for (int i = 0; i < cellCount; i++)
        {
            EnvForecastRow r = rows[i];
            AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
            nextOutlookKey = HashCode.Combine(nextOutlookKey, r.OffsetMinutes, (int)r.Regime, r.Code, AvBindMath.QuantizeStep(r.Rain, 0.01f), (int)st);
        }
        if (Moved(ref outlookKey, ref outlookSeen, nextOutlookKey))
        {
            for (int i = 0; i < cellCount; i++)
            {
                EnvForecastRow r = rows[i];
                AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                    : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
                outlook.Set(i, OffsetLabel(i, r.OffsetMinutes), i == 0, r.Regime, RegimeWord(r.Regime, d.Snow), r.Rain, st, true, d.Snow);
            }
        }
    }

    private static string OffsetLabel(int index, int minutes)
    {
        if (index == 0) return MfdStrings.Weather.Now;
        if (minutes >= 60 && minutes % 60 == 0) return MfdStrings.Weather.H((minutes / 60));
        return MfdStrings.Weather.M(minutes);
    }

    private static string RegimeWord(WeatherRegimeType type, bool snow) => type switch
    {
        WeatherRegimeType.Clear => MfdStrings.Weather.ClearLabel,
        WeatherRegimeType.Fair => MfdStrings.Weather.Fair,
        WeatherRegimeType.Scattered => MfdStrings.Weather.ScatteredLabel,
        WeatherRegimeType.Broken => MfdStrings.Weather.BrokenLabel,
        WeatherRegimeType.Overcast => MfdStrings.Weather.OvercastLabel,
        WeatherRegimeType.RainSquall => snow ? MfdStrings.Weather.Snow : MfdStrings.Weather.Showers,
        WeatherRegimeType.Storm => MfdStrings.Weather.Storm,
        _ => MfdStrings.Weather.Clouds,
    };

    private void ApplySky(EnvData d)
    {
        bool lowLight = d.SunElevation <= -6f, strongWind = d.WindKts > 30f;
        AvState lightState = lowLight ? AvState.Caution : AvState.Info;
        AvState windState = strongWind ? AvState.Caution : AvState.Info;

        string solar = d.PolarDay ? MfdStrings.Weather.PolarDay : d.PolarNight ? MfdStrings.Weather.PolarNight
            : d.SunElevation > 0f ? MfdStrings.Weather.Daylight : d.SunElevation > -6f ? MfdStrings.Weather.Twilight : MfdStrings.Weather.Night;
        string events = d.PolarDay || d.PolarNight ? "" : d.SunEvent;
        if (Moved(ref sunKey, ref sunSeen, HashCode.Combine(Mathf.RoundToInt(d.SunElevation * 10f), Mathf.RoundToInt(d.TimeOfDay * 60f),
                Mathf.RoundToInt(d.Sunrise * 60f) * 4096 + Mathf.RoundToInt(d.Sunset * 60f), d.PolarDay, d.PolarNight, solar, events)))
        {
            string sunMain = d.PolarDay || d.PolarNight ? EnvSunCard.Hhmm(d.TimeOfDay)
                : d.SunElevation > 0f ? EnvSunCard.Hhmm(d.Sunset) : EnvSunCard.Hhmm(d.Sunrise);
            string sunSub = d.PolarDay || d.PolarNight ? solar
                : d.SunElevation > 0f ? MfdStrings.Weather.Sunset : MfdStrings.Weather.Sunrise;
            sunTile.Set(sunMain, "", sunSub, 0f, lightState);
            AvTip.Set(sunTile.Rect, string.IsNullOrEmpty(events) ? solar : events);
        }

        if (Moved(ref moonKey, ref moonSeen, HashCode.Combine(d.MoonPhase, Mathf.RoundToInt(d.MoonLit * 100f), d.MoonWaxing, d.Moonless)))
        {
            string moonSub = d.Moonless ? MfdStrings.Weather.NewMoon : d.MoonWaxing ? MfdStrings.Weather.Waxing : MfdStrings.Weather.Waning;
            moonTile.Set(AvNum.Fixed(d.MoonLit * 100f, 0), "%", moonSub, d.MoonLit, AvState.Info);
            AvTip.Set(moonTile.Rect, d.MoonPhase);
        }

        if (Moved(ref windKey, ref windSeen, HashCode.Combine(Mathf.RoundToInt(d.WindKts), d.WindFrom, Mathf.RoundToInt(d.Turbulence * 100f), (int)windState)))
        {
            string wVal = AvNum.Fixed(d.WindFrom, 0).PadLeft(3, '0') + "°";
            string wUnit = MfdStrings.Weather.Kt(AvNum.Fixed(d.WindKts, 0));
            string wSub = MfdStrings.Weather.Turb(AvNum.Fixed(d.Turbulence, 2));
            windTile.Set(wVal, wUnit, wSub, 0f, windState);
            windTile.SetWind(d.WindFrom);
        }
    }

    private static void FlightCat(EnvData d, out string name, out AvState state)
    {
        if (d.VisibilityKm < 0f) { name = "N/A"; state = AvState.Inert; return; }
        FlightCategory c = WeatherWords.Category(d.VisibilityKm, d.Deck);
        name = WeatherWords.CategoryName(c);
        state = c == FlightCategory.Vfr ? AvState.Ready
            : c == FlightCategory.Mvfr ? AvState.Info
            : c == FlightCategory.Ifr ? AvState.Caution : AvState.Danger;
    }

    internal static AvState RegimeState(WeatherRegimeType type) => type switch
    {
        WeatherRegimeType.Scattered => AvState.Ready,
        WeatherRegimeType.Broken or WeatherRegimeType.Overcast or WeatherRegimeType.RainSquall => AvState.Caution,
        WeatherRegimeType.Storm => AvState.Danger,
        _ => AvState.Info,
    };

    private sealed class ConsoleHeaderPart : AvPart
    {
        public readonly AvControl Button;

        public ConsoleHeaderPart(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "ConsoleAction");
            Button = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Weather.ConsoleButton, onClick, AvButtonStyle.Quiet, AvIcon.Maximize));
            Button.SingleLine();
            Button.Cue = AvUiCue.Open;
        }

        public override float Measure(float width) => 26f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(Button.Rect, 0f, 0f, s.W, s.H);
        }

        public override void Restyle() => Button.Restyle();
    }
}
