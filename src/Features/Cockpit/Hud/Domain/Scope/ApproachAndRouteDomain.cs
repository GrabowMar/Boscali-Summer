using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Hud.Domain;

namespace BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;

internal sealed class ApproachCam
{
    public const float Kx = 2000f, Ky = 3000f, Near = 8f, EyeAbove = 2.5f;

    private float cx, cy, ax, ay, az, sp, cp;

    public float Horizon { get; private set; }

    public void Set(float centreX, float centreY, float lateral, float height, float along, float pitchDeg)
    {
        cx = centreX; cy = centreY;
        ax = lateral; ay = height + EyeAbove; az = along;
        double p = pitchDeg * Math.PI / 180.0;
        sp = (float)Math.Sin(p); cp = (float)Math.Cos(p);
        Horizon = centreY - Ky * (float)Math.Tan(p);
    }

    private void View(float x, float y, float z, out float vx, out float vy, out float vz)
    {
        float rx = x - ax, ry = y - ay, rz = z - az;
        vx = rx; vy = ry * cp + rz * sp; vz = -ry * sp + rz * cp;
    }

    private void Screen(float vx, float vy, float vz, out float sx, out float sy)
    {
        sx = cx + Kx * vx / vz;
        sy = cy - Ky * vy / vz;
    }

    public float Depth(float x, float y, float z) { View(x, y, z, out _, out _, out float vz); return vz; }

    public bool Point(float x, float y, float z, out float sx, out float sy)
    {
        View(x, y, z, out float vx, out float vy, out float vz);
        sx = sy = 0f;
        if (vz <= Near) return false;
        Screen(vx, vy, vz, out sx, out sy);
        return true;
    }

    public int Polygon(float[] xyz, int n, float[] dst)
    {
        int m = 0;
        float px, py;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            View(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2], out float ax0, out float ay0, out float az0);
            View(xyz[3 * j], xyz[3 * j + 1], xyz[3 * j + 2], out float bx0, out float by0, out float bz0);
            bool ain = az0 > Near, bin = bz0 > Near;
            if (ain) { Screen(ax0, ay0, az0, out px, out py); dst[2 * m] = px; dst[2 * m + 1] = py; m++; }
            if (ain != bin)
            {
                float u = (Near - az0) / (bz0 - az0);
                Screen(ax0 + (bx0 - ax0) * u, ay0 + (by0 - ay0) * u, Near, out px, out py);
                dst[2 * m] = px; dst[2 * m + 1] = py; m++;
            }
        }
        return m;
    }

    public bool Segment(float x1, float y1, float z1, float x2, float y2, float z2, out float sx1, out float sy1, out float sx2, out float sy2)
    {
        sx1 = sy1 = sx2 = sy2 = 0f;
        View(x1, y1, z1, out float ax0, out float ay0, out float az0);
        View(x2, y2, z2, out float bx0, out float by0, out float bz0);
        if (az0 <= Near && bz0 <= Near) return false;
        if (az0 <= Near) { float u = (Near - az0) / (bz0 - az0); ax0 += (bx0 - ax0) * u; ay0 += (by0 - ay0) * u; az0 = Near; }
        if (bz0 <= Near) { float u = (Near - bz0) / (az0 - bz0); bx0 += (ax0 - bx0) * u; by0 += (ay0 - by0) * u; bz0 = Near; }
        Screen(ax0, ay0, az0, out sx1, out sy1);
        Screen(bx0, by0, bz0, out sx2, out sy2);
        return true;
    }
}

