using System;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.C2
{
    internal static class C2Orbit
    {
        public static string TrackId(int id) => "T" + id.ToString(CultureInfo.InvariantCulture);

        public static string BirdName(BirdKind bird) =>
            bird == BirdKind.Optical ? "OPTICAL" : bird == BirdKind.Radar ? "RADAR" : "KINETIC";

        public static string BirdState(BirdKind bird, bool linked, bool hasBird, SpaceFamilyState family, int radarSeconds, bool radarUnavailable, out C2Tone tone)
        {
            tone = C2Tone.Danger;
            if (!linked) return "NO LINK";
            if (!hasBird) return "NO BIRD";
            if (family == SpaceFamilyState.Dark) return "OFFLINE";
            tone = C2Tone.Warn;
            if (bird == BirdKind.Radar)
            {
                if (radarUnavailable) return "UNAVAIL";
                if (radarSeconds > 0) return C2Words.Clock(radarSeconds);
            }
            if (family == SpaceFamilyState.Degraded) return "DEGRADED";
            tone = C2Tone.Info;
            return "READY";
        }

        public static string ConstellationMeta(bool known, bool active, int live, SpaceFamilyState family)
        {
            if (!known) return "NO HOST LINK";
            if (!active) return "NO SPACE LINK";
            return "PADS " + live.ToString(CultureInfo.InvariantCulture) + "/" + FrontRules.PadCap.ToString(CultureInfo.InvariantCulture) + " · " +
                (family == SpaceFamilyState.Normal ? "NORMAL" : family == SpaceFamilyState.Degraded ? "DEGRADED" : "OFFLINE");
        }
    }
}
