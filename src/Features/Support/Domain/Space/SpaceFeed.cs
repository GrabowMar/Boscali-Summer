using System.Collections.Generic;
using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal enum OpticalVerdict : byte { Ok, NightUnavailable, SkyUnknown }

internal readonly struct CockpitThreatSnapshot
{
    public readonly bool ValidOwnship, RwrSpike, MissileWarning, ValidOperator;
    public readonly float NearestKnownBanditMeters, TerrainUrgency;

    public CockpitThreatSnapshot(bool validOwnship, bool rwrSpike, bool missileWarning, float nearestKnownBanditMeters,
        float terrainUrgency, bool validOperator = true)
    {
        ValidOwnship = validOwnship; RwrSpike = rwrSpike; MissileWarning = missileWarning;
        NearestKnownBanditMeters = nearestKnownBanditMeters; TerrainUrgency = terrainUrgency; ValidOperator = validOperator;
    }
}

internal enum DownlinkMode : byte { Eo, Ir, LowLight, Sar, Strike }

internal sealed class FeedDraft
{
    private float closedAt = float.NaN;

    public int Selected;

    public float Zoom = 1f, PanX, PanZ;
    public DownlinkMode Mode = DownlinkMode.Eo;
    public BirdKind Source => SpaceFeedRules.SourceOf(Mode);

    public void Touch(float now)
    {
        if (!SpaceRules.MissionTime(now)) return;
        closedAt = float.NaN;
    }

    public void Close(float now)
    {
        if (!SpaceRules.MissionTime(now)) return;
        closedAt = now;
    }

    public bool CanRestore(float now) =>
        SpaceRules.MissionTime(now) && SpaceRules.MissionTime(closedAt) && now >= closedAt && now - closedAt < SpaceFeedRules.DraftSeconds;

    public void Clear()
    {
        closedAt = float.NaN;
        Selected = 0;
        Zoom = 1f; PanX = PanZ = 0f;
        Mode = DownlinkMode.Eo;
    }
}

internal enum PostStatus : byte { Open, Launching, Stale }

internal static class SpaceFeedRules
{
    public const float CloudRadiusLoss = 0.5f;

    public const float NightRadiusFactor = 0.35f;

    public const float MinimumOpticalRadius = 100f;

    public const float SarApprovedSigma = 30f;

    public const float SarMoverRadial = 2.5f;

    public static float SarContactRadial(bool moving) => moving ? SarMoverRadial : 0f;

    private static float Cover(in WeatherViewSample w)
    {
        float cover = !float.IsFinite(w.Cover) ? 0f : Math.Clamp(w.Cover, 0f, 1f);
        float rain = !float.IsFinite(w.Rain01) ? 0f : Math.Clamp(w.Rain01, 0f, 1f);
        return Math.Max(cover, rain);
    }

    public static float RadiusFactor(in WeatherViewSample weather, bool sar)
    {
        if (sar) return 1f;
        float factor = 1f - CloudRadiusLoss * Cover(weather);
        return weather.Night ? factor * NightRadiusFactor : factor;
    }

    public static float OpticalRadius(float baseRadius, in WeatherViewSample weather)
    {
        if (!float.IsFinite(baseRadius) || baseRadius <= 0f) return 0f;
        return Math.Max(MinimumOpticalRadius, baseRadius * RadiusFactor(weather, false));
    }

    public static float Softness(in WeatherViewSample weather) => Cover(weather);

    public static OpticalVerdict Optical(bool haveSample, in WeatherViewSample weather)
    {
        if (!haveSample) return OpticalVerdict.SkyUnknown;
        return weather.Night ? OpticalVerdict.NightUnavailable : OpticalVerdict.Ok;
    }

    public static string OpticalRefusal(OpticalVerdict verdict)
    {
        switch (verdict)
        {
            case OpticalVerdict.NightUnavailable: return "NEGATIVE: OPTICAL NIGHT UNAVAILABLE — USE RADAR";
            case OpticalVerdict.SkyUnknown: return "NEGATIVE: SKY STATE UNKNOWN — USE RADAR";
            default: return "";
        }
    }

    public const float DraftSeconds = 120f;

    public const float BanditWarnMeters = 30000f;

