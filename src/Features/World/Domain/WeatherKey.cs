using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal enum WeatherSeedMode { Random, Mission, Fixed }

internal readonly struct MissionSeedInputs
{
    public readonly string MissionName, MapKey;
    public readonly float TimeOfDay, WeatherIntensity, CloudAltitude, WindSpeed, WindHeading;

    public MissionSeedInputs(string missionName, string mapKey, float timeOfDay, float weatherIntensity,
        float cloudAltitude, float windSpeed, float windHeading)
    {
        MissionName = missionName;
        MapKey = mapKey;
        TimeOfDay = timeOfDay;
        WeatherIntensity = weatherIntensity;
        CloudAltitude = cloudAltitude;
        WindSpeed = windSpeed;
        WindHeading = windHeading;
    }
}

internal static class WeatherSeed
{
    public const int MaxFixed = 16777215;

    public static bool IsFreeFlightName(string name) => MissionProfile.IsFreeFlightName(name);

    public static uint Resolve(WeatherSeedMode mode, int fixedSeed, ulong entropy, in MissionSeedInputs mission)
    {
        return mode switch
        {
            WeatherSeedMode.Mission => FromMission(mission),
            WeatherSeedMode.Fixed when fixedSeed >= 1 && fixedSeed <= MaxFixed => (uint)fixedSeed,
            _ => Mix(entropy),
        };
    }

    public static uint Mix(ulong entropy)
    {
        unchecked
        {
            ulong z = entropy + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            uint seed = (uint)(z ^ (z >> 32));
            return seed == 0u ? 1u : seed;
        }
    }

    public static uint FromMission(in MissionSeedInputs mission)
    {
        int name = (int)Deterministic.HashString(mission.MissionName ?? string.Empty);
        int map = (int)Deterministic.HashString(mission.MapKey ?? string.Empty);
        uint first = Deterministic.Hash(name, map, Quantise(mission.TimeOfDay, 100f), Quantise(mission.WeatherIntensity, 1000f));
        uint second = Deterministic.Hash((int)first, Quantise(mission.CloudAltitude, 1f),
            Quantise(mission.WindSpeed, 100f), Quantise(mission.WindHeading, 10f));
        return second == 0u ? 1u : second;
    }

    private static int Quantise(float value, float scale) =>
        float.IsNaN(value) || float.IsInfinity(value) ? 0 : (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
}

/// <summary>
/// The small immutable recipe (seed, story, pinned sky, heading, clock, anchor, climate) from which host and clients each
/// compute the same weather; the host sends it to everyone.
/// </summary>
internal sealed class WeatherKey : IEquatable<WeatherKey>
{
    public const byte None = 255;
    public const float DefaultSystemSpeed = 27f;
    public const int ClassCount = 7, StoryCount = WeatherStories.Count, SkyCount = 47;
    public const float EditorCloudAltitude = 1800f, OpeningBaseStep = 10f;

    private readonly uint tapeId;

    public WeatherKey(uint seed, float epoch, bool dynamic, byte missionClass = None, byte sets = 0,
        byte layoutSalt = 0, bool hasAnchor = false, float anchorX = 0f, float anchorZ = 0f,
        byte story = None, byte skyPin = None, float openingBase = 0f, float headingDeg = float.NaN,
        float offset = 0f, float systemSpeed = DefaultSystemSpeed, float setOriginSquall = 0f,
        float setOriginSupercell = 0f, float setOriginCell = 0f, byte climate = 0)
    {
        Seed = seed;
        Story = story;
        SkyPin = skyPin;
        LayoutSalt = layoutSalt;
        MissionClass = missionClass;
        OpeningBase = Math.Max(0f, Clean(openingBase));
        HeadingDeg = Scalar.IsFinite(headingDeg) ? Wrap(headingDeg) : SeededHeading(seed);
        Epoch = Clean(epoch);
        Offset = Clean(offset);
        SystemSpeed = Scalar.IsFinite(systemSpeed) ? Math.Max(0f, systemSpeed) : DefaultSystemSpeed;
        Dynamic = dynamic;
        Sets = (byte)(sets & Superstructures.AllSets);
        HasAnchor = hasAnchor && Scalar.IsFinite(anchorX) && Scalar.IsFinite(anchorZ);
        AnchorX = HasAnchor ? Clean(anchorX) : 0f;
        AnchorZ = HasAnchor ? Clean(anchorZ) : 0f;
        SetOriginSquall = Clean(setOriginSquall);
        SetOriginSupercell = Clean(setOriginSupercell);
        SetOriginCell = Clean(setOriginCell);
        tapeId = Deterministic.Hash((int)Deterministic.Hash((int)seed, story, skyPin, layoutSalt), missionClass,
            (int)Math.Round(OpeningBase / OpeningBaseStep, MidpointRounding.AwayFromZero), 0x5A9E);

        Climate = WeatherClimate.Clean(climate);
        if (Climate != 0) tapeId = Deterministic.Hash((int)tapeId, Climate, 0xC11A);
    }

