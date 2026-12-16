using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.State;

internal readonly struct WeatherViewSample
{
    public readonly float Cover, CloudBase, CloudTop, Rain01;
    public readonly bool Night;

    public WeatherViewSample(float cover, float cloudBase, float cloudTop, float rain01, bool night)
    {
        Cover = cover;
        CloudBase = cloudBase;
        CloudTop = cloudTop;
        Rain01 = rain01;
        Night = night;
    }

    public static bool IsNightHour(float timeOfDayHours) => timeOfDayHours >= 18.5f || timeOfDayHours <= 5.5f;
}

internal readonly struct FlightEnvironmentSnapshot
{
    public int FrameIndex { get; }
    public int SceneGeneration { get; }
    public int AircraftInstanceId { get; }
    public int CameraInstanceId { get; }
    public double MissionTimeSeconds { get; }
    public bool IsCockpit { get; }
    public bool ValidWeather { get; }
    public float Precipitation01 { get; }
    public float CloudDensity01 { get; }
    public float Condensation01 { get; }
    public float Exposure01 { get; }
    public float TemperatureC { get; }
    public float DewpointC { get; }
    public Vector3 WindWorldMps { get; }
    public float GustMps { get; }
    public float Turbulence01 { get; }
    public float DirectLightTransmission01 { get; }
    public float CloudShade01 { get; }
    public float Snow01 { get; }

    public FlightEnvironmentSnapshot(
        int frameIndex, int sceneGeneration, int aircraftInstanceId,
        int cameraInstanceId, double missionTimeSeconds, bool isCockpit, bool validWeather,
        float precipitation01, float cloudDensity01, float condensation01, float exposure01,
        float temperatureC, float dewpointC, Vector3 windWorldMps, float gustMps,
        float turbulence01, float directLightTransmission01, float cloudShade01, float snow01 = 0f)
    {
        FrameIndex = frameIndex;
        SceneGeneration = sceneGeneration;
        AircraftInstanceId = aircraftInstanceId;
        CameraInstanceId = cameraInstanceId;
        MissionTimeSeconds = missionTimeSeconds;
        IsCockpit = isCockpit;
        ValidWeather = validWeather;
        Precipitation01 = precipitation01;
        CloudDensity01 = cloudDensity01;
        Condensation01 = condensation01;
        Exposure01 = exposure01;
        TemperatureC = temperatureC;
        DewpointC = dewpointC;
        WindWorldMps = windWorldMps;
        GustMps = gustMps;
        Turbulence01 = turbulence01;
        DirectLightTransmission01 = directLightTransmission01;
        CloudShade01 = cloudShade01;
        Snow01 = snow01;
    }

    public bool MatchesView(int frameIndex, int aircraftInstanceId, int cameraInstanceId) =>
        ValidWeather && SceneGeneration > 0 && CameraInstanceId != 0 &&
        AircraftInstanceId == aircraftInstanceId && CameraInstanceId == cameraInstanceId &&
        frameIndex >= FrameIndex && (long)frameIndex - FrameIndex <= 1;
}

internal readonly struct CanopyPane
{
    internal readonly MeshRenderer Renderer;
    internal readonly Mesh Mesh;
    internal readonly int Submesh;
    internal readonly LODGroup Lod;

    internal CanopyPane(MeshRenderer renderer, Mesh mesh, int submesh, LODGroup lod)
    {
        Renderer = renderer;
        Mesh = mesh;
        Submesh = submesh;
        Lod = lod;
    }
}

internal struct CloudLight
{
    public Vector3 Sun;
    public Color SunColor, Ambient, Ground, Fog;
    public float Extinction;
}

internal sealed class ClimateProfile
{
    public string profile = "";
    public byte id = 0;
    public float seaLevelTempC = 21f, diurnalC = 5f, hazeScale = 1f;
}

internal static class MapClimate
{
    internal static Func<ClimateProfile> Current = () => null;
}

internal static class NuclearAftermath
{
    public static bool Active { get; private set; }
    public static uint Epoch { get; private set; }
    public static uint Site { get; private set; }
    public static float X { get; private set; }
    public static float Y { get; private set; }
    public static float Z { get; private set; }
    public static float StartedAt { get; private set; }
    public static int Revision { get; private set; }
    // Client-only exposure at the viewer (0..1). Changes every frame without revising the site.
    public static float LocalFallout { get; set; }

    public static float Age(float now) => Active && Finite(now) ? now - StartedAt : 0f;