    private static bool TerrainOn(in CockpitThreatSnapshot s) => s.ValidOwnship && float.IsFinite(s.TerrainUrgency) && s.TerrainUrgency > 0f;
    private static bool MissileOn(in CockpitThreatSnapshot s) => s.ValidOwnship && s.MissileWarning;
    private static bool RwrOn(in CockpitThreatSnapshot s) => s.ValidOwnship && s.RwrSpike;
    private static bool BanditOn(in CockpitThreatSnapshot s) =>
        s.ValidOwnship && float.IsFinite(s.NearestKnownBanditMeters) && s.NearestKnownBanditMeters >= 0f && s.NearestKnownBanditMeters < BanditWarnMeters;

    public static string ThreatStrip(in CockpitThreatSnapshot s)
    {
        string text = "";
        if (TerrainOn(s)) text = "TERRAIN";
        if (MissileOn(s)) text = Join(text, "MISSILE WARNING");
        if (RwrOn(s)) text = Join(text, "RWR SPIKE");
        if (BanditOn(s))
            text = Join(text, "BANDIT " + Math.Max(1, (int)Math.Round(s.NearestKnownBanditMeters / 1000f)) + " KM");
        return text;
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : a + " · " + b;

    public const float MinZoom = 1f, MaxZoom = 16f;

    public const int ResolvePackets = 256;

    public static float ClampZoom(float zoom) => float.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : MinZoom;

    public static float Footprint(float zoom, float windowRadius) => 2f * windowRadius / ClampZoom(zoom);

    public static float NextZoomStep(float zoom)
    {
        float z = ClampZoom(zoom);
        for (float s = 2f; s <= MaxZoom; s *= 2f) if (s > z + 1e-3f) return s;
        return MinZoom;
    }

    public static string ZoomWord(float zoom) => ClampZoom(zoom).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "X";

    public static float PanReach(float zoom, float windowRadius) => Math.Max(0f, windowRadius - Footprint(zoom, windowRadius) * 0.5f);

    public static (float X, float Z) ClampPan(float px, float pz, float maxRadius)
    {
        if (!float.IsFinite(px) || !float.IsFinite(pz) || !float.IsFinite(maxRadius) || maxRadius <= 0f) return (0f, 0f);
        float length = (float)Math.Sqrt((double)px * px + (double)pz * pz);
        if (length <= maxRadius) return (px, pz);
        float k = maxRadius / length;
        return (px * k, pz * k);
    }

    public static int LinkQuality(int padsLive, int padsTotal, bool jammed)
    {
        int live = Math.Max(0, Math.Min(padsLive, padsTotal));
        int link = live >= 2 ? 5 : live == 1 ? 3 : 1;
        return Math.Max(1, jammed ? link - 1 : link);
    }

    private static int ClampLink(int link) => Math.Clamp(link, 1, 5);

    public static float ResolveSeconds(int link) => 0.6f + 0.25f * (5 - ClampLink(link));

    public static int ResolveBands(int link) => 1 << ((5 - ClampLink(link)) / 2);

    public const int LookNadir = 0, LookAirbase = 1, LookLand = 2, LookWater = 3;

    public static (float X, float Z, int Kind) DefaultLook(float nadirX, float nadirZ, float radius, float[] airX, float[] airZ, int airN, Func<float, float, bool> land)
    {
        float best = float.MaxValue, bx = nadirX, bz = nadirZ;
        for (int i = 0; airX != null && airZ != null && i < Math.Min(airN, Math.Min(airX.Length, airZ.Length)); i++)
        {
            float dx = airX[i] - nadirX, dz = airZ[i] - nadirZ, d = dx * dx + dz * dz;
            if (d <= radius * radius && d < best) { best = d; bx = airX[i]; bz = airZ[i]; }
        }
        if (best < float.MaxValue) return (bx, bz, LookAirbase);
        if (land == null || !float.IsFinite(radius) || radius <= 0f) return (nadirX, nadirZ, LookNadir);
        if (land(nadirX, nadirZ)) return (nadirX, nadirZ, LookNadir);
        const float Step = 1000f, Inland = 1500f;
        for (float r = Step; r <= radius; r += Step)
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8.0;
                float sx = (float)Math.Sin(a), sz = (float)Math.Cos(a), x = nadirX + sx * r, z = nadirZ + sz * r;
                if (!land(x, z)) continue;
                float ix = nadirX + sx * (r + Inland), iz = nadirZ + sz * (r + Inland);
                return r + Inland <= radius && land(ix, iz) ? (ix, iz, LookLand) : (x, z, LookLand);
            }
        return (nadirX, nadirZ, LookWater);
    }