    public uint Seed { get; }
    public byte Story { get; }
    public byte SkyPin { get; }
    public byte LayoutSalt { get; }
    public byte MissionClass { get; }
    public float OpeningBase { get; }
    public byte Climate { get; }
    public float HeadingDeg { get; }
    public float Epoch { get; }
    public float Offset { get; }
    public float SystemSpeed { get; }
    public bool Dynamic { get; }
    public byte Sets { get; }
    public bool HasAnchor { get; }
    public float AnchorX { get; }
    public float AnchorZ { get; }
    public float SetOriginSquall { get; }
    public float SetOriginSupercell { get; }
    public float SetOriginCell { get; }

    public uint TapeId => tapeId;
    public uint LayoutSeed => Deterministic.Hash((int)Seed, LayoutSalt, 0x4C41, 0x5EED);
    public float DownwindHeading => Wrap(HeadingDeg + 180f);

    public double OffsetAt(double t) => Dynamic ? Offset + (double)SystemSpeed * (t - Epoch) : Offset;

    public WeatherKey Rebased(float now, bool? dynamic = null, float? systemSpeed = null) =>
        Copy(epoch: now, offset: (float)OffsetAt(now), dynamic: dynamic, systemSpeed: systemSpeed);

    public WeatherKey AfterClockReset(double lastTime, float newTime) =>
        Copy(epoch: newTime, offset: (float)OffsetAt(lastTime));

    public bool SameTape(WeatherKey other) =>
        other != null && TapeId == other.TapeId && HeadingDeg == other.HeadingDeg;

    public WeatherKey WithSets(byte sets) => Copy(sets: sets);
    public WeatherKey WithOffset(float offset) => Copy(offset: offset);

    public WeatherKey WithStory(byte story) => new WeatherKey(Seed, Epoch, Dynamic, MissionClass, Sets, LayoutSalt, HasAnchor, AnchorX, AnchorZ, story, SkyPin, OpeningBase,
        HeadingDeg, Offset, SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);

    public WeatherKey With(byte story, byte skyPin, byte sets) =>
        new WeatherKey(Seed, Epoch, Dynamic, MissionClass, sets, LayoutSalt, HasAnchor, AnchorX, AnchorZ, story, skyPin, OpeningBase,
            HeadingDeg, Offset, SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);

    public WeatherKey WithLayoutSalt(byte salt) => Copy(salt: salt);
    public WeatherKey WithAnchor(float x, float z) => Copy(anchor: true, x: x, z: z);
    public WeatherKey WithoutAnchor() => Copy(anchor: false);
    public WeatherKey WithSkyPin(byte skyPin) => Copy(skyPin: skyPin);

    private WeatherKey Copy(byte? sets = null, byte? salt = null, bool? anchor = null,
        float? x = null, float? z = null, float? epoch = null, float? offset = null, bool? dynamic = null,
        float? systemSpeed = null, byte? skyPin = null) =>
        new WeatherKey(Seed, epoch ?? Epoch, dynamic ?? Dynamic, MissionClass, sets ?? Sets,
            salt ?? LayoutSalt, anchor ?? HasAnchor, x ?? AnchorX, z ?? AnchorZ, Story, skyPin ?? SkyPin, OpeningBase,
            HeadingDeg, offset ?? Offset, systemSpeed ?? SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);

