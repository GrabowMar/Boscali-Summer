using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// Zero-allocation collector for live world lights that scatter through volumetric clouds and rain curtains:
// conventional explosions, nuclear flashes & rising fireballs, missile rocket motors, flares, jet afterburners,
// and subtle night airfield skyglow. Uploads up to 4 top-scored spheres for pre-loop GPU ray culling.
internal sealed class CloudDynamicLights
{
    private const float UnitScanRange = 5500f;
    private const float AirbaseScanRangeSq = 18000f * 18000f;
    // Which emitters matter changes slowly, so the battlefield grid is scanned at 4 Hz. The few that won a slot are followed
    // every frame: their glow hugs the source, and a missile covers over a hundred metres between scans.
    private const float CombatScanSeconds = 0.25f;
    private const float CombatScanMove = 400f;
    // Longer burns are the turbojets of cruise missiles and drones: no flame to light a cloud.
    private const float RocketBurnSeconds = 90f;
    // How tightly a small source's glow hugs it (FlightCloud.shader, DynGlow); blasts and fireballs keep the broad fall-off.
    private const float PointTightness = 40f;

    private static readonly int DynCountId = Shader.PropertyToID("_CloudDynCount");
    private static readonly int DynPosId = Shader.PropertyToID("_CloudDynPos");
    private static readonly int DynColId = Shader.PropertyToID("_CloudDynCol");

    private readonly List<Unit> unitBuffer = new List<Unit>(64);
    private readonly Vector4[] blastPos = new Vector4[WeatherState.MaxBlastFlashes];
    private readonly float[] blastGain = new float[WeatherState.MaxBlastFlashes];
    private readonly CloudDynamicLight[] slots = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
    private readonly CloudDynamicLight[] combatScan = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
    private readonly Emitter[] combatCached = new Emitter[CloudDynamicLightMath.MaxLights];
    private readonly List<Emitter> emitters = new List<Emitter>(32);
    // The nozzle behind each engine's heat source, null for turbines and fans.
    private readonly Dictionary<IRSource, JetNozzle> nozzles = new Dictionary<IRSource, JetNozzle>();
    private CloudDynamicLight airbaseLight;
    private readonly Vector4[] gpuPos = new Vector4[CloudDynamicLightMath.MaxLights];
    private readonly Vector4[] gpuCol = new Vector4[CloudDynamicLightMath.MaxLights];

    private int lastUploadedCount = -1;
    private float previousFlashPower;

    // Changes when a light the march reads does.
    internal int Stamp { get; private set; }
    private Vector3 combatCamera;
    private float nextCombatScan, combatScanTime;
    private int combatCount;
    private bool combatScanned;