    public const float AcquireWide = 0.3f, AcquireSlew = 0.4f;

    public static int AcquirePhase(float t, int link, float slow, out float k)
    {
        k = 1f;
        float s = float.IsFinite(slow) && slow > 0f ? slow : 1f, wide = AcquireWide * s, slew = AcquireSlew * s, resolve = ResolveSeconds(link) * s;
        if (!float.IsFinite(t) || t < 0f || t >= wide + slew + resolve) return 3;
        if (t < wide) { k = t / wide; return 0; }
        if (t < wide + slew) { k = (t - wide) / slew; return 1; }
        k = (t - wide - slew) / resolve;
        return 2;
    }

    public static bool AcquireFull(DownlinkMode was, DownlinkMode now, int wasSelected, int nowSelected, bool restarted) =>
        SourceOf(was) != SourceOf(now) || (nowSelected != wasSelected && nowSelected != 0) || (restarted && was == now && wasSelected == nowSelected);

    public static string ModeWord(DownlinkMode mode) =>
        mode == DownlinkMode.Ir ? "IR" : mode == DownlinkMode.LowLight ? "LOW LIGHT" : mode == DownlinkMode.Sar ? "SAR" : mode == DownlinkMode.Strike ? "STRIKE" : "EO";

    public static BirdKind SourceOf(DownlinkMode mode) =>
        mode == DownlinkMode.Sar ? BirdKind.Radar : mode == DownlinkMode.Strike ? BirdKind.Kinetic : BirdKind.Optical;

    public static PostStatus PostStatusOf(in FeedPost post, float now)
    {
        if (!SpaceRules.MissionTime(now) || !SpaceRules.MissionTime(post.Expires) || post.Expires <= now) return PostStatus.Stale;
        return post.Launching ? PostStatus.Launching : PostStatus.Open;
    }

    public static void CoverCrop(float areaAspect, float textureAspect, out float u0, out float v0, out float uw, out float vh)
    {
        u0 = 0f; v0 = 0f; uw = 1f; vh = 1f;
        if (!float.IsFinite(areaAspect) || !float.IsFinite(textureAspect) || areaAspect <= 0.01f || textureAspect <= 0.01f) return;
        if (areaAspect > textureAspect) { vh = textureAspect / areaAspect; v0 = (1f - vh) * 0.5f; }
        else if (areaAspect < textureAspect) { uw = areaAspect / textureAspect; u0 = (1f - uw) * 0.5f; }
    }

    public static bool CropPoint(float u, float v, float u0, float v0, float uw, float vh, out float areaX, out float areaY)
    {
        areaX = (u - u0) / uw;
        areaY = (v - v0) / vh;
        return float.IsFinite(areaX) && float.IsFinite(areaY) && areaX >= 0f && areaX <= 1f && areaY >= 0f && areaY <= 1f;
    }

    public static string StatusLine(SpaceFeedState s, bool known)
    {
        if (!known || s == null) return "NO HOST LINK · WAIT FOR THE MIRROR";
        if (!s.Active) return "NO SPACE LINK · FACTION HAS NO SATELLITES";
        string uplinks = "PADS " + s.UplinksLive + "/" + Fronts.FrontRules.PadCap;
        if (s.Family == SpaceFamilyState.Dark) return "SPACE OFFLINE · " + uplinks + " · BUILD A PAD";
        return "MARKS " + s.LiveMarks + "/" + SpaceWire.MaxMarks + " · " + uplinks + " · SPACE " + (s.Family == SpaceFamilyState.Degraded ? "DEGRADED" : "NORMAL");
    }

    public static int RadarReadySeconds(int deadline, float now)
    {
        if (deadline <= 0 || deadline == SpaceWire.RadarUnavailable || !SpaceRules.MissionTime(now)) return 0;
        return Math.Max(0, (int)Math.Ceiling(deadline - (double)now));
    }

    public static string NoContactsLine(SpaceFamilyState family, int uplinksLive, int radarSeconds, bool radarUnavailable = false)
    {
        if (family == SpaceFamilyState.Dark || uplinksLive <= 0) return "NO CONTACTS — SPACE OFFLINE · RESTORE A SITE";
        if (radarUnavailable) return "NO CONTACTS — RADAR UNAVAILABLE · TRY SAT CAMERA";
        if (radarSeconds <= 0) return "NO CONTACTS — RADAR SCAN READY";
        return "NO CONTACTS — RADAR READY " + (radarSeconds / 60) + ":" + (radarSeconds % 60).ToString("00");
    }

