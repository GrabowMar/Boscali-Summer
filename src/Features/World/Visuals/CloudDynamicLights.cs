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
    // Combat emitters and night airbase glow change slowly; scan the battlefield grid at 10 Hz and reuse the ranked lights
    // between scans. Explosions, nuclear flashes and rising fireballs are still evaluated every frame.
    private const float CombatScanSeconds = 0.1f;
    private const float CombatScanMove = 400f;

    private static readonly int DynCountId = Shader.PropertyToID("_CloudDynCount");
    private static readonly int DynPosId = Shader.PropertyToID("_CloudDynPos");
    private static readonly int DynColId = Shader.PropertyToID("_CloudDynCol");

    private readonly List<Unit> unitBuffer = new List<Unit>(64);
    private readonly Vector4[] blastPos = new Vector4[WeatherState.MaxBlastFlashes];
    private readonly float[] blastGain = new float[WeatherState.MaxBlastFlashes];
    private readonly CloudDynamicLight[] slots = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
    private readonly CloudDynamicLight[] combatScan = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
    private readonly CloudDynamicLight[] combatCached = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
    private readonly Vector4[] gpuPos = new Vector4[CloudDynamicLightMath.MaxLights];
    private readonly Vector4[] gpuCol = new Vector4[CloudDynamicLightMath.MaxLights];

    private int lastUploadedCount = -1;
    private float previousFlashPower;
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
        // throttled to 10 Hz or a 400 m camera move; ranked lights are cached and re-merged with the live flashes every frame.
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
            if (BattlefieldGrid.gridLookup != null && Datum.origin != null)
            {
                unitBuffer.Clear();
                BattlefieldGrid.GetUnitsInRangeNonAlloc(new GlobalPosition(cameraGlobal), UnitScanRange, unitBuffer);
                int unitCount = Math.Min(unitBuffer.Count, 48);
                for (int u = 0; u < unitCount; u++)
                {
                    Unit unit = unitBuffer[u];
                    if (unit == null || unit.disabled) continue;
                    List<IRSource> sources = unit.IRSources;
                    if (sources == null || sources.Count == 0) continue;

                    bool isMissile = unit is Missile;
                    bool isAircraft = !isMissile && unit is Aircraft;
                    int srcLimit = Math.Min(sources.Count, 6);
                    for (int s = 0; s < srcLimit; s++)
                    {
                        IRSource ir = sources[s];
                        if (ir == null || ir.transform == null) continue;
                        float intensity = ir.intensity;
                        if (intensity <= 0.2f) continue;

                        float radius, r, g, b, fw;
                        if (ir.flare)
                        {
                            float gain = Mathf.Clamp01(intensity * 0.65f) * nightBoost;
                            radius = 520f;
                            r = 2.2f * gain; g = 1.65f * gain; b = 0.90f * gain;
                            fw = 0.35f;
                        }
                        else if (isMissile && intensity > 0.30f)
                        {
                            float gain = Mathf.Clamp(intensity * 0.55f, 0.25f, 1.5f) * nightBoost;
                            radius = 820f;
                            r = 2.45f * gain; g = 1.15f * gain; b = 0.36f * gain;
                            fw = 0.2f;
                        }
                        else if (isAircraft && intensity > 0.85f)
                        {
                            // Only hot afterburner/reheat exhaust illuminates surrounding clouds (skip idle/taxi turbines).
                            float burner = Mathf.Clamp01((intensity - 0.85f) / 1.4f);
                            if (burner <= 0.04f) continue;
                            float gain = burner * nightBoost;
                            radius = 480f;
                            r = 1.65f * gain; g = 0.80f * gain; b = 0.32f * gain;
                            fw = 0.1f;
                        }
                        else continue;

                        GlobalPosition gp = ir.transform.GlobalPosition();
                        CloudDynamicLightMath.TryInsert(combatScan, ref scanCount, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z,
                            new CloudDynamicLight
                            {
                                X = gp.x, Y = gp.y, Z = gp.z,
                                Radius = radius,
                                R = r, G = g, B = b,
                                FlashWeight = fw,
                            });
                    }
                }
                unitBuffer.Clear();
            }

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
                    CloudDynamicLightMath.TryInsert(combatScan, ref scanCount, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z,
                        new CloudDynamicLight
                        {
                            X = bestPos.x, Y = bestPos.y, Z = bestPos.z,
                            Radius = 6200f,
                            R = 0.16f * airbaseGlow, G = 0.10f * airbaseGlow, B = 0.048f * airbaseGlow,
                            FlashWeight = 0f,
                        });
                }
            }
            combatCount = scanCount;
            for (int i = 0; i < scanCount; i++) combatCached[i] = combatScan[i];
        }
        for (int i = 0; i < combatCount; i++)
        {
            CloudDynamicLight cached = combatCached[i];
            CloudDynamicLightMath.TryInsert(slots, ref count, cameraGlobal.x, cameraGlobal.y, cameraGlobal.z, cached);
        }

        float flashPower = 0f;
        for (int i = 0; i < CloudDynamicLightMath.MaxLights; i++)
        {
            if (i < count)
            {
                CloudDynamicLight l = slots[i];
                float invR2 = 1f / (l.Radius * l.Radius);
                gpuPos[i] = new Vector4(l.X, l.Y, l.Z, invR2);
                gpuCol[i] = new Vector4(l.R, l.G, l.B, l.FlashWeight);
                flashPower = Mathf.Max(flashPower, l.FlashWeight);
            }
            else
            {
                gpuPos[i] = Vector4.zero;
                gpuCol[i] = Vector4.zero;
            }
        }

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

    internal void Reset(Material material = null)
    {
        unitBuffer.Clear();
        previousFlashPower = 0f;
        lastUploadedCount = -1;
        combatCount = 0;
        combatScanned = false;
        nextCombatScan = combatScanTime = 0f;
        combatCamera = Vector3.zero;
        if (material != null) material.SetFloat(DynCountId, 0f);
    }
}
