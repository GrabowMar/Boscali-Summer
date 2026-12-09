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
    public string Title = "", Footer = "", Next = "";
    public AvState FooterState = AvState.Info;
    public float NextFrac;
    public WeatherRegimeType Regime;
    public string Code = "", Name = "", Briefing = "";
    public string Story = "", Role = "", NextMarker = "";
    public bool ForecastHeld, AtPosition;
    public string Metar = "";
    public float Cover, Deck, Top, VisibilityKm = -1f, Rain, Turbulence;
    // Surface precipitation falls as snow (now and, for want of a forecast temperature, the next hour).
    public bool Snow;
    public float WindKts;
    public int WindFrom, WindTo;
    public bool HasCamera;
    public float CameraAlt, AirDensity, SoundSpeed;
    public float[] DensityByAlt;
    public bool HasViewAir;
    public float ViewCloud, ViewRain, ViewMoisture, ViewTemperature;
    public float SunElevation, SunAzimuth, TimeOfDay, Sunrise, Sunset;
    public bool PolarDay, PolarNight;
    public string SunEvent = "";
    public string MoonPhase = "";
    public float MoonLit, MoonGlow;
    public bool MoonWaxing = true, Moonless;
    public EnvForecastRow[] Forecast;
}

internal sealed class WeatherEnvView
{
    private readonly List<AvPart> parts = new List<AvPart>(8);
    private AvCard condCard, profileCard, almanacCard;
    private AvRow emptyRow;
    private EnvStateRow stateRow;
    private AvRow briefRow;
    private AvRow coverEq;
    private AvNote outlookHeldNote;
    private EnvConditionCard card;
    private AvGauge visGauge, rainGauge, turbGauge, densityGauge, soundGauge, nextGauge;
    private AvHazardBar stormBar;
    private AvRow viewAirRow;
    private EnvProfile profile;
    private EnvOutlookStrip outlook;
    private EnvSunCard sun;
    private EnvMoonCard moon;
    private EnvWindCard wind;

    private const string OutlookAtPosHelp =
        "NEXT 60 MIN, AT POSITION: the sky over where you are now, at +5, +10, +15, +30 and +60 minutes. The bar under each icon is the chance of rain; amber or red marks rain or a storm.";
    private const string OutlookMovingHelp =
        "NEXT 60 MIN: the sky over where you are now, at +5 to +60 minutes. You are moving fast, so you will not be here then. The bar is the chance of rain.";

