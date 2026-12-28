using System;
using System.Text;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal readonly struct ForecastStep
{
    public int OffsetMinutes { get; }
    public float Conditions { get; }
    public float CloudDeckMetres { get; }
    public float RainProbability { get; }
    public RegimeSnapshot Regime { get; }

    public ForecastStep(int offsetMinutes, float conditions, float cloudDeckMetres, float rainProbability,
        WeatherRegimeType? state = null)
    {
        OffsetMinutes = offsetMinutes;
        Conditions = Math.Max(0f, Math.Min(1f, conditions));
        CloudDeckMetres = cloudDeckMetres;
        RainProbability = Math.Max(0f, Math.Min(1f, rainProbability));
        Regime = state.HasValue ? RegimeSnapshot.FromType(state.Value) : RegimeSnapshot.FromConditions(Conditions);
    }
}

internal readonly struct SolarData
{
    public float ElevationDegrees { get; }
    public float AzimuthDegrees { get; }
    public float SunriseHour { get; }
    public float SunsetHour { get; }
    public bool PolarDay { get; }
    public bool PolarNight { get; }
    public float TimeToNextEventMinutes { get; }
    public string NextEventName { get; }

    public SolarData(float elevation, float azimuth, float sunriseHour, float sunsetHour,
        bool polarDay, bool polarNight, float timeToNextEvent, string nextEventName)
    {
        ElevationDegrees = elevation; AzimuthDegrees = azimuth;
        SunriseHour = sunriseHour; SunsetHour = sunsetHour;
        PolarDay = polarDay; PolarNight = polarNight;
        TimeToNextEventMinutes = timeToNextEvent; NextEventName = nextEventName;
    }
}

internal readonly struct LunarData
{
    public string PhaseName { get; }
    public float IlluminationFraction { get; }
    public float MoonlightIntensity { get; }
    public bool IsMoonless { get; }

    public LunarData(string phaseName, float illumination, float moonlightIntensity, bool isMoonless)
    {
        PhaseName = phaseName;
        IlluminationFraction = Math.Max(0f, Math.Min(1f, illumination));
        MoonlightIntensity = moonlightIntensity;
        IsMoonless = isMoonless;
    }
}

/// <summary>
/// Pure maths for sunrise and sunset, moon phase and wind text, plus the rough forecast shown while no weather field exists
/// yet; also turns game conditions into rain strength.
/// </summary>
internal static class WeatherForecast
{
    public const float Rad2Deg = (float)(180.0 / Math.PI);
    public const float Deg2Rad = (float)(Math.PI / 180.0);
    public static readonly int[] DefaultOffsetsMinutes = { 0, 5, 10, 15, 30, 60 };
    public const float RainThreshold = 0.60f;

    public static float RainIntensityFromConditions(float conditions)
    {
        if (conditions < RainThreshold) return 0f;
        return (float)Math.Max(0.0, Math.Min(1.0, (conditions - RainThreshold) / 0.35));
    }

    public static ForecastStep SampleForecast(float currentConditions, float baseCloudHeight,
        int seed, float elapsedSeconds, int offsetMinutes)
    {
        float futureElapsed = elapsedSeconds + (offsetMinutes * 60f);
        double wave1 = Math.Sin((futureElapsed / 1200.0) + (seed * 0.17));
        double wave2 = Math.Cos((futureElapsed / 2700.0) + (seed * 0.31));
        double wave3 = Math.Sin((futureElapsed / 5400.0) + (seed * 0.73));
        double delta = (wave1 * 0.15) + (wave2 * 0.10) + (wave3 * 0.05);
        float futureConditions = (float)Math.Max(0.0, Math.Min(1.0, currentConditions + delta));
        double deckRatio = 1.0 - Math.Pow(futureConditions, 1.5) * 0.65;
        float futureDeck = (float)Math.Max(800.0, baseCloudHeight * deckRatio);
        float rainProb = RainIntensityFromConditions(futureConditions);
        return new ForecastStep(offsetMinutes, futureConditions, futureDeck, rainProb);
    }