internal static class ScreenClip
{
    public static bool Line(ref float x1, ref float y1, ref float x2, ref float y2, float left, float top, float right, float bottom)
    {
        float dx = x2 - x1, dy = y2 - y1, u0 = 0f, u1 = 1f;
        for (int k = 0; k < 4; k++)
        {
            float p = k == 0 ? -dx : k == 1 ? dx : k == 2 ? -dy : dy;
            float q = k == 0 ? x1 - left : k == 1 ? right - x1 : k == 2 ? y1 - top : bottom - y1;
            if (p == 0f) { if (q < 0f) return false; continue; }
            float r = q / p;
            if (p < 0f) { if (r > u1) return false; if (r > u0) u0 = r; }
            else { if (r < u0) return false; if (r < u1) u1 = r; }
        }
        float nx1 = x1 + u0 * dx, ny1 = y1 + u0 * dy, nx2 = x1 + u1 * dx, ny2 = y1 + u1 * dy;
        x1 = nx1; y1 = ny1; x2 = nx2; y2 = ny2;
        return true;
    }

    public static int Half(float[] src, int n, float[] dst, int edge, float v)
    {
        int m = 0;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            float ax = src[2 * i], ay = src[2 * i + 1], bx = src[2 * j], by = src[2 * j + 1];
            float da = Dist(edge, ax, ay, v), db = Dist(edge, bx, by, v);
            if (da >= 0f && m < dst.Length / 2) { dst[2 * m] = ax; dst[2 * m + 1] = ay; m++; }
            if ((da >= 0f) != (db >= 0f) && m < dst.Length / 2)
            {
                float u = da / (da - db);
                dst[2 * m] = ax + (bx - ax) * u;
                dst[2 * m + 1] = ay + (by - ay) * u;
                m++;
            }
        }
        return m;
    }

    public static int Polygon(float[] xy, int n, float[] dst, float[] tmp, float left, float top, float right, float bottom)
    {
        int m = Half(xy, n, tmp, 0, left);
        m = Half(tmp, m, dst, 1, right);
        m = Half(dst, m, tmp, 2, top);
        return Half(tmp, m, dst, 3, bottom);
    }

    public static int Convex(float[] xy, int n, float[] clip, int m, float[] dst, float[] tmp)
    {
        float[] a = xy, to;
        int count = n;
        for (int e = 0; e < m && count > 0; e++)
        {
            int f = (e + 1) % m;
            float ex = clip[2 * e], ey = clip[2 * e + 1], dx = clip[2 * f] - ex, dy = clip[2 * f + 1] - ey;
            to = (e & 1) == 0 ? dst : tmp;
            int k = 0;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                float x0 = a[2 * i], y0 = a[2 * i + 1], x1 = a[2 * j], y1 = a[2 * j + 1];
                float s0 = dx * (y0 - ey) - dy * (x0 - ex), s1 = dx * (y1 - ey) - dy * (x1 - ex);
                bool in0 = s0 >= 0f, in1 = s1 >= 0f;
                if (in0) { to[2 * k] = x0; to[2 * k + 1] = y0; k++; }
                if (in0 != in1)
                {
                    float u = s0 / (s0 - s1);
                    to[2 * k] = x0 + (x1 - x0) * u; to[2 * k + 1] = y0 + (y1 - y0) * u; k++;
                }
            }
            a = to;
            count = k;
        }
        if (count > 0 && !ReferenceEquals(a, dst)) Array.Copy(a, dst, count * 2);
        return count;
    }

    private static float Dist(int edge, float x, float y, float v) => edge == 0 ? x - v : edge == 1 ? v - x : edge == 2 ? y - v : v - y;
}

internal static class ApproachMath
{
    public const float LocPerDot = 1.25f, GsPerDot = 0.35f, LocDotPx = 44f, GsDotPx = 18f;

    public const float CautionLocDeg = 2.0f, CautionGsDeg = 0.6f, CautionSpeedMps = 10f / 3.6f;

    public const float OnSpeedMps = 5f / 3.6f, SpeedBarMps = 20f / 3.6f;

    public const float RolloutDecel = 4f;

    public const float SinkCautionMps = 8f;

    public const float FlareSeconds = 5f;

    public static float LocDots(float locDeg) => Scalar.Clamp(locDeg / LocPerDot, -2.6f, 2.6f);

    public static float GsDots(float gsDeg) => Scalar.Clamp(gsDeg / GsPerDot, -2.6f, 2.6f);