    private string briefStory, briefRole, briefMarker, tileNext, stateHelp, coverEqText;
    private bool briefHeld, outlookAtPos, outlookHelpSet;
    private long viewKey = long.MinValue, tileKey = long.MinValue, atmoKey = long.MinValue;
    private int cardKey, profileKey, sunKey, moonKey, windKey, stormKey, outlookKey;
    private bool cardSeen, profileSeen, sunSeen, moonSeen, windSeen, stormSeen, outlookSeen;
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
        Console = AvConsole.Build(root, id, "WEATHER", 1, width, height);
        BuildPage(Console.Page(0));
        Console.Orders(0, "Read the flight category first: IFR and LIFR are instrument weather.");
    }

    public void Finish() => Console.Finish();

    private T Track<T>(T part) where T : AvPart { parts.Add(part); return part; }

    private void BuildPage(AvFlow p)
    {
        condCard = Track(p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "FLIGHT CONDITIONS & VISIBILITY")));
        AvFlow cf = condCard.Flow;
        cf.Section(AvIcon.Cloud, "CURRENT CONDITIONS", "AT YOUR POSITION");
        card = cf.Add(new EnvConditionCard(cf.Content));
        card.SetHelp("SKY: the sky code and word for the current weather state, how much of the sky the cloud covers, and the flight category from visibility and ceiling (VFR good, MVFR marginal, IFR poor, LIFR very poor).");

        visGauge = new AvGauge(cf.Content, "VIS KM");
        rainGauge = new AvGauge(cf.Content, "RAIN");
        turbGauge = new AvGauge(cf.Content, "TURB");
        visGauge.Help = "VIS KM: horizontal visibility in kilometres. The ladder is full at 10 km or more.";
        rainGauge.Help = "RAIN: current rain intensity, as a percentage of the heaviest rain.";
        turbGauge.Help = "TURB: atmospheric turbulence index at your altitude.";
        cf.Row(visGauge, rainGauge, turbGauge);

        stateRow = cf.Add(new EnvStateRow(cf.Content));
        stateRow.SetHelp("");
        viewAirRow = cf.Add(new AvRow(cf.Content));
        viewAirRow.Help = "VIEW AIR: conditions at the current camera. Cloud density follows visible cloud bodies, including clear gaps. Rain is falling precipitation; cloud moisture can wet the glass without rain. Temperature is the local weather estimate at altitude.";

        profileCard = Track(p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "CLOUD PROFILE & 60-MIN OUTLOOK")));
        AvFlow pf = profileCard.Flow;
        pf.Section(AvIcon.CloudRain, "CLOUD & FORECAST", "PROFILE · +60 MIN");
        stormBar = pf.Add(new AvHazardBar(pf.Content, "STORM RISK"));
        stormBar.SetShown(false);
        profile = pf.Add(new EnvProfile(pf.Content));
        profile.SetHelp("PROFILE: the cloud layer as a slab between its base and top on a metre scale, with your altitude as a dashed level. The line under the top edge says whether you are below, inside or above the cloud.");
        briefRow = pf.Add(new AvRow(pf.Content));
        briefRow.Help = "The weather system overhead, its movement and the next front.";
        outlook = pf.Add(new EnvOutlookStrip(pf.Content, WeatherForecast.DefaultOffsetsMinutes.Length));
        outlook.SetHelp(OutlookMovingHelp);
        outlookAtPos = false;
        outlookHelpSet = true;
        coverEq = pf.Add(new AvRow(pf.Content));
        coverEq.Help = "Cloud cover and base evolution over the next 60 minutes.";
        coverEq.SetShown(false);
        outlookHeldNote = pf.Add(new AvNote(pf.Content, AvTextRole.Label, emphasize: true) { CollapseEmpty = true });
        outlookHeldNote.Set("", AvState.Inert);
        outlookHeldNote.SetShown(false);

        almanacCard = Track(p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "ATMOSPHERE · WIND · SOLAR / LUNAR")));
        AvFlow af = almanacCard.Flow;
        af.Section(AvIcon.Wind, "ATMOSPHERE & ALMANAC", "AIR · WIND · SKY");
        densityGauge = new AvGauge(af.Content, "AIR DENSITY");
        soundGauge = new AvGauge(af.Content, "MACH 1");
        nextGauge = new AvGauge(af.Content, "NEXT FRONT");
        densityGauge.Help = "AIR DENSITY: relative air density at camera altitude compared to sea level (100% SL).";
        soundGauge.Help = "MACH 1: local speed of sound at camera altitude.";
        nextGauge.Help = "NEXT FRONT: distance to the next front ahead, with the ladder full at 150 km. HELD means the tape is not moving.";
        af.Row(densityGauge, soundGauge, nextGauge);
        wind = af.Add(new EnvWindCard(af.Content));
        wind.SetHelp("WIND: the tape runs N-E-S-W-N and its cursor marks the direction the wind comes FROM. Exact FROM and TO bearings are listed beside it. The bar is turbulence: amber above 0.35, red above 0.6.");
        sun = af.Add(new EnvSunCard(af.Content));
        sun.SetHelp("SUN: the strip spans midnight to midnight. Bright hourly blocks indicate daylight; the vertical cursor is the current time. Elevation, bearing and sunrise/sunset are listed beside it. Below about -6 degrees expect poor visual range.");
        moon = af.Add(new EnvMoonCard(af.Content));
        moon.SetHelp("MOON: phase, illuminated fraction and natural moonlight level. The labeled meter shows illumination; a new moon means dark nights.");

        emptyRow = p.Add(new AvRow(p.Content));
        emptyRow.Set("NO MISSION LOADED", "", "", AvState.Inert);
        emptyRow.SetShown(false);
    }

    public void Apply(EnvData d, bool immediate = false)
    {
        if (d == null) return;
        if (!string.IsNullOrEmpty(d.Title)) Console.SetTitle(d.Title);
        SetEmpty(!d.HasMission);
        Console.Footer.Set(d.Footer, d.FooterState);
        if (!d.HasMission)
        {
            stormBar.SetShown(false);
            outlook.SetShown(false);
            coverEq.SetShown(false);
            outlookHeldNote.SetShown(false);
            if (immediate) Console.Page(0).Relayout();
            return;
        }
        ApplyWeather(d);
        ApplySky(d);
        if (immediate) Console.Page(0).Relayout();
    }

    private void SetEmpty(bool value)
    {
        if (value == empty) return;
        empty = value;
        cardSeen = profileSeen = sunSeen = moonSeen = windSeen = stormSeen = outlookSeen = false;
        viewKey = tileKey = atmoKey = long.MinValue;
        briefStory = null;
        stateHelp = null;
        coverEqText = null;
        foreach (AvPart part in parts) part.SetShown(!value);
        if (value)
        {
            outlook.SetShown(false);
            coverEq.SetShown(false);
            outlookHeldNote.SetShown(false);
        }
        emptyRow.SetShown(value);
    }

    private static string Tag(string text, AvState st) =>
        (st == AvState.Caution || st == AvState.Danger ? AvStates.Glyph(st) : "") + text;

    private static float IsaDensity(float altMetres)
    {
        float alt = Mathf.Max(0f, altMetres);
        float tempK = alt < 11000f ? 288.15f - 0.0065f * alt : 216.65f;
        return alt < 11000f
            ? 1.225f * Mathf.Pow(tempK / 288.15f, 4.2561f)
            : 0.3639f * Mathf.Exp(-(alt - 11000f) / 6341.62f);
    }

    private static float IsaSoundSpeed(float altMetres)
    {
        float alt = Mathf.Max(0f, altMetres);
        float tempK = alt < 11000f ? 288.15f - 0.0065f * alt : 216.65f;
        return 20.0468f * Mathf.Sqrt(tempK);
    }

    private void ApplyWeather(EnvData d)
    {
        float rain = Mathf.Clamp01(d.Rain);
        float turb = Mathf.Clamp01(d.Turbulence);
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
                string fall = WeatherClimate.Snow(d.ViewTemperature) >= 0.5f ? "SNOW" : "RAIN";
                string air = wet ? fall : coldWet ? "COLD MOISTURE" : cloud ? "IN CLOUD" : "CLEAR AIR";
                viewAirRow.Set("VIEW AIR · " + air,
                    "CLOUD " + AvNum.Percent(d.ViewCloud) + " · " + fall + " " + AvNum.Percent(d.ViewRain) +
                    " · MOISTURE " + AvNum.Percent(d.ViewMoisture),
                    AvNum.Fixed(d.ViewTemperature, 0) + "°C EST", coldWet ? AvState.Caution : AvState.Info);
            }
        }
        FlightCat(d, out string cat, out AvState catState);

        int lit = EnvStateRow.LitFor(d.Regime);
        if (d.VisibilityKm >= 0f && d.VisibilityKm < 5f) lit |= EnvStateRow.Mist;
        stateRow.SetSnow(d.Snow);
        stateRow.Set(lit, RegimeState(d.Regime));
        if (!string.Equals(stateHelp, d.Briefing, StringComparison.Ordinal))
        {
            stateHelp = d.Briefing;
            stateRow.SetHelp(d.Briefing);
        }
        briefRow.SetShown(d.Story.Length > 0);
        if (d.Story.Length > 0 && (briefStory != d.Story || briefRole != d.Role || briefMarker != d.NextMarker || briefHeld != d.ForecastHeld))
        {
            briefStory = d.Story; briefRole = d.Role; briefMarker = d.NextMarker; briefHeld = d.ForecastHeld;
            string role = d.Role.Length > 0 && !string.Equals(d.Role, d.Story, StringComparison.OrdinalIgnoreCase)
                ? " · " + d.Role.ToUpperInvariant() : "";
            briefRow.Set(d.Story.ToUpperInvariant() + role,
                d.NextMarker, d.ForecastHeld ? "HELD" : "MOVING", d.ForecastHeld ? AvState.Inert : AvState.Info);
        }

        if (Moved(ref cardKey, ref cardSeen, HashCode.Combine(d.Code, d.Name, d.Metar, (int)d.Regime, Mathf.RoundToInt(d.Cover * 100f), cat, (int)catState, d.Snow)))
            card.Set(new EnvSky
            {
                Code = d.Code, Word = d.Name, Metar = d.Metar, Regime = d.Regime, Snow = d.Snow,
                Cover = d.Cover, State = RegimeState(d.Regime), Category = cat, CategoryState = catState,
            });

        float vis = d.VisibilityKm;
        long tiles = (vis < 0f ? -1L : Mathf.RoundToInt(vis * 10f)) * 1000000L + Mathf.RoundToInt(rain * 100f) * 1000L + Mathf.RoundToInt(turb * 100f);
        if (tiles != tileKey)
        {
            tileKey = tiles;
            visGauge.Set(vis < 0f ? 0f : Mathf.Clamp01(vis / 10f), vis < 0f ? "—" : vis >= 10f ? "10+" : AvNum.Fixed(vis, 1),
                vis < 0f ? AvState.Inert : vis < 1.5f ? AvState.Danger : vis < 5f ? AvState.Caution : AvState.Ready);
            AvState rainState = rain > 0.6f ? AvState.Caution : AvState.Ready;
            rainGauge.Set(rain, Tag(AvNum.Percent(rain), rainState), rainState);
            AvState turbState = d.Turbulence >= 0.6f ? AvState.Danger : d.Turbulence >= 0.35f ? AvState.Caution : AvState.Ready;
            turbGauge.Set(Mathf.Clamp01(d.Turbulence / 0.8f), Tag(AvNum.Fixed(d.Turbulence, 2), turbState), turbState);
        }

        float slDensity = d.DensityByAlt != null && d.DensityByAlt.Length > 0 && d.DensityByAlt[0] > 0.01f
            ? d.DensityByAlt[0] : 1.225f;
        float airDensity = d.AirDensity > 0.01f ? d.AirDensity : IsaDensity(d.HasCamera ? d.CameraAlt : 0f);
        float densityRatio = Mathf.Clamp01(airDensity / slDensity);
        int densityPct = Mathf.RoundToInt(densityRatio * 100f);
        float soundMs = d.SoundSpeed > 1f ? d.SoundSpeed : IsaSoundSpeed(d.HasCamera ? d.CameraAlt : 0f);
        long nextAtmo = densityPct * 100000L + Mathf.RoundToInt(soundMs) * 100L + Mathf.RoundToInt(Mathf.Clamp01(d.NextFrac) * 100f);
        if (nextAtmo != atmoKey || tileNext != d.Next)
        {
            atmoKey = nextAtmo; tileNext = d.Next;
            densityGauge.Set(densityRatio, AvNum.Fixed(densityPct, 0) + "% SL",
                densityPct < 45 ? AvState.Caution : AvState.Ready);
            soundGauge.Set(Mathf.Clamp01((soundMs - 280f) / 70f), AvNum.Fixed(soundMs, 0) + " M/S", AvState.Info);
            nextGauge.Set(Mathf.Clamp01(d.NextFrac), d.Next, AvState.Ready);
        }

        EnvForecastRow[] rows = d.Forecast;
        int stormAt = -1;
        if (rows != null)
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Regime == WeatherRegimeType.Storm) { stormAt = rows[i].OffsetMinutes; break; }
        int stormKeyVal = d.Regime == WeatherRegimeType.Storm ? -2 : stormAt;
        if (Moved(ref stormKey, ref stormSeen, stormKeyVal))
        {
            if (d.Regime == WeatherRegimeType.Storm)
            {
                stormBar.SetShown(true);
                stormBar.Set(1f, "ACTIVE", AvState.Danger);
            }
            else if (stormAt >= 0)
            {
                stormBar.SetShown(true);
                stormBar.Set(Mathf.Clamp01(1f - stormAt / 90f), "+" + stormAt + " MIN", AvState.Caution);
            }
            else stormBar.SetShown(false);
        }

        string status; AvState statusState;
        if (!d.HasCamera) { status = "CAMERA UNAVAILABLE"; statusState = AvState.Inert; }
        else if (d.CameraAlt < d.Deck - 50f) { status = "BELOW CLOUD BASE"; statusState = AvState.Info; }
        else if (d.CameraAlt < d.Top - 50f) { status = "IN CLOUD LAYER"; statusState = AvState.Caution; }
        else { status = "ABOVE CLOUD TOP"; statusState = AvState.Ready; }
        if (Moved(ref profileKey, ref profileSeen, HashCode.Combine(Mathf.RoundToInt(d.Deck / 5f), Mathf.RoundToInt(d.Top / 5f),
                Mathf.RoundToInt(d.CameraAlt / 5f), d.HasCamera, (int)statusState)))
            profile.Set(new EnvProfileData
            {
                Base = d.Deck, Top = d.Top, CameraAlt = d.CameraAlt, HasCamera = d.HasCamera, State = statusState, Status = status,
            });

        bool hasForecast = rows != null && rows.Length > 0 && !d.ForecastHeld;
        outlook.SetShown(hasForecast);
        coverEq.SetShown(hasForecast);
        outlookHeldNote.SetShown(!hasForecast);
        if (!hasForecast)
        {
            outlookHeldNote.Set("OUTLOOK HELD · WEATHER TAPE STATIONARY", AvState.Caution);
            return;
        }
        outlookHeldNote.Set("", AvState.Inert);

        if (!outlookHelpSet || outlookAtPos != d.AtPosition)
        {
            outlookAtPos = d.AtPosition;
            outlookHelpSet = true;
            outlook.SetHelp(d.AtPosition ? OutlookAtPosHelp : OutlookMovingHelp);
        }

        EnvForecastRow first = rows[0], last = rows[rows.Length - 1];
        string eq = "COVER " + AvNum.Percent(first.Cover) + " -> " + AvNum.Percent(last.Cover) +
            (last.Deck > 0f ? " · BASE " + AvNum.Fixed(last.Deck, 0) + " M" : "");
        if (!string.Equals(coverEqText, eq, StringComparison.Ordinal))
        {
            coverEqText = eq;
            coverEq.Set("60-MIN TREND", eq, d.AtPosition ? "AT POS" : "LOCAL", AvState.Info);
        }

        int nextOutlookKey = HashCode.Combine(rows.Length, d.Snow);
        for (int i = 0; i < rows.Length; i++)
        {
            EnvForecastRow r = rows[i];
            AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
            nextOutlookKey = HashCode.Combine(nextOutlookKey, r.OffsetMinutes, (int)r.Regime, r.Code, AvBindMath.QuantizeStep(r.Rain, 0.01f), (int)st);
        }
        if (Moved(ref outlookKey, ref outlookSeen, nextOutlookKey))
        {
            for (int i = 0; i < rows.Length; i++)
            {
                EnvForecastRow r = rows[i];
                AvState st = r.Regime == WeatherRegimeType.Storm ? AvState.Danger
                    : r.Rain > 0.2f ? AvState.Caution : RegimeState(r.Regime);
                outlook.Set(i, OffsetLabel(i, r.OffsetMinutes), i == 0, r.Regime, r.Code, r.Rain, st, true, d.Snow);
            }
        }
    }

    private static string OffsetLabel(int index, int minutes)
    {
        if (index == 0) return "NOW";
        return minutes switch
        {
            5 => "+5",
            10 => "+10",
            15 => "+15",
            30 => "+30",
            60 => "+60",
            _ => "+" + minutes,
        };
    }

    private void ApplySky(EnvData d)
    {
        bool lowLight = d.SunElevation <= -6f, strongWind = d.WindKts > 30f;
        AvState lightState = lowLight ? AvState.Caution : AvState.Info;
        AvState windState = strongWind ? AvState.Caution : AvState.Info;

        string solar = d.PolarDay ? "POLAR DAY" : d.PolarNight ? "POLAR NIGHT"
            : d.SunElevation > 0f ? "DAYLIGHT" : d.SunElevation > -6f ? "CIVIL TWILIGHT" : "NIGHT";
        string events = d.PolarDay || d.PolarNight ? "" : d.SunEvent;
        if (Moved(ref sunKey, ref sunSeen, HashCode.Combine(Mathf.RoundToInt(d.SunElevation * 10f), Mathf.RoundToInt(d.SunAzimuth),
                Mathf.RoundToInt(d.TimeOfDay * 60f), Mathf.RoundToInt(d.Sunrise * 60f) * 4096 + Mathf.RoundToInt(d.Sunset * 60f),
                d.PolarDay, d.PolarNight, solar, events)))
            sun.Set(new EnvSun
            {
                Elevation = d.SunElevation, Azimuth = d.SunAzimuth, TimeOfDay = d.TimeOfDay, Sunrise = d.Sunrise, Sunset = d.Sunset,
                PolarDay = d.PolarDay, PolarNight = d.PolarNight, Light = solar, Event = events, LightState = lightState,
            });

        if (Moved(ref moonKey, ref moonSeen, HashCode.Combine(d.MoonPhase, Mathf.RoundToInt(d.MoonLit * 100f), Mathf.RoundToInt(d.MoonGlow * 100f), d.MoonWaxing, d.Moonless)))
            moon.Set(new EnvMoon
            {
                Phase = d.MoonPhase, Lit = d.MoonLit, Glow = d.MoonGlow, Waxing = d.MoonWaxing, Moonless = d.Moonless,
            });

        AvState turbState = d.Turbulence >= 0.6f ? AvState.Danger : d.Turbulence >= 0.35f ? AvState.Caution : AvState.Ready;
        if (Moved(ref windKey, ref windSeen, HashCode.Combine(Mathf.RoundToInt(d.WindKts), d.WindFrom, d.WindTo, Mathf.RoundToInt(d.Turbulence * 100f), (int)windState)))
            wind.Set(new EnvWind
            {
                Kts = d.WindKts, From = d.WindFrom, To = d.WindTo, Turbulence = d.Turbulence,
                Cardinal = d.WindKts < 1f ? "" : WeatherWords.Cardinal(d.WindFrom),
                TurbWord = WeatherWords.Turbulence(d.Turbulence), TurbState = turbState, State = windState,
            });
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