    // Unity's directional light points along the incoming rays. The weather display needs the vector toward the sun.
    public static SolarData SolarFromLight(float forwardX, float forwardY, float forwardZ,
        float axisX, float axisY, float axisZ, float timeOfDayHours) =>
        ComputeSolarData(-forwardX, -forwardY, -forwardZ, axisX, axisY, axisZ, timeOfDayHours);

    public static SolarData ComputeSolarData(float sunDirX, float sunDirY, float sunDirZ,
        float axisX, float axisY, float axisZ, float timeOfDayHours)
    {
        float mag = (float)Math.Sqrt(sunDirX * sunDirX + sunDirY * sunDirY + sunDirZ * sunDirZ);
        if (mag < 0.001f) { sunDirX = 0f; sunDirY = 1f; sunDirZ = 0f; mag = 1f; }
        float sx = sunDirX / mag, sy = sunDirY / mag, sz = sunDirZ / mag;

        float elevation = (float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, sy))) * Rad2Deg;
        float azimuth = (float)Math.Atan2(sx, sz) * Rad2Deg;
        if (azimuth < 0f) azimuth += 360f;

        float aMag = (float)Math.Sqrt(axisX * axisX + axisY * axisY + axisZ * axisZ);
        if (aMag < 0.001f) { axisX = 0f; axisY = 0f; axisZ = 1f; aMag = 1f; }
        float ax = axisX / aMag, ay = axisY / aMag, az = axisZ / aMag;

        float sunrise = -1f, sunset = -1f;
        bool alwaysAbove = true, alwaysBelow = true;
        const int sampleCount = 144;
        float prevElev = 0f;
        bool hasPrev = false;

        for (int i = 0; i <= sampleCount; i++)
        {
            float tHours = (i * 24f) / sampleCount;
            float hourDelta = tHours - timeOfDayHours;
            float angleRad = hourDelta * 15f * Deg2Rad;
            float cosA = (float)Math.Cos(angleRad), sinA = (float)Math.Sin(angleRad);
            float dot = ax * sx + ay * sy + az * sz;
            float crossY = az * sx - ax * sz;
            float rotY = sy * cosA + crossY * sinA + ay * dot * (1f - cosA);
            float elev = (float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, rotY))) * Rad2Deg;

            if (elev > 0f) alwaysBelow = false;
            if (elev < 0f) alwaysAbove = false;

            if (hasPrev)
            {
                if (prevElev <= 0f && elev > 0f && sunrise < 0f)
                    sunrise = ((i - 1 + (-prevElev / (elev - prevElev))) * 24f) / sampleCount;
                else if (prevElev >= 0f && elev < 0f && sunset < 0f)
                    sunset = ((i - 1 + (prevElev / (prevElev - elev))) * 24f) / sampleCount;
            }
            prevElev = elev;
            hasPrev = true;
        }

        bool polarDay = alwaysAbove, polarNight = alwaysBelow;
        float nextEventMinutes = -1f;
        string nextEvent = "---";

        if (!polarDay && !polarNight && sunrise >= 0f && sunset >= 0f)
        {
            float hoursToSunrise = (sunrise - timeOfDayHours + 24f) % 24f;
            float hoursToSunset = (sunset - timeOfDayHours + 24f) % 24f;
            if (hoursToSunrise < hoursToSunset) { nextEvent = "SUNRISE"; nextEventMinutes = hoursToSunrise * 60f; }
            else { nextEvent = "SUNSET"; nextEventMinutes = hoursToSunset * 60f; }
        }

        return new SolarData(elevation, azimuth, sunrise, sunset, polarDay, polarNight, nextEventMinutes, nextEvent);
    }

    public static LunarData ComputeLunarData(float moonPhase, float baseMoonlight = 0.05f)
    {
        float phase = moonPhase % 1f;
        if (phase < 0f) phase += 1f;
        float illumination = (float)(0.5 * (1.0 - Math.Cos(phase * Math.PI * 2.0)));
        float moonlight = baseMoonlight * illumination;
        string name = phase < 0.03f || phase > 0.97f ? "New Moon"
            : phase < 0.22f ? "Waxing Crescent"
            : phase < 0.28f ? "First Quarter"
            : phase < 0.47f ? "Waxing Gibbous"
            : phase < 0.53f ? "Full Moon"
            : phase < 0.72f ? "Waning Gibbous"
            : phase < 0.78f ? "Last Quarter"
            : "Waning Crescent";
        return new LunarData(name, illumination, moonlight, illumination < 0.02f);
    }

    public static void FormatWind(float vx, float vz, out float speedKts, out int towardsDeg, out int fromDeg)
    {
        float speedMs = (float)Math.Sqrt(vx * vx + vz * vz);
        speedKts = speedMs * 1.943844f;
        if (speedMs < 0.1f) { towardsDeg = 0; fromDeg = 0; return; }
        towardsDeg = (int)Math.Round(Math.Atan2(vx, vz) * Rad2Deg);
        if (towardsDeg < 0) towardsDeg += 360;
        towardsDeg %= 360;
        fromDeg = (towardsDeg + 180) % 360;
    }
}