    public static bool LocCaution(float locDeg) => Math.Abs(locDeg) >= CautionLocDeg;

    public static bool GsCaution(float gsDeg) => Math.Abs(gsDeg) >= CautionGsDeg;

    public static bool SpeedCaution(float deltaMps) => Math.Abs(deltaMps) >= CautionSpeedMps;

    public static bool OnSpeed(float deltaMps) => Math.Abs(deltaMps) < OnSpeedMps;

    public static float RulerFrac(float deltaMps) => 0.5f + 0.5f * Scalar.Clamp(deltaMps / SpeedBarMps, -1f, 1f);

    public static float StageProgress(ApproachStage stage, bool pad, float distanceM, float toTouchdownM, float touchdownS, float groundMps, float rolloutRef)
    {
        switch (stage)
        {
            case ApproachStage.Intercept: return 1f - Scalar.Clamp(distanceM / (pad ? 2000f : 10000f), 0f, 1f);
            case ApproachStage.Glide: return 1f - Scalar.Clamp(toTouchdownM / (pad ? 60f : 6000f), 0f, 1f);
            case ApproachStage.Flare: return 1f - Scalar.Clamp(touchdownS / FlareSeconds, 0f, 1f);
            default: return rolloutRef > 1f ? 1f - Scalar.Clamp(groundMps / rolloutRef, 0f, 1f) : 0f;
        }
    }

    public static float StopM(float alongM, float groundMps, float runwayLength) =>
        Math.Min(runwayLength, alongM + groundMps * groundMps / (2f * RolloutDecel));

    public static float RemainM(float alongM, float runwayLength) => Math.Max(0f, runwayLength - alongM);

    public static float LadderKm(float kmToThreshold) => Scalar.Clamp(kmToThreshold, -0.45f, 5.45f);

    public static int Round10(float v) => (int)(Math.Round(v / 10f) * 10f);
}

internal struct CargoLoad
{
    public CargoKind Kind;

    public string Name;

    public int Station;
    public int Ammo, Max;
    public bool Selected;
}

internal enum CargoLight : byte { Red, Amber, Green }

internal enum CargoCheck : byte { NotApplicable, Fail, Pass }

internal struct CargoScope
{
    public CargoKind Kind;
    public string Name;
    public int Station, Ammo, Max, Troops, Cargo, Gliders;
    public bool Selected, Safe, Reloading, ZoneAvailable, UsesLandingZone, HasZone, HasReach;

    public float DistanceM, ReachM;

    public float BearingDeg, HeightM, GroundMps, ClosingMps;

    public CargoLoad[] Loads;
    public int LoadCount;
}

internal static class CargoManifestRules
{
    public const int MaxLoads = 4;

    public const int TeamSize = 4;

    public static bool Present(in CargoScope d) => d.Kind != CargoKind.None && d.Troops + d.Cargo + d.Gliders > 0;
    public static bool InRange(in CargoScope d) => d.HasZone && d.HasReach && d.DistanceM >= 0f && d.ReachM >= 0f && d.DistanceM <= d.ReachM;

    public static string Status(in CargoScope d)
    {
        if (d.Reloading) return "RELOADING";
        if (d.Ammo <= 0) return "LOAD EXPENDED";
        if (!d.Selected) return "SELECT LOAD";
        if (d.Safe) return "SAFETY ON";
        if (!d.UsesLandingZone) return "NATIVE RELEASE";
        if (!d.ZoneAvailable && !d.HasZone) return "NATIVE TARGET";
        if (!d.HasZone) return "SET DROP ZONE";
        if (!d.HasReach) return "ZONE ASSIGNED";
        return InRange(d) ? "IN DROP RANGE" : "OUT OF REACH";
    }

