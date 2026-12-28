using System;
using System.Threading;
using UnityEngine;

namespace BoscaliSummer.Core.State;

internal enum Sa74LaunchMode : byte { FullArc = 0, Terminal = 1, Instant = 2, Orbital = 3 }

internal enum Sa74BurstMode : byte { Airburst = 0, LowAirburst = 1, Surface = 2 }

/// <summary>
/// Lets other features launch or abort the SA-74N ICBM and lift satellites into orbit, and announces nuclear blasts that
/// flatten trees and scenery.
/// </summary>
internal static class Sa74ControlState
{
    public static readonly float[] YieldPresetsKt = { 15000f, 50000f, 74000f };

    /// <summary>Server: lifts a satellite off <paramref name="site"/>, flying towards <paramref name="downrange"/>; seconds to orbit.</summary>
    public delegate float OrbitalLaunchHandler(GlobalPosition site, GlobalPosition downrange, byte factionSide);

    /// <summary>The launcher's payload section: children Fairing_L, Fairing_R and Satellite (with Wings), nose +Z.</summary>
    public delegate GameObject OrbitalPayloadBuilder(byte factionSide, Transform parent);

    internal static readonly StateSlot<ISa74ControlPort> Sa74Slot = new StateSlot<ISa74ControlPort>("Aircraft.Sa74");
    internal static readonly StateSlot<OrbitalLaunchHandler> OrbitalLaunchSlot = new StateSlot<OrbitalLaunchHandler>("Aircraft.Sa74OrbitalLaunch");
    internal static readonly StateSlot<OrbitalPayloadBuilder> OrbitalPayloadSlot = new StateSlot<OrbitalPayloadBuilder>("Aircraft.Sa74OrbitalPayload");

    public static event Action<Vector3, float> SceneryBlastCleared;

    public static bool Available => Sa74Slot.Available;
    public static int ActiveLaunchCount { get { ISa74ControlPort p = Sa74Slot.Current; return p != null ? p.ActiveLaunchCount : 0; } }
    public static int SiteCount { get { ISa74ControlPort p = Sa74Slot.Current; return p != null ? p.SiteCount : 0; } }
    public static string StatusSummary { get { ISa74ControlPort p = Sa74Slot.Current; return p != null ? p.StatusSummary : "SA-74N OFFLINE"; } }

    public static string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide)
    {
        ISa74ControlPort p = Sa74Slot.Current;
        return p != null ? p.LaunchAt(target, mode, burst, yieldKt, factionSide) : "SA-74N ICBM service is offline.";
    }

    public static int AbortActive() { ISa74ControlPort p = Sa74Slot.Current; return p != null ? p.AbortActive() : 0; }

    /// <summary>Seconds until the satellite reaches orbit; 0 when no launcher is bound (the caller links it at once).</summary>
    public static float LaunchOrbital(GlobalPosition site, GlobalPosition downrange, byte factionSide)
    {
        OrbitalLaunchHandler h = OrbitalLaunchSlot.Current;
        return h != null ? h(site, downrange, factionSide) : 0f;
    }

    public static GameObject BuildOrbitalPayload(byte factionSide, Transform parent)
    {
        OrbitalPayloadBuilder b = OrbitalPayloadSlot.Current;
        return b != null ? b(factionSide, parent) : null;
    }

    public static void BindOrbitalLaunch(OrbitalLaunchHandler handler) => OrbitalLaunchSlot.Bind(handler);

    public static void BindOrbitalPayload(OrbitalPayloadBuilder builder) => OrbitalPayloadSlot.Bind(builder);

    public static void ClearAftermath() { ISa74ControlPort p = Sa74Slot.Current; if (p != null) p.ClearAftermath(); }

    public static void NotifySceneryBlast(Vector3 globalPos, float radiusM) =>
        SceneryBlastCleared?.Invoke(globalPos, radiusM);

    public static void Bind(ISa74ControlPort port) => Sa74Slot.Bind(port);

    public static void Unbind()
    {
        Sa74Slot.Unbind();
        OrbitalLaunchSlot.Unbind();
    }

    public static void ResetForScene()
    {
        NuclearCloudPlumes.Clear();
    }

    public static void ClearBindings()
    {
        Unbind();
        OrbitalPayloadSlot.Unbind();
        SceneryBlastCleared = null;
        NuclearCloudPlumes.Clear();
    }
}