internal readonly struct EnvBriefing
{
    public readonly string SkyName, Metar, Story, Role, NextMarker;
    public readonly int SkyNumber;
    public readonly float NextKm;
    public readonly bool Held;
    public readonly bool AtPosition;

    public EnvBriefing(string skyName, int skyNumber, string metar, string story, string role, string nextMarker, float nextKm, bool held, bool atPosition)
    {
        SkyName = skyName; SkyNumber = skyNumber; Metar = metar; Story = story; Role = role; NextMarker = nextMarker; NextKm = nextKm; Held = held; AtPosition = atPosition;
    }
}

internal static class EnvBriefings
{
    public const float AtPositionMaxGroundSpeed = 40f;
    public const string NoFront = "NO FRONT AHEAD";

    public static EnvBriefing Build(WeatherTape tape, TapeFrame frame, in WeatherPoint at, float x, float z, float groundSpeed, bool moving)
    {
        float s = frame.S(x, z);
        int sky = tape.SkyIndexAt(s);
        string name = sky >= 0 && sky < SkyLibrary.Count ? SkyLibrary.Get(sky).Name : "-";
        TapeSegment seg = SegmentAt(tape, s);
        string story = seg.Story >= 0 ? WeatherStories.Name(seg.Story) : "Opening";
        return new EnvBriefing(name, sky + 1, WeatherMetar.Line(at), story, seg.Label ?? "", NextMarker(tape, frame, x, z, s, out float nextKm), nextKm,
            !moving, groundSpeed < AtPositionMaxGroundSpeed);
    }

    public static TapeSegment SegmentAt(WeatherTape tape, float s)
    {
        int found = 0;
        for (int i = 0; i < tape.Segments.Length; i++)
            if (s >= tape.Segments[i].S0) found = i;
        return tape.Segments[found];
    }

    public static string NextMarker(WeatherTape tape, TapeFrame frame, float x, float z, float s, out float km)
    {
        km = -1f;
        float slope = frame.MeanderSlope(frame.Across(x, z));
        int best = -1;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < tape.Markers.Count; i++)
        {
            float d = tape.Markers.Distance(i, s, slope);
            if (d < 0f && -d < bestDistance) { best = i; bestDistance = -d; }
        }
        if (best < 0) return NoFront;
        km = bestDistance * 0.001f;
        float bearing = WeatherMath.VectorToHeading(frame.UX, frame.UZ);
        return MetOfficeText.FrontWord(MetOfficeTapeFill.KindOf(tape.Markers.Items[best].Kind)) + " " + MetOfficeText.Where(bestDistance * 0.001f, bearing);
    }
}

