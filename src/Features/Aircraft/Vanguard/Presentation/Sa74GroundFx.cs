using System;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;
using BoscaliSummer.ThirdParty;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    // Lightweight burn-zone aftermath: noise-clustered ember patches hugging the terrain and a few thin smoke wisps.
    // One particle system per layer, fed with SetParticles from fixed arrays: no emission, no per-frame allocation.
    [DefaultExecutionOrder(1900)]
    internal sealed class Sa74GroundFx : MonoBehaviour, ISceneService
    {
        private const int Side = 30, Near = Side * Side, Far = 900, Embers = Near + Far;
        private const int Wisps = 200, NearWisps = 72, Licks = 3, Flames = 2400, CastsPerFrame = 48, Unset = int.MinValue;
        private const float Cell = 40f, NearRange = 2500f;

        private readonly ParticleSystem.Particle[] embers = new ParticleSystem.Particle[Embers];
        private readonly ParticleSystem.Particle[] wisps = new ParticleSystem.Particle[Wisps];
        private readonly ParticleSystem.Particle[] flames = new ParticleSystem.Particle[Flames];
        // Near ring: a camera-centred lattice; a cell is raycast once when the camera brings it into the ring.
        private readonly int[] cellX = new int[Near], cellZ = new int[Near];
        private readonly Vector3[] nearAt = new Vector3[Near], nearTilt = new Vector3[Near];
        private readonly float[] nearNoise = new float[Near], nearHeat = new float[Near];
        // Far glow: sparse fixed points over the whole zone so it reads from altitude, raycast once.
        private readonly Vector3[] farAt = new Vector3[Far], farTilt = new Vector3[Far];
        private readonly float[] farNoise = new float[Far], farHeat = new float[Far];
        private readonly int[] wispCycle = new int[Wisps];
        private readonly Vector3[] wispFrom = new Vector3[Wisps];
        private readonly float[] wispHeat = new float[Wisps];
        private readonly FastNoiseLite patches = new FastNoiseLite(), flicker = new FastNoiseLite();

        private Sa74Fallout.Site site;
        private GameObject root;
        private ParticleSystem emberSystem, smokeSystem, flameSystem;
        private ParticleSystemRenderer emberRenderer, smokeRenderer, flameRenderer;
        private Material emberMaterial, smokeMaterial, flameMaterial;
        private Texture2D emberTexture, smokeTexture;
        private Vector3 centre;
        private float maxReach, zone;
        private int farReady;

        public void ResetForScene() => Clear();

        private void Awake() => Teardown();

        private void LateUpdate()
        {
            if (Application.isBatchMode || Datum.origin == null) return;
            Sa74Fallout.Site newest = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1] : null;
            if (!ReferenceEquals(newest, site)) { Clear(); site = newest; }
            if (site == null) return;
            float age = Mathf.Max(0f, Time.time - site.Started);
            float glow = Sa74Firestorm.EmberGlow(age);
            if (glow <= 0f) { if (root != null) Teardown(); return; }
            if (root == null && !Build()) return;

            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameras != null ? cameras.mainCamera : null;
            if (camera == null) camera = Camera.main;
            if (camera == null) return;

            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            float ambient = level != null ? level.GetAmbientLight() * 2.5f : 1f;
            float day = Mathf.Clamp01(ambient), light = Mathf.Clamp(ambient, .22f, 1f);
            Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 14f) : Vector3.zero;
            wind.y = 0f;
            float reach = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.FrontRadius(age), site.GroundClearance);
            Vector3 eye = Datum.origin.InverseTransformPoint(camera.transform.position);

            int embersShown = 0, wispsShown = 0, flamesShown = 0;
            if (reach > 1f)
            {
                CastFar();
                float gain = Mathf.Lerp(1f, .3f, day); // bright at night, subtle in daylight
                embersShown = NearEmbers(eye, reach, glow, gain, Time.time);
                embersShown = FarEmbers(eye, reach, glow, gain, Time.time, embersShown);
                wispsShown = Smoke(age, glow, day, light, wind);
                // Open flame through the firestorm, then scattered stragglers for as long as the ground glows.
                flamesShown = Fire(eye, glow * Mathf.Max(Sa74Firestorm.FlameFade(age), .15f) * Mathf.Lerp(1f, .6f, day), wind, Time.time);
            }
            emberSystem.SetParticles(embers, embersShown);
            smokeSystem.SetParticles(wisps, wispsShown);
            flameSystem.SetParticles(flames, flamesShown);
            var bounds = new Bounds(Datum.origin.TransformPoint(centre), new Vector3(zone * 2f + 3000f, 8000f, zone * 2f + 3000f));
            emberRenderer.bounds = bounds;
            smokeRenderer.bounds = bounds;
            flameRenderer.bounds = bounds;
        }

        // Patches shrink toward the zone edge and as the ground cools; noise in about [-1, 1].
        private float Heat(float noise, Vector3 at, float reach, float glow)
        {
            float dx = at.x - centre.x, dz = at.z - centre.z;
            float distance = Mathf.Sqrt(dx * dx + dz * dz);
            if (distance > reach) return 0f;
            // Hot patches over roughly half the cells near ground zero, thinning outward: a burning zone, not a carpet.
            float threshold = Mathf.Lerp(.02f, .40f, distance / Mathf.Max(1f, zone)) + .25f * (1f - glow);
            return Mathf.Clamp01((noise - threshold) / .4f);
        }

        private int NearEmbers(Vector3 eye, float reach, float glow, float gain, float time)
        {
            float gx = eye.x - centre.x, gz = eye.z - centre.z, ring = reach + Side * Cell;
            bool active = eye.y - centre.y < NearRange && gx * gx + gz * gz < ring * ring;
            int ex = Mathf.FloorToInt(eye.x / Cell) - Side / 2, ez = Mathf.FloorToInt(eye.z / Cell) - Side / 2;
            const float half = Side * Cell * .5f;
            int casts = 0, n = 0;
            for (int i = 0; i < Near; i++)
            {
                nearHeat[i] = 0f;
                if (!active) continue;
                int cx = ex + Mod(i % Side - ex, Side), cz = ez + Mod(i / Side - ez, Side);
                if (cellX[i] != cx || cellZ[i] != cz)
                {
                    if (casts++ >= CastsPerFrame) continue;
                    cellX[i] = cx; cellZ[i] = cz;
                    uint key = Key(cx, cz);
                    float x = (cx + .15f + .7f * Sa74Firestorm.Hash(key)) * Cell, z = (cz + .15f + .7f * Sa74Firestorm.Hash(key + 1u)) * Cell;
                    Ground(x, z, key, .8f, out nearAt[i], out nearTilt[i]);
                    nearNoise[i] = patches.GetNoise(x, z);
                }
                Vector3 at = nearAt[i];
                if (float.IsNaN(at.y)) continue;
                float heat = Heat(nearNoise[i], at, reach, glow);
                if (heat <= 0f) continue;
                nearHeat[i] = heat;
                float edge = Mathf.Clamp01((half - Mathf.Max(Mathf.Abs(at.x - eye.x), Mathf.Abs(at.z - eye.z))) / (Cell * 3f));
                float fade = edge * Mathf.Clamp01((NearRange - (at - eye).magnitude) / 800f);
                if (fade <= 0f) continue;
                float flick = .4f + .6f * (flicker.GetNoise(at.x * .03f, at.z * .03f, time * .9f) * .5f + .5f);
                float jitter = Sa74Firestorm.Hash(Key(cx, cz) + 3u);
                embers[n++] = Particle(at, nearTilt[i], (5f + 13f * heat) * (.8f + .4f * jitter),
                    EmberColor(heat * glow, heat * glow * flick * gain * fade), (uint)i);
            }
            return n;
        }

        private int FarEmbers(Vector3 eye, float reach, float glow, float gain, float time, int n)
        {
            for (int i = 0; i < farReady; i++)
            {
                farHeat[i] = 0f;
                Vector3 at = farAt[i];
                if (float.IsNaN(at.y)) continue;
                float heat = Heat(farNoise[i], at, reach, glow);
                if (heat <= 0f) continue;
                farHeat[i] = heat;
                // The near ring takes over close to the camera.
                float fade = Mathf.Clamp01(((at - eye).magnitude - 600f) / 1500f);
                if (fade <= 0f) continue;
                float flick = .7f + .3f * (flicker.GetNoise(at.x * .002f, at.z * .002f, time * .25f) * .5f + .5f);
                float size = (300f + 400f * heat) * (.8f + .4f * Sa74Firestorm.Hash((uint)i * 2654435761u));
                embers[n++] = Particle(at, farTilt[i], size, EmberColor(heat * glow * .7f, heat * glow * flick * gain * fade * .45f), (uint)(Near + i));
            }
            return n;
        }

        private int Smoke(float age, float glow, float day, float light, Vector3 wind)
        {
            int n = 0;
            float strength = Mathf.Min(1f, glow * 1.5f);
            for (int i = 0; i < Wisps; i++)
            {
                bool near = i < NearWisps;
                float period = near ? 36f : 70f;
                float clock = age + Sa74Firestorm.Hash((uint)i * 2654435761u + 11u) * period;
                int cycle = Mathf.FloorToInt(clock / period);
                float life = clock - cycle * period;
                // Re-pick an idle wisp early in its cycle: at Build and on entering the ring the cells are not cast yet.
                if (cycle != wispCycle[i] || (wispHeat[i] <= 0f && life < period * .15f)) { wispCycle[i] = cycle; PickSource(i, near, cycle); }
                float heat = wispHeat[i];
                if (heat <= 0f) continue;
                float tau = life / period, envelope = Mathf.Sin(Mathf.PI * tau);
                float alpha = envelope * envelope * (near ? .13f : .16f) * heat * strength;
                if (alpha < .004f) continue;
                float seed = i * 13.37f + cycle * 3.1f;
                var drift = new Vector3(flicker.GetNoise(seed, life * .03f, 0f), 0f, flicker.GetNoise(0f, seed, life * .03f)) * (near ? 18f : 60f);
                Vector3 at = wispFrom[i] + wind * (life * .85f) + drift + Vector3.up * (life * (near ? 1.6f + 1.4f * heat : 3.5f));
                float warm = (1f - tau) * (1f - tau) * glow * (1f - day) * .5f; // ember underglow at night
                float soot = light * (near ? 1f : .5f); // the far columns are whole blocks burning: black smoke
                wisps[n++] = new ParticleSystem.Particle
                {
                    position = at,
                    rotation = Sa74Firestorm.Hash((uint)i + 97u) * 360f + life * 4f,
                    startSize = near ? 14f + 55f * tau : 110f + 420f * tau,
                    startColor = new Color(.42f * soot + .3f * warm, .40f * soot + .12f * warm, .38f * soot + .04f * warm, alpha),
                    startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = (uint)i * 7919u + 3u
                };
            }
            return n;
        }

        // Fire as additive licks rising on a fixed clock: no emission, the whole life of a lick is a function of time.
        // Near cells burn at wreckage scale; the far points are whole blocks alight, readable from altitude.
        private int Fire(Vector3 eye, float burn, Vector3 wind, float time)
        {
            int n = 0;
            if (burn <= .01f) return 0;
            for (int i = 0; i < Near + farReady && n <= Flames - Licks; i++)
            {
                bool near = i < Near;
                float heat = near ? nearHeat[i] : farHeat[i - Near];
                if (heat < .25f) continue;
                Vector3 at = near ? nearAt[i] : farAt[i - Near];
                float range = (at - eye).magnitude;
                float fade = near ? Mathf.Clamp01((Side * Cell * .5f - range) / (Cell * 3f)) : Mathf.Clamp01((range - 600f) / 1500f);
                if (fade <= 0f) continue;
                float tall = near ? 5f + 11f * heat : 35f + 70f * heat;
                for (int k = 0; k < Licks; k++)
                {
                    uint key = unchecked((uint)i * 2654435761u + (uint)k * 40503u + 5u);
                    float clock = time / ((near ? .9f : 2.2f) * (.75f + .5f * Sa74Firestorm.Hash(key))) + Sa74Firestorm.Hash(key + 1u);
                    float tau = clock - Mathf.Floor(clock);
                    float envelope = tau < .15f ? tau / .15f : 1f - (tau - .15f) / .85f;
                    var spread = new Vector3(Sa74Firestorm.Hash(key + 2u) - .5f, 0f, Sa74Firestorm.Hash(key + 3u) - .5f);
                    flames[n++] = new ParticleSystem.Particle
                    {
                        position = at + spread * (tall * 1.2f) + Vector3.up * (tall * (.2f + tau)) + wind * (tau * tall * .04f),
                        rotation = Sa74Firestorm.Hash(key + 4u) * 360f + tau * 40f,
                        startSize = tall * (1.2f - .7f * tau),
                        startColor = new Color(1f, Mathf.Lerp(.72f, .16f, tau), Mathf.Lerp(.30f, .02f, tau), envelope * heat * burn * fade * .55f),
                        startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = key
                    };
                }
            }
            return n;
        }

        // Each wisp cycle rises from a hot patch of the current frame; a cold pick leaves the wisp idle for that cycle.
        private void PickSource(int i, bool near, int cycle)
        {
            wispHeat[i] = 0f;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                float pick = Sa74Firestorm.Hash(unchecked((uint)i * 73856093u ^ (uint)cycle * 19349663u ^ (uint)attempt * 83492791u));
                int j = (int)(pick * ((near ? Near : Far) - 1));
                float heat = near ? nearHeat[j] : farHeat[j];
                if (heat < .45f) continue;
                wispFrom[i] = near ? nearAt[j] : farAt[j];
                wispHeat[i] = heat;
                return;
            }
        }

        private void CastFar()
        {
            for (int casts = 0; farReady < Far && casts < 30; casts++, farReady++)
            {
                int i = farReady;
                uint key = unchecked(site.Id * 7919u + (uint)i * 104729u + 31u);
                float distance = Mathf.Sqrt((i + Sa74Firestorm.Hash(key)) / Far) * zone;
                float angle = i * 2.39996323f + Sa74Firestorm.Hash(key + 7u);
                float x = centre.x + Mathf.Cos(angle) * distance, z = centre.z + Mathf.Sin(angle) * distance;
                Ground(x, z, key, 4f, out farAt[i], out farTilt[i]);
                farNoise[i] = patches.GetNoise(x, z);
            }
        }

        // Datum-local ground point lifted along the normal, plus a flat-on-terrain particle rotation; NaN y on water or no hit.
        private static void Ground(float x, float z, uint key, float lift, out Vector3 at, out Vector3 tilt)
        {
            Transform datum = Datum.origin;
            Vector3 above = datum.TransformPoint(new Vector3(x, 0f, z));
            above.y += 20000f;
            if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 45000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                hit.point.y <= Datum.LocalSeaY + 1f)
            {
                at = new Vector3(x, float.NaN, z); tilt = Vector3.zero;
                return;
            }
            Vector3 normal = datum.InverseTransformDirection(hit.normal);
            at = datum.InverseTransformPoint(hit.point) + normal * lift;
            tilt = (Quaternion.FromToRotation(Vector3.forward, normal) * Quaternion.Euler(0f, 0f, Sa74Firestorm.Hash(key + 2u) * 360f)).eulerAngles;
        }

        private static ParticleSystem.Particle Particle(Vector3 at, Vector3 tilt, float size, Color color, uint seed) => new ParticleSystem.Particle
        {
            position = at, rotation3D = tilt, startSize = size, startColor = color,
            startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = seed * 104729u + 74u
        };

        private static Color EmberColor(float hot, float alpha) =>
            new Color(Mathf.Lerp(.55f, 1f, hot), Mathf.Lerp(.06f, .42f, hot * hot), Mathf.Lerp(.02f, .1f, hot * hot), Mathf.Min(.55f, alpha));

        private static uint Key(int cx, int cz) => unchecked((uint)cx * 73856093u ^ (uint)cz * 19349663u);

        private static int Mod(int a, int n) { int m = a % n; return m < 0 ? m + n : m; }

        private bool Build()
        {
            Material glowSource = GlowFx.Glow, smokeSource = SmokeFx.Puff;
            if (glowSource == null || smokeSource == null) return false;
            Teardown(); // a root destroyed from outside leaves materials and caches behind
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings map = level != null ? level.LoadedMapSettings : null;
            Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
            maxReach = Sa74Firestorm.Reach(span.x, span.y);
            zone = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.ShockRadius, site.GroundClearance);
            centre = Datum.origin.InverseTransformPoint(site.Position.ToLocalPosition());

            int seed = unchecked((int)site.Id * 7919 + 74);
            patches.SetSeed(seed);
            patches.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
            patches.SetFractalType(FastNoiseLite.FractalType.FBm);
            patches.SetFractalOctaves(3);
            patches.SetFrequency(1f / 900f);
            flicker.SetSeed(seed + 1);
            flicker.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
            flicker.SetFrequency(1f);

            root = new GameObject("SA-74N ground embers / " + site.Id);
            root.transform.SetParent(Datum.origin, false);
            emberTexture = NoiseTexture("SA-74N ember patch", seed + 2, .09f, 4f);
            smokeTexture = NoiseTexture("SA-74N smoke wisp", seed + 3, .05f, 2.5f);
            emberSystem = CreateSystem("embers", glowSource, emberTexture, Embers, true, out emberMaterial, out emberRenderer);
            smokeSystem = CreateSystem("smoke", smokeSource, smokeTexture, Wisps, false, out smokeMaterial, out smokeRenderer);
            flameSystem = CreateSystem("flames", glowSource, emberTexture, Flames, false, out flameMaterial, out flameRenderer);
            return true;
        }

        private ParticleSystem CreateSystem(string name, Material source, Texture2D texture, int capacity, bool flat,
            out Material material, out ParticleSystemRenderer renderer)
        {
            var host = new GameObject(name);
            host.transform.SetParent(root.transform, false);
            ParticleSystem system = host.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.loop = true; main.playOnAwake = false; main.startLifetime = 10000f; main.startSpeed = 0f;
            main.maxParticles = capacity; main.startRotation3D = flat;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom; main.customSimulationSpace = Datum.origin;
            var shape = system.shape; shape.enabled = false;
            var emission = system.emission; emission.enabled = false;
            material = new Material(source) { name = "SA-74N ground " + name };
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            renderer = host.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            // Embers lie flat on the terrain (rotation3D from the ground normal); smoke faces the camera.
            renderer.alignment = flat ? ParticleSystemRenderSpace.World : ParticleSystemRenderSpace.View;
            renderer.sortMode = flat ? ParticleSystemSortMode.None : ParticleSystemSortMode.Distance;
            renderer.maxParticleSize = flat ? 1f : .6f;
            system.Play();
            return system;
        }

        // Soft radial falloff broken up by fractal noise: mottled embers, ragged wisps.
        private static Texture2D NoiseTexture(string name, int seed, float frequency, float softness)
        {
            const int side = 64;
            var noise = new FastNoiseLite(seed);
            noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
            noise.SetFractalType(FastNoiseLite.FractalType.FBm);
            noise.SetFractalOctaves(4);
            noise.SetFrequency(frequency);
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
            { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var pixels = new Color[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float u = (x + .5f) / side * 2f - 1f, v = (y + .5f) / side * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float n = noise.GetNoise(x, y) * .5f + .5f;
                    float falloff = Mathf.Exp(-r * r * softness) * (1f - Mathf.SmoothStep(.75f, 1f, r));
                    pixels[y * side + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(falloff * (.3f + .9f * n * n)));
                }
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private void Teardown()
        {
            if (root != null) Destroy(root);
            if (emberMaterial != null) Destroy(emberMaterial);
            if (smokeMaterial != null) Destroy(smokeMaterial);
            if (flameMaterial != null) Destroy(flameMaterial);
            if (emberTexture != null) Destroy(emberTexture);
            if (smokeTexture != null) Destroy(smokeTexture);
            root = null; emberSystem = smokeSystem = flameSystem = null; emberRenderer = smokeRenderer = flameRenderer = null;
            emberMaterial = smokeMaterial = flameMaterial = null; emberTexture = smokeTexture = null;
            farReady = 0;
            Array.Fill(cellX, Unset); Array.Fill(cellZ, Unset); Array.Fill(wispCycle, Unset);
            Array.Clear(nearHeat, 0, Near); Array.Clear(farHeat, 0, Far); Array.Clear(wispHeat, 0, Wisps);
        }

        private void Clear() { Teardown(); site = null; }

        private void OnDestroy() => Clear();
    }
}
