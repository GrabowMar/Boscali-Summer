using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// Zero-allocation collector for live world lights that scatter through volumetric clouds and rain curtains:
// conventional explosions, nuclear flashes & rising fireballs, in-cloud sheet & horizon lightning,
// missile rocket motors, flares, jet afterburners, and subtle night airfield skyglow.
// Uploads up to FxBus.Profile.CloudDynLightCap (0/2/4) top-scored spheres for pre-loop GPU ray culling.
internal sealed class CloudDynamicLights
{
    private const float UnitScanRange = 5500f;
    private const float AirbaseScanRangeSq = 18000f * 18000f;
    private const float CombatScanSeconds = 0.25f;
    private const float CombatScanMove = 400f;
    private const float RocketBurnSeconds = 90f;
    private const float PointTightness = 40f;
    private const float NozzlePruneSeconds = 30f;
    private const int NozzlePruneThreshold = 96;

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
    private readonly Dictionary<IRSource, JetNozzle> nozzles = new Dictionary<IRSource, JetNozzle>();
    private readonly List<IRSource> deadNozzlesScratch = new List<IRSource>(32);
    private readonly CloudDynamicLight[] sheetFlashes = new CloudDynamicLight[2];
    private int sheetFlashCount;

    private CloudDynamicLight airbaseLight;
    private readonly Vector4[] gpuPos = new Vector4[CloudDynamicLightMath.MaxLights];
    private readonly Vector4[] gpuCol = new Vector4[CloudDynamicLightMath.MaxLights];

    private int lastUploadedCount = -1;
    private float previousFlashPower;

    // Changes when a light the march reads does.
    internal int Stamp { get; private set; }
    private Vector3 combatCamera;
    private float nextCombatScan, combatScanTime, nextNozzlePrune;
    private int combatCount;
    private bool combatScanned;

    /// <summary>Supplies active in-cloud sheet &amp; distant horizon lightning lights for the current frame (zero GC).</summary>
    internal void SetSheetFlashes(CloudDynamicLight[] flashes, int count)
    {
        if (flashes == null || count <= 0)
        {
            sheetFlashCount = 0;
            return;
        }
        int n = Mathf.Min(Mathf.Min(count, flashes.Length), sheetFlashes.Length);
        for (int i = 0; i < n; i++) sheetFlashes[i] = flashes[i];
        sheetFlashCount = n;
    }