internal static class EnvForecast
{
    public static void Fill(ForecastStep[] into, WeatherField scratch, WeatherKey key, float now, float halfX, float halfZ, float hourOfDay,
        int[] offsetsMinutes, float x, float z, bool moving, float? forcedRain)
    {
        for (int i = 0; i < into.Length && i < offsetsMinutes.Length; i++)
        {
            scratch.Build(key, now + offsetsMinutes[i] * 60f, halfX, halfZ, hourOfDay, 1f, moving);
            WeatherPoint p = scratch.Sample(x, z);
            into[i] = new ForecastStep(offsetsMinutes[i], p.SkyCover, p.NativeDeck,
                forcedRain ?? Math.Max(0f, Math.Min(1f, p.RainRate / 20f)), SkyMath.ClassOf(scratch.RowAt(x, z)));
        }
    }
}

internal enum FlightCategory : byte { Vfr = 0, Mvfr = 1, Ifr = 2, Lifr = 3 }

internal static class WeatherWords
{
    private static readonly string[] Cardinals =
    {
        "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
        "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW",
    };

    public static string Cardinal(float bearing)
    {
        int index = (int)Math.Round(Scalar.Wrap360(bearing) / 22.5f) % 16;
        return Cardinals[index];
    }

    public static FlightCategory Category(float visibilityKm, float ceilingMetres)
    {
        float ceilingFeet = ceilingMetres * 3.28084f;
        if (visibilityKm < 1.6f || ceilingFeet < 500f) return FlightCategory.Lifr;
        if (visibilityKm < 4.8f || ceilingFeet < 1000f) return FlightCategory.Ifr;
        if (visibilityKm < 8f || ceilingFeet < 3000f) return FlightCategory.Mvfr;
        return FlightCategory.Vfr;
    }

    public static string CategoryName(FlightCategory category) => category switch
    {
        FlightCategory.Mvfr => "MVFR",
        FlightCategory.Ifr => "IFR",
        FlightCategory.Lifr => "LIFR",
        _ => "VFR",
    };
}

internal static class WeatherMetar
{
    public const float FeetPerMetre = 3.28084f;

    public static string Oktas(float cover)
    {
        if (cover < 0.05f) return "";
        if (cover < 0.19f) return "FEW";
        if (cover < 0.44f) return "SCT";
        if (cover < 0.81f) return "BKN";
        return "OVC";
    }

    public static string Height(float metres)
    {
        int hundreds = (int)Math.Round(Math.Max(0f, metres) * FeetPerMetre / 100f);
        return Math.Min(999, hundreds).ToString("000");
    }

    public static string Rain(float mmPerHour)
    {
        if (mmPerHour < 0.1f) return "";
        return mmPerHour < 2.5f ? "-RA" : mmPerHour < 10f ? "RA" : "+RA";
    }

    public static string Line(in WeatherPoint p)
    {
        var text = new StringBuilder();
        void Group(float cover, float baseMetres)
        {
            string oktas = Oktas(cover);
            if (oktas.Length == 0) return;
            if (text.Length > 0) text.Append(' ');
            text.Append(oktas).Append(Height(baseMetres));
        }
        Group(p.LowCover, p.CloudBase);
        Group(p.MidCover, p.MidBase);
        Group(p.HighCover, p.HighBase);
        if (text.Length == 0) text.Append("SKC");
        bool climate = WeatherClimate.Local != null;
        string rain = Rain(p.RainRate);
        if (rain.Length > 0) text.Append(' ').Append(WeatherClimate.Snow(p.Temperature) >= 0.5f ? rain.Replace("RA", "SN") : rain);
        if (p.LightningRate > 0.05f) text.Append(" TS");
        if (climate) text.Append(' ').Append(WeatherClimate.MetarDegrees(p.Temperature)).Append('/').Append(WeatherClimate.MetarDegrees(p.Dewpoint));
        return text.ToString();
    }
}

internal static class SkySummary
{
    public const float OpaqueEffective = 0.5f;
    public const float PresentCover = 0.05f;
    public const float MinDeck = 250f, MaxDeck = 9500f;
    public const float RainBearing = 0.1f;

