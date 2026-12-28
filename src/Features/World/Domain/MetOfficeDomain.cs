using System;
using System.Globalization;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.World.Domain;

internal static class MetOfficeLayout
{
    public const float Width = 1144f, Title = 30f, Pad = 8f, Gap = 5f,  Footer = 30f;
    public const float Left = 720f, Right = 400f;
    public const float Row = 28f, CardChrome = 30f, CellGap = 4f;
    public const float SkyCard = 176f, RoseSize = 104f;
    public const float StripArt = 120f, StripBand = 18f, StripAxis = 17f, StripMeta = 15f;
    public const float TileArt = 88f, TileButton = 64f;
    public const float Tile = TileArt + TileButton;
    public const float Gallery = 2f * Tile + CellGap;
    public const float StripBody = StripArt + StripBand + StripAxis + StripMeta;
    public const float TapeCard = CardChrome + StripBody;
    public const float BodyTop = Title + Pad;
    public const float BodyHeight = Row + Gap + Gallery;
    public const float TapeTop = BodyTop + BodyHeight + Gap;
    public const float Height = TapeTop + TapeCard + Gap + Footer;
}

internal enum MetControl : byte { Pin, SkyPrev, SkyNext, Auto, Reroll, LocalStorms }

internal static class MetCatalog
{
    public static readonly string[] ClassCodes = { "CLR", "FEW", "SCT", "BKN", "OVC", "RA+", "TS" };
    public static readonly string[] ClassWords = { "CLEAR", "FAIR", "SCATTERED", "BROKEN", "OVERCAST", "RAIN", "STORM" };

    public static string Name(MetControl id) => id switch
    {
        MetControl.Pin => "SKY",
        MetControl.SkyPrev => "PREVIOUS SKY",
        MetControl.SkyNext => "NEXT SKY",
        MetControl.Auto => "AUTO",
        MetControl.LocalStorms => "LOCAL STORMS",
        _ => "RE-ROLL",
    };

    public static string Help(MetControl id) => id switch
    {
        MetControl.Pin => "Click to set this sky over the whole theater for every player. Rain, wind and storms follow the sky. AUTO restores the mission weather.",
        MetControl.SkyPrev => "Immediately sets the previous sky of the class shown (key: left arrow).",
        MetControl.SkyNext => "Immediately sets the next sky of the class shown (key: right arrow).",
        MetControl.Auto => "Restores the mission's own weather. Clears a set sky and anything a mission script forced (key: backspace).",
        MetControl.LocalStorms => "Storms that break out here and there under any sky, for every player (key: L).",
        _ => "Keeps the same weather and moves the clouds and storms to new places (key: R).",
    };
}

internal enum MetFrontKind : byte { Warm, Cold, Occluded, Squall }

internal struct MetLayer
{
    public bool Present;
    public string Label;
    public float BaseMetres, Cover;
}

internal sealed class MetFront
{
    public const int MaxPoints = 32;
    public MetFrontKind Kind;
    public int Count;
    public readonly float[] X = new float[MaxPoints], Z = new float[MaxPoints];
}

internal struct MetStorm { public float DistKm, BearingDeg, AlongKm, AcrossKm, BaseMetres, TopMetres, RadiusMetres, Rain; public bool Anvil; }
internal struct MetBlock { public float FromKm, ToKm; public WeatherRegimeType Class; public string Code, Name; }
internal struct MetMark { public float AtKm; public MetFrontKind Kind; public string Label; }

internal sealed class MetOfficeModel
{
    public const int MaxFronts = 4, MaxBlocks = 12, MaxMarks = 6, LayerCount = 3, MaxStorms = 48, Slices = 151;

