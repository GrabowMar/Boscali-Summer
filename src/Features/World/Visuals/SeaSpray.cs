using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;

namespace BoscaliSummer.Features.World.Visuals;

internal interface ISeaSurfaceSampler
{
    // Height above mean sea level at a local world position, including the same calm-ring
    // attenuation the ocean shader applies around ships. Returns 0 when unavailable.
    float WaveHeightAt(Vector3 localPosition);
}

/// <summary>
/// Throws up spray and foam over the sea: behind low, fast aircraft, at ships' bows, under sea-skimming missiles and as
/// spindrift torn off the waves in storms.
/// </summary>
internal sealed class SeaSpray
{
    private const int MaxParticles = 1400, MaxWash = 4, MaxWake = 700, MaxSpindrift = 240, MaxTrackedMissiles = 8, MaxBowSlots = 8;
    private const float Reach = 5000f, RatePerSecond = 600f;
    private const float SpindriftCeiling = 180f, BowReach = 2200f, MissileReach = 3500f;

    private GameObject root, spindriftRoot;
    private ParticleSystem system, wake, spindrift;
    private Material material, wakeMaterial;
    private Texture2D texture, wakeTexture;
    private bool failed;
    private readonly Dictionary<int, float> carry = new Dictionary<int, float>();
    private readonly Dictionary<int, float> wakeRun = new Dictionary<int, float>();
    private readonly int[] bowIds = new int[MaxBowSlots];
    private readonly float[] bowCarry = new float[MaxBowSlots];
    private readonly Missile[] trackedMissiles = new Missile[MaxTrackedMissiles];
    private readonly int[] trackedMissileIds = new int[MaxTrackedMissiles];
    private readonly float[] trackedMissileCarry = new float[MaxTrackedMissiles];
    private readonly float[] trackedMissileWakeRun = new float[MaxTrackedMissiles];
    private readonly float[] trackedMissileDist2 = new float[MaxTrackedMissiles];
    private readonly int[] prevMissileIds = new int[MaxTrackedMissiles];
    private readonly float[] prevMissileCarry = new float[MaxTrackedMissiles];
    private readonly float[] prevMissileWakeRun = new float[MaxTrackedMissiles];
    private int trackedMissileCount;
    private float nextMissileScan, spindriftCarry, bowClock, nextCarryPrune;
    private readonly List<int> staleKeys = new List<int>();
    private readonly HashSet<int> activeCarryIds = new HashSet<int>();
    private Matrix4x4 datumWorldToLocal = Matrix4x4.identity;
    private readonly Vector3[] splashPositions = new Vector3[WaterSplashRing.Capacity];
    private readonly float[] splashScales = new float[WaterSplashRing.Capacity];
    private int appliedMaxParticles = -1;
    private uint noise = 0x9E3779B9u;

    internal readonly Vector4[] Wash = new Vector4[MaxWash];
    internal readonly Vector4[] WashDir = new Vector4[MaxWash];
    internal int WashCount { get; private set; }
    internal float Strongest { get; private set; }
    internal int Particles => system != null ? system.particleCount : 0;
    internal int WakeParticles => wake != null ? wake.particleCount : 0;
    internal int SpindriftParticles => spindrift != null ? spindrift.particleCount : 0;

    internal void Tick(Camera camera, float seaY, float waveHeight, float stormIntensity, Vector2 windVelocity,
        Vector4 flashA, Vector4 flashB, Ship[] ships, int shipCount, bool emit, float dt, ISeaSurfaceSampler surface,
        float cloudShade = 0f)
    {
        WashCount = 0;
        Strongest = 0f;
        bowClock = (bowClock + dt) % 10000f;
        if (camera == null) return;
        datumWorldToLocal = Datum.origin != null ? Datum.origin.worldToLocalMatrix : Matrix4x4.identity;
        ref readonly VisualProfile profile = ref FxBus.Profile;
        bool wantEmit = emit && profile.SeaSprayEnabled;
        float cullM = profile.SeaSprayCullM > 0f ? profile.SeaSprayCullM : Reach;
        int tierMaxParticles = profile.SeaSprayMaxParticles > 0 ? profile.SeaSprayMaxParticles : MaxParticles;
        if (system != null && appliedMaxParticles != tierMaxParticles)
        {
            var main = system.main;
            main.maxParticles = tierMaxParticles;
            appliedMaxParticles = tierMaxParticles;
        }
        Vector3 eye = camera.transform.position;
        Color sceneShade = SceneLightTint(cloudShade);
        Color foam = WakeTint(waveHeight, sceneShade);

        List<Aircraft> aircraft = UnitRegistry.allAircraft;
        if (aircraft != null)
        {
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft plane = aircraft[i];
                if (plane == null || plane.rb == null) continue;
                Vector3 at = plane.transform.position;
                // Checks both ocean (Datum.LocalSeaY) and inland lakes/floods (WaterBlock), accounting for belly spawnOffset.y.
                float spawnOffsetY = plane.definition != null ? plane.definition.spawnOffset.y : 0f;
                float height = WaterManager.GetHeightAboveWater(at, 150f + spawnOffsetY);
                if (height < -1.5f || height > 150f + spawnOffsetY) continue;
                if (!FxFrame.IsVisible(at, cullM, out _, checkBehind: true, behindMarginM: 180f)) continue;
                if (!WaterSplashMath.IsOverOpenWater(height, spawnOffsetY, plane.radarAlt, 150f, out float bellyHeight)) continue;
                float aglWater = Mathf.Max(0f, bellyHeight);
                float waterY = at.y - height;
                bool isSea = Mathf.Abs(waterY - seaY) < 0.75f;
                float radius = plane.maxRadius, speed = plane.speed;
                Vector3 velocity = plane.rb.linearVelocity;
                Vector2 flat = new Vector2(velocity.x, velocity.z);
                float wash = SeaState.WashIntensity(aglWater, radius);
                if (isSea && wash > 0.01f) AddWash(plane, at, flat, radius, aglWater, speed, wash);
                float skim = Mathf.Max(SeaState.SprayIntensity(aglWater, speed, radius), WaterSplashMath.SeaSkimIntensity(aglWater, speed, radius));
                float hover = WaterSplashMath.HoverDownwashIntensity(aglWater, speed, radius, !plane.disabled && plane.radarAlt > 0.35f);
                float spray = Mathf.Max(skim, hover);
                Strongest = Mathf.Max(Strongest, spray);
                if (wantEmit && skim > 0.01f) Emit(plane, at, flat, velocity, radius, waterY, isSea, skim, sceneShade, dt, surface);
                if (wantEmit && hover > 0.02f) EmitHoverRing(plane, at, radius, waterY, isSea, hover, sceneShade, dt, surface);
                if (wantEmit && wash > 0.05f && speed > 15f && foam.a > 0.02f) DropWake(plane, at, flat, radius, waterY, isSea, wash, speed, foam, dt, surface);
            }
        }

