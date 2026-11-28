using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Support.Domain.Space
{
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

        public const int ContactsPerPage = 6;

        public static int PageCount(int contacts, int perPage) => contacts <= 0 || perPage <= 0 ? 1 : (contacts + perPage - 1) / perPage;
        public static int ClampPage(int page, int contacts, int perPage) => Math.Max(0, Math.Min(page, PageCount(contacts, perPage) - 1));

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
}