    public static string MarkWords(MarkVerdict verdict, bool replayed)
    {
        string words;
        switch (verdict)
        {
            case MarkVerdict.Confirmed: words = "MARK CONFIRMED — READY TO SEND"; break;
            case MarkVerdict.Neutral: words = "MARK: NEUTRAL — NOT A TARGET"; break;
            case MarkVerdict.Friendly: words = "NEGATIVE: FRIENDLY — DO NOT STRIKE"; break;
            case MarkVerdict.Decoy: words = "MARK: DECOY — NOT A REAL TARGET"; break;
            case MarkVerdict.RateLimited: words = "NEGATIVE: TOO MANY MARKS — WAIT A MOMENT"; break;
            default: words = "NEGATIVE: NO CONTACT — RE-SELECT A TARGET"; break;
        }
        return replayed ? "EARLIER MARK · " + words : words;
    }

    public static string SendWords(TaskedOutcome outcome, int detail, bool replayed)
    {
        string words = TaskedWords.Of(outcome, detail);
        return replayed ? "EARLIER SEND · " + words : words;
    }

    public static string ContactLabel(ProbableClass probable, int percent)
    {
        string word;
        switch (probable)
        {
            case ProbableClass.Hostile: word = "HOSTILE"; break;
            case ProbableClass.Neutral: word = "NEUTRAL"; break;
            case ProbableClass.Friendly: word = "FRIENDLY"; break;
            default: word = "UNKNOWN"; break;
        }
        return percent > 0 && percent <= 100 ? word + " " + percent + "%" : word;
    }
}

internal enum FeedEntryKind : byte { Contact, Mark }

internal readonly struct FeedEntry
{
    public readonly int Id;
    public readonly FeedEntryKind Kind;
    public readonly ProbableClass Class;
    public readonly byte Percent;
    public readonly bool Moving, Marked;
    public readonly float X, Z, Expires;
    public readonly BirdKind Source;

    public FeedEntry(int id, FeedEntryKind kind, ProbableClass cls, byte percent, bool moving, bool marked, float x, float z, float expires, BirdKind source)
    {
        Id = id; Kind = kind; Class = cls; Percent = percent; Moving = moving; Marked = marked; X = x; Z = z; Expires = expires; Source = source;
    }
}

internal static class SpaceFeedEntries
{
    public static void Build(IReadOnlyList<FeedContact> contacts, IReadOnlyList<FeedMark> marks, float now, List<FeedEntry> into)
    {
        into.Clear();
        int markCount = marks?.Count ?? 0;
        for (int i = 0; contacts != null && i < contacts.Count && into.Count < SpaceWire.MaxContacts; i++)
        {
            FeedContact c = contacts[i];
            if (SpaceRules.MissionTime(now) && c.Expires <= now) continue;
            bool marked = false;
            for (int m = 0; m < markCount; m++) if (marks[m].Id == c.Id) { marked = true; break; }
            into.Add(new FeedEntry(c.Id, FeedEntryKind.Contact, c.Class, c.Percent, c.Moving, marked, c.X, c.Z, c.Expires, c.Source));
        }
        for (int m = 0; m < markCount && into.Count < SpaceWire.MaxContacts + SpaceWire.MaxMarks; m++)
        {
            FeedMark mark = marks[m];
            bool listed = false;
            for (int i = 0; i < into.Count; i++) if (into[i].Id == mark.Id) { listed = true; break; }
            if (listed) continue;
            into.Add(new FeedEntry(mark.Id, FeedEntryKind.Mark, ProbableClass.Unknown, 0, mark.Moving, true, mark.X, mark.Z, mark.Expires, mark.Source));
        }
    }

    public static string Title(in FeedEntry e)
    {
        if (e.Kind == FeedEntryKind.Mark) return "MARK";
        return SpaceFeedRules.ContactLabel(e.Class, 0);
    }

    public static string Sub(in FeedEntry e)
    {
        if (e.Marked) return "MARKED";
        string pct = e.Percent > 0 && e.Percent <= 100 ? e.Percent + "%" : "";
        string move = e.Moving ? "MOVING" : "";
        return pct.Length > 0 && move.Length > 0 ? pct + " " + move : pct.Length > 0 ? pct : move.Length > 0 ? move : "UNKNOWN";
    }