    public static void NativeDeck(float lowCover, float lowBase, float lowTop,
        float midCover, float midOpacity, float midBase, float midTop,
        float highCover, float highOpacity, float highBase, float highTop, out float deckBase, out float deckTop)
    {
        if (lowCover >= OpaqueEffective) { Pick(lowBase, lowTop, out deckBase, out deckTop); return; }
        if (midCover * midOpacity >= OpaqueEffective) { Pick(midBase, midTop, out deckBase, out deckTop); return; }
        if (highCover * highOpacity >= OpaqueEffective) { Pick(highBase, highTop, out deckBase, out deckTop); return; }
        if (lowCover >= PresentCover) { Pick(lowBase, lowTop, out deckBase, out deckTop); return; }
        if (midCover >= PresentCover) { Pick(midBase, midTop, out deckBase, out deckTop); return; }
        if (highCover >= PresentCover) { Pick(highBase, highTop, out deckBase, out deckTop); return; }
        Pick(lowBase, lowTop, out deckBase, out deckTop);
    }

    public static void RainLayer(float cellRain, float stratiformRain, float lowCover, float midEffective,
        float lowBase, float lowTop, float midBase, float midTop, out float rainBase, out float rainTop)
    {
        bool stratiformFromMid = stratiformRain >= RainBearing && cellRain < RainBearing && midEffective > lowCover;
        if (stratiformFromMid) { rainBase = midBase; rainTop = Math.Max(midBase, midTop); return; }
        rainBase = lowBase;
        rainTop = Math.Max(lowBase, lowTop);
    }

    private static void Pick(float layerBase, float layerTop, out float deckBase, out float deckTop)
    {
        deckBase = Scalar.Clamp(layerBase, MinDeck, MaxDeck);
        deckTop = Math.Max(deckBase, layerTop);
    }

    public static WeatherViewSample View(in WeatherPoint p, bool night)
    {
        float deckBase = Scalar.IsFinite(p.NativeDeck) ? p.NativeDeck : MinDeck;
        float deckTop = Scalar.IsFinite(p.NativeDeckTop) ? Math.Max(deckBase, p.NativeDeckTop) : deckBase;
        return new WeatherViewSample(Scalar.Clamp01(p.SkyCover), deckBase, deckTop, Scalar.Clamp01(p.RainRate / 20f), night);
    }
}

internal readonly struct NativeBaseline
{
    public readonly float WindX, WindY, WindZ, Turbulence;
    public readonly float MinConditions, MaxConditions, WindVariability, TurbulenceMultiplier;

    public NativeBaseline(float windX, float windY, float windZ, float turbulence,
        float minConditions, float maxConditions, float windVariability, float turbulenceMultiplier)
    {
        WindX = windX; WindY = windY; WindZ = windZ; Turbulence = turbulence;
        MinConditions = minConditions; MaxConditions = maxConditions;
        WindVariability = windVariability; TurbulenceMultiplier = turbulenceMultiplier;
    }
}

internal struct NativeValues
{
    public float Conditions, CloudHeight, WindX, WindY, WindZ, Turbulence;
}

/// <summary>
/// Translates the mod's weather into the game's own conditions, cloud height, wind and turbulence, sampled over the map on
/// the host and around camera and aircraft on clients.
/// </summary>
internal static class NativeWeather
{
    public const float ConditionsCap = 0.6f;
    public const float ConditionsRate = 0.04f, CloudHeightRate = 50f, WindRate = 4f, TurbulenceRate = 0.1f;
    public const float MeanRadiusMetres = 10000f;
    public const float ConvectiveFog = 0.55f, MinWindRatio = 0.25f, MaxWindRatio = 3f;

    public static float Conditions(float meanSkyCover, float convective, in NativeBaseline b)
    {
        float lo = Math.Min(b.MinConditions, b.MaxConditions), hi = Math.Max(b.MinConditions, b.MaxConditions);
        float cover = Scalar.Clamp(Scalar.IsFinite(meanSkyCover) ? meanSkyCover : 0f, lo, hi);
        return Math.Min(ConditionsCap, Scalar.Clamp01(cover * (1f - ConvectiveFog * Scalar.Clamp01(convective))));
    }

