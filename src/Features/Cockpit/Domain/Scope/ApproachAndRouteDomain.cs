using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Domain.Scope;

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
