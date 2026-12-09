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
    public float Cover, Deck, Rain;
}

internal sealed class EnvData
{
    public bool HasMission = true;
    public string Footer = "", Next = "";
    public AvState FooterState = AvState.Info;
    public float NextFrac;
    public WeatherRegimeType Regime;
    public string Code = "", Name = "", Briefing = "";
    public string Story = "", Role = "", NextMarker = "";
    public bool ForecastHeld, AtPosition;
    public string Metar = "";
    public float Cover, Deck, Top, VisibilityKm = -1f, Rain, Turbulence;
    public bool Snow;
    public float WindKts;
    public int WindFrom, WindTo;
    public bool HasCamera;
    public float CameraAlt, AirDensity, SoundSpeed;
    public bool HasViewAir;
    public float ViewCloud, ViewRain, ViewMoisture, ViewTemperature;
    public float SunElevation, SunAzimuth, TimeOfDay, Sunrise, Sunset;
    public bool PolarDay, PolarNight;
    public string SunEvent = "";
    public string MoonPhase = "";
    public float MoonLit, MoonGlow;
    public bool MoonWaxing = true, Moonless;
    public EnvForecastRow[] Forecast;
    public float[] DensityByAlt;
}

internal sealed class WeatherEnvView
{
    private readonly List<AvPart> parts = new List<AvPart>(16);
    private AvChip[] chips;
    private AvRow emptyRow;
    private EnvFlightCatCard card;
    private EnvKvTile visTile, rainTile, nextTile;
    private AvSection stormHead, profileHead, outlookHead;
    private EnvStormRiskBar stormBar;
    private EnvProfile profile;
    private EnvOutlookStrip outlook;
    private AvNote coverEq;
    private AvNote outlookHeldNote;
    private EnvKvTile sunTile, moonTile, windTile;
    private EnvBaroGauge densityGauge;
    private AvRow viewAirRow;

    private const string OutlookAtPosHelp =
        "Outlook at position: sky over where you are now across upcoming intervals.";
    private const string OutlookMovingHelp =
        "Outlook: sky over the theater across upcoming intervals.";

    private string tileNext, stateHelp;
    private bool outlookAtPos, outlookHelpSet;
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

    public WeatherEnvView(RectTransform root, string id, float width, float height)
    {
        Console = AvConsole.Build(root, id, "Weather", 1, width, height);
        Console.SetEyebrow("SYSTEM");
        chips = Console.Chips(1);
        chips[0].Set("Live", AvState.Ready);
        BuildPage(Console.Page(0));
        Console.Orders(0, "Conditions over the theater and the next six hours.");
    }

    public void Finish() => Console.Finish();

    private T Track<T>(T part) where T : AvPart { parts.Add(part); return part; }