    // Method signature locked by BoscaliSummer.SimHooks CloudGlowProbe Harmony patch — do not change parameters.
    internal float UpdateAndApply(Material material, Vector3 cameraGlobal, float sunHeight, float now)
    {
        if (material == null) return 0f;

        int maxSlots = Mathf.Clamp(FxBus.Profile.CloudDynLightCap, 0, CloudDynamicLightMath.MaxLights);
        if (maxSlots <= 0)
        {
            Stamp = 0;
            if (lastUploadedCount != 0)
            {
                material.SetFloat(DynCountId, 0f);
                lastUploadedCount = 0;
            }
            float prev = previousFlashPower;
            previousFlashPower = 0f;
            return prev;
        }

        bool reducedFlashes = FxBus.ReducedFlashes || (WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes());
        float nightBoost = CloudDynamicLightMath.NightBoost(sunHeight);
        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        int count = 0;

        // 1 & 2a. Conventional explosion, nuclear flashes, and in-cloud sheet/horizon lightning (suppressed under ReducedFlashes).
        if (!reducedFlashes)
        {
            int blasts = WeatherState.ReadBlastFlashes(now, blastPos, blastGain);
            for (int i = 0; i < blasts; i++)
            {
                float g = blastGain[i] * nightBoost;
                if (g <= 0.01f) continue;
                Vector4 bp = blastPos[i];
                InsertCapped(maxSlots, ref count, cameraGlobal, new CloudDynamicLight
                {
                    X = bp.x, Y = bp.y, Z = bp.z,
                    Radius = bp.w,
                    R = 2.85f * g, G = 1.35f * g, B = 0.42f * g,
                    FlashWeight = blastGain[i],
                });
            }

            bool hasFlashSlot = false;
            Vector3 flashPos = Vector3.zero;
            if (WeatherState.TryGetNuclearFlash(now, out Vector4 nFlash))
            {
                float ng = nFlash.w;
                float nRadius = CloudDynamicLightMath.NuclearLightRadius(
                    nuke.Active ? nuke.PrimaryFireballRadiusM : 0f,
                    nuke.Active ? nuke.PrimaryYieldScale : 1f,
                    ng,
                    nuke.Active ? nuke.Firestorm01 : 0f);
                Color fCol = nuke.Active
                    ? Color.Lerp(nuke.PrimaryFireballColor, new Color(0.76f, 0.90f, 1.0f), Mathf.Clamp01(nuke.Ion01 * 1.4f))
                    : new Color(1.0f, 0.70f, 0.35f);
                float gain = 3.2f * ng;
                float r = fCol.r * gain, g = fCol.g * gain, b = fCol.b * gain;
                CloudDynamicLightMath.SoftClampNuclearLight(ref r, ref g, ref b, 2.35f);
                hasFlashSlot = true;
                flashPos = new Vector3(nFlash.x, nFlash.y, nFlash.z);
                InsertCapped(maxSlots, ref count, cameraGlobal, new CloudDynamicLight
                    {
                        X = nFlash.x, Y = nFlash.y, Z = nFlash.z,
                        Radius = nRadius,
                        R = r, G = g, B = b,
                        FlashWeight = nFlash.w,
                    });
            }

            // 2b (early check). Steady rising nuclear fireballs — skip double-stacking on the same site while the prompt
            // flash slot already covers it, and soft-clamp RGB so nearby cumulus retain billowing volume instead of white clip.
            VolumetricMushroomPlume[] plumesEarly = NuclearCloudPlumes.Current;
            if (plumesEarly != null)
            {
                for (int i = 0; i < plumesEarly.Length; i++)
                {
                    VolumetricMushroomPlume p = plumesEarly[i];
                    float emit = p.FireballEmission * p.GlobalAlpha;
                    if (emit <= 0.02f) continue;
                    float py = p.GroundGlobalY + p.FireballAltAboveGround;
                    if (hasFlashSlot)
                    {
                        float dx = p.GlobalX - flashPos.x, dz = p.GlobalZ - flashPos.z;
                        if (dx * dx + dz * dz < 4000f * 4000f) continue;
                    }
                    float g = Mathf.Min(emit, 2.0f) * nightBoost;
                    float radius = CloudDynamicLightMath.NuclearLightRadius(
                        p.FireballRadius, p.YieldScale, p.FlashPhase, nuke.Active ? nuke.Firestorm01 : 0f);
                    Color fbCol = nuke.Active && nuke.PrimaryFireballColor.maxColorComponent > 0.05f
                        ? nuke.PrimaryFireballColor
                        : new Color(1.0f, 0.44f, 0.14f);
                    float lr = fbCol.r * 2.1f * g, lg = fbCol.g * 2.1f * g, lb = fbCol.b * 2.1f * g;
                    CloudDynamicLightMath.SoftClampNuclearLight(ref lr, ref lg, ref lb, 2.05f);
                    InsertCapped(maxSlots, ref count, cameraGlobal, new CloudDynamicLight
                        {
                            X = p.GlobalX, Y = py, Z = p.GlobalZ,
                            Radius = radius,
                            R = lr, G = lg, B = lb,
                            FlashWeight = Mathf.Clamp01(p.FlashPhase),
                        });
                }
            }

            for (int i = 0; i < sheetFlashCount; i++)
                InsertCapped(maxSlots, ref count, cameraGlobal, sheetFlashes[i]);
        }
        else
        {
            // Under ReducedFlashes, still allow gentle steady fireball glow without flash spikes.
            VolumetricMushroomPlume[] plumesReduced = NuclearCloudPlumes.Current;
            if (plumesReduced != null)
            {
                for (int i = 0; i < plumesReduced.Length; i++)
                {
                    VolumetricMushroomPlume p = plumesReduced[i];
                    float emit = p.FireballEmission * p.GlobalAlpha;
                    if (emit <= 0.02f) continue;
                    float g = Mathf.Min(emit, 1.4f) * nightBoost;
                    float radius = CloudDynamicLightMath.NuclearLightRadius(
                        p.FireballRadius, p.YieldScale, p.FlashPhase, nuke.Active ? nuke.Firestorm01 : 0f);
                    Color fbCol = nuke.Active && nuke.PrimaryFireballColor.maxColorComponent > 0.05f
                        ? nuke.PrimaryFireballColor
                        : new Color(1.0f, 0.44f, 0.14f);
                    float lr = fbCol.r * 1.6f * g, lg = fbCol.g * 1.6f * g, lb = fbCol.b * 1.6f * g;
                    CloudDynamicLightMath.SoftClampNuclearLight(ref lr, ref lg, ref lb, 1.45f);
                    InsertCapped(maxSlots, ref count, cameraGlobal, new CloudDynamicLight
                        {
                            X = p.GlobalX, Y = p.GroundGlobalY + p.FireballAltAboveGround, Z = p.GlobalZ,
                            Radius = radius,
                            R = lr, G = lg, B = lb,
                            FlashWeight = 0f,
                        });
                }
            }
        }

        // 2c. Lingering firestorm & glowing crater bounce light washing the underside of the ash cloud deck crimson-amber.
        if (nuke.Active && !nuke.PrimaryIsWaterBurst && (nuke.HorizonGlowStrength > 0.02f || nuke.CraterEmberGlow > 0.05f))
        {
            float fg = Mathf.Clamp01(nuke.HorizonGlowStrength * 0.90f + nuke.CraterEmberGlow * 0.35f)
                * (0.85f + 0.55f * (nightBoost - 1f));
            if (fg > 0.01f)
            {
                float radius = Mathf.Clamp(44000f * nuke.PrimaryYieldScale, 24000f, 58000f);
                float fr = 2.1f * fg, fgC = 0.58f * fg, fb = 0.14f * fg;
                CloudDynamicLightMath.SoftClampNuclearLight(ref fr, ref fgC, ref fb, 1.55f);
                InsertCapped(maxSlots, ref count, cameraGlobal, new CloudDynamicLight
                    {
                        X = nuke.PrimarySiteGlobalPos.x,
                        Y = nuke.PrimarySiteGlobalPos.y + 450f,
                        Z = nuke.PrimarySiteGlobalPos.z,
                        Radius = radius,
                        R = fr, G = fgC, B = fb,
                    });
            }
        }

        // 3 & 4. Nearby combat emitters and night airbase glow (throttled to 4 Hz or 400 m move; only when maxSlots > 2 or spare slots exist).
        float scanNow = Time.unscaledTime;
        if (nozzles.Count > 0 && (scanNow >= nextNozzlePrune || nozzles.Count >= NozzlePruneThreshold))
        {
            nextNozzlePrune = scanNow + NozzlePruneSeconds;
            PruneDeadNozzles();
        }

        if (maxSlots >= 3 || count < maxSlots)
        {
            float moveSq = (cameraGlobal - combatCamera).sqrMagnitude;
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

                // Subtle night airfield skyglow warming low cloud ceilings over the nearest active airbase; suppressed on blackout.
                float airbaseGlow = CloudDynamicLightMath.AirbaseGlowWithBlackout(sunHeight, nuke.Active ? nuke.Blackout01 : 0f);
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
                    InsertCapped(maxSlots, ref count, cameraGlobal, light);
            }
            if (airbaseLight.Radius > 0f && (!nuke.Active || nuke.Blackout01 < 0.95f))
                InsertCapped(maxSlots, ref count, cameraGlobal, airbaseLight);
        }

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