    public static bool CanConfirm(in FeedEntry e) => e.Kind == FeedEntryKind.Contact && !e.Marked;

    public static int SendIds(IReadOnlyList<FeedMark> marks, int selectedId, int[] ids)
    {
        int n = 0, count = marks?.Count ?? 0;
        bool lead = false;
        for (int i = 0; i < count && n < ids.Length; i++)
            if (marks[i].Id == selectedId) { ids[n++] = selectedId; lead = true; break; }
        for (int i = 0; i < count && n < ids.Length; i++)
        {
            if (lead && marks[i].Id == selectedId) continue;
            ids[n++] = marks[i].Id;
        }
        return n;
    }
}

internal enum TaskedReceiptState : byte { Pending, Launching, Launched, Refused }

internal static class TaskedReceipts
{
    public static TaskedReceiptState State(TaskedOutcome outcome, bool postLaunching)
    {
        switch (outcome)
        {
            case TaskedOutcome.Queued: return postLaunching ? TaskedReceiptState.Launching : TaskedReceiptState.Pending;
            case TaskedOutcome.Fired: return TaskedReceiptState.Launched;
            default: return TaskedReceiptState.Refused;
        }
    }

    public static string Words(TaskedReceiptState state, TaskedOutcome outcome, int detail)
    {
        switch (state)
        {
            case TaskedReceiptState.Pending: return "PENDING · " + TaskedWords.Of(TaskedOutcome.Queued);
            case TaskedReceiptState.Launching: return "LAUNCHING · STAND BY";
            case TaskedReceiptState.Launched: return "SHOT · " + TaskedWords.Of(TaskedOutcome.Fired);
            default: return TaskedWords.Of(outcome, detail);
        }
    }
}

internal readonly struct SarGeometry
{
    public readonly double Incidence;

    public readonly double RangeX, RangeZ;

    public readonly double SlantRange;
    public readonly double PlatformSpeed;

    public SarGeometry(double incidence, double rangeX, double rangeZ, double slantRange, double platformSpeed)
    {
        Incidence = Math.Clamp(incidence, 5.0 * OrbitMath.Deg, 80.0 * OrbitMath.Deg);
        double length = Math.Sqrt(rangeX * rangeX + rangeZ * rangeZ);
        RangeX = length > 1e-9 ? rangeX / length : 0.0;
        RangeZ = length > 1e-9 ? rangeZ / length : 1.0;
        SlantRange = Math.Max(1.0, slantRange);
        PlatformSpeed = Math.Max(1.0, platformSpeed);
    }

    public double AzimuthX => -RangeZ;
    public double AzimuthZ => RangeX;
}

internal sealed class SarImageFormer
{
    public const double PointTargetSigma = 5.0;
    private const double MinimumDb = -60.0;
    private const double MaximumDb = 30.0;
    private const int HistogramBins = 512;

    private static readonly float[] Sidelobes = { 0.12f, 0.05f, 0.02f };

    private readonly float[] intensity;
    private readonly double[] db;
    private readonly int[] histogram = new int[HistogramBins];
    private readonly byte[] bytes;
    private readonly SarGeometry geometry;
    private readonly double cotIncidence;
    private readonly int seed;

    public SarImageFormer(int width, int height, double halfSize, in SarGeometry geometry, int seed)
    {
        Width = Math.Clamp(width, 8, 512);
        Height = Math.Clamp(height, 8, 512);
        HalfSize = Math.Max(50.0, halfSize);
        this.geometry = geometry;
        cotIncidence = 1.0 / Math.Tan(geometry.Incidence);
        this.seed = seed == 0 ? 0x2545F491 : seed;
        intensity = new float[Width * Height];
        db = new double[Width * Height];
        bytes = new byte[Width * Height];
    }

    public int Width { get; }
    public int Height { get; }
    public double HalfSize { get; }
    public int Accepted { get; private set; }
    public int Dropped { get; private set; }

    public double PixelRange => 2.0 * HalfSize / Width;
    public double PixelAzimuth => 2.0 * HalfSize / Height;