    public bool Host, Captured, HasCamera;
    public WeatherRegimeType Class;
    public float Cover;
    public int SkyNumber;
    public string SkyName = "", Metar = "";
    public readonly MetLayer[] Layers = new MetLayer[LayerCount];
    public int PinnedSky = -1;
    public bool Forced;
    public float WindMps;
    public int WindFromDeg;
    public int FrontCount;
    public readonly MetFront[] Fronts = NewFronts();
    public float CamX, CamZ;
    public string StoryName = "", SkyRole = "";
    public int BlockCount, MarkCount;
    public readonly MetBlock[] Blocks = new MetBlock[MaxBlocks];
    public readonly MetMark[] Marks = new MetMark[MaxMarks];
    public int StormCount;
    public readonly MetStorm[] Storms = new MetStorm[MaxStorms];
    public bool LocalStorms, HasProfile;
    // The sky every 2 km along the wind, and where on the tape the camera stands.
    public readonly SkySlice[] Profile = new SkySlice[Slices];
    public float TapeMetres;
    public int LayoutSalt;
    public float MissionSeconds;

    private static MetFront[] NewFronts()
    {
        var fronts = new MetFront[MaxFronts];
        for (int i = 0; i < fronts.Length; i++) fronts[i] = new MetFront();
        return fronts;
    }

    public void Reset()
    {
        Host = Captured = HasCamera = false;
        Class = WeatherRegimeType.Clear; Cover = 0f; SkyNumber = 0; SkyName = Metar = ""; PinnedSky = -1; Forced = false;
        Array.Clear(Layers, 0, Layers.Length);
        WindMps = 0f; WindFromDeg = 0; FrontCount = 0; CamX = CamZ = 0f;
        StoryName = SkyRole = ""; BlockCount = MarkCount = 0;
        LayoutSalt = 0; MissionSeconds = TapeMetres = 0f; StormCount = 0; LocalStorms = HasProfile = false;
    }

    private static float Fin(float v) => Scalar.IsFinite(v) ? v : 0f;
    private static float Unit(float v) => Scalar.IsFinite(v) ? Scalar.Clamp01(v) : 0f;

    public void Sanitize()
    {
        Cover = Unit(Cover); WindMps = Fin(WindMps); MissionSeconds = Fin(MissionSeconds); CamX = Fin(CamX); CamZ = Fin(CamZ); TapeMetres = Fin(TapeMetres);
        for (int i = 0; i < Layers.Length; i++) { Layers[i].Cover = Unit(Layers[i].Cover); Layers[i].BaseMetres = Fin(Layers[i].BaseMetres); }
        for (int i = 0; i < Blocks.Length; i++) { Blocks[i].FromKm = Fin(Blocks[i].FromKm); Blocks[i].ToKm = Fin(Blocks[i].ToKm); }
        for (int i = 0; i < Marks.Length; i++) Marks[i].AtKm = Fin(Marks[i].AtKm);
        for (int i = 0; i < Fronts.Length; i++)
            for (int p = 0; p < MetFront.MaxPoints; p++) { Fronts[i].X[p] = Fin(Fronts[i].X[p]); Fronts[i].Z[p] = Fin(Fronts[i].Z[p]); }
    }
}

internal readonly struct MetState
{
    public readonly bool Enabled;
    public readonly string Why;
    public MetState(bool enabled, string why) { Enabled = enabled; Why = why ?? ""; }
    public static readonly MetState On = new MetState(true, "");
}

internal static class MetOfficeRules
{
    public const string Client = "HOST CONTROLS THE WEATHER";
    public const string Waiting = "WAITING FOR MISSION ENVIRONMENT";

    public static MetState State(MetControl id, MetOfficeModel m)
    {
        if (!m.Host) return new MetState(false, Client);
        if (!m.Captured) return new MetState(false, Waiting);
        return id == MetControl.Auto && m.PinnedSky < 0 && !m.Forced ? new MetState(false, "THE MISSION'S WEATHER IS ON") : MetState.On;
    }

    public static string Tip(MetControl id, MetOfficeModel m)
    {
        MetState s = State(id, m);
        return s.Enabled ? MetCatalog.Help(id) : MetCatalog.Name(id) + " DISABLED. " + s.Why + ".";
    }