    public static CargoLight Light(in CargoScope d)
    {
        if (d.Reloading || d.Ammo <= 0 || !d.Selected || d.Safe) return CargoLight.Red;
        if (!d.UsesLandingZone || !d.ZoneAvailable && !d.HasZone) return CargoLight.Green;
        if (!d.HasZone) return CargoLight.Amber;
        if (!d.HasReach) return CargoLight.Green;
        return InRange(d) ? CargoLight.Green : CargoLight.Red;
    }

    public static string Hint(in CargoScope d)
    {
        if (d.Reloading) return "WAIT FOR THE RELOAD";
        if (d.Ammo <= 0) return "THIS STATION IS EMPTY";
        if (!d.Selected) return "SELECT IT IN WEAPONS";
        if (d.Safe) return "TURN THE SAFETY OFF";
        if (!d.UsesLandingZone) return "FIRE THE STATION TO DROP";
        if (!d.ZoneAvailable && !d.HasZone) return "IT AIMS AT ITS TARGET";
        if (!d.HasZone) return "DROPS FOLLOW THE TARGET";
        if (!d.HasReach) return "IT FLIES TO THE ZONE";
        return InRange(d) ? "IN THE WINDOW - DROP" : "FLY TOWARD THE DZ";
    }

    public static string LightWord(CargoLight light) => light == CargoLight.Green ? "GREEN LIGHT" : light == CargoLight.Amber ? "AMBER LIGHT" : "RED LIGHT";

    public static CargoCheck LoadCheck(in CargoScope d) => d.Selected && d.Ammo > 0 && !d.Reloading ? CargoCheck.Pass : CargoCheck.Fail;
    public static CargoCheck SafetyCheck(in CargoScope d) => d.Safe ? CargoCheck.Fail : CargoCheck.Pass;

    public static CargoCheck ZoneCheck(in CargoScope d) => !d.UsesLandingZone || !d.ZoneAvailable && !d.HasZone ? CargoCheck.NotApplicable : d.HasZone ? CargoCheck.Pass : CargoCheck.Fail;

    public static CargoCheck ReachCheck(in CargoScope d) => !d.HasZone || !d.HasReach ? CargoCheck.NotApplicable : InRange(d) ? CargoCheck.Pass : CargoCheck.Fail;

    public static float WindowSeconds(in CargoScope d)
    {
        if (!d.HasZone || !d.HasReach || float.IsNaN(d.DistanceM) || float.IsNaN(d.ReachM)) return float.NaN;
        if (d.DistanceM <= d.ReachM) return 0f;
        return d.ClosingMps > 1f ? (d.DistanceM - d.ReachM) / d.ClosingMps : float.PositiveInfinity;
    }

    private static readonly float[] PlotSteps = { 500f, 1000f, 2000f, 3000f, 5000f, 7500f, 10000f, 15000f, 20000f, 30000f, 50000f, 75000f, 100000f };

    public static float PlotRangeM(float distanceM, float reachM)
    {
        float d = float.IsNaN(distanceM) || distanceM < 0f ? 0f : distanceM, r = float.IsNaN(reachM) || reachM < 0f ? 0f : reachM;
        float need = r > 0f ? Math.Max(r * 1.3f, Math.Min(d * 1.1f, r * 4f)) : d * 1.1f;
        foreach (float step in PlotSteps) if (step >= need) return step;
        return PlotSteps[PlotSteps.Length - 1];
    }

    public static string KindWord(CargoKind kind) => kind == CargoKind.Paratroopers ? "HALO" : kind == CargoKind.Troops ? "TROOPS" : kind == CargoKind.Glider ? "GLIDER" : "CARGO";
}

internal static class DockMath
{
    public const float PxPerM = 3.2f, BullseyeR = 96f;

    public const float ConeRatio = 0.12f, ConeMinM = 6f, ConeMaxM = 90f, ConeMinPx = 19f;

    public const float OkM = 5f, BoldM = 10f;

    public const float FastShare = 25f / 30f, BarShare = 40f / 30f;

    public const float RibbonM = 240f, RibbonMarkM = 150f;

    public static float ConeM(float rangeM) => Scalar.Clamp(ConeRatio * rangeM, ConeMinM, ConeMaxM);