/// <summary>
/// The shape of one nuclear mushroom cloud at one moment: cap, stem, fireball, wind lean, glow and age, as handed to the
/// volumetric cloud renderer.
/// </summary>
internal readonly struct VolumetricMushroomPlume
{
    public readonly float GlobalX;
    public readonly float GroundGlobalY;
    public readonly float GlobalZ;
    public readonly float AgeSeconds;

    public readonly float CapAltAboveGround;
    public readonly float CapRadius;
    public readonly float CapHeight;
    public readonly float AnvilRadius;

    public readonly float OvershootHeight;
    public readonly float OvershootRadius;
    public readonly float StemRadius;
    public readonly float StemBaseGap;

    public readonly float PedestalHeight;
    public readonly float PedestalRadius;
    public readonly float RollTurns;
    public readonly float EmberStrength;

    public readonly float FireballAltAboveGround;
    public readonly float FireballRadius;
    public readonly float FireballEmission;
    public readonly float GlobalAlpha;

    public readonly float WindDirX;
    public readonly float WindDirZ;
    public readonly float WaterBurst01;
    public readonly float BurstHeightM;

    public readonly float FlashPhase;
    public readonly float IonStrength;
    public readonly float YieldScale;

    public VolumetricMushroomPlume(
        float globalX, float groundGlobalY, float globalZ, float ageSeconds,
        float capAltAboveGround, float capRadius, float capHeight, float anvilRadius,
        float overshootHeight, float overshootRadius, float stemRadius, float stemBaseGap,
        float pedestalHeight, float pedestalRadius, float rollTurns, float emberStrength,
        float fireballAltAboveGround, float fireballRadius, float fireballEmission, float globalAlpha,
        float windDirX, float windDirZ, float waterBurst01, float burstHeightM,
        float flashPhase, float ionStrength, float yieldScale)
    {
        GlobalX = globalX;
        GroundGlobalY = groundGlobalY;
        GlobalZ = globalZ;
        AgeSeconds = ageSeconds;
        CapAltAboveGround = capAltAboveGround;
        CapRadius = capRadius;
        CapHeight = capHeight;
        AnvilRadius = anvilRadius;
        OvershootHeight = overshootHeight;
        OvershootRadius = overshootRadius;
        StemRadius = stemRadius;
        StemBaseGap = stemBaseGap;
        PedestalHeight = pedestalHeight;
        PedestalRadius = pedestalRadius;
        RollTurns = rollTurns;
        EmberStrength = emberStrength;
        FireballAltAboveGround = fireballAltAboveGround;
        FireballRadius = fireballRadius;
        FireballEmission = fireballEmission;
        GlobalAlpha = globalAlpha;
        WindDirX = windDirX;
        WindDirZ = windDirZ;
        WaterBurst01 = waterBurst01;
        BurstHeightM = burstHeightM;
        FlashPhase = flashPhase;
        IonStrength = ionStrength;
        YieldScale = yieldScale;
    }
}

/// <summary>
/// Thread-safe list of the mushroom clouds to draw now, published by the SA-74 effects and read by cloud drawing and cloud
/// lighting on each player's machine.
/// </summary>
internal static class NuclearCloudPlumes
{
    public const int MaxPlumes = 4;
    private const float YoungPlumeMaxAgeSeconds = 35f;

    private static readonly object Gate = new object();
    private static readonly VolumetricMushroomPlume[][] PingBuffers = InitBuffers();
    private static readonly VolumetricMushroomPlume[][] PongBuffers = InitBuffers();
    private static readonly bool[] UsePong = new bool[MaxPlumes + 1];

    private static VolumetricMushroomPlume[] current = Array.Empty<VolumetricMushroomPlume>();
    private static int revision;
    private static int version;
    private static int hasYoungPlume;
    private static float youngestAge = float.MaxValue;

    public static VolumetricMushroomPlume[] Current => Volatile.Read(ref current);
    public static int Revision => Volatile.Read(ref revision);
    internal static int Version => Volatile.Read(ref version);
    public static bool HasYoungPlume => Volatile.Read(ref hasYoungPlume) != 0;
    internal static float YoungestAgeSeconds => Volatile.Read(ref youngestAge);

    public static void Publish(VolumetricMushroomPlume[] plumes, int revision)
        => Publish(plumes, plumes != null ? plumes.Length : 0, revision);

    public static void Publish(VolumetricMushroomPlume[] plumes, int count, int revision)
    {
        int clamped = plumes == null || count <= 0 ? 0 : (count < MaxPlumes ? count : MaxPlumes);
        if (clamped == 0)
        {
            lock (Gate)
            {
                Volatile.Write(ref current, Array.Empty<VolumetricMushroomPlume>());
                Volatile.Write(ref hasYoungPlume, 0);
                Volatile.Write(ref youngestAge, float.MaxValue);
                Volatile.Write(ref NuclearCloudPlumes.revision, revision);
                Interlocked.Increment(ref version);
            }
            return;
        }

        lock (Gate)
        {
            bool pong = UsePong[clamped];
            UsePong[clamped] = !pong;
            VolumetricMushroomPlume[] target = pong ? PongBuffers[clamped] : PingBuffers[clamped];
            bool young = false;
            float minAge = float.MaxValue;
            for (int i = 0; i < clamped; i++)
            {
                VolumetricMushroomPlume plume = plumes[i];
                target[i] = plume;
                float age = plume.AgeSeconds;
                if (!float.IsNaN(age) && !float.IsInfinity(age) && age >= 0f && age < YoungPlumeMaxAgeSeconds)
                {
                    young = true;
                    if (age < minAge) minAge = age;
                }
            }
            Volatile.Write(ref current, target);
            Volatile.Write(ref hasYoungPlume, young ? 1 : 0);
            Volatile.Write(ref youngestAge, minAge);
            Volatile.Write(ref NuclearCloudPlumes.revision, revision);
            Interlocked.Increment(ref version);
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Volatile.Write(ref current, Array.Empty<VolumetricMushroomPlume>());
            Volatile.Write(ref hasYoungPlume, 0);
            Volatile.Write(ref youngestAge, float.MaxValue);
            Volatile.Write(ref revision, 0);
            Interlocked.Increment(ref version);
        }
    }

    private static VolumetricMushroomPlume[][] InitBuffers()
    {
        var sets = new VolumetricMushroomPlume[MaxPlumes + 1][];
        sets[0] = Array.Empty<VolumetricMushroomPlume>();
        for (int len = 1; len <= MaxPlumes; len++)
            sets[len] = new VolumetricMushroomPlume[len];
        return sets;
    }
}