    private void InsertCapped(int cap, ref int count, Vector3 cam, CloudDynamicLight candidate)
    {
        candidate.FlashWeight = Scalar.IsFinite(candidate.FlashWeight) ? Scalar.Clamp01(candidate.FlashWeight) : 0f;
        float score = CloudDynamicLightMath.EvaluateScore(cam.x, cam.y, cam.z, candidate);
        if (!(score > 0.002f)) return;
        candidate.Score = score;
        if (count < cap)
        {
            slots[count++] = candidate;
            return;
        }
        int worst = 0;
        float worstScore = slots[0].Score;
        for (int i = 1; i < cap; i++)
        {
            if (slots[i].Score < worstScore) { worstScore = slots[i].Score; worst = i; }
        }
        if (score > worstScore) slots[worst] = candidate;
    }

    private void PruneDeadNozzles()
    {
        deadNozzlesScratch.Clear();
        foreach (KeyValuePair<IRSource, JetNozzle> pair in nozzles)
        {
            if (pair.Key == null || pair.Key.transform == null || (pair.Value != null && pair.Value.gameObject == null))
                deadNozzlesScratch.Add(pair.Key);
        }
        for (int i = 0; i < deadNozzlesScratch.Count; i++)
            nozzles.Remove(deadNozzlesScratch[i]);
        deadNozzlesScratch.Clear();
    }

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

    private float Burner(Unit unit, IRSource ir)
    {
        if (!nozzles.TryGetValue(ir, out JetNozzle nozzle))
        {
            foreach (JetNozzle candidate in AircraftParts.Find<JetNozzle>(unit))
                if (candidate.irSource != null) nozzles[candidate.irSource] = candidate;
            if (!nozzles.TryGetValue(ir, out nozzle)) nozzles[ir] = null;
        }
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
        sheetFlashCount = 0;
        Array.Clear(combatCached, 0, combatCached.Length);
        emitters.Clear();
        nozzles.Clear();
        deadNozzlesScratch.Clear();
        airbaseLight = default;
        combatScanned = false;
        nextCombatScan = combatScanTime = nextNozzlePrune = 0f;
        combatCamera = Vector3.zero;
        if (material != null) material.SetFloat(DynCountId, 0f);
    }
}