    private void BuildPage(AvFlow p)
    {
        card = Track(p.Add(new EnvFlightCatCard(p.Content)));
        card.SetHelp("Flight category from visibility and ceiling (VFR good, MVFR marginal, IFR poor, LIFR very poor) plus active weather hazards.");

        visTile = new EnvKvTile(p.Content, "VISIBILITY", hasBar: true, icon: AvIcon.Eye, kpiStyle: true);
        rainTile = new EnvKvTile(p.Content, "RAIN", hasBar: true, icon: AvIcon.CloudRain, kpiStyle: true);
        nextTile = new EnvKvTile(p.Content, "NEXT CHANGE", hasBar: true, icon: AvIcon.Wind, kpiStyle: true);
        visTile.SetHelp("Horizontal visibility in kilometres.");
        rainTile.SetHelp("Current precipitation intensity.");
        nextTile.SetHelp("Time or distance to the next weather shift.");
        p.Row(Track(visTile), Track(rainTile), Track(nextTile));

        stormHead = Track(p.Section(AvIcon.Bolt, "Storm risk", "Low · 0%"));
        stormBar = Track(p.Add(new EnvStormRiskBar(p.Content)));

        profileHead = Track(p.Section(AvIcon.Cloud, "Cloud profile", "layers over the theater"));
        profile = Track(p.Add(new EnvProfile(p.Content)));
        profile.SetHelp("Cloud layer between base and top on a kilometre scale with freezing level and your altitude.");

        outlookHead = Track(p.Section(AvIcon.Clock, "Outlook", "wind from · knots"));
        outlook = Track(p.Add(new EnvOutlookStrip(p.Content, 5)));
        outlook.SetHelp(OutlookMovingHelp);
        outlookAtPos = false;
        outlookHelpSet = true;

        coverEq = Track(p.Add(new AvNote(p.Content, AvTextRole.ProseSmall) { CollapseEmpty = true }));
        coverEq.SetShown(false);

        outlookHeldNote = p.Add(new AvNote(p.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        outlookHeldNote.SetShown(false);

        sunTile = new EnvKvTile(p.Content, "SUN", hasBar: false, icon: AvIcon.Star);
        moonTile = new EnvKvTile(p.Content, "MOON", hasBar: false, icon: AvIcon.Circle);
        windTile = new EnvKvTile(p.Content, "WIND", hasBar: false, icon: AvIcon.Wind, windRose: true);
        sunTile.SetHelp("Next solar transition and elevation.");
        moonTile.SetHelp("Moon illumination and phase.");
        windTile.SetHelp("Surface wind direction and speed.");
        p.Row(Track(sunTile), Track(moonTile), Track(windTile));

        densityGauge = Track(p.Add(new EnvBaroGauge(p.Content, "AIR DENSITY")));
        densityGauge.SetHelp("Local air density relative to sea level standard (1.225 kg/m^3).");

        viewAirRow = Track(p.Add(new AvRow(p.Content)));
        viewAirRow.Help = "Camera-altitude cloud, precipitation, moisture and estimated temperature.";

        emptyRow = p.Add(new AvRow(p.Content));
        emptyRow.Set("NO MISSION LOADED", "", "", AvState.Inert);
        emptyRow.SetShown(false);
    }

    public void Apply(EnvData d, bool immediate = false)
    {
        if (d == null) return;
        SetEmpty(!d.HasMission);
        Console.Footer.Set(d.Footer, d.FooterState);
        if (!d.HasMission)
        {
            chips[0].Set("No mission", AvState.Inert);
            outlookHeldNote.SetShown(false);
            return;
        }
        chips[0].Set(d.ForecastHeld ? "Held" : "Live", d.ForecastHeld ? AvState.Caution : AvState.Ready);
        ApplyWeather(d);
        ApplySky(d);
    }

    private void SetEmpty(bool value)
    {
        if (value == empty) return;
        empty = value;
        cardSeen = profileSeen = sunSeen = moonSeen = windSeen = stormSeen = outlookSeen = densitySeen = false;
        viewKey = tileKey = long.MinValue;
        stateHelp = null;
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
            string visStr = d.VisibilityKm < 0f ? "visibility N/A" : "visibility " + AvNum.Fixed(d.VisibilityKm, d.VisibilityKm >= 10f ? 0 : 1) + " km";
            string skyWord = d.Cover < 0.1f ? "clear" : d.Cover < 0.35f ? "few" : d.Cover < 0.6f ? "scattered" : d.Cover < 0.85f ? "broken" : "overcast";
            string summary = "Ceiling " + AvNum.Fixed(d.Deck, 0) + " m " + skyWord + " · " + visStr;
            card.Set(cat, catState, summary, gusts, icing, shear, lightning, fog);
        }
        if (!string.Equals(stateHelp, d.Briefing, StringComparison.Ordinal))
        {
            stateHelp = d.Briefing;
            card.SetHelp(d.Briefing);
        }

        float vis = d.VisibilityKm;
        long tiles = (vis < 0f ? -1L : Mathf.RoundToInt(vis * 10f)) * 1000000L + Mathf.RoundToInt(rain * 100f) * 1000L + Mathf.RoundToInt(Mathf.Clamp01(d.NextFrac) * 100f);
        if (tiles != tileKey || tileNext != d.Next)
        {
            tileKey = tiles; tileNext = d.Next;
            visTile.Set(vis < 0f ? "—" : AvNum.Fixed(vis, vis >= 10f ? 0 : 1), vis < 0f ? "" : " km",
                "", vis < 0f ? 0f : Mathf.Clamp01(vis / 25f),
                vis < 0f ? AvState.Inert : vis < 1.5f ? AvState.Danger : vis < 5f ? AvState.Caution : AvState.Ready);
            AvState rainState = rain > 0.6f ? AvState.Danger : rain > 0.15f ? AvState.Caution : AvState.Ready;
            string rainSub = rain <= 0.02f ? "dry now" : d.Snow ? "snow" : rain > 0.6f ? "heavy rain" : "showers";
            rainTile.Set(AvNum.Fixed(rain * 100f, 0), " %", rainSub, rain, rainState);

            string nextVal = string.IsNullOrEmpty(d.Next) ? "—"
                : d.Next.StartsWith("NEXT ", StringComparison.OrdinalIgnoreCase) ? d.Next.Substring(5) : d.Next;
            string nextSub = d.ForecastHeld ? "tape paused" : d.NextMarker.Length > 0 ? d.NextMarker : d.Story;
            nextTile.Set(nextVal, "", string.IsNullOrEmpty(nextSub) ? "steady" : nextSub, d.NextFrac,
                d.ForecastHeld ? AvState.Caution : AvState.Info);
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
            AvState riskState = pct >= 65 || d.Regime == WeatherRegimeType.Storm ? AvState.Danger
                : pct >= 30 || stormAt >= 0 ? AvState.Caution : AvState.Ready;
            string word = riskState == AvState.Danger ? "High" : riskState == AvState.Caution ? "Moderate" : "Low";
            stormHead.SetCaption(word + " · " + pct + "%");
            stormBar.Set(pct, riskState);
        }

        string status; AvState statusState;
        if (!d.HasCamera) { status = "Camera unavailable"; statusState = AvState.Inert; }
        else if (d.CameraAlt < d.Deck - 50f) { status = "Below cloud base"; statusState = AvState.Info; }
        else if (d.CameraAlt < d.Top - 50f) { status = "In cloud layer"; statusState = AvState.Caution; }
        else { status = "Above cloud top"; statusState = AvState.Ready; }
        if (Moved(ref profileKey, ref profileSeen, HashCode.Combine(Mathf.RoundToInt(d.Deck / 5f), Mathf.RoundToInt(d.Top / 5f),
                Mathf.RoundToInt(d.CameraAlt / 5f), d.HasCamera, (int)statusState, d.Code)))
        {
            profileHead.SetCaption(status);
            profile.Set(new EnvProfileData
            {
                Base = d.Deck, Top = d.Top, CameraAlt = d.CameraAlt, HasCamera = d.HasCamera,
                Code = d.Code, State = statusState, Status = status,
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
                string fall = WeatherClimate.Snow(d.ViewTemperature) >= 0.5f ? "Snow" : "Rain";
                string air = wet ? fall : coldWet ? "Cold moisture" : cloud ? "In cloud" : "Clear air";
                viewAirRow.Set("Air at camera · " + air,
                    "Cloud " + AvNum.Percent(d.ViewCloud) + " · " + fall + " " + AvNum.Percent(d.ViewRain) +
                    " · Moisture " + AvNum.Percent(d.ViewMoisture),
                    AvNum.Fixed(d.ViewTemperature, 0) + "°C", coldWet ? AvState.Caution : AvState.Info);
            }
        }

        float rho = d.AirDensity > 0f ? d.AirDensity
            : d.DensityByAlt != null && d.DensityByAlt.Length > 0 ? d.DensityByAlt[0] : 1.225f;
        int slPct = Mathf.RoundToInt(rho / 1.225f * 100f);
        if (Moved(ref densityKey, ref densitySeen, slPct))
        {
            densityGauge.Set(Mathf.Clamp01(slPct / 120f), slPct + "% SL · " + AvNum.Fixed(rho, 2) + " kg/m³",
                slPct < 55 ? AvState.Caution : AvState.Ready);
        }

        bool hasForecast = rows != null && rows.Length > 0;
        outlook.SetShown(hasForecast);
        coverEq.SetShown(hasForecast);
        outlookHeldNote.SetShown(!hasForecast && d.ForecastHeld);
        if (!hasForecast)
        {
            if (d.ForecastHeld)
            {
                outlookHead.SetCaption("OUTLOOK HELD");
                outlookHeldNote.Set("OUTLOOK HELD · Weather tape paused at current conditions.", AvState.Caution);
            }
            else
            {
                outlookHead.SetCaption("unavailable");
            }
            return;
        }

        outlookHead.SetCaption("wind from · knots");
        if (!outlookHelpSet || outlookAtPos != d.AtPosition)
        {
            outlookAtPos = d.AtPosition;
            outlookHelpSet = true;
            outlook.SetHelp(d.AtPosition ? OutlookAtPosHelp : OutlookMovingHelp);
        }
        int cellCount = Mathf.Min(5, rows.Length);
        int nextOutlookKey = HashCode.Combine(cellCount, d.Snow, d.WindFrom, Mathf.RoundToInt(d.WindKts));
        for (int i = 0; i < cellCount; i++)
        {
            EnvForecastRow r = rows[i];
            AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
            nextOutlookKey = HashCode.Combine(nextOutlookKey, r.OffsetMinutes, (int)r.Regime, r.Code, AvBindMath.QuantizeStep(r.Rain, 0.01f), (int)st);
        }
        if (Moved(ref outlookKey, ref outlookSeen, nextOutlookKey))
        {
            string windCol = AvNum.Fixed(d.WindFrom, 0).PadLeft(3, '0') + "/" + AvNum.Fixed(d.WindKts, 0).PadLeft(2, '0');
            for (int i = 0; i < cellCount; i++)
            {
                EnvForecastRow r = rows[i];
                AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                    : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
                outlook.Set(i, OffsetLabel(i, r.OffsetMinutes), i == 0, r.Regime, RegimeWord(r.Regime, d.Snow), windCol, r.Rain, st, true, d.Snow);
            }
            coverEq.Set(d.Story.Length > 0 ? d.Story + (d.NextMarker.Length > 0 ? " · " + d.NextMarker : "") : "", AvState.Info);
        }
    }

    private static string OffsetLabel(int index, int minutes)
    {
        if (index == 0) return "Now";
        if (minutes >= 60 && minutes % 60 == 0) return "+" + (minutes / 60) + " h";
        return "+" + minutes + " m";
    }

    private static string RegimeWord(WeatherRegimeType type, bool snow) => type switch
    {
        WeatherRegimeType.Clear => "Clear",
        WeatherRegimeType.Fair => "Fair",
        WeatherRegimeType.Scattered => "Scattered",
        WeatherRegimeType.Broken => "Broken",
        WeatherRegimeType.Overcast => "Overcast",
        WeatherRegimeType.RainSquall => snow ? "Snow" : "Showers",
        WeatherRegimeType.Storm => "Storm",
        _ => "Clouds",
    };

    private void ApplySky(EnvData d)
    {
        bool lowLight = d.SunElevation <= -6f, strongWind = d.WindKts > 30f;
        AvState lightState = lowLight ? AvState.Caution : AvState.Info;
        AvState windState = strongWind ? AvState.Caution : AvState.Info;

        string solar = d.PolarDay ? "polar day" : d.PolarNight ? "polar night"
            : d.SunElevation > 0f ? "daylight" : d.SunElevation > -6f ? "twilight" : "night";
        string events = d.PolarDay || d.PolarNight ? "" : d.SunEvent;
        if (Moved(ref sunKey, ref sunSeen, HashCode.Combine(Mathf.RoundToInt(d.SunElevation * 10f), Mathf.RoundToInt(d.TimeOfDay * 60f),
                Mathf.RoundToInt(d.Sunrise * 60f) * 4096 + Mathf.RoundToInt(d.Sunset * 60f), d.PolarDay, d.PolarNight, solar, events)))
        {
            string sunMain = d.PolarDay || d.PolarNight ? EnvSunCard.Hhmm(d.TimeOfDay)
                : d.SunElevation > 0f ? EnvSunCard.Hhmm(d.Sunset) : EnvSunCard.Hhmm(d.Sunrise);
            string sunSub = d.PolarDay || d.PolarNight ? solar
                : d.SunElevation > 0f ? "sunset" : "sunrise";
            sunTile.Set(sunMain, "", sunSub, 0f, lightState);
        }

        if (Moved(ref moonKey, ref moonSeen, HashCode.Combine(d.MoonPhase, Mathf.RoundToInt(d.MoonLit * 100f), d.MoonWaxing, d.Moonless)))
        {
            string moonSub = d.Moonless ? "new moon" : d.MoonWaxing ? "waxing" : "waning";
            moonTile.Set(AvNum.Fixed(d.MoonLit * 100f, 0), "%", moonSub, d.MoonLit, AvState.Info);
        }

        if (Moved(ref windKey, ref windSeen, HashCode.Combine(Mathf.RoundToInt(d.WindKts), d.WindFrom, Mathf.RoundToInt(d.Turbulence * 100f), (int)windState)))
        {
            string wVal = AvNum.Fixed(d.WindFrom, 0).PadLeft(3, '0') + "°";
            string wUnit = AvNum.Fixed(d.WindKts, 0) + " kt";
            string wSub = "turb " + AvNum.Fixed(d.Turbulence, 2);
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
}