    public static float SeededHeading(uint seed) => Wrap(WeatherMath.Hash01(seed, 41) * 360f + 180f);

    public static float HeadingFromWind(float windX, float windZ, float windSpeed, uint seed) =>
        Scalar.IsFinite(windX) && Scalar.IsFinite(windZ) && Scalar.IsFinite(windSpeed) && windSpeed > 0.5f
            ? Wrap(WeatherMath.VectorToHeading(windX, windZ) + 180f)
            : SeededHeading(seed);

    public static float QuantiseOpeningBase(float altitude)
    {
        if (!Scalar.IsFinite(altitude) || altitude <= 0f) return 0f;
        float quantised = (float)(Math.Round(altitude / OpeningBaseStep, MidpointRounding.AwayFromZero) * OpeningBaseStep);
        return quantised == EditorCloudAltitude ? 0f : quantised;
    }

    private static float Wrap(float degrees)
    {
        float h = Scalar.Wrap360(degrees);
        return h >= 360f ? 0f : h;
    }

    private static float Clean(float value) => Scalar.IsFinite(value) ? value + 0f : 0f;

    public bool Equals(WeatherKey other)
    {
        if (other is null) return false;
        return Seed == other.Seed && Story == other.Story && SkyPin == other.SkyPin &&
            LayoutSalt == other.LayoutSalt && MissionClass == other.MissionClass &&
            OpeningBase == other.OpeningBase && HeadingDeg == other.HeadingDeg &&
            Epoch == other.Epoch && Offset == other.Offset && SystemSpeed == other.SystemSpeed &&
            Dynamic == other.Dynamic && Sets == other.Sets && HasAnchor == other.HasAnchor &&
            AnchorX == other.AnchorX && AnchorZ == other.AnchorZ && SetOriginSquall == other.SetOriginSquall &&
            SetOriginSupercell == other.SetOriginSupercell && SetOriginCell == other.SetOriginCell &&
            Climate == other.Climate;
    }

    public override bool Equals(object obj) => Equals(obj as WeatherKey);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Seed;
            h = h * 31 + Story;
            h = h * 31 + SkyPin;
            h = h * 31 + LayoutSalt;
            h = h * 31 + MissionClass;
            h = h * 31 + OpeningBase.GetHashCode();
            h = h * 31 + HeadingDeg.GetHashCode();
            h = h * 31 + Epoch.GetHashCode();
            h = h * 31 + Offset.GetHashCode();
            h = h * 31 + SystemSpeed.GetHashCode();
            h = h * 31 + (Dynamic ? 1 : 0);
            h = h * 31 + Sets;
            h = h * 31 + (HasAnchor ? 1 : 0);
            h = h * 31 + AnchorX.GetHashCode();
            h = h * 31 + AnchorZ.GetHashCode();
            h = h * 31 + SetOriginSquall.GetHashCode();
            h = h * 31 + SetOriginSupercell.GetHashCode();
            h = h * 31 + SetOriginCell.GetHashCode();
            h = h * 31 + Climate;
            return h;
        }
    }
}

internal static class WeatherKeyWire
{
    public const double MaxClockSkewSeconds = 10.0;

    public struct Fields
    {
        public uint Seed;
        public byte Story, SkyPin, LayoutSalt, MissionClass;
        public float OpeningBase, HeadingDeg, Epoch, Offset, SystemSpeed;
        public bool Dynamic;
        public byte Sets;
        public bool HasAnchor;
        public float AnchorX, AnchorZ, SetOriginSquall, SetOriginSupercell, SetOriginCell;
        public byte Climate;
    }

    public static Fields FromKey(WeatherKey key) => new Fields
    {
        Seed = key.Seed, Story = key.Story, SkyPin = key.SkyPin, LayoutSalt = key.LayoutSalt,
        MissionClass = key.MissionClass, OpeningBase = key.OpeningBase, HeadingDeg = key.HeadingDeg,
        Epoch = key.Epoch, Offset = key.Offset, SystemSpeed = key.SystemSpeed, Dynamic = key.Dynamic,
        Sets = key.Sets, HasAnchor = key.HasAnchor, AnchorX = key.AnchorX, AnchorZ = key.AnchorZ,
        SetOriginSquall = key.SetOriginSquall, SetOriginSupercell = key.SetOriginSupercell,
        SetOriginCell = key.SetOriginCell, Climate = key.Climate,
    };