    public static float ConePx(float coneM) => Scalar.Clamp(coneM * PxPerM, ConeMinPx, BullseyeR);

    public static float ErrM(float x, float y) => (float)Math.Sqrt(x * x + y * y);

    public static bool Inside(float errM, float coneM) => errM <= coneM;

    public static bool NearEdge(float errM, float coneM, float rangeM) => errM > 0.75f * coneM && rangeM > 30f;

    public static float TtcS(float rangeM, float closureMps) => closureMps > 0.8f && rangeM > 0f ? rangeM / closureMps : 0f;

    public static bool TooFast(float closureMps, float maxClosingMps, float rangeM) => maxClosingMps > 0f && closureMps >= FastShare * maxClosingMps && rangeM > 0f;

    public static float ClosureFill(float closureMps, float maxClosingMps) => maxClosingMps > 0f ? Scalar.Clamp(closureMps / (BarShare * maxClosingMps), 0f, 1f) : 0f;

    public static float LimitTick => 1f / BarShare;

    public static float SilhouetteScale(float rangeM) => 8600f / Math.Max(rangeM, 40f);

    public static float SilhouetteFade(float scale) => Scalar.Clamp(1f - (scale - 110f) / 150f, 0f, 1f);

    public static float RibbonAt(float rangeM) => 1f - Scalar.Clamp(rangeM, 0f, RibbonM) / RibbonM;

    public static void Directors(float relX, float relY, out float up, out float down, out float left, out float right)
    {
        up = relY < 0f ? -relY : 0f;
        down = relY > 0f ? relY : 0f;
        left = relX > 0f ? relX : 0f;
        right = relX < 0f ? -relX : 0f;
    }
}

internal enum ObjectiveLine : byte { ContactLost, TooLow, NoSightline, NoTrack, Progress, Next }

internal struct SamExposure
{
    public float DistanceM, ReachM, MaskM, BearingDeg;
    public bool Inside;
}

internal static class ObjectiveMath
{
    private static readonly float[] Ladder = { 1.2f, 2f, 3.2f, 5f, 8f, 12f, 20f, 32f, 50f, 80f, 130f, 200f };

    public const float ZoneShare = 0.4f;

    public const float OwnShare = 0.9f;

    public const float ConeCeilingM = 3000f;

    private static readonly float[] MetricBars = { 100f, 200f, 500f, 1000f, 2000f, 5000f, 10000f, 20000f, 50000f, 100000f };
    private static readonly float[] ImperialBars = { 926f, 1852f, 3704f, 9260f, 18520f, 37040f, 92600f };

    public static float ScaleBar(float pxPerKm, bool imperial, float maxPx)
    {
        float[] bars = imperial ? ImperialBars : MetricBars;
        float best = bars[0];
        for (int i = 0; i < bars.Length; i++) if (bars[i] / 1000f * pxPerKm <= maxPx) best = bars[i];
        return best;
    }

    public static float Need(float zoneRadiusKm, float ownDistanceKm) => Math.Max(zoneRadiusKm / ZoneShare, ownDistanceKm / OwnShare);

    public static float Range(float current, float need)
    {
        int cur = IndexOf(current);
        if (need > Ladder[cur]) return Ladder[Fit(need)];
        if (cur > 0 && need < Ladder[cur - 1] * 0.7f) return Ladder[Fit(need / 0.7f)];
        return Ladder[cur];
    }

    private static int Fit(float need)
    {
        for (int i = 0; i < Ladder.Length; i++) if (Ladder[i] >= need) return i;
        return Ladder.Length - 1;
    }

    private static int IndexOf(float range)
    {
        for (int i = 0; i < Ladder.Length; i++) if (Math.Abs(Ladder[i] - range) < 0.001f) return i;
        return Fit(range);
    }

    public static float Bearing(float dx, float dz) => (float)((Math.Atan2(dx, dz) * 180.0 / Math.PI % 360.0 + 360.0) % 360.0);

