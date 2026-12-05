using BepInEx.Configuration;

namespace BoscaliSummer.Core.Ai.Strategic;

internal enum AirDefenceKind : byte
{
    Unknown = 0,
    RadarSam = 1,
    IrSam = 2,
    Gun = 3,
    Sensor = 4,
}

internal enum RingSource : byte
{
    Tracked = 0,
    PreWar = 1,
    Launch = 2,
}

internal static class ThreatPictureLimits
{
    public const int MaximumRings = 96;
    public const byte RadarConeMask = (1 << (int)AirDefenceKind.Unknown) | (1 << (int)AirDefenceKind.RadarSam);
    public const byte PointDefenceMask = (1 << (int)AirDefenceKind.IrSam) | (1 << (int)AirDefenceKind.Gun);
    public const byte AllRingsMask = RadarConeMask | PointDefenceMask;

    public static byte Bit(AirDefenceKind kind) => (byte)(1 << (int)kind);
}

internal readonly struct AirDefenceRing
{
    public readonly float X;
    public readonly float Z;
    public readonly float MaxRange;
    public readonly float MinAltitude;
    public readonly float MaxAltitude;
    public readonly AirDefenceKind Kind;
    public readonly bool RadarGuided;
    public readonly bool Emitting;
    public readonly RingSource Source;
    public readonly bool Confirmed;
    public readonly float AgeSeconds;
    public readonly bool Stale;
    public readonly int Launchers;
    public readonly int SiteHash;
    public readonly int RadarHash;

    public AirDefenceRing(float x, float z, float maxRange, float minAltitude, float maxAltitude,
        AirDefenceKind kind, bool radarGuided, bool emitting, RingSource source, bool confirmed,
        float ageSeconds, bool stale, int launchers, int siteHash, int radarHash)
    {
        X = x;
        Z = z;
        MaxRange = maxRange;
        MinAltitude = minAltitude;
        MaxAltitude = maxAltitude;
        Kind = kind;
        RadarGuided = radarGuided;
        Emitting = emitting;
        Source = source;
        Confirmed = confirmed;
        AgeSeconds = ageSeconds;
        Stale = stale;
        Launchers = launchers;
        SiteHash = siteHash;
        RadarHash = radarHash;
    }

    public float EffectiveRadius(float agl) => EffectiveRadius(MaxRange, MinAltitude, MaxAltitude, agl);

    public static float EffectiveRadius(float maxRange, float minAltitude, float maxAltitude, float agl)
    {
        if (float.IsNaN(agl) || !(maxRange > 0f) || agl > maxAltitude) return 0f;
        if (agl < 0f) agl = 0f;
        if (minAltitude > 0f)
        {
            float cone = agl * maxRange / minAltitude;
            return cone < maxRange ? cone : maxRange;
        }
        return maxRange;
    }
}

internal readonly struct AreaIntel
{
    public static readonly AreaIntel Unknown =
        new AreaIntel(false, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);

    public readonly bool Scouted;
    public readonly float LastObservedAgeSeconds;
    public readonly float Power;
    public readonly float AntiTank;
    public readonly float AirDefence;
    public readonly float Artillery;

    public AreaIntel(bool scouted, float lastObservedAgeSeconds, float power, float antiTank,
        float airDefence, float artillery)
    {
        Scouted = scouted;
        LastObservedAgeSeconds = lastObservedAgeSeconds;
        Power = power;
        AntiTank = antiTank;
        AirDefence = airDefence;
        Artillery = artillery;
    }
}

internal sealed class IntelSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> PreWarIntel { get; }

    public IntelSettings(ConfigFile config)
    {
        const string section = "Intel";
        Enabled = config.Bind(section, "Enabled", true,
            "Build each faction's fog-of-war threat picture: known enemy air defence with vanilla's real " +
            "engagement cones, launch memory and scouted ground. It reads only each faction's own tracking, " +
            "patches nothing and sends nothing. The theater staff and the SA page read it and fall back to " +
            "their old behaviour without it. Read at startup.");
        PreWarIntel = config.Bind(section, "PreWarIntel", true,
            "Each faction starts the mission knowing the other factions' fixed, mission-placed air-defence " +
            "sites, labelled PRE-WAR until its own tracking confirms them. Mobile units, factory output and " +
            "garrisons are never pre-war. Off: knowledge comes strictly from live tracking. Read when a " +
            "mission starts.");
    }
}