    public static WeatherKey ToKey(in Fields f, Action<string> warn = null)
    {
        byte story = Sentinel(f.Story, WeatherKey.StoryCount, "story", warn);
        byte skyPin = Sentinel(f.SkyPin, WeatherKey.SkyCount, "sky pin", warn);
        byte missionClass = Sentinel(f.MissionClass, WeatherKey.ClassCount, "mission class", warn);
        return new WeatherKey(f.Seed, f.Epoch, f.Dynamic, missionClass, f.Sets, f.LayoutSalt, f.HasAnchor,
            f.AnchorX, f.AnchorZ, story, skyPin, f.OpeningBase, f.HeadingDeg, f.Offset, f.SystemSpeed,
            f.SetOriginSquall, f.SetOriginSupercell, f.SetOriginCell, f.Climate);
    }

    public static bool CanAdopt(bool dynamic, bool haveClock, double localMissionTime, uint messageSeconds) =>
        !dynamic || (haveClock && Math.Abs(localMissionTime - messageSeconds) <= MaxClockSkewSeconds);

    public static WeatherKey Reuse(WeatherKey current, WeatherKey incoming) =>
        incoming != null && incoming.Equals(current) ? current : incoming;

    private static byte Sentinel(byte value, int count, string what, Action<string> warn)
    {
        if (value == WeatherKey.None || value < count) return value;
        warn?.Invoke("weather key " + what + " " + value + " is outside its table (" + count + "); using auto");
        return WeatherKey.None;
    }
}

internal static class TapePace
{
    public const int MinPace = 1, MaxPace = 6;
    public const float MinSpeed = 18f, MaxSpeed = 45f;

    private static readonly float[] PaceSpeed = { 14f, 20f, 27f, 34f, 40f, 45f };

    public static float WindFactor(float missionWind)
    {
        float wind = float.IsNaN(missionWind) ? 6f : Scalar.Clamp(missionWind, 6f, 18f);
        return Scalar.Lerp(0.85f, 1.15f, (wind - 6f) / 12f);
    }

    public static float Speed(int pace, float missionWind)
    {
        int index = (pace < MinPace ? MinPace : pace > MaxPace ? MaxPace : pace) - 1;
        return Scalar.Clamp(PaceSpeed[index] * WindFactor(missionWind), MinSpeed, MaxSpeed);
    }
}

internal static class TapeReconcile
{
    public static bool Needed(WeatherKey key, bool wantDynamic, float wantSpeed) =>
        key.Dynamic != wantDynamic || (Scalar.IsFinite(wantSpeed) && Math.Abs(key.SystemSpeed - wantSpeed) > 1e-4f);
}

internal enum SyncDecision : byte { Buffer, Ignore, Adopt }

internal static class SyncGate
{
    public static SyncDecision Decide(bool server, bool clientCaptured, bool dynamic, bool haveClock, double localMissionTime, uint messageSeconds)
    {
        if (server) return SyncDecision.Ignore;
        if (!clientCaptured) return SyncDecision.Buffer;
        return WeatherKeyWire.CanAdopt(dynamic, haveClock, localMissionTime, messageSeconds) ? SyncDecision.Adopt : SyncDecision.Ignore;
    }
}

internal sealed class PendingSync<T> where T : struct
{
    private T held;
    private bool has;

    public bool Has => has;
    public void Hold(T message) { held = message; has = true; }

    public bool TryTake(out T message)
    {
        message = held;
        if (!has) return false;
        has = false;
        held = default;
        return true;
    }

    public void Clear() { has = false; held = default; }
}

internal static class WeatherHeartbeat
{
    public const float PeriodSeconds = 8f;

    public static bool Due(bool server, bool fieldReady, bool hasKey, float unscaledNow, float lastBroadcast) =>
        server && fieldReady && hasKey && unscaledNow - lastBroadcast > PeriodSeconds;
}