    public static void Wind(in WeatherPoint at, in NativeBaseline b, out float x, out float y, out float z)
    {
        float factor = WindFactor(at, b.WindVariability);
        x = b.WindX * factor; y = b.WindY; z = b.WindZ * factor;
    }

    public static float WindFactor(in WeatherPoint at, float windVariability) =>
        Scalar.Lerp(1f, Scalar.Clamp(at.WindSpeed / WeatherField.BaseWindSpeed, MinWindRatio, MaxWindRatio), Scalar.Clamp01(windVariability));

    public static NativeBaseline MissionFromTargets(in WeatherPoint regional, in NativeBaseline captured, float targetWindX, float targetWindZ, float targetTurbulence)
    {
        float factor = WindFactor(regional, captured.WindVariability);
        bool wind = factor > 1e-3f && Scalar.IsFinite(targetWindX) && Scalar.IsFinite(targetWindZ);
        bool turbulence = captured.TurbulenceMultiplier > 1e-3f && Scalar.IsFinite(targetTurbulence);
        return new NativeBaseline(wind ? targetWindX / factor : captured.WindX, captured.WindY, wind ? targetWindZ / factor : captured.WindZ,
            turbulence ? Math.Min(captured.Turbulence, targetTurbulence / captured.TurbulenceMultiplier) : captured.Turbulence,
            captured.MinConditions, captured.MaxConditions, captured.WindVariability, captured.TurbulenceMultiplier);
    }

    public static float Turbulence(in WeatherPoint at, in NativeBaseline b) =>
        Math.Max(b.Turbulence, at.Turbulence) * Math.Max(0f, b.TurbulenceMultiplier);

    public static NativeValues Server(WeatherField field, in NativeBaseline b)
    {
        WeatherPoint centre = field.Regional();
        return Build(field.MeanCover(3), centre, centre, b);
    }

    public static NativeValues Client(WeatherField field, float cameraX, float cameraZ, float aircraftX, float aircraftZ, in NativeBaseline b)
    {
        WeatherPoint camera = field.Sample(cameraX, cameraZ);
        return Build(MeanSkyCover(field, cameraX, cameraZ, MeanRadiusMetres), camera, field.Sample(aircraftX, aircraftZ), b);
    }

    public static float MeanSkyCover(WeatherField field, float x, float z, float radius)
    {
        float sum = 0f;
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
                sum += field.Sample(x + i * radius, z + j * radius).SkyCover;
        return sum / 9f;
    }

    private static NativeValues Build(float meanSkyCover, in WeatherPoint sky, in WeatherPoint air, in NativeBaseline b)
    {
        var v = new NativeValues
        {
            Conditions = Conditions(meanSkyCover, sky.Convective, b),
            CloudHeight = sky.NativeDeck,
            Turbulence = Turbulence(air, b),
        };
        Wind(air, b, out v.WindX, out v.WindY, out v.WindZ);
        return v;
    }

    public static NativeValues Ease(in NativeValues current, in NativeValues target, float dt)
    {
        dt = Math.Max(0f, dt);
        var next = new NativeValues
        {
            Conditions = Toward(current.Conditions, target.Conditions, ConditionsRate * dt),
            CloudHeight = Toward(current.CloudHeight, target.CloudHeight, CloudHeightRate * dt),
            Turbulence = Toward(current.Turbulence, target.Turbulence, TurbulenceRate * dt),
        };
        float dx = target.WindX - current.WindX, dy = target.WindY - current.WindY, dz = target.WindZ - current.WindZ;
        float length = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz), reach = WindRate * dt;
        float k = length <= reach || length < 1e-6f ? 1f : reach / length;
        next.WindX = current.WindX + dx * k; next.WindY = current.WindY + dy * k; next.WindZ = current.WindZ + dz * k;
        return next;
    }

    private static float Toward(float from, float to, float maxDelta) =>
        float.IsNaN(to) ? from : Math.Abs(to - from) <= maxDelta ? to : from + (to > from ? maxDelta : -maxDelta);
}