    public static float Relative(float bearing, float heading) => ((bearing - heading) % 360f + 360f) % 360f;

    public static float Distance(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    public static SamExposure Expose(in AirDefenceRing ring, float ownX, float ownZ, float agl)
    {
        float d = Distance(ownX, ownZ, ring.X, ring.Z), reach = ring.EffectiveRadius(agl);
        return new SamExposure
        {
            DistanceM = d, ReachM = reach, Inside = d < reach,
            MaskM = ring.MinAltitude > 0f && ring.MaxRange > 0f ? ring.MinAltitude * d / ring.MaxRange : 0f,
            BearingDeg = Bearing(ring.X - ownX, ring.Z - ownZ),
        };
    }

    public static bool Radar(in AirDefenceRing ring) => (ThreatPictureLimits.RadarConeMask & ThreatPictureLimits.Bit(ring.Kind)) != 0;

    public static int NearestRadar(AirDefenceRing[] rings, int count, float ownX, float ownZ)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < count && i < rings.Length; i++)
        {
            if (!Radar(rings[i])) continue;
            float d = Distance(ownX, ownZ, rings[i].X, rings[i].Z);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    public static string Kind(AirDefenceKind kind) =>
        kind == AirDefenceKind.RadarSam ? "SAM" : kind == AirDefenceKind.IrSam ? "IR SAM" : kind == AirDefenceKind.Gun ? "GUN" : "SAM?";

    public static ObjectiveLine Line(in ObjectiveScope d)
    {
        if (!d.HasMarker || d.Contact == ObjectiveContact.Lost || d.Contact == ObjectiveContact.Unavailable) return ObjectiveLine.ContactLost;
        if (d.HasGates && d.GateRange)
        {
            if (!d.GateAlt) return ObjectiveLine.TooLow;
            if (!d.GateTrack) return ObjectiveLine.NoTrack;
            if (!d.GateLos) return ObjectiveLine.NoSightline;
        }
        return Progress(d) > 0f ? ObjectiveLine.Progress : ObjectiveLine.Next;
    }

    public static float Progress(in ObjectiveScope d) =>
        d.Phases != null && d.Current >= 0 && d.Current < d.PhaseCount && d.Current < d.Phases.Length ? Scalar.Clamp01(d.Phases[d.Current].Progress) : 0f;

    public static bool Warns(ObjectiveLine line) => line == ObjectiveLine.TooLow || line == ObjectiveLine.NoSightline || line == ObjectiveLine.NoTrack || line == ObjectiveLine.ContactLost;

    public static string LineWord(ObjectiveLine line) =>
        line == ObjectiveLine.ContactLost ? "CONTACT LOST" : line == ObjectiveLine.TooLow ? "TOO LOW - CLIMB" : line == ObjectiveLine.NoSightline ? "NO SIGHTLINE - CLIMB" :
        line == ObjectiveLine.NoTrack ? "NO FRESH TRACK" : null;

    public static string Contact(ObjectiveContact contact) =>
        contact == ObjectiveContact.Fixed ? "FIXED" : contact == ObjectiveContact.Known ? "KNOWN" : contact == ObjectiveContact.LastKnown ? "LAST KNOWN" : "LOST";

    public static int Wrap(string text, int width, string[] lines)
    {
        int n = 0, at = 0;
        while (text != null && n < lines.Length && width > 1)
        {
            while (at < text.Length && text[at] == ' ') at++;
            if (at >= text.Length) break;
            bool last = n == lines.Length - 1;
            int cut = Math.Min(text.Length, at + width);
            if (cut < text.Length)
            {
                int limit = last ? at + width - 1 : cut;
                int space = text.LastIndexOf(' ', limit, limit - at + 1);
                cut = space > at ? space : limit;
            }
            string line = text.Substring(at, cut - at);
            lines[n++] = last && cut < text.Length ? line + "…" : line;
            at = cut;
        }
        return n;
    }

    public static bool DeadlineLow(float left) => left > 0f && left < 60f;
}