    public static void Observe(uint epoch, uint site, float x, float y, float z, float now, float age)
    {
        if (site == 0 || !Finite(now) || !Finite(age) || age < 0f || !Finite(x) || !Finite(y) || !Finite(z)) return;
        if (Epoch != epoch) ResetState();
        if (Active && site <= Site) return;
        Active = true;
        Epoch = epoch;
        Site = site;
        X = x;
        Y = y;
        Z = z;
        StartedAt = now - age;
        Revision++;
    }

    public static void Reset()
    {
        ResetState();
        Revision++;
    }

    private static void ResetState()
    {
        Active = false;
        Epoch = 0;
        Site = 0;
        X = Y = Z = 0f;
        StartedAt = 0f;
        LocalFallout = 0f;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

internal static class WeatherState
{
    public delegate bool EnvironmentReader(out FlightEnvironmentSnapshot snapshot);
    public delegate bool SampleReader(float globalX, float globalZ, out WeatherViewSample sample);
    public delegate int CanopyGlassResolver(Transform cockpit, Vector3 eye, int layerMask, CanopyPane[] output);
    public delegate byte[] CloudNoiseReader(out int size);
    public delegate bool CloudLightReader(out CloudLight light);

    private static EnvironmentReader environmentReader;
    private static SampleReader sampleReader;
    private static CanopyGlassResolver canopyResolver;
    private static readonly List<Predicate<Camera>> cameraExclusions = new List<Predicate<Camera>>();

    public static Action<LevelInfo> NativeOverride;
    public static Func<bool> ReducedFlashes;
    public static Vector4 StormFlash;

    private static Vector3 nuclearFlashGlobal;
    private static float nuclearFlashYield;
    private static float nuclearFlashAt = -100f;

    public const int MaxBlastFlashes = 4;
    private struct BlastFlashEntry
    {
        public Vector3 GlobalPos;
        public float Time;
        public float Radius;
        public float Intensity;
    }
    private static readonly BlastFlashEntry[] blastFlashes = new BlastFlashEntry[MaxBlastFlashes];
    private static int blastWriteIndex;

    public static void ReportBlastFlash(Vector3 globalPos, float now, float radius = 2200f, float intensity = 1f)
    {
        if (!Scalar.IsFinite(globalPos.x) || !Scalar.IsFinite(globalPos.y) || !Scalar.IsFinite(globalPos.z) || !Scalar.IsFinite(now)) return;
        int slot = blastWriteIndex++ & (MaxBlastFlashes - 1);
        blastFlashes[slot] = new BlastFlashEntry
        {
            GlobalPos = globalPos,
            Time = now,
            Radius = Scalar.IsFinite(radius) && radius > 100f ? radius : 2200f,
            Intensity = Scalar.IsFinite(intensity) && intensity > 0f ? intensity : 1f,
        };
    }

    public static int ReadBlastFlashes(float now, Vector4[] positionsAndRadius, float[] gains)
    {
        if (positionsAndRadius == null || gains == null) return 0;
        int limit = positionsAndRadius.Length < gains.Length ? positionsAndRadius.Length : gains.Length;
        int count = 0;
        for (int i = 0; i < MaxBlastFlashes && count < limit; i++)
        {
            BlastFlashEntry entry = blastFlashes[i];
            if (entry.Intensity <= 0f || now < entry.Time) continue;
            float age = now - entry.Time;
            if (age > 2.2f) continue;
            float gain = entry.Intensity * (float)System.Math.Exp(-age / 0.42f);
            if (gain <= 0.02f) continue;
            positionsAndRadius[count] = new Vector4(entry.GlobalPos.x, entry.GlobalPos.y, entry.GlobalPos.z, entry.Radius);
            gains[count] = gain;
            count++;
        }
        return count;
    }

    public static void ReportNuclearFlash(Vector3 globalPos, float yieldKt, float now)
    {
        if (yieldKt < NuclearBlastMath.MinYieldKt) return;
        nuclearFlashGlobal = globalPos;
        nuclearFlashYield = yieldKt;
        nuclearFlashAt = now;
    }

    public static bool TryGetNuclearFlash(float now, out Vector4 flashGlobal)
    {
        float gain = NuclearBlastMath.FlashGain(nuclearFlashYield, now - nuclearFlashAt);
        if (gain <= 0.005f) { flashGlobal = Vector4.zero; return false; }
        flashGlobal = new Vector4(nuclearFlashGlobal.x, nuclearFlashGlobal.y, nuclearFlashGlobal.z, gain);
        return true;
    }

    public static float NuclearRadiation01(Vector3 eyeGlobal, float now) =>
        NuclearBlastMath.Radiation01(nuclearFlashYield, Vector3.Distance(eyeGlobal, nuclearFlashGlobal), now - nuclearFlashAt);

    public static void BindEnvironment(EnvironmentReader reader) => environmentReader = reader;
    public static void BindSampler(SampleReader reader) => sampleReader = reader;
    public static void BindCanopyGlass(CanopyGlassResolver resolver) => canopyResolver = resolver;

    public static bool TryGetEnvironment(out FlightEnvironmentSnapshot snapshot)
    {
        if (environmentReader != null) return environmentReader(out snapshot);
        snapshot = default;
        return false;
    }

    public static bool TrySample(float globalX, float globalZ, out WeatherViewSample sample)
    {
        if (sampleReader != null) return sampleReader(globalX, globalZ, out sample);
        sample = default;
        return false;
    }

    public static int ResolveCanopyGlass(Transform cockpit, Vector3 eye, int layerMask, CanopyPane[] output) =>
        canopyResolver != null ? canopyResolver(cockpit, eye, layerMask, output) : 0;

    public static void AddCameraExclusion(Predicate<Camera> exclusion)
    {
        if (exclusion != null && !cameraExclusions.Contains(exclusion)) cameraExclusions.Add(exclusion);
    }

    public static void RemoveCameraExclusion(Predicate<Camera> exclusion)
    {
        if (exclusion != null) cameraExclusions.Remove(exclusion);
    }

    public static bool IsCameraExcluded(Camera camera)
    {
        if (camera == null) return false;
        for (int i = 0; i < cameraExclusions.Count; i++)
            if (cameraExclusions[i](camera)) return true;
        return false;
    }

    internal static class CloudVolume
    {
        private static CloudNoiseReader noiseReader;
        private static Predicate<Camera> resolvedCheck;
        private static CloudLightReader lightReader;
        private static Func<bool> activeCheck;

        public static bool Available => noiseReader != null || lightReader != null;
        public static bool IsActive => activeCheck != null && activeCheck();

        public static void Bind(CloudNoiseReader noise, Predicate<Camera> hasResolved, CloudLightReader light, Func<bool> isActive = null)
        {
            noiseReader = noise;
            resolvedCheck = hasResolved;
            lightReader = light;
            if (isActive != null) activeCheck = isActive;
        }

        public static void BindActive(Func<bool> isActive) => activeCheck = isActive;

        public static void UnbindActive() => activeCheck = null;

        public static void Unbind()
        {
            noiseReader = null;
            resolvedCheck = null;
            lightReader = null;
            activeCheck = null;
        }

        public static byte[] GetNoise(out int size)
        {
            if (noiseReader != null) return noiseReader(out size);
            size = 0;
            return null;
        }

        public static bool HasResolved(Camera camera) =>
            camera != null && resolvedCheck != null && resolvedCheck(camera);

        public static bool TryGetLight(out CloudLight light)
        {
            if (lightReader != null) return lightReader(out light);
            light = default;
            return false;
        }
    }

    internal static class Director
    {
        private static Func<string, bool> hold;
        private static Action resume;
        private static Action openConsole;

        public static bool Available => hold != null || resume != null || openConsole != null;

        public static void Bind(Func<string, bool> onHold, Action onResume, Action onOpenConsole)
        {
            hold = onHold;
            resume = onResume;
            openConsole = onOpenConsole;
        }

        public static void Unbind()
        {
            hold = null;
            resume = null;
            openConsole = null;
        }

        public static bool Hold(string setPiece) => hold != null && hold(setPiece);
        public static void Resume() => resume?.Invoke();
        public static void OpenConsole() => openConsole?.Invoke();
    }

    public static void ResetForScene()
    {
        NuclearAftermath.Reset();
        CloudClearance.ClearAll();
        StormFlash = Vector4.zero;
        nuclearFlashGlobal = Vector3.zero;
        nuclearFlashYield = 0f;
        nuclearFlashAt = -100f;
        Array.Clear(blastFlashes, 0, blastFlashes.Length);
        blastWriteIndex = 0;
    }

    public static void ClearBindings()
    {
        environmentReader = null;
        sampleReader = null;
        canopyResolver = null;
        cameraExclusions.Clear();
        NativeOverride = null;
        ReducedFlashes = null;
        StormFlash = Vector4.zero;
        nuclearFlashGlobal = Vector3.zero;
        nuclearFlashYield = 0f;
        nuclearFlashAt = -100f;
        Array.Clear(blastFlashes, 0, blastFlashes.Length);
        blastWriteIndex = 0;
        MapClimate.Current = () => null;
        CloudVolume.Unbind();
        Director.Unbind();
    }
}