    internal float UpdateAndApply(Material material, Vector3 cameraGlobal, float sunHeight, float now)
    {
        if (material == null) return 0f;

        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        float nightBoost = CloudDynamicLightMath.NightBoost(sunHeight);
        int count = 0;

        // 1 & 2a. Conventional explosion and initial nuclear flashes (strictly suppressed under ReducedFlashes).
        if (!reducedFlashes)
        {
            int blasts = WeatherState.ReadBlastFlashes(now, blastPos, blastGain);
            for (int i = 0; i < blasts; i++)
            {
                float g = blastGain[i] * nightBoost;
                if (g <= 0.01f) continue;
                Vector4 bp = blastPos[i];
                CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z,
                    new CloudDynamicLight
                    {
                        X = bp.x, Y = bp.y, Z = bp.z,
                        Radius = bp.w,
                        R = 2.85f * g, G = 1.35f * g, B = 0.42f * g,
                        FlashWeight = blastGain[i],
                    });
            }

            if (WeatherState.TryGetNuclearFlash(now, out Vector4 nFlash))
            {
                float ng = nFlash.w;
                CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z,
                    new CloudDynamicLight
                    {
                        X = nFlash.x, Y = nFlash.y, Z = nFlash.z,
                        Radius = 26000f,
                        R = 6.0f * ng, G = 4.2f * ng, B = 2.1f * ng,
                        FlashWeight = nFlash.w,
                    });
            }
        }

        // 2b. Steady rising nuclear fireballs (already flash-capped by Sa74ThermonuclearVfx).
        VolumetricMushroomPlume[] plumes = NuclearCloudPlumes.Current;
        if (plumes != null)
        {
            for (int i = 0; i < plumes.Length; i++)
            {
                VolumetricMushroomPlume p = plumes[i];
                float emit = p.FireballEmission * p.GlobalAlpha;
                if (emit <= 0.02f) continue;
                float g = Mathf.Min(emit, 2.5f) * nightBoost;
                float radius = Mathf.Clamp(p.FireballRadius * 14f, 5000f, 24000f);
                CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z,
                    new CloudDynamicLight
                    {
                        X = p.GlobalX, Y = p.GroundGlobalY + p.FireballAltAboveGround, Z = p.GlobalZ,
                        Radius = radius,
                        R = 3.5f * g, G = 1.48f * g, B = 0.44f * g,
                        FlashWeight = reducedFlashes ? 0f : Mathf.Clamp01(p.FlashPhase),
                    });
            }
        }

        // 3 & 4. Nearby combat emitters (BattlefieldGrid + Unit.IRSources) and the nearest night airbase glow. The scan is
        // throttled to 4 Hz or a 400 m camera move; the emitters it picked are read again every frame.
        float moveSq = (cameraGlobal - combatCamera).sqrMagnitude;
        float scanNow = Time.unscaledTime;
        bool scanCombat = !combatScanned || scanNow < combatScanTime || scanNow >= nextCombatScan || moveSq > CombatScanMove * CombatScanMove;
        if (scanCombat)
        {
            combatScanned = true;
            combatScanTime = scanNow;
            nextCombatScan = scanNow + CombatScanSeconds;
            combatCamera = cameraGlobal;
            int scanCount = 0;
            emitters.Clear();
            airbaseLight = default;
            if (BattlefieldGrid.gridLookup != null && Datum.origin != null)
            {
                unitBuffer.Clear();
                BattlefieldGrid.GetUnitsInRangeNonAlloc(new GlobalPosition(cameraGlobal), UnitScanRange, unitBuffer);
                for (int u = 0; u < unitBuffer.Count; u++)
                {
                    Unit unit = unitBuffer[u];
                    if (unit == null || unit.disabled || !(unit is Missile || unit is Aircraft)) continue;
                    List<IRSource> sources = unit.IRSources;
                    if (sources == null) continue;
                    for (int s = 0; s < sources.Count; s++)
                    {
                        var emitter = new Emitter { Unit = unit, Source = sources[s] };
                        if (!TryLight(emitter, cameraGlobal, nightBoost, out CloudDynamicLight light)) continue;
                        light.Index = emitters.Count;
                        emitters.Add(emitter);
                        CloudDynamicLightMath.TryInsert(combatScan, ref scanCount, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z, light);
                    }
                }
                unitBuffer.Clear();
            }
            combatCount = scanCount;
            for (int i = 0; i < scanCount; i++) combatCached[i] = emitters[combatScan[i].Index];

            // Subtle night airfield skyglow warming low cloud ceilings over the nearest active airbase.
            float airbaseGlow = CloudDynamicLightMath.AirbaseGlowWeight(sunHeight);
            if (airbaseGlow > 0.01f && FactionRegistry.airbaseLookup != null && Datum.origin != null)
            {
                float bestDistSq = AirbaseScanRangeSq;
                Vector3 bestPos = Vector3.zero;
                bool foundBase = false;
                foreach (KeyValuePair<string, Airbase> pair in FactionRegistry.airbaseLookup)
                {
                    Airbase airbase = pair.Value;
                    if (airbase == null || airbase.center == null) continue;
                    GlobalPosition gp = airbase.center.GlobalPosition();
                    float dx = gp.x - cameraGlobal.x, dz = gp.z - cameraGlobal.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        bestPos = new Vector3(gp.x, gp.y + 120f, gp.z);
                        foundBase = true;
                    }
                }
                if (foundBase)
                {
                    airbaseLight = new CloudDynamicLight
                    {
                        X = bestPos.x, Y = bestPos.y, Z = bestPos.z,
                        Radius = 6200f,
                        R = 0.16f * airbaseGlow, G = 0.10f * airbaseGlow, B = 0.048f * airbaseGlow,
                    };
                }
            }
        }
        for (int i = 0; i < combatCount; i++)
        {
            if (TryLight(combatCached[i], cameraGlobal, nightBoost, out CloudDynamicLight light))
                CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z, light);
        }
        if (airbaseLight.Radius > 0f)
            CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z, airbaseLight);

        float flashPower = 0f;
        int stamp = count;
        for (int i = 0; i < CloudDynamicLightMath.MaxLights; i++)
        {
            if (i < count)
            {
                CloudDynamicLight l = slots[i];
                float invR2 = 1f / (l.Radius * l.Radius);
                gpuPos[i] = new Vector4(l.X, l.Y, l.Z, invR2);
                gpuCol[i] = new Vector4(l.R, l.G, l.B, l.Tightness);
                flashPower = Mathf.Max(flashPower, l.FlashWeight);
                // Half a metre and a 256th of light: finer than the picture shows.
                stamp = HashCode.Combine(stamp, Mathf.RoundToInt(l.X * 2f), Mathf.RoundToInt(l.Y * 2f), Mathf.RoundToInt(l.Z * 2f),
                    Mathf.RoundToInt(l.R * 256f), Mathf.RoundToInt(l.G * 256f), Mathf.RoundToInt(l.B * 256f));
            }
            else
            {
                gpuPos[i] = Vector4.zero;
                gpuCol[i] = Vector4.zero;
            }
        }

        Stamp = stamp;
        if (count > 0 || lastUploadedCount != 0)
        {
            material.SetFloat(DynCountId, count);
            material.SetVectorArray(DynPosId, gpuPos);
            material.SetVectorArray(DynColId, gpuCol);
            lastUploadedCount = count;
        }

        float deltaFlash = Mathf.Abs(flashPower - previousFlashPower);
        previousFlashPower = flashPower;
        return deltaFlash;
    }

    // The light a heat source sends into cloud right now; false when nothing there burns brightly enough.
    private bool TryLight(in Emitter emitter, Vector3 cameraGlobal, float nightBoost, out CloudDynamicLight light)
    {
        light = default;
        IRSource ir = emitter.Source;
        if (emitter.Unit == null || ir == null || ir.transform == null || ir.intensity <= 0.2f) return false;
        float gain, radius, r, g, b;
        if (ir.flare)
        {
            gain = Mathf.Clamp01(ir.intensity);
            radius = 380f; r = 2.3f; g = 1.75f; b = 1.05f;
        }
        else if (emitter.Unit is Missile missile)
        {
            // Vanilla leaves the heat at full after burnout, so ask the motor.
            if (!missile.EngineOn() || missile.GetTotalBurnTime() > RocketBurnSeconds) return false;
            gain = Mathf.Clamp01(ir.intensity);
            radius = 520f; r = 2.6f; g = 1.55f; b = 0.75f;
        }
        else
        {
            gain = Burner(emitter.Unit, ir);
            radius = 300f; r = 1.7f; g = 0.95f; b = 0.50f;
        }
        if (gain <= 0.04f) return false;
        Vector3 at = ir.transform.GlobalPosition().AsVector3();
        gain *= nightBoost * CloudDynamicLightMath.NearFade((at - cameraGlobal).magnitude, radius);
        light = new CloudDynamicLight
        {
            X = at.x, Y = at.y, Z = at.z, Radius = radius,
            R = r * gain, G = g * gain, B = b * gain, Tightness = PointTightness,
        };
        return true;
    }

    // Afterburner share of an engine's heat, 0..1. Dry engines report 1 to 6.5 depending on the type, so only the nozzle's own range tells.
    private float Burner(Unit unit, IRSource ir)
    {
        if (!nozzles.TryGetValue(ir, out JetNozzle nozzle))
        {
            foreach (JetNozzle candidate in AircraftParts.Find<JetNozzle>(unit))
                if (candidate.irSource != null) nozzles[candidate.irSource] = candidate;
            if (!nozzles.TryGetValue(ir, out nozzle)) nozzles[ir] = null;
        }
        // Turbines stay under 4; the strap-on booster is the only other source that reaches 5.
        if (nozzle == null) return Mathf.InverseLerp(4.2f, 5f, ir.intensity);
        float wet = nozzle.GetIRMax() - nozzle.IRMax;
        return wet > 0.1f ? Mathf.Clamp01((ir.intensity - nozzle.IRMax) / wet) : 0f;
    }

    private struct Emitter
    {
        public Unit Unit;
        public IRSource Source;
    }

    internal void Reset(Material material = null)
    {
        unitBuffer.Clear();
        previousFlashPower = 0f;
        lastUploadedCount = -1;
        combatCount = 0;
        Array.Clear(combatCached, 0, combatCached.Length);
        emitters.Clear();
        nozzles.Clear();
        airbaseLight = default;
        combatScanned = false;
        nextCombatScan = combatScanTime = 0f;
        combatCamera = Vector3.zero;
        if (material != null) material.SetFloat(DynCountId, 0f);
    }
}
