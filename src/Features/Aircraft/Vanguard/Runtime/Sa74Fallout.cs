using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    [DefaultExecutionOrder(2000)]
    internal sealed class Sa74Fallout : MonoBehaviour, ISceneService
    {
        internal const float YieldKilotons = 74000f;
        internal const float CraterRadius = 3200f;
        internal const int MaxSites = 16;
        internal sealed class Site
        {
            internal uint Id;
            internal GlobalPosition Position;
            internal float Started;
            internal float GroundClearance;
            internal uint Owner;
        }
        internal static Sa74Fallout Instance;
        internal static readonly List<Site> Sites = new List<Site>();
        internal static uint Epoch = 1;
        internal static int Events;
        private static uint nextId;
        private static uint lastReceivedId;
        private readonly Sa74FalloutTerrain terrain = new Sa74FalloutTerrain();
        private readonly List<GameObject> blasts = new List<GameObject>();
        private GameObject dressing, ashRoot;
        private VolumeProfile profile;
        private Volume volume;
        private ColorAdjustments grade;
        private WhiteBalance balance;
        private Bloom bloom;
        private FilmGrain radiationGrain;
        private Vignette radiationVignette;
        private float radiationGrainBase;
        private Light flashLight;
        private float flashExposure, thermalPulse, winterBlend, falloutBlend, darkBlend, fireBlend, nightBlend;
        private Color beforeFogColor, writtenFogColor;
        private float radiationStrength, beforeFog, writtenFog, beforeAmbient, writtenAmbient, beforeSun, writtenSun;
        private Light hazeSun;
        private bool hazeApplied;
        private readonly Vector3[] flakes = new Vector3[1500];
        private Material beforeSkybox, falloutSkybox;
        private static readonly string[] SkyColours = { "_SkyColor", "_SkyColorAzimuth", "_SkyColorBright", "_SkyColorHorizon" };
        private readonly Color[] beforeSkyColours = new Color[SkyColours.Length];
        private readonly ParticleSystem.Particle[] snow = new ParticleSystem.Particle[1500];
        private ParticleSystem ash;
        private ParticleSystemRenderer ashRenderer;
        private Material ashMaterial;
        private Texture2D ashTexture;
        private AudioSource geiger;
        private AudioClip crackle;

        private AudioSource wasteland;
        private float wastelandLevel;
        private LevelInfo winterLevel;
        private float beforeConditions, beforeCloudHeight;
        private bool winterCaptured;

        // At night the scene is already dark: most of the ash darkening is eased off so it stays playable without NVG.
        internal float AtmosphereExposure => -(darkBlend * 1.5f + fireBlend * .6f * (1f - darkBlend)) * (1f - .75f * nightBlend);

        private void Awake()
        {
            Instance = this;
            // Per-flake random constants, hashed once instead of 4500 hashes per frame.
            for (int i = 0; i < flakes.Length; i++)
            {
                uint seed = unchecked((uint)i * 104729u + 74074u);
                flakes[i] = new Vector3(Sa74Firestorm.Hash(seed), Sa74Firestorm.Hash(seed + 17u), Sa74Firestorm.Hash(seed + 97u));
            }
        }
        internal static bool Active => Sites.Count != 0;
        internal static float ShockRadius
        {
            get
            {
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                MapSettings map = level != null ? level.LoadedMapSettings : null;
                Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
                return Sa74BlastShape.Radius(span.x, span.y);
            }
        }
        internal static float FrontRadius(float age) => Sa74BlastShape.FrontRadius(age, ShockRadius);

        internal static void Detonate(Vector3 position, Unit source)
        {
            if (!GameAccess.IsServer() || Instance == null || Datum.origin == null || !Finite(position)) return;
            Events++;
            var site = new Site { Id = ++nextId, Position = position.ToGlobalPosition(), Started = Time.time,
                Owner = source != null ? source.persistentID.Id : 0 };

            if (Sites.Count < MaxSites) Sites.Add(site);
            Sa74Exposure.Apply(position, ShockRadius, new PersistentID { Id = site.Owner });
            Instance.ApplySite(site, true);
            Sa74Net.Broadcast(site);
        }

        internal static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) &&
            !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z) && p.sqrMagnitude < 1e14f;

        internal static void Receive(uint epoch, uint id, Vector3 global, float age, uint owner, int events)
        {
            if (Instance == null || Datum.origin == null || !Finite(global) || id == 0 || age < 0f || age > 864000f) return;
            if (Epoch != epoch) { Instance.Clear(); Epoch = epoch; }
            Events = Math.Max(Events, events);
            if (Sites.Exists(s => s.Id == id) || (Sites.Count >= MaxSites && id <= lastReceivedId)) return;
            lastReceivedId = Math.Max(lastReceivedId, id);
            var site = new Site { Id = id, Position = new GlobalPosition(global), Started = Time.time - age, Owner = owner };
            if (Sites.Count < MaxSites) Sites.Add(site);
            Instance.ApplySite(site, age < 2f);
        }

        private void ApplySite(Site site, bool explosion)
        {
            Sa74Destruction.Observe(site);
            float age = Mathf.Max(0f, Time.time - site.Started);
            BoscaliSummer.Core.Contracts.RadioAftermath.Observe(Epoch, site.Id, Time.time, age);
            NuclearAftermath.Observe(Epoch, site.Id, site.Position.x, site.Position.y, site.Position.z, Time.time, age);
            Vector3 at = site.Position.ToLocalPosition();
            site.GroundClearance = Sa74FalloutTerrain.GroundClearance(at);
            if (explosion) NativeBlast(at, site.Owner, site.Id, site.GroundClearance);
            else
            {
                var detailBlasts = SceneSingleton<NuclearOption.Effects.BlastManager>.i;
                if (detailBlasts != null) detailBlasts.AddBlast(site.Position, ShockRadius * .5f);
            }
            terrain.Scar(at, CraterRadius);
            CaptureWinter();
            if (!Application.isBatchMode) EnsureDressing();
            Presentation.Sa74BlastAudio.Observe(site, explosion);
        }

        private void NativeBlast(Vector3 at, uint owner, uint siteId, float groundClearance)
        {
            Missile donor = null;
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (encyclopedia != null)
                foreach (MissileDefinition definition in encyclopedia.missiles)
                {
                    Missile candidate = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Missile>() : null;
                    if (candidate != null && candidate.blastYield > 200f && (donor == null || candidate.blastYield > donor.blastYield)) donor = candidate;
                }
            GameObject effect = null;
            Missile.Warhead warhead = donor != null ? donor.warhead : null;
            if (warhead != null)
            {
                bool surface = groundClearance <= 120f;
                effect = surface ? warhead.terrainEffect : warhead.airEffect;
                if (effect == null) effect = surface ? warhead.airEffect : warhead.terrainEffect;
            }
            GameObject blast = effect != null ? UnityEngine.Object.Instantiate(effect, Datum.origin) : new GameObject("SA-74N blast");
            if (effect == null) blast.transform.SetParent(Datum.origin, false);
            blast.name = "SA-74N FLASHBACK / 74 Mt";
            bool waterContact = at.y < Datum.LocalSeaY + 1f;
            Vector3 visualPosition = at;
            if (waterContact) visualPosition.y = Datum.LocalSeaY + 8f;
            blast.transform.SetPositionAndRotation(visualPosition, Quaternion.LookRotation(Vector3.up));
            Sa74NativeGround.Prepare(blast, YieldKilotons, !waterContact && groundClearance <= 120f);

            if (donor != null)
            {
                float scale = Mathf.Pow(YieldKilotons * 1e6f / donor.blastYield, 1f / 3f);
                foreach (ParticleSystem particles in blast.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = particles.main;
                    main.startSizeMultiplier *= scale;
                    main.startSpeedMultiplier *= scale;
                    var shape = particles.shape;
                    if (shape.enabled) shape.scale *= scale;
                }

                foreach (MonoBehaviour component in blast.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component != null && component.GetType().Name == "LightAnimation") component.enabled = false;
                foreach (Light light in blast.GetComponentsInChildren<Light>(true)) { light.enabled = false; light.intensity = 0f; }
                foreach (MushroomCloud cloud in blast.GetComponentsInChildren<MushroomCloud>(true))
                {
                    cloud.yield = YieldKilotons * 1e6f;
                    ScaleMushroom(cloud, scale);
                    BrightenFireball(cloud);
                }
            }
            blast.AddComponent<Sa74BlastTag>().SiteId = siteId;
            Shockwave shockwave = blast.GetComponentInChildren<Shockwave>(true);
            blast.AddComponent<Sa74NativeGroundLifetime>().Initialize(shockwave, siteId);
            if (shockwave == null) shockwave = blast.AddComponent<Shockwave>();
            shockwave.SetOwner(new PersistentID { Id = owner }, YieldKilotons);
            blasts.Add(blast);
            UnityEngine.Object.Destroy(blast, Sa74BlastShape.ArrivalSeconds(ShockRadius) + 45f);
        }

        private static void ScaleMushroom(MushroomCloud cloud, float scale)
        {
            var lengths = new HashSet<string> { "horizontalSizeOverTime", "riseRateOverTime", "sizeOverTime", "radiusOverTime", "startSizeOverTime" };
            Visit(cloud);
            void Visit(object owner)
            {
                if (owner == null) return;
                foreach (FieldInfo field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    object value = field.GetValue(owner);
                    if (value == null) continue;
                    if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(Optional<>))
                        value = field.FieldType.GetProperty("Value")?.GetValue(value, null);
                    if (value is AnimationCurve curve && lengths.Contains(field.Name))
                    {
                        Keyframe[] keys = curve.keys;
                        for (int i = 0; i < keys.Length; i++)
                        {
                            keys[i].value *= scale; keys[i].inTangent *= scale; keys[i].outTangent *= scale;
                        }
                        curve.keys = keys;
                    }
                    else if (value != null && value.GetType().DeclaringType == typeof(MushroomCloud)) Visit(value);
                }
            }
        }

        private static void BrightenFireball(MushroomCloud cloud)
        {
            cloud.lensFlareIntensity = AnimationCurve.Constant(0f, 1f, 0f);
            MushroomCloud.Fireball fireball = cloud.fireball.Value;
            if (fireball == null) return;
            MeshRenderer renderer = fireball.renderer;
            float unitRadius = .5f;
            MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
            if (filter != null && filter.sharedMesh != null)
            {
                Vector3 extents = filter.sharedMesh.bounds.extents;
                unitRadius = Mathf.Max(.01f, Mathf.Max(extents.x, Mathf.Max(extents.y, extents.z)));
                if (renderer.transform.parent != null) unitRadius *= Mathf.Abs(renderer.transform.parent.lossyScale.x);
            }
            unitRadius = Mathf.Max(.01f, unitRadius);
            var size = new AnimationCurve();
            float[] times = { 0f, .06f, .45f, 2f, 5.8f, 10f, 18f, 30f, 60f, 95f };
            float[] radii = { 10f, 420f, 1400f, 3640f, 4870f, 5000f, 5300f, 5000f, 3800f, 0f };
            var emission = new AnimationCurve();
            for (int i = 0; i < times.Length; i++)
            {
                size.AddKey(new Keyframe(times[i], radii[i] / unitRadius));
                emission.AddKey(new Keyframe(times[i], 95f * Sa74Flash.Pulse(times[i])));
            }
            fireball.sizeOverTime = size;
            fireball.emitOverTime = emission;
            var color = new Gradient();
            color.SetKeys(new[] {
                new GradientColorKey(new Color(2.3f, 2.4f, 2.5f), 0f),
                new GradientColorKey(new Color(2.2f, 2.08f, 1.65f), .09f),
                new GradientColorKey(new Color(1.6f, .95f, .24f), .24f),
                new GradientColorKey(new Color(.8f, .23f, .04f), .55f),
                new GradientColorKey(new Color(.12f, .05f, .02f), 1f)
            }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            fireball.colorOverTime = color;
        }

        private float WinterStrength()
        {
            float age = 0f;
            foreach (Site site in Sites) age = Mathf.Max(age, Time.time - site.Started);
            return Sa74Flash.Winter(age);
        }

        private void CaptureWinter()
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (winterCaptured || level == null) return;
            winterLevel = level;
            beforeConditions = level.conditions;
            beforeCloudHeight = level.cloudHeight;
            winterCaptured = true;
        }

        internal static void Winter(LevelInfo level)
        {
            if (!Active || Instance == null || level == null) return;
            Instance.CaptureWinter();
            float strength = Instance.WinterStrength();

            if (strength <= 0f) { Instance.beforeConditions = level.conditions; Instance.beforeCloudHeight = level.cloudHeight; return; }

            // Native conditions above .6 (Weather's cap) switch the sun off and shade the skybox under Weather's own clouds,
            // which seams at the horizon; the ash darkness comes from our own grade, fog, ambient and sun writes instead.
            level.conditions = Mathf.Lerp(Instance.beforeConditions, Mathf.Max(Instance.beforeConditions, .6f), strength);
        }

        internal static void ReceiveReset(uint epoch)
        {
            if (Instance == null) return;
            if (Active || Epoch != epoch) Instance.Clear();
            Epoch = epoch;
        }

        private void EnsureDressing()
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (dressing != null || level == null || level.PostProcessing == null) return;
            dressing = new GameObject("SA-74N permanent nuclear winter");
            dressing.transform.SetParent(transform, false);
            dressing.layer = level.PostProcessing.gameObject.layer;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            grade = profile.Add<ColorAdjustments>();
            grade.colorFilter.Override(Color.white);
            grade.contrast.Override(0f);
            balance = profile.Add<WhiteBalance>();
            balance.temperature.Override(0f);
            balance.tint.Override(0f);
            radiationGrain = profile.Add<FilmGrain>();

            radiationGrain.type.Override(FilmGrainLookup.Custom);
            radiationGrain.texture.Override(FeedCamera.Noise());
            radiationGrain.response.Override(.65f);
            radiationGrain.intensity.Override(0f);
            radiationVignette = profile.Add<Vignette>();
            radiationVignette.color.Override(Color.black); radiationVignette.smoothness.Override(.55f);
            radiationVignette.intensity.Override(0f);
            volume = dressing.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = .9f;
            volume.sharedProfile = profile;
            bloom = profile.Add<Bloom>();
            bloom.threshold.Override(1.15f); bloom.scatter.Override(.72f);
            if (RenderSettings.skybox != null)
            {
                beforeSkybox = RenderSettings.skybox;
                falloutSkybox = new Material(beforeSkybox) { name = "SA-74N native ash sky" };
                for (int i = 0; i < SkyColours.Length; i++)
                    if (falloutSkybox.HasProperty(SkyColours[i])) beforeSkyColours[i] = falloutSkybox.GetColor(SkyColours[i]);
                RenderSettings.skybox = falloutSkybox;
            }
            var lightObject = new GameObject("SA-74N thermal illumination");
            lightObject.transform.SetParent(dressing.transform, false);
            flashLight = lightObject.AddComponent<Light>();
            flashLight.type = LightType.Directional; flashLight.shadows = LightShadows.None;
            flashLight.color = new Color(1f, .91f, .73f); flashLight.intensity = 0f;
            lightObject.AddComponent<Sa74MoonCookieLift>();
            CreateAsh();
            CreateGeiger();
        }

        private void CreateAsh()
        {
            ashRoot = new GameObject("SA-74N permanent fallout snowfall");
            ashRoot.transform.SetParent(Datum.origin, false);
            ash = ashRoot.AddComponent<ParticleSystem>();
            ash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ash.main;
            main.loop = true; main.startLifetime = 10000f;
            main.startSize = .15f;
            main.startSpeed = 0f; main.startColor = Color.white;
            main.maxParticles = snow.Length;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
            var shape = ash.shape; shape.enabled = false;
            var emission = ash.emission; emission.enabled = false;
            const int side = 32;
            ashTexture = new Texture2D(side, side, TextureFormat.RGBA32, true, true)
            { name = "SA-74N soft ash flakes", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var pixels = new Color[side * side];
            for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
            {
                float u = (x + .5f) / side * 2f - 1f, v = (y + .5f) / side * 2f - 1f;
                float r = new Vector2(u, v).magnitude;
                float edge = .78f + .09f * Mathf.Sin(Mathf.Atan2(v, u) * 3f + .7f);
                pixels[y * side + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((edge - r) * 5f));
            }
            ashTexture.SetPixels(pixels); ashTexture.Apply(true, true);
            Material source = SmokeFx.Puff;
            if (source != null)
            {
                ashMaterial = new Material(source) { name = "SA-74N ash", renderQueue = 3100 };
                if (ashMaterial.HasProperty("_BaseMap")) ashMaterial.SetTexture("_BaseMap", ashTexture);
                if (ashMaterial.HasProperty("_MainTex")) ashMaterial.SetTexture("_MainTex", ashTexture);
                var renderer = ash.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = ashMaterial; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                renderer.maxParticleSize = .022f;
                renderer.sortMode = ParticleSystemSortMode.Distance;
            }
            ash.Play();
        }

        private void Snowfall(Camera camera, LevelInfo level)
        {
            if (ash == null || camera == null || Datum.origin == null) return;

            GlobalPosition eye = camera.transform.position.ToGlobalPosition();
            if (eye.y < -1f || falloutBlend < .012f) { ash.SetParticles(snow, 0); return; }
            // Never fall straight down: a minimum drift keeps the ash visibly wind-blown.
            Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 14f) : Vector3.zero;
            if (wind.sqrMagnitude < 9f) wind = new Vector3(3f, 0f, 1.2f);
            float light = level != null ? Mathf.Clamp(level.GetAmbientLight() * 2.5f, .18f, 1f) : 1f;
            float age = 0f;
            foreach (Site site in Sites) age = Mathf.Max(age, Time.time - site.Started);
            int count = 0;

            Matrix4x4 toDatum = Datum.origin.worldToLocalMatrix;
            Vector3 cameraAt = camera.transform.position;
            for (int i = 0; i < snow.Length; i++)
            {
                Vector3 flake = flakes[i];
                float a = flake.x, b = flake.y, c = flake.z;
                bool near = i < 900;
                float width = near ? 60f : 170f, height = near ? 50f : 100f;
                float fall = 1.1f + c * 1.8f;
                Vector3 relative = new Vector3(
                    Mathf.Repeat(a * width + wind.x * age - eye.x, width) - width * .5f,
                    Mathf.Repeat(b * height - fall * age - eye.y, height) - height * .5f + 12f,
                    Mathf.Repeat(c * width + wind.z * age - eye.z, width) - width * .5f);
                float sway = age * .7f + c * 30f;
                relative.x += Mathf.Sin(sway) * 1.8f;
                relative.z += Mathf.Sin(sway * .8f + a * 20f) * 1.2f;

                if (relative.sqrMagnitude < 36f) continue;
                float edge = Mathf.Clamp01((1f - Mathf.Max(Mathf.Abs(relative.x), Mathf.Abs(relative.z)) / (width * .5f)) * 5f);
                float alpha = falloutBlend * edge * (.6f + .4f * b);
                if (alpha < .01f) continue;
                snow[count++] = new ParticleSystem.Particle
                {
                    position = toDatum.MultiplyPoint3x4(cameraAt + relative),
                    startSize = near ? .10f + a * .26f : .34f + a * .5f,
                    startColor = new Color((.40f + c * .1f) * light, (.36f + c * .09f) * light, (.31f + c * .08f) * light, alpha),
                    rotation = a * 360f + age * (b - .5f) * 15f,
                    startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = unchecked((uint)i * 104729u + 74075u)
                };
            }
            ash.SetParticles(snow, count);
            if (ashRenderer == null) ashRenderer = ash.GetComponent<ParticleSystemRenderer>();
            ashRenderer.bounds = new Bounds(cameraAt, Vector3.one * 240f);
        }

        private void Update() => RestoreHaze();

        private void RestoreHaze()
        {
            if (!hazeApplied) return;
            // Undo only our own writes: a value someone else wrote since LateUpdate becomes the next base.
            if (Mathf.Approximately(RenderSettings.fogDensity, writtenFog)) RenderSettings.fogDensity = beforeFog;
            if (SameColor(RenderSettings.fogColor, writtenFogColor)) RenderSettings.fogColor = beforeFogColor;
            if (Mathf.Approximately(RenderSettings.ambientIntensity, writtenAmbient)) RenderSettings.ambientIntensity = beforeAmbient;
            if (hazeSun != null && Mathf.Approximately(hazeSun.intensity, writtenSun)) hazeSun.intensity = beforeSun;
            hazeSun = null;
            hazeApplied = false;
        }

        private static bool SameColor(Color a, Color b) => ((Vector4)a - (Vector4)b).sqrMagnitude < 1e-10f;
        private static float Luminance(Color c) => c.r * .2126f + c.g * .7152f + c.b * .0722f;

        private void AftermathHaze(LevelInfo level)
        {
            beforeFog = RenderSettings.fogDensity;
            if (beforeFog > .02f) return;
            beforeFogColor = RenderSettings.fogColor;
            beforeAmbient = RenderSettings.ambientIntensity;
            hazeSun = level != null ? level.sun : null;
            if (hazeSun != null) beforeSun = hazeSun.intensity;
            // Thick dirty haze (about 5 km to 1/e at full winter), capped at .0005 so you can still fly.
            writtenFog = Mathf.Min(Mathf.Max(.0005f, beforeFog * (1f - winterBlend)), Mathf.Lerp(beforeFog, .0002f, winterBlend) + .00008f * fireBlend);
            RenderSettings.fogDensity = writtenFog;
            // Weather's clouds read fogColor before this runs (order 100 < 2000): keep the fog near theirs so far clouds don't
            // seam against the terrain at the horizon; the red dusk lives in the grade and the sky tint.
            float fogLuminance = Luminance(beforeFogColor);
            Color ashFog = new Color(fogLuminance * .58f, fogLuminance * .50f, fogLuminance * .41f, beforeFogColor.a);
            writtenFogColor = Color.Lerp(beforeFogColor, ashFog, darkBlend * .5f);
            RenderSettings.fogColor = writtenFogColor;
            float ease = 1f - .7f * nightBlend;
            writtenAmbient = beforeAmbient * (1f - (.3f * darkBlend + .15f * fireBlend) * ease);
            RenderSettings.ambientIntensity = writtenAmbient;
            if (hazeSun != null) { writtenSun = beforeSun * (1f - .55f * darkBlend - .25f * fireBlend); hazeSun.intensity = writtenSun; }
            hazeApplied = true;
            if (falloutSkybox != null && RenderSettings.skybox == falloutSkybox)
                for (int i = 0; i < SkyColours.Length; i++)
                {
                    if (!falloutSkybox.HasProperty(SkyColours[i])) continue;
                    Color native = beforeSkyColours[i];
                    float luminance = Luminance(native), skyGlow = Mathf.Max(luminance, .3f);
                    Color dirty = new Color(luminance * .30f, luminance * .26f, luminance * .21f, native.a);
                    Color ember = new Color(.70f * skyGlow, .28f * skyGlow, .09f * skyGlow, native.a);
                    falloutSkybox.SetColor(SkyColours[i], Color.Lerp(Color.Lerp(native, dirty, darkBlend * .95f), ember, fireBlend * .6f));
                }
        }

        private void CreateGeiger()
        {
            crackle = SfxClips.Get("sa74-geiger");
            if (crackle == null) return;
            geiger = dressing.AddComponent<AudioSource>();
            geiger.clip = crackle; geiger.loop = true; geiger.playOnAwake = false; geiger.spatialBlend = 0f;
            geiger.volume = .12f; geiger.priority = 150;
            AudioClip bed = SfxClips.Get("sa74-aftermath");
            if (bed == null) return;
            wasteland = dressing.AddComponent<AudioSource>();
            wasteland.clip = bed; wasteland.loop = true; wasteland.playOnAwake = false; wasteland.spatialBlend = 0f;
            wasteland.volume = 0f; wasteland.priority = 140;
        }

        private void LateUpdate()
        {
            if (!Active) return;
            if (!Application.isBatchMode) Sa74PowerCut.Tick();
            CaptureWinter();
            Winter(NetworkSceneSingleton<LevelInfo>.i);
            if (Application.isBatchMode) return;
            EnsureDressing();
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameras != null ? cameras.mainCamera : null;
            if (camera == null) camera = Camera.main;
            bool nv = GameAccess.TryGetNightVisionState(out _, out bool night) && night;
            if (volume != null) volume.enabled = !nv;
            float nearest = float.MaxValue, illumination = 0f, ember = 0f;
            Vector3 source = Vector3.zero, emberSource = Vector3.zero;
            flashExposure = thermalPulse = fireBlend = 0f;
            foreach (Site site in Sites)
            {
                float age = Mathf.Max(0f, Time.time - site.Started);
                float pulse = Sa74Flash.Pulse(age);
                thermalPulse = Mathf.Max(thermalPulse, pulse);
                float fire = Sa74Flash.Firestorm(age);
                fireBlend = Mathf.Max(fireBlend, fire);
                if (camera == null) continue;
                Vector3 from = site.Position.ToLocalPosition() + Vector3.up * 500f;
                Vector3 toward = from - camera.transform.position;
                float distance = toward.magnitude;
                nearest = Mathf.Min(nearest, distance);
                float range = Sa74Flash.Range(distance);
                float light = pulse * range;
                if (light > illumination) { illumination = light; source = from; }
                // The burning ground lights the underside of the ash from the site's direction.
                float glow = fire * Sa74Flash.Range(distance * .4f) * .35f;
                if (glow > ember) { ember = glow; emberSource = from; }
                float glare = light * Sa74Flash.Facing(Vector3.Dot(camera.transform.forward, toward.normalized));
                flashExposure = Mathf.Max(flashExposure, glare * Sa74Flash.GlareGain(age));
            }
            winterBlend = WinterStrength();
            float oldest = 0f;
            foreach (Site site in Sites) oldest = Mathf.Max(oldest, Time.time - site.Started);
            falloutBlend = Sa74Flash.Fallout(oldest);
            darkBlend = Mathf.Max(.55f * falloutBlend, winterBlend);
            wastelandLevel = Mathf.Max(Mathf.SmoothStep(0f, 1f, (oldest - 12f) / 40f), darkBlend);

            radiationStrength = Mathf.Pow(Mathf.Clamp01(1f - nearest / ShockRadius), 2f);
            LevelInfo levelNow = NetworkSceneSingleton<LevelInfo>.i;
            Light sunNow = levelNow != null ? levelNow.sun : null;
            nightBlend = sunNow != null ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.08f, .15f, -sunNow.transform.forward.y)) : 0f;
            AftermathHaze(levelNow);
            Snowfall(camera, levelNow);
            if (grade != null)
            {
                grade.postExposure.Override(flashExposure + AtmosphereExposure);

                // Grey-brown ash winter, overlaid early by a red-orange firestorm dusk.
                Color filter = Color.Lerp(Color.white, new Color(.80f, .76f, .66f), darkBlend);
                grade.colorFilter.Override(Color.Lerp(filter, new Color(1f, .60f, .36f), fireBlend * .8f));
                grade.contrast.Override((18f * darkBlend + 10f * fireBlend) * (1f - .6f * nightBlend));
                grade.saturation.Override(-55f * darkBlend + 12f * fireBlend * (1f - darkBlend));
                balance.temperature.Override(-12f * darkBlend + 40f * fireBlend); balance.tint.Override(-10f * darkBlend + 8f * fireBlend);

                radiationGrainBase = .05f * radiationStrength;
                radiationGrain.intensity.Override(radiationGrainBase + .03f * darkBlend);
                radiationVignette.intensity.Override((.32f * darkBlend + .14f * fireBlend) * (1f - .5f * nightBlend) + .10f * radiationStrength);
                bloom.active = illumination > .008f;
                bloom.intensity.Override(illumination * (thermalPulse > .5f ? 4f : 1.5f));
            }
            if (flashLight != null)
            {
                bool flash = illumination > .008f, glowing = !flash && ember > .008f;
                Vector3 lightSource = flash ? source : emberSource;
                flashLight.enabled = flash || glowing;
                flashLight.intensity = flash ? illumination * 9f : ember * 2.5f;
                flashLight.color = flash ? new Color(1f, .91f, .73f) : new Color(1f, .42f, .16f);
                if (camera != null && (flash || glowing) && (camera.transform.position - lightSource).sqrMagnitude > .001f)
                    flashLight.transform.rotation = Quaternion.LookRotation(camera.transform.position - lightSource);
            }
            if (geiger != null)
            {
                if (SoundManager.i != null) geiger.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                geiger.volume = .015f + .27f * radiationStrength;
                geiger.pitch = .9f + .4f * radiationStrength;
                if (radiationStrength > .005f)
                {
                    if (!geiger.isPlaying && geiger.outputAudioMixerGroup != null && FxVoiceBus.TryStartLoop("sa74-geiger")) geiger.Play();
                }
                else if (geiger.isPlaying) { geiger.Stop(); FxVoiceBus.EndLoop("sa74-geiger"); }
            }
            if (wasteland != null)
            {
                if (SoundManager.i != null) wasteland.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                wasteland.volume = .34f * wastelandLevel;
                if (wastelandLevel > .01f)
                {
                    if (!wasteland.isPlaying && wasteland.outputAudioMixerGroup != null && FxVoiceBus.TryStartLoop("sa74-aftermath")) wasteland.Play();
                }
                else if (wasteland.isPlaying) { wasteland.Stop(); FxVoiceBus.EndLoop("sa74-aftermath"); }
            }
        }

        public void ResetForScene() { Clear(); unchecked { Epoch++; } }
        internal void Clear()
        {
            Sa74Destruction.Reset();
            Sa74PowerCut.Reset();
            BoscaliSummer.Core.Contracts.RadioAftermath.Reset();
            NuclearAftermath.Reset();
            Sa74NativeGround.Reset();
            terrain.Clear();
            if (winterCaptured && winterLevel != null) { winterLevel.conditions = beforeConditions; winterLevel.cloudHeight = beforeCloudHeight; }
            RestoreHaze();
            if (falloutSkybox != null)
            {
                if (RenderSettings.skybox == falloutSkybox) RenderSettings.skybox = beforeSkybox;
                UnityEngine.Object.Destroy(falloutSkybox);
            }
            beforeSkybox = falloutSkybox = null;
            winterCaptured = false; winterLevel = null;
            foreach (GameObject blast in blasts) if (blast != null) UnityEngine.Object.Destroy(blast);
            blasts.Clear();
            if (dressing != null) UnityEngine.Object.Destroy(dressing);
            if (ashRoot != null) UnityEngine.Object.Destroy(ashRoot);
            if (profile != null) { foreach (VolumeComponent component in profile.components) UnityEngine.Object.Destroy(component); UnityEngine.Object.Destroy(profile); }
            if (ashMaterial != null) UnityEngine.Object.Destroy(ashMaterial);
            if (ashTexture != null) UnityEngine.Object.Destroy(ashTexture);
            FxVoiceBus.EndLoop("sa74-geiger"); FxVoiceBus.EndLoop("sa74-aftermath");
            dressing = ashRoot = null; profile = null; volume = null; grade = null; balance = null; bloom = null; radiationGrain = null; radiationVignette = null; radiationGrainBase = 0f; flashLight = null;
            ash = null; ashRenderer = null; ashMaterial = null; ashTexture = null; geiger = null; crackle = null; wasteland = null; wastelandLevel = 0f;
            flashExposure = thermalPulse = winterBlend = falloutBlend = darkBlend = fireBlend = radiationStrength = 0f;
            Sites.Clear(); Events = 0;
            lastReceivedId = 0;
        }
        private void OnDestroy() { Clear(); if (Instance == this) Instance = null; }
    }

    internal sealed class Sa74BlastTag : MonoBehaviour { internal uint SiteId; }

    [HarmonyPatch(typeof(Shockwave), "Start")]
    internal static class Sa74BlastTargetsPatch
    {
        private sealed class StartState { internal Collider[] Buffer; internal float Yield, Power, Radius; }
        private static void Prefix(Shockwave __instance, ref Collider[] ___colliderBuffer, ref float ___yieldKilotons, ref StartState __state)
        {
            if (__instance.GetComponentInParent<Sa74BlastTag>() == null) return;
            float radius = Sa74Fallout.ShockRadius;
            __state = new StartState { Buffer = ___colliderBuffer, Yield = ___yieldKilotons,
                Power = Mathf.Pow(___yieldKilotons * 1e6f, .3333f), Radius = radius };
            ___yieldKilotons = Sa74BlastShape.InitializationYield(radius);

            Collider[] targets = Physics.OverlapSphere(__instance.transform.position, radius * 2f);
            ___colliderBuffer = targets.Length > __state.Buffer.Length ? targets : __state.Buffer;
        }
        private static void Postfix(StartState __state, ref float ___yieldKilotons, ref float ___blastPower,
            ref float ___blastRadius, ref float ___blastPropagation)
        {
            if (__state == null) return;

            ___yieldKilotons = __state.Yield; ___blastPower = __state.Power;
            ___blastRadius = __state.Radius; ___blastPropagation = Sa74BlastShape.InitialRadius;
        }
        private static Exception Finalizer(Shockwave __instance, Exception __exception, StartState __state)
        {
            if (__state != null)
            {
                Shockwave.colliderBuffer = __state.Buffer;
                __instance.yieldKilotons = __state.Yield;
                if (__exception != null) __instance.enabled = false;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Shockwave), "Update")]
    internal static class Sa74PressureTimingPatch
    {
        private static void Prefix(Shockwave __instance, float ___yieldKilotons, float ___blastTime, ref float ___blastPropagation)
        {
            if (___yieldKilotons != Sa74Fallout.YieldKilotons || __instance.GetComponentInParent<Sa74BlastTag>() == null) return;

            ___blastPropagation = Sa74BlastShape.FrontRadius(___blastTime + Time.deltaTime, float.MaxValue) - 340f * Time.deltaTime;
        }
    }

    [HarmonyPatch(typeof(LevelInfo), "UpdateVisuals")]
    internal static class Sa74WinterPatch
    {
        private static void Prefix(LevelInfo __instance) => Sa74Fallout.Winter(__instance);
    }
[DefaultExecutionOrder(10000)]

    internal sealed class Sa74MoonCookieLift : MonoBehaviour
    {
        private Light own;
        private void Awake() => own = GetComponent<Light>();
        private void LateUpdate()
        {
            Light moon = LevelInfo.i != null ? LevelInfo.i.moon : null;
            if (own != null && own.enabled && moon != null && moon.cookie != null) moon.cookie = null;
        }
    }
}