        if (wantEmit)
        {
            TickImpactSplashes(cullM, seaY, sceneShade, surface);
            if (profile.SeaSprayTier >= 2)
            {
                TickSpindrift(eye, seaY, waveHeight, stormIntensity, windVelocity, flashA, flashB, sceneShade, dt, surface);
                TickShipBowSpray(eye, seaY, waveHeight, stormIntensity, ships, shipCount, sceneShade, dt, surface);
                TickMissileSpray(eye, seaY, foam, sceneShade, dt, surface);
            }
            PruneCarry(aircraft);
        }
        else if (spindriftRoot != null && spindriftRoot.activeSelf && spindrift != null && spindrift.particleCount == 0)
        {
            spindriftRoot.SetActive(false);
        }

        if (!wantEmit && root != null && root.activeSelf && system.particleCount == 0 &&
            (wake == null || wake.particleCount == 0) && (spindrift == null || spindrift.particleCount == 0))
            root.SetActive(false);
    }

    private static float SurfaceHeight(ISeaSurfaceSampler surface, float x, float z) =>
        surface != null ? surface.WaveHeightAt(new Vector3(x, 0f, z)) : 0f;

    private void PruneCarry(List<Aircraft> aircraft)
    {
        if (Time.unscaledTime < nextCarryPrune) return;
        nextCarryPrune = Time.unscaledTime + 5f;
        if (carry.Count == 0 && wakeRun.Count == 0) return;
        if (aircraft == null || aircraft.Count == 0)
        {
            carry.Clear();
            wakeRun.Clear();
            activeCarryIds.Clear();
            return;
        }
        activeCarryIds.Clear();
        for (int i = 0; i < aircraft.Count; i++)
        {
            Aircraft plane = aircraft[i];
            if (plane != null)
            {
                int id = plane.GetInstanceID();
                activeCarryIds.Add(id);
                activeCarryIds.Add(id ^ 0x51A7);
            }
        }
        PruneOne(carry);
        PruneOne(wakeRun);
    }

    private void PruneOne(Dictionary<int, float> table)
    {
        if (table.Count == 0) return;
        staleKeys.Clear();
        foreach (KeyValuePair<int, float> pair in table)
            if (!activeCarryIds.Contains(pair.Key)) staleKeys.Add(pair.Key);
        for (int i = 0; i < staleKeys.Count; i++) table.Remove(staleKeys[i]);
    }

    private void AddWash(Aircraft plane, Vector3 at, Vector2 flat, float radius, float height, float speed, float strength)
    {
        int slot;
        if (WashCount < MaxWash) slot = WashCount++;
        else
        {
            slot = 0;
            for (int i = 1; i < MaxWash; i++) if (Wash[i].w < Wash[slot].w) slot = i;
            if (Wash[slot].w >= strength) return;
        }
        GlobalPosition g = at.ToGlobalPosition();
        Vector3 forward = plane.transform.forward;
        Vector2 heading = flat.sqrMagnitude > 1f ? flat.normalized : new Vector2(forward.x, forward.z).normalized;
        float reach = radius * 1.4f + height * 0.5f, stretch = 1f + speed / 50f, back = reach * (stretch - 1f);
        Wash[slot] = new Vector4(g.x - heading.x * back, g.z - heading.y * back, reach, strength);
        WashDir[slot] = new Vector4(heading.x, heading.y, stretch, 0f);
    }

    private void ActivateRoot()
    {
        if (!root.activeSelf) root.SetActive(true);
        if (system != null && !system.isPlaying) system.Play();
        if (wake != null && !wake.isPlaying) wake.Play();
    }

    private void Emit(Aircraft plane, Vector3 at, Vector2 flat, Vector3 velocity, float radius, float waterY, bool isSea, float spray, Color shade, float dt,
        ISeaSurfaceSampler surface)
    {
        if (!Ensure()) return;
        ActivateRoot();
        int id = plane.GetInstanceID();
        carry.TryGetValue(id, out float owed);
        owed += RatePerSecond * spray * dt;
        int count = Mathf.Min((int)owed, 44);
        carry[id] = owed - (int)owed;
        if (count <= 0) return;
        Vector3 right = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 1f ? new Vector3(flat.x, 0f, flat.y).normalized : plane.transform.forward);
        // Sample once per emitter/frame: particles span <30 m, avoiding 5–8k double trig calls/frame.
        float waveY = waterY + (isSea ? SurfaceHeight(surface, at.x, at.z) : 0f) + 0.45f;
        Color tint = new Color(shade.r, shade.g, shade.b, Mathf.Clamp01(0.84f * spray + 0.24f));
        for (int n = 0; n < count; n++)
        {
            // Denser sunlit rooster-tail plume rising directly behind the jet exhaust & wingtips.
            float back = Next(0.01f, 0.20f);
            float side = Next(-0.85f, 0.85f) * radius;
            float px = at.x - flat.x * back + right.x * side;
            float pz = at.z - flat.y * back + right.z * side;
            Vector3 point = new Vector3(px, waveY, pz);
            Vector3 kick = (0.65f + 1.25f * spray) * Next(5.5f, 13.5f) * Vector3.up + new Vector3(velocity.x, 0f, velocity.z) * Next(0.05f, 0.16f)
                + right * Next(-7.5f, 7.5f);
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datumWorldToLocal.MultiplyPoint3x4(point),
                velocity = datumWorldToLocal.MultiplyVector(kick),
                startSize = Next(5.5f, 12.5f) * (0.80f + 0.65f * spray),
                startLifetime = Next(1.5f, 3.0f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    // Radial ring of spray blown outward by hovering helicopters and VTOLs over ocean or inland lakes.
    private void EmitHoverRing(Aircraft plane, Vector3 at, float radius, float waterY, bool isSea, float hover, Color shade, float dt,
        ISeaSurfaceSampler surface)
    {
        if (!Ensure()) return;
        ActivateRoot();
        int id = plane.GetInstanceID() ^ 0x51A7;
        carry.TryGetValue(id, out float owed);
        owed += 260f * hover * dt;
        int count = Mathf.Min((int)owed, 18);
        carry[id] = owed - (int)owed;
        if (count <= 0) return;
        float waveY = waterY + (isSea ? SurfaceHeight(surface, at.x, at.z) : 0f) + 0.3f;
        float ringR = Mathf.Clamp(radius * 0.72f, 4f, 18f);
        Color tint = new Color(shade.r, shade.g, shade.b, Mathf.Clamp01(0.58f * hover + 0.18f));
        Transform datum = Datum.origin;
        for (int n = 0; n < count; n++)
        {
            float ang = Next(0f, Mathf.PI * 2f);
            float r = ringR * Next(0.45f, 1.15f);
            float cx = Mathf.Cos(ang), cz = Mathf.Sin(ang);
            Vector3 point = new Vector3(at.x + cx * r, waveY, at.z + cz * r);
            float outSpeed = Next(7f, 16f) * (0.6f + 0.6f * hover);
            Vector3 kick = new Vector3(cx * outSpeed, Next(3.0f, 7.5f) * (0.5f + 0.7f * hover), cz * outSpeed);
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(point),
                velocity = datum.InverseTransformDirection(kick),
                startSize = Next(3.2f, 7.8f) * (0.7f + 0.5f * hover),
                startLifetime = Next(1.2f, 2.3f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void TickImpactSplashes(float cullM, float seaY, Color shade, ISeaSurfaceSampler surface)
    {
        int count = WaterSplashRing.ConsumeForSpray(splashPositions, splashScales, splashPositions.Length);
        if (count <= 0) return;
        Transform datum = Datum.origin;
        for (int i = 0; i < count; i++)
        {
            Vector3 at = splashPositions[i];
            if (!FxFrame.IsVisible(at, cullM, out _, checkBehind: false)) continue;
            if (!Ensure()) return;
            ActivateRoot();
            float scale = Mathf.Clamp(Mathf.Pow(Mathf.Max(splashScales[i], 1f), 0.3333f), 1.2f, 14f);
            bool isSea = Mathf.Abs(at.y - seaY) < 1.5f;
            float waveY = at.y + (isSea ? SurfaceHeight(surface, at.x, at.z) : 0f) + 0.5f;
            int puffs = Mathf.Clamp(Mathf.RoundToInt(10f + scale * 3.5f), 12, 48);
            Color tint = new Color(shade.r, shade.g, shade.b, 0.85f);
            for (int n = 0; n < puffs; n++)
            {
                float ang = Next(0f, Mathf.PI * 2f);
                float r = Next(0f, scale * 1.4f);
                bool column = n < puffs / 2;
                float cx = Mathf.Cos(ang), cz = Mathf.Sin(ang);
                Vector3 point = new Vector3(at.x + cx * r, waveY, at.z + cz * r);
                Vector3 kick = column
                    ? new Vector3(cx * Next(1.5f, 4.5f), Next(12f, 26f) * Mathf.Clamp(scale * 0.45f, 0.8f, 3.2f), cz * Next(1.5f, 4.5f))
                    : new Vector3(cx * Next(8f, 18f) * Mathf.Clamp(scale * 0.35f, 0.7f, 2.5f), Next(4f, 11f), cz * Next(8f, 18f) * Mathf.Clamp(scale * 0.35f, 0.7f, 2.5f));
                system.Emit(new ParticleSystem.EmitParams
                {
                    position = datum.InverseTransformPoint(point),
                    velocity = datum.InverseTransformDirection(kick),
                    startSize = Next(4f, 9f) * Mathf.Clamp(scale * 0.4f, 0.8f, 2.8f),
                    startLifetime = Next(1.5f, 3.2f),
                    rotation = Next(0f, 360f),
                    startColor = tint,
                    applyShapeToPosition = false,
                }, 1);
            }
        }
    }

    private static Color SceneLightTint(float cloudShade)
    {
        Light sun = RenderSettings.sun;
        float sunLight = sun == null ? 1f : Mathf.Lerp(0.18f, 1f, Mathf.Clamp01(Vector3.Dot(-sun.transform.forward, Vector3.up) * 5f + 0.3f));
        float overcast = Mathf.Lerp(1f, 0.56f, Mathf.Clamp01(cloudShade));
        Color amb = RenderSettings.ambientSkyColor;
        float ambLuma = Mathf.Clamp01(amb.r * 0.2126f + amb.g * 0.7152f + amb.b * 0.0722f);
        float light = Mathf.Clamp(Mathf.Max(sunLight * overcast, ambLuma * 0.55f), 0.15f, 1f);
        return new Color(0.92f * light, 0.96f * light, 1f * light, 1f);
    }

    private static Color WakeTint(float waveHeight, Color sceneShade)
    {
        Color c = sceneShade;
        c.a = 1f - 0.8f * Mathf.Clamp01((waveHeight - 1.2f) / 2.5f);
        return c;
    }

    private void DropWake(Aircraft plane, Vector3 at, Vector2 flat, float radius, float waterY, bool isSea, float strength, float speed, Color foam, float dt,
        ISeaSurfaceSampler surface)
    {
        if (!Ensure() || wake == null) return;
        ActivateRoot();
        int id = plane.GetInstanceID();
        float spacing = Mathf.Max(radius * 1.2f, speed * 0.06f, 4f);
        wakeRun.TryGetValue(id, out float run);
        run += speed * dt;
        if (run < spacing) { wakeRun[id] = run; return; }
        wakeRun[id] = Mathf.Min(run - spacing, spacing);
        Vector2 heading = flat.sqrMagnitude > 1f ? flat.normalized : new Vector2(plane.transform.forward.x, plane.transform.forward.z).normalized;
        Vector3 right = new Vector3(heading.y, 0f, -heading.x);
        float open = Mathf.Min(speed * 0.04f, 8f), fade = foam.a;
        float waveY = waterY + (isSea ? SurfaceHeight(surface, at.x, at.z) : 0f) + 0.3f;
        for (int side = -1; side <= 1; side++)
        {
            float offset = side * radius * 0.35f + Next(-1f, 1f);
            float px = at.x + right.x * offset;
            float pz = at.z + right.z * offset;
            Vector3 point = new Vector3(px, waveY, pz);
            foam.a = strength * fade * (side == 0 ? 0.85f : 0.55f) * Next(0.7f, 1f);
            wake.Emit(new ParticleSystem.EmitParams
            {
                position = datumWorldToLocal.MultiplyPoint3x4(point),
                velocity = datumWorldToLocal.MultiplyVector(right * (side * open * Next(0.6f, 1.2f))),
                startSize = spacing * Next(1.6f, 2.2f) * (side == 0 ? 1f : 0.8f) + radius * 0.5f,
                startLifetime = Next(9f, 14f),
                rotation = Next(0f, 360f),
                startColor = foam,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void TickSpindrift(Vector3 eye, float seaY, float waveHeight, float stormIntensity, Vector2 windVelocity,
        Vector4 flashA, Vector4 flashB, Color sceneShade, float dt, ISeaSurfaceSampler surface)
    {
        float alt = eye.y - seaY;
        bool active = alt >= -0.5f && alt < SpindriftCeiling && stormIntensity > 0.20f;
        if (!active)
        {
            spindriftCarry = 0f;
            if (spindriftRoot != null && spindriftRoot.activeSelf && spindrift != null && spindrift.particleCount == 0)
                spindriftRoot.SetActive(false);
            return;
        }
        if (!Ensure() || spindrift == null) return;
        ActivateRoot();
        if (!spindriftRoot.activeSelf) spindriftRoot.SetActive(true);
        if (!spindrift.isPlaying) spindrift.Play();

        float altFade = 1f - Mathf.Clamp01((alt - 20f) / (SpindriftCeiling - 20f));
        float strength = Mathf.Clamp01((stormIntensity - 0.20f) / 0.80f) * altFade;
        spindriftCarry += 200f * strength * dt;   // tries; two in five find a crest
        int count = Mathf.Min((int)spindriftCarry, 12);
        spindriftCarry -= (int)spindriftCarry;
        if (count <= 0) return;

        float windSpd = windVelocity.magnitude;
        Vector2 windDir = windSpd > 0.5f ? windVelocity / windSpd : Vector2.up;
        Vector2 right = new Vector2(windDir.y, -windDir.x);
        float driftSpeed = Mathf.Clamp(windSpd * 0.75f, 6f, 26f);

        Color tint = sceneShade;
        float flashBoost = Mathf.Clamp01(Mathf.Max(flashA.w, flashB.w) * 0.45f);
        tint.r = Mathf.Clamp01(tint.r + flashBoost * 0.35f);
        tint.g = Mathf.Clamp01(tint.g + flashBoost * 0.42f);
        tint.b = Mathf.Clamp01(tint.b + flashBoost * 0.55f);

        for (int n = 0; n < count; n++)
        {
            // Torn off the crests only: of four looks at the water the highest counts, and only if it stands well up.
            float px = 0f, pz = 0f, top = float.MinValue;
            for (int look = 0; look < 4; look++)
            {
                float dist = Next(25f, 260f), ang = Next(0f, Mathf.PI * 2f);
                float x = eye.x + Mathf.Cos(ang) * dist, z = eye.z + Mathf.Sin(ang) * dist, height = SurfaceHeight(surface, x, z);
                if (height <= top) continue;
                top = height; px = x; pz = z;
            }
            if (top < waveHeight * 0.3f) continue;
            Vector3 point = new Vector3(px, seaY + top + Next(0.2f, 1.4f), pz);
            Vector3 vel = new Vector3(
                windDir.x * driftSpeed + right.x * Next(-1.5f, 1.5f),
                Next(0f, 1.8f),
                windDir.y * driftSpeed + right.y * Next(-1.5f, 1.5f));
            tint.a = Mathf.Lerp(0.10f, 0.26f, strength) * Next(0.6f, 1f);
            spindrift.Emit(new ParticleSystem.EmitParams
            {
                position = datumWorldToLocal.MultiplyPoint3x4(point),
                velocity = datumWorldToLocal.MultiplyVector(vel),
                startSize = Next(1.6f, 4.4f) * (0.75f + 0.45f * strength),
                startLifetime = Next(1.1f, 2.0f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void TickShipBowSpray(Vector3 eye, float seaY, float waveHeight, float stormIntensity, Ship[] ships, int shipCount, Color sceneShade, float dt,
        ISeaSurfaceSampler surface)
    {
        if (ships == null || shipCount <= 0 || (waveHeight <= 1.4f && stormIntensity <= 0.2f)) return;
        int emittedShips = 0;
        for (int i = 0; i < shipCount && emittedShips < 4; i++)
        {
            Ship ship = ships[i];
            if (ship == null || ship.rb == null || ship.disabled) continue;
            Vector3 pos = ship.transform.position;
            if ((pos - eye).sqrMagnitude > BowReach * BowReach) continue;
            Vector3 vel = ship.rb.linearVelocity;
            Vector2 flat = new Vector2(vel.x, vel.z);
            float speed = flat.magnitude;
            float bow = SeaState.ShipBowSprayIntensity(speed, waveHeight, stormIntensity);
            if (bow <= 0.02f) continue;
            emittedShips++;

            int id = ship.GetInstanceID();
            float pulse = 0.4f + 0.6f * (0.5f + 0.5f * Mathf.Sin(bowClock * (0.7f + speed * 0.06f) + (id & 63) * 0.37f));
            int bowSlot = FindOrClaimBowSlot(id, ships, shipCount);
            float owed = bowCarry[bowSlot] + 25f * bow * pulse * dt;
            int count = Mathf.Min((int)owed, 4);
            bowCarry[bowSlot] = owed - (int)owed;
            if (count <= 0) continue;
            if (!Ensure()) return;
            ActivateRoot();

            Vector2 fwd = flat / speed;
            Vector3 right = new Vector3(fwd.y, 0f, -fwd.x);
            float radius = Mathf.Max(ship.maxRadius, 6f);
            float bowX = pos.x + fwd.x * radius * 0.85f, bowZ = pos.z + fwd.y * radius * 0.85f;
            float bowY = seaY + SurfaceHeight(surface, bowX, bowZ) + 0.6f;
            Color tint = new Color(sceneShade.r * 0.96f, sceneShade.g * 0.98f, sceneShade.b, 0.45f * bow + 0.12f);
            for (int n = 0; n < count; n++)
            {
                float side = n % 2 == 0 ? 1f : -1f;
                float across = side * Next(1.2f, radius * 0.16f);
                float px = bowX + right.x * across, pz = bowZ + right.z * across;
                Vector3 p = new Vector3(px, bowY, pz);
                Vector3 kick = Vector3.up * Next(3.5f, 8.5f) * (0.5f + 0.6f * bow)
                    + right * (side * Next(3.0f, 7.5f))
                    + new Vector3(fwd.x, 0f, fwd.y) * (speed * Next(0.25f, 0.55f));
                system.Emit(new ParticleSystem.EmitParams
                {
                    position = datumWorldToLocal.MultiplyPoint3x4(p),
                    velocity = datumWorldToLocal.MultiplyVector(kick),
                    startSize = Next(3.5f, 7.5f) * (0.7f + 0.5f * bow),
                    startLifetime = Next(1.1f, 2.0f),
                    rotation = Next(0f, 360f),
                    startColor = tint,
                    applyShapeToPosition = false,
                }, 1);
            }
        }
    }

    private void TickMissileSpray(Vector3 eye, float seaY, Color foam, Color sceneShade, float dt, ISeaSurfaceSampler surface)
    {
        if (Time.unscaledTime >= nextMissileScan)
        {
            nextMissileScan = Time.unscaledTime + 0.15f;
            ScanLowMissiles(eye, seaY);
        }
        if (trackedMissileCount <= 0) return;

        for (int i = 0; i < trackedMissileCount; i++)
        {
            Missile m = trackedMissiles[i];
            if (m == null || m.rb == null || m.disabled) continue;
            Vector3 at = m.transform.position;
            float height = at.y - seaY;
            if (height < 0.2f || height > 28f || m.radarAlt < height - 3f) continue;
            if ((at - eye).sqrMagnitude > MissileReach * MissileReach) continue;

            Vector3 vel = m.rb.linearVelocity;
            Vector2 flat = new Vector2(vel.x, vel.z);
            float speed = flat.magnitude;
            float spray = SeaState.MissileSprayIntensity(height, speed);
            if (spray <= 0.01f) continue;
            if (!Ensure()) return;
            ActivateRoot();

            float owed = trackedMissileCarry[i] + 140f * spray * dt;
            int count = Mathf.Min((int)owed, 10);
            trackedMissileCarry[i] = owed - (int)owed;

            Vector2 dir = flat / Mathf.Max(speed, 1f);
            Vector3 right = new Vector3(dir.y, 0f, -dir.x);
            float localWaveY = SurfaceHeight(surface, at.x, at.z);
            float sprayY = seaY + localWaveY + 0.35f;
            Color tint = new Color(sceneShade.r, sceneShade.g, sceneShade.b, 0.55f * spray + 0.15f);
            for (int n = 0; n < count; n++)
            {
                float back = Next(0.02f, 0.12f);
                float side = Next(-1.8f, 1.8f);
                float px = at.x - flat.x * back + right.x * side;
                float pz = at.z - flat.y * back + right.z * side;
                Vector3 p = new Vector3(px, sprayY, pz);
                Vector3 kick = Vector3.up * Next(4.5f, 11f) * (0.5f + 0.6f * spray)
                    + right * Next(-4.5f, 4.5f)
                    + new Vector3(dir.x, 0f, dir.y) * (speed * Next(0.03f, 0.08f));
                system.Emit(new ParticleSystem.EmitParams
                {
                    position = datumWorldToLocal.MultiplyPoint3x4(p),
                    velocity = datumWorldToLocal.MultiplyVector(kick),
                    startSize = Next(2.5f, 5.5f) * (0.7f + 0.5f * spray),
                    startLifetime = Next(0.9f, 1.7f),
                    rotation = Next(0f, 360f),
                    startColor = tint,
                    applyShapeToPosition = false,
                }, 1);
            }

            if (height < 14f && wake != null && foam.a > 0.02f)
            {
                float spacing = Mathf.Max(speed * 0.045f, 5f);
                float run = trackedMissileWakeRun[i] + speed * dt;
                if (run >= spacing)
                {
                    trackedMissileWakeRun[i] = Mathf.Min(run - spacing, spacing);
                    Color wf = foam;
                    wf.a *= spray * 0.7f;
                    wake.Emit(new ParticleSystem.EmitParams
                    {
                        position = datumWorldToLocal.MultiplyPoint3x4(new Vector3(at.x, seaY + localWaveY + 0.25f, at.z)),
                        velocity = datumWorldToLocal.MultiplyVector(right * Next(-1.5f, 1.5f)),
                        startSize = spacing * Next(0.9f, 1.4f),
                        startLifetime = Next(5f, 8f),
                        rotation = Next(0f, 360f),
                        startColor = wf,
                        applyShapeToPosition = false,
                    }, 1);
                }
                else trackedMissileWakeRun[i] = run;
            }
        }
    }

    private int FindOrClaimBowSlot(int id, Ship[] activeShips, int activeCount)
    {
        int free = -1;
        for (int s = 0; s < MaxBowSlots; s++)
        {
            if (bowIds[s] == id) return s;
            if (bowIds[s] == 0 && free < 0) free = s;
        }
        if (free >= 0) { bowIds[free] = id; bowCarry[free] = 0f; return free; }
        for (int s = 0; s < MaxBowSlots; s++)
        {
            bool stillActive = false;
            for (int a = 0; a < activeCount; a++)
                if (activeShips[a] != null && activeShips[a].GetInstanceID() == bowIds[s]) { stillActive = true; break; }
            if (!stillActive) { bowIds[s] = id; bowCarry[s] = 0f; return s; }
        }
        bowIds[0] = id;
        bowCarry[0] = 0f;
        return 0;
    }

    private void ScanLowMissiles(Vector3 eye, float seaY)
    {
        int prevCount = trackedMissileCount;
        for (int i = 0; i < prevCount; i++)
        {
            prevMissileIds[i] = trackedMissileIds[i];
            prevMissileCarry[i] = trackedMissileCarry[i];
            prevMissileWakeRun[i] = trackedMissileWakeRun[i];
        }
        trackedMissileCount = 0;
        System.Array.Clear(trackedMissiles, 0, trackedMissiles.Length);
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return;
        float maxD2 = MissileReach * MissileReach;
        for (int i = 0; i < units.Count; i++)
        {
            if (!(units[i] is Missile m) || m == null || m.disabled || m.rb == null) continue;
            Vector3 at = m.transform.position;
            float height = at.y - seaY;
            if (height < 0.2f || height > 28f || m.radarAlt < height - 3f) continue;
            float d2 = (at - eye).sqrMagnitude;
            if (d2 > maxD2) continue;

            int slot;
            if (trackedMissileCount < MaxTrackedMissiles) slot = trackedMissileCount++;
            else
            {
                slot = 0;
                for (int s = 1; s < MaxTrackedMissiles; s++)
                    if (trackedMissileDist2[s] > trackedMissileDist2[slot]) slot = s;
                if (trackedMissileDist2[slot] <= d2) continue;
            }
            int id = m.GetInstanceID();
            trackedMissiles[slot] = m;
            trackedMissileIds[slot] = id;
            trackedMissileDist2[slot] = d2;
            trackedMissileCarry[slot] = 0f;
            trackedMissileWakeRun[slot] = 0f;
            for (int p = 0; p < prevCount; p++)
            {
                if (prevMissileIds[p] == id)
                {
                    trackedMissileCarry[slot] = prevMissileCarry[p];
                    trackedMissileWakeRun[slot] = prevMissileWakeRun[p];
                    break;
                }
            }
        }
    }

    private float Next(float min, float max)
    {
        noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
        return min + (max - min) * (noise & 0xFFFFFF) / 16777216f;
    }

    private bool Ensure()
    {
        if (system != null) return true;
        if (failed) return false;
        if (root != null || spindriftRoot != null || material != null || texture != null || wakeMaterial != null || wakeTexture != null)
            ReleaseObjects();
        material = GameSprayMaterial();
        if (material == null)
        {
            texture = GetOrCreatePuffTexture();
            material = RainStreakMaterial.CreateMaterial(texture, additive: false, cameraFade: true);
        }
        if (material == null) { failed = true; return false; }
        root = new GameObject("BoscaliSeaSpray") { hideFlags = HideFlags.DontSave };
        system = root.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.gravityModifier = 0.4f;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 2.4f));
        var colour = system.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.85f, 0.88f, 0.9f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.06f), new GradientAlphaKey(0.55f, 0.45f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = 0.6f;
        system.Play();
        CreateWake();
        CreateSpindrift();
        return true;
    }

    private void CreateSpindrift()
    {
        if (material == null) return;
        spindriftRoot = new GameObject("BoscaliStormSpindrift") { hideFlags = HideFlags.DontSave };
        spindriftRoot.transform.SetParent(root.transform, false);
        spindrift = spindriftRoot.AddComponent<ParticleSystem>();
        spindrift.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = spindrift.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxSpindrift;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.gravityModifier = 0.12f;
        var emission = spindrift.emission;
        emission.rateOverTime = 0f;
        var shape = spindrift.shape;
        shape.enabled = false;
        var size = spindrift.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.85f, 1f, 1.35f));
        var colour = spindrift.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.82f, 0.88f, 0.93f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.18f), new GradientAlphaKey(0.65f, 0.65f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var renderer = spindriftRoot.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;   // smoke down the wind, not puffs
        renderer.lengthScale = 2.2f;
        renderer.velocityScale = 0.35f;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = 0.45f;
        spindrift.Play();
        spindriftRoot.SetActive(false);
    }

    private void CreateWake()
    {
        wakeTexture = GetOrCreateLaceTexture();
        wakeMaterial = RainStreakMaterial.CreateMaterial(wakeTexture, additive: false, cameraFade: false);
        if (wakeMaterial == null) return;
        var child = new GameObject("BoscaliSeaWake") { hideFlags = HideFlags.DontSave };
        child.transform.SetParent(root.transform, false);
        wake = child.AddComponent<ParticleSystem>();
        wake.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = wake.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxWake;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.gravityModifier = 0f;
        var emission = wake.emission;
        emission.rateOverTime = 0f;
        var shape = wake.shape;
        shape.enabled = false;
        var drag = wake.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 0.35f;
        drag.multiplyDragByParticleSize = false;
        var size = wake.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.8f, 1f, 2.6f));
        var colour = wake.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.8f, 0.86f, 0.9f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.04f), new GradientAlphaKey(0.5f, 0.4f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var renderer = child.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        renderer.sharedMaterial = wakeMaterial;
        renderer.sortingFudge = 40f;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = 4f;
        wake.Play();
    }

    private static System.WeakReference<Material> cachedSpraySource;
    private static Texture2D cachedLaceTexture, cachedPuffTexture;

    // Called during scene setup (outside LateUpdate) so the 36k PerlinNoise calls never hitch on first low pass.
    internal static void Prewarm()
    {
        if (Application.isBatchMode) return;
        WarmSource();
        GetOrCreateLaceTexture();
        GetOrCreatePuffTexture();
    }

    internal static void ReleaseShared()
    {
        if (cachedLaceTexture != null) Object.Destroy(cachedLaceTexture);
        if (cachedPuffTexture != null) Object.Destroy(cachedPuffTexture);
        cachedLaceTexture = null;
        cachedPuffTexture = null;
        cachedSpraySource = null;
    }

    private static Texture2D GetOrCreateLaceTexture()
    {
        if (cachedLaceTexture == null) cachedLaceTexture = LaceTexture();
        return cachedLaceTexture;
    }

    private static Texture2D GetOrCreatePuffTexture()
    {
        if (cachedPuffTexture == null) cachedPuffTexture = PuffTexture();
        return cachedPuffTexture;
    }

    private static bool TryGetCachedSource(out Material source)
    {
        System.WeakReference<Material> cached = cachedSpraySource;
        if (cached != null && cached.TryGetTarget(out source) && source != null) return true;
        cachedSpraySource = null;
        source = null;
        return false;
    }

    private static float nextSourceScanAt;

    private static void WarmSource()
    {
        if (TryGetCachedSource(out _)) return;
        float now = Time.unscaledTime;
        if (now < nextSourceScanAt) return;
        nextSourceScanAt = now + 15f;
        Material[] all = Resources.FindObjectsOfTypeAll<Material>();
        if (all == null) return;
        for (int i = 0; i < all.Length; i++)
        {
            Material candidate = all[i];
            if (candidate != null && candidate.name == "WaterSpray")
            {
                cachedSpraySource = new System.WeakReference<Material>(candidate);
                nextSourceScanAt = 0f;
                return;
            }
        }
    }

    private static Material GameSprayMaterial()
    {
        WarmSource();
        if (!TryGetCachedSource(out Material source)) return null;
        return new Material(source) { name = "BoscaliSeaSpray", hideFlags = HideFlags.HideAndDontSave };
    }

    private static Texture2D LaceTexture()
    {
        const int s = 128;
        var t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = "BoscaliWakeLace", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s * 2f - 1f, v = (y + 0.5f) / s * 2f - 1f;
                float disc = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                float n = Mathf.PerlinNoise(x * 0.06f + 7f, y * 0.06f + 1f) * 0.65f + Mathf.PerlinNoise(x * 0.19f + 2f, y * 0.19f + 5f) * 0.35f;
                float lace = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((n - 0.62f + disc * 0.35f) * 5f));
                float a = Mathf.Clamp01(disc * 2.2f) * lace;
                pixels[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        t.SetPixels32(pixels);
        t.Apply(true, true);
        return t;
    }

    private static Texture2D PuffTexture()
    {
        const int s = 64;
        var t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = "BoscaliSprayPuff", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s * 2f - 1f, v = (y + 0.5f) / s * 2f - 1f;
                float lump = Mathf.PerlinNoise(x * 0.11f + 3f, y * 0.11f + 9f);
                float a = Mathf.Clamp01((1f - Mathf.Sqrt(u * u + v * v)) * 1.6f) * (0.55f + 0.45f * lump);
                pixels[y * s + x] = new Color32(250, 252, 255, (byte)(a * a * 255f));
            }
        t.SetPixels32(pixels);
        t.Apply(true, true);
        return t;
    }

    private void ReleaseObjects()
    {
        if (root != null) Object.Destroy(root);
        else if (spindriftRoot != null) Object.Destroy(spindriftRoot);
        if (material != null) Object.Destroy(material);
        if (wakeMaterial != null) Object.Destroy(wakeMaterial);
        // Instance textures only hold references to the static cached Lace/Puff textures (released by ReleaseShared).
        root = null; spindriftRoot = null; system = null; material = null; texture = null;
        wake = null; spindrift = null; wakeMaterial = null; wakeTexture = null;
        appliedMaxParticles = -1;
    }

    internal void Reset()
    {
        WashCount = 0;
        Strongest = 0f;
        trackedMissileCount = 0;
        nextMissileScan = spindriftCarry = bowClock = nextCarryPrune = 0f;
        staleKeys.Clear();
        activeCarryIds.Clear();
        System.Array.Clear(trackedMissiles, 0, trackedMissiles.Length);
        System.Array.Clear(trackedMissileIds, 0, trackedMissileIds.Length);
        System.Array.Clear(trackedMissileCarry, 0, trackedMissileCarry.Length);
        System.Array.Clear(trackedMissileWakeRun, 0, trackedMissileWakeRun.Length);
        System.Array.Clear(trackedMissileDist2, 0, trackedMissileDist2.Length);
        System.Array.Clear(prevMissileIds, 0, prevMissileIds.Length);
        System.Array.Clear(prevMissileCarry, 0, prevMissileCarry.Length);
        System.Array.Clear(prevMissileWakeRun, 0, prevMissileWakeRun.Length);
        System.Array.Clear(bowIds, 0, bowIds.Length);
        System.Array.Clear(bowCarry, 0, bowCarry.Length);
        carry.Clear();
        wakeRun.Clear();
        ReleaseObjects();
        failed = false;
    }
}