    public bool Project(double x, double y, double z, double radialVelocity, out int column, out int row)
    {
        double ground = x * geometry.RangeX + z * geometry.RangeZ + y * cotIncidence;
        double azimuth = x * geometry.AzimuthX + z * geometry.AzimuthZ +
                         radialVelocity * geometry.SlantRange / geometry.PlatformSpeed;
        double c = (HalfSize - ground) / PixelRange;
        double r = (HalfSize - azimuth) / PixelAzimuth;
        column = (int)Math.Floor(c);
        row = (int)Math.Floor(r);
        return column >= 0 && column < Width && row >= 0 && row < Height &&
               !double.IsNaN(c) && !double.IsNaN(r);
    }

    public void Add(double x, double y, double z, double sigma, double radialVelocity)
    {
        if (double.IsNaN(sigma) || sigma <= 0.0) return;
        if (!Project(x, y, z, radialVelocity, out int column, out int row))
        {
            Dropped++;
            return;
        }
        Accepted++;
        float value = (float)Math.Min(sigma, 1e6);
        intensity[row * Width + column] += value;
        if (sigma < PointTargetSigma) return;
        for (int k = 0; k < Sidelobes.Length; k++)
        {
            float lobe = value * Sidelobes[k];
            int d = k + 1;
            Deposit(column - d, row, lobe);
            Deposit(column + d, row, lobe);
            Deposit(column, row - d, lobe);
            Deposit(column, row + d, lobe);
        }
    }

    public void PlanRay(int index, int rangeSamples, out double x, out double z)
    {
        int perRow = Math.Max(1, rangeSamples);
        int row = index / perRow;
        int column = index % perRow;
        uint hash = BoscaliSummer.Core.Math.Deterministic.Hash(seed, index, 0x5a2, 7);
        double jitterU = BoscaliSummer.Core.Math.Deterministic.UnitFloat(hash) - 0.5;
        double jitterV = BoscaliSummer.Core.Math.Deterministic.UnitFloat(hash * 2654435761u) - 0.5;
        double ground = HalfSize - (column + 0.5 + jitterU) / perRow * 2.0 * HalfSize;
        double azimuth = HalfSize - (row + 0.5 + jitterV) / Height * 2.0 * HalfSize;
        x = ground * geometry.RangeX + azimuth * geometry.AzimuthX;
        z = ground * geometry.RangeZ + azimuth * geometry.AzimuthZ;
    }

    public int RayCount(int rangeSamples) => Math.Max(1, rangeSamples) * Height;

    public byte[] Form(int looks, double noiseFloor)
    {
        int n = intensity.Length;
        uint state = (uint)seed;
        int lookCount = Math.Clamp(looks, 1, 8);
        double floor = Math.Max(0.0, noiseFloor);

        for (int i = 0; i < n; i++)
        {
            double speckle = 0.0;
            for (int l = 0; l < lookCount; l++) speckle += Exponential(ref state);
            speckle /= lookCount;
            double value = intensity[i] * speckle + floor * Exponential(ref state);
            db[i] = 10.0 * Math.Log10(value + 1e-9);
        }

        Array.Clear(histogram, 0, histogram.Length);
        for (int i = 0; i < n; i++) histogram[Bin(db[i])]++;
        double low = Percentile(histogram, n, 0.02);
        double high = Percentile(histogram, n, 0.996);
        if (high - low < 1.0) high = low + 1.0;

        for (int i = 0; i < n; i++)
        {
            double t = Math.Clamp((db[i] - low) / (high - low), 0.0, 1.0);
            bytes[i] = (byte)Math.Round(Math.Pow(t, 0.9) * 255.0);
        }
        return bytes;
    }

    private void Deposit(int column, int row, float value)
    {
        if (column < 0 || column >= Width || row < 0 || row >= Height) return;
        intensity[row * Width + column] += value;
    }

    private static double Exponential(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        double u = (state & 0x00ffffffu) / 16777216.0;
        return -Math.Log(1.0 - u);
    }

    private static int Bin(double db)
    {
        int bin = (int)((db - MinimumDb) / (MaximumDb - MinimumDb) * (HistogramBins - 1));
        return bin < 0 ? 0 : bin >= HistogramBins ? HistogramBins - 1 : bin;
    }

    private static double Percentile(int[] histogram, int total, double fraction)
    {
        int target = (int)(total * fraction);
        int running = 0;
        for (int i = 0; i < histogram.Length; i++)
        {
            running += histogram[i];
            if (running > target) return MinimumDb + (MaximumDb - MinimumDb) * i / (HistogramBins - 1);
        }
        return MaximumDb;
    }
}