    public static string Status(MetOfficeModel m)
    {
        if (!m.Host) return "READ ONLY. " + Client;
        if (!m.Captured) return Waiting;
        return m.PinnedSky >= 0 ? "SKY #" + (m.PinnedSky + 1) + " SET FOR ALL PLAYERS · AUTO RESTORES MISSION WEATHER" : "MISSION WEATHER · CLICK A SKY TO SET IT FOR ALL PLAYERS";
    }
}

internal sealed class MetSkyPicker
{
    private bool touched;
    private int lastPinned = -2;

    public WeatherRegimeType Class { get; private set; }

    public void Sync(MetOfficeModel m)
    {
        if (m.PinnedSky != lastPinned)
        {
            lastPinned = m.PinnedSky;
            if (m.PinnedSky >= 0 && m.PinnedSky < SkyLibrary.Count) { Class = SkyLibrary.ClassOf(m.PinnedSky); touched = true; return; }
        }
        if (!touched) Class = m.Class;
    }

    public void Browse(WeatherRegimeType cls) { touched = true; Class = cls; }

    public int Step(int from, int direction)
    {
        int first = -1, last = -1, prev = -1, next = -1;
        bool seen = false;
        for (int i = 0; i < SkyLibrary.Count; i++)
        {
            if (SkyLibrary.ClassOf(i) != Class) continue;
            if (first < 0) first = i;
            last = i;
            if (i == from) seen = true;
            else if (!seen) prev = i;
            else if (next < 0) next = i;
        }
        if (first < 0) return 0;
        if (!seen) return direction > 0 ? first : last;
        return direction > 0 ? (next >= 0 ? next : first) : (prev >= 0 ? prev : last);
    }
}

internal static class MetOfficeText
{
    public static string WindStrip(int fromDeg, float mps)
    {
        if (!(mps >= 0.3f) || float.IsInfinity(mps)) return "WIND CALM";
        return "WIND " + fromDeg.ToString("000", CultureInfo.InvariantCulture) + "° · " + AvNum.Fixed(mps, 0) + " M/S " + AvNum.Fixed(mps * 1.943844f, 0) + " KT";
    }

    public static string FrontWord(MetFrontKind kind) => kind switch
    {
        MetFrontKind.Warm => "WARM FRONT",
        MetFrontKind.Occluded => "OCCLUDED FRONT",
        MetFrontKind.Squall => "SQUALL LINE",
        _ => "COLD FRONT",
    };

    public static string Where(float km, float bearingDeg) => AvNum.Fixed(km, 0) + " KM " + WeatherWords.Cardinal(bearingDeg);
    public static string Cover(float cover01) => AvNum.PercentWhole(cover01);

    public static string LayerGroup(float cover, float baseMetres)
    {
        string oktas = WeatherMetar.Oktas(cover);
        return oktas.Length == 0 ? "" : oktas + WeatherMetar.Height(baseMetres);
    }

    public static string BaseKm(float metres) => AvNum.Fixed(metres / 1000f, 1) + " KM";
    public static string SkyHead(int skyNumber, string name) => skyNumber > 0 ? "#" + skyNumber + " " + name : name;

    public static string MissionClock(float seconds)
    {
        int s = seconds < 0f || float.IsNaN(seconds) ? 0 : (int)seconds;
        return "T+" + (s / 3600).ToString("00", CultureInfo.InvariantCulture) + ":" + (s / 60 % 60).ToString("00", CultureInfo.InvariantCulture) +
            ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string Dtg(DateTime utc) =>
        utc.ToString("ddHHmm", CultureInfo.InvariantCulture) + "Z " + utc.ToString("MMM yy", CultureInfo.InvariantCulture).ToUpperInvariant();
}

internal readonly struct TapeSwitchPlan
{
    public readonly WeatherKey Key;
    public readonly bool TapeMoves, ConsoleAuto, ManualOverride;

    public TapeSwitchPlan(WeatherKey key, bool tapeMoves, bool consoleAuto, bool manualOverride)
    { Key = key; TapeMoves = tapeMoves; ConsoleAuto = consoleAuto; ManualOverride = manualOverride; }
}

internal static class TapeSwitch
{
    public static TapeSwitchPlan Plan(WeatherKey key, bool moves, float now, float speedMps)
    {
        WeatherKey next = key.Rebased(now, moves, speedMps);
        bool pinned = key.SkyPin < SkyLibrary.Count;
        return new TapeSwitchPlan(next, moves, moves, !moves || pinned);
    }

    public static WeatherKey Pace(WeatherKey key, float now, float speedMps) => key.Rebased(now, key.Dynamic, speedMps);
    public static WeatherKey Held(WeatherKey before, WeatherKey after) => after.WithOffset(before.Offset);

    public static int Step(int pace, int direction) =>
        pace + direction < TapePace.MinPace ? TapePace.MinPace : pace + direction > TapePace.MaxPace ? TapePace.MaxPace : pace + direction;
}

internal static class MetChartMath
{
    public const float RangeKm = 150f;

    public static float Fin(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;

    public static bool Nearest(float camX, float camZ, MetFront front, out float distKm, out float bearingDeg)
    {
        distKm = float.MaxValue; bearingDeg = 0f;
        if (front == null || front.Count < 2) return false;
        camX = Fin(camX); camZ = Fin(camZ);
        float bx = camX, bz = camZ;
        for (int i = 0; i + 1 < front.Count; i++)
        {
            float ax = front.X[i], az = front.Z[i], dx = front.X[i + 1] - ax, dz = front.Z[i + 1] - az;
            float len2 = dx * dx + dz * dz;
            float t = len2 < 1e-9f ? 0f : ((camX - ax) * dx + (camZ - az) * dz) / len2;
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            float px = ax + dx * t, pz = az + dz * t;
            float d = (float)Math.Sqrt((px - camX) * (px - camX) + (pz - camZ) * (pz - camZ));
            if (d < distKm) { distKm = d; bx = px; bz = pz; }
        }
        bearingDeg = distKm < 1e-4f ? 0f : WeatherMath.VectorToHeading(bx - camX, bz - camZ);
        return true;
    }

    public static int NextFronts(MetOfficeModel m, int[] order, float[] distances)
    {
        int n = 0;
        for (int i = 0; i < m.FrontCount && n < order.Length; i++)
        {
            if (!Nearest(m.CamX, m.CamZ, m.Fronts[i], out float d, out _)) continue;
            int at = n++;
            while (at > 0 && distances[at - 1] > d) { order[at] = order[at - 1]; distances[at] = distances[at - 1]; at--; }
            order[at] = i; distances[at] = d;
        }
        return n;
    }
}

/// <summary>
/// Turns the weather tape around the camera into the weather console's picture: the ALONG THE WIND blocks and marks, and
/// the nearest warm, cold, squall and occluded fronts.
/// </summary>
internal static class MetOfficeTapeFill
{
    public const float ReachKm = 150f;
    private const float FrontReachMetres = 260000f;

    public static MetFrontKind KindOf(MarkerKind kind) => kind switch
    {
        MarkerKind.Warm => MetFrontKind.Warm,
        MarkerKind.Squall => MetFrontKind.Squall,
        MarkerKind.Occluded => MetFrontKind.Occluded,
        _ => MetFrontKind.Cold,
    };

    public static void Line(TapeMarker marker, TapeFrame frame, MetFront into)
    {
        into.Kind = KindOf(marker.Kind);
        into.Count = MetFront.MaxPoints;
        float step = 2f * MetChartMath.RangeKm / (MetFront.MaxPoints - 1);
        for (int i = 0; i < into.Count; i++)
        {
            float across = -MetChartMath.RangeKm + i * step;
            float along = marker.S - frame.Offset - frame.Meander(across * 1000f);
            into.X[i] = (frame.UX * along - frame.UZ * across * 1000f) * 0.001f;
            into.Z[i] = (frame.UZ * along + frame.UX * across * 1000f) * 0.001f;
        }
    }

    public static void Fronts(MetOfficeModel m, WeatherTape tape, TapeFrame frame, float camXMetres, float camZMetres)
    {
        m.FrontCount = 0;
        float sCam = frame.S(camXMetres, camZMetres);
        var used = new bool[tape.Markers.Count];
        while (m.FrontCount < MetOfficeModel.MaxFronts)
        {
            int best = -1;
            float bestGap = FrontReachMetres;
            for (int i = 0; i < used.Length; i++)
            {
                float gap = Math.Abs(tape.Markers.Items[i].S - sCam);
                if (!used[i] && gap < bestGap) { best = i; bestGap = gap; }
            }
            if (best < 0) break;
            used[best] = true;
            Line(tape.Markers.Items[best], frame, m.Fronts[m.FrontCount++]);
        }
    }

    /// <summary>The sky from 150 km downwind to 150 km upwind of the camera.</summary>
    public static void Profile(MetOfficeModel m, TapeSampler sky, float sCam)
    {
        m.TapeMetres = sCam;
        m.HasProfile = true;
        for (int i = 0; i < MetOfficeModel.Slices; i++) m.Profile[i] = SkySlice.Of(sky.At(sCam - ReachKm * 1000f + 2000f * i));
    }

    /// <summary>The storms within reach of the camera, nearest first.</summary>
    public static int Storms(WeatherField field, float x, float z, StormCell[] scratch, MetStorm[] into)
    {
        field.Frame.ToTape(x, z, out float qx, out float qz);
        int count = field.NearestStorms(x, z, ReachKm * 1000f, scratch);
        float sCam = field.Frame.STape(qx, qz);
        for (int i = 0; i < count; i++)
        {
            StormCell c = scratch[i];
            float dx = c.X - qx, dz = c.Z - qz;
            into[i] = new MetStorm
            {
                DistKm = c.Distance(qx, qz) * 0.001f, BearingDeg = WeatherMath.VectorToHeading(dx, dz),
                AlongKm = (field.Frame.STape(c.X, c.Z) - sCam) * 0.001f, AcrossKm = field.Frame.Across(dx, dz) * 0.001f,
                BaseMetres = c.Base, TopMetres = c.Top, RadiusMetres = c.Radius, Rain = c.PeakRain * c.Strength, Anvil = c.Anvil > 0f,
            };
        }
        return count;
    }

    public static void Strip(MetOfficeModel m, WeatherTape tape, float sCam)
    {
        m.BlockCount = m.MarkCount = 0;
        int under = 0;
        for (int i = 0; i < tape.Segments.Length; i++)
        {
            TapeSegment seg = tape.Segments[i];
            if (sCam >= seg.S0 && sCam < seg.S1) under = i;
            float from = (seg.S0 - sCam) * 0.001f, to = (seg.S1 - sCam) * 0.001f;
            if (to < -ReachKm || from > ReachKm || m.BlockCount >= MetOfficeModel.MaxBlocks) continue;
            m.Blocks[m.BlockCount++] = new MetBlock
            {
                FromKm = Math.Max(from, -ReachKm), ToKm = Math.Min(to, ReachKm), Class = seg.Class, Code = RegimeSnapshot.FromType(seg.Class).Code, Name = seg.Label,
            };
        }
        for (int i = 0; i < tape.Markers.Count && m.MarkCount < MetOfficeModel.MaxMarks; i++)
        {
            TapeMarker k = tape.Markers.Items[i];
            float at = (k.S - sCam) * 0.001f;
            if (at < -ReachKm || at > ReachKm) continue;
            m.Marks[m.MarkCount++] = new MetMark { AtKm = at, Kind = KindOf(k.Kind), Label = Short(k.Kind) };
        }
        TapeSegment now = tape.Segments[Math.Min(under, tape.Segments.Length - 1)];
        m.StoryName = now.Story >= 0 ? WeatherStories.Name(now.Story) : "Opening";
        m.SkyRole = now.Label;
    }

    private static string Short(MarkerKind kind) =>
        kind switch { MarkerKind.Warm => "WARM", MarkerKind.Squall => "SQUALL", MarkerKind.Occluded => "OCCL", _ => "COLD" };
}
