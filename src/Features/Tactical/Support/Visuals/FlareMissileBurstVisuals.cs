using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class FlareMissileBurstVisuals : MonoBehaviour
    {
        private const int DeduplicationLimit = 16;
        private const int MaximumLiveBarrages = 2;
        private const int MaximumIrRegistrations = 256;
        private static readonly List<(Vector3 Position, float Time)> RecentBarrages =
            new List<(Vector3 Position, float Time)>(DeduplicationLimit);
        private static readonly List<FlareMissileBurstVisuals> Live =
            new List<FlareMissileBurstVisuals>(MaximumLiveBarrages);

        private readonly List<(Aircraft Aircraft, IRSource Source)> irRegistrations =
            new List<(Aircraft Aircraft, IRSource Source)>(64);

        private FlareTrailFx fx;
        private static GameObject cachedFlarePrefab;
        private static bool hasSearchedPrefab;
        private static AudioClip burstAudioClip;

        private static readonly FieldInfo SeekerIrTargetField = AccessTools.Field(typeof(IRSeeker), "IRTarget");
        private static readonly FieldInfo SeekerDazzleField = AccessTools.Field(typeof(IRSeeker), "dazzleAmount");
        private static readonly MethodInfo SeekerLoseLockMethod = AccessTools.Method(typeof(IRSeeker), "LoseLock");
        private static readonly FieldInfo MissileTargetField = AccessTools.Field(typeof(Missile), "target");
        private static readonly FieldInfo FlareIrField = AccessTools.Field(typeof(IRFlare), "IR");
        private static readonly FieldInfo FlareVelocityField = AccessTools.Field(typeof(IRFlare), "velocity");
        private static readonly FieldInfo FlareBurnTimeField = AccessTools.Field(typeof(IRFlare), "burnTime");
        private static readonly FieldInfo FlareDragField = AccessTools.Field(typeof(IRFlare), "drag");
        private static readonly FieldInfo FlareGravityField = AccessTools.Field(typeof(IRFlare), "gravityVector");

        public static void TriggerBarrage(Vector3 impactPoint, float radius = 4000f, float duration = 15f, int initialFlares = 36,
            FactionHQ owner = null)
        {
            float now = Time.time;

            for (int i = RecentBarrages.Count - 1; i >= 0; i--)
            {
                if (now - RecentBarrages[i].Time > 3.0f)
                {
                    RecentBarrages.RemoveAt(i);
                }
                else if (Vector3.Distance(RecentBarrages[i].Position, impactPoint) < 400f)
                {
                    return;
                }
            }

            if (RecentBarrages.Count >= DeduplicationLimit)
            {
                RecentBarrages.RemoveAt(0);
            }
            RecentBarrages.Add((impactPoint, now));

            if (GameManager.IsHeadless)
            {
                MisguideVicinity(impactPoint, radius, null, owner);
                return;
            }

            var barrageObj = new GameObject("FlareBarrage_" + Time.frameCount);
            barrageObj.transform.position = impactPoint;
            if (Datum.origin != null)
            {
                barrageObj.transform.SetParent(Datum.origin.transform, true);
            }

            var barrage = barrageObj.AddComponent<FlareMissileBurstVisuals>();
            if (Live.Count >= MaximumLiveBarrages)
            {
                FlareMissileBurstVisuals oldest = Live[0];
                Live.RemoveAt(0);
                if (oldest != null) Destroy(oldest.gameObject);
            }
            Live.Add(barrage);
            barrage.StartCoroutine(barrage.BarrageRoutine(impactPoint, radius, duration, initialFlares, owner));
        }

        public static void Reset()
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                FlareMissileBurstVisuals live = Live[i];
                if (live == null) continue;
                live.UnregisterFlareIr();
                Destroy(live.gameObject);
            }
            Live.Clear();
            RecentBarrages.Clear();
        }

        private void OnDestroy()
        {
            if (fx != null) fx.Finish();
            UnregisterFlareIr();
            Live.Remove(this);
        }

        private IEnumerator BarrageRoutine(Vector3 impactPoint, float radius, float duration, int initialFlares, FactionHQ owner)
        {
            EnsureAudio();
            fx = FlareFx.Begin(impactPoint);
            GameObject flarePrefab = ResolveFlarePrefab();
            float endTime = Time.time + duration;
            var activeSources = new List<IRSource>(64);

            var lightObj = new GameObject("ImpactFlashLight");
            lightObj.transform.SetParent(transform, false);
            lightObj.transform.position = impactPoint + Vector3.up * 8f;

            Light flashLight = lightObj.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.color = new Color(1f, 0.94f, 0.82f);
            flashLight.range = 1800f;
            flashLight.intensity = 180f;
            flashLight.shadows = LightShadows.None;
            StartCoroutine(FlashDecayRoutine(flashLight));

            if (GameAssets.i != null && GameAssets.i.sonicBoom != null)
            {
                var snapSource = gameObject.AddComponent<AudioSource>();
                snapSource.clip = GameAssets.i.sonicBoom;
                snapSource.spatialBlend = 1f;
                snapSource.minDistance = 300f;
                snapSource.maxDistance = 15000f;
                snapSource.rolloffMode = AudioRolloffMode.Logarithmic;
                snapSource.volume = 1f;
                snapSource.pitch = UnityEngine.Random.Range(1.1f, 1.25f);
                snapSource.playOnAwake = false;
                CineFx.Play(snapSource);
            }

            if (burstAudioClip != null)
            {
                if (SceneSingleton<ExplosionAudioManager>.i != null && FxVoiceBus.TryOneShot(burstAudioClip.length))
                {
                    var boomObj = new GameObject("BurstAudioBoom");
                    boomObj.transform.position = impactPoint;
                    boomObj.transform.SetParent(transform, false);
                    var boomSrc = boomObj.AddComponent<AudioSource>();
                    boomSrc.clip = burstAudioClip;
                    boomSrc.playOnAwake = false;
                    if (SoundManager.i != null) boomSrc.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                    boomSrc.spatialBlend = 1f;
                    boomSrc.minDistance = 300f;
                    boomSrc.maxDistance = 18000f;
                    var filter = boomObj.AddComponent<AudioLowPassFilter>();
                    SceneSingleton<ExplosionAudioManager>.i.AddExplosionAudio(boomSrc, filter, 0.25f);
                }
            }

            AudioSource waveAudioSource = gameObject.AddComponent<AudioSource>();
            waveAudioSource.spatialBlend = 1f;
            waveAudioSource.minDistance = 200f;
            waveAudioSource.maxDistance = 12000f;
            waveAudioSource.playOnAwake = false;
            if (SoundManager.i != null) waveAudioSource.outputAudioMixerGroup = SoundManager.i.EffectsMixer;

            Aircraft targetAircraft = FindCandidateAircraft(impactPoint);
            SpawnFlares(impactPoint, radius, flarePrefab, targetAircraft, initialFlares, 45f, 115f, activeSources);

            float nextWaveTime = Time.time + 1.25f;
            float nextMisguideTime = 0f;

            while (Time.time < endTime)
            {
                if (Time.time >= nextWaveTime)
                {
                    nextWaveTime = Time.time + 1.25f;

                    if (burstAudioClip != null && waveAudioSource != null)
                    {
                        waveAudioSource.pitch = UnityEngine.Random.Range(0.92f, 1.12f);
                        if (waveAudioSource.outputAudioMixerGroup != null && FxVoiceBus.TryOneShot(burstAudioClip.length / waveAudioSource.pitch))
                            waveAudioSource.PlayOneShot(burstAudioClip, 0.85f);
                    }

                    int waveCount = UnityEngine.Random.Range(4, 7);
                    SpawnFlares(impactPoint, radius, flarePrefab, targetAircraft, waveCount, 55f, 95f, activeSources);
                }

                for (int s = activeSources.Count - 1; s >= 0; s--)
                {
                    if (activeSources[s] == null || activeSources[s].transform == null)
                    {
                        activeSources.RemoveAt(s);
                    }
                }

                if (Time.time >= nextMisguideTime)
                {
                    nextMisguideTime = Time.time + 0.1f;
                    MisguideVicinity(impactPoint, radius, activeSources, owner);
                }

                yield return null;
            }

            float residualEndTime = Time.time + 8.0f;
            while (Time.time < residualEndTime)
            {
                for (int s = activeSources.Count - 1; s >= 0; s--)
                {
                    if (activeSources[s] == null || activeSources[s].transform == null)
                    {
                        activeSources.RemoveAt(s);
                    }
                }

                if (activeSources.Count > 0)
                {
                    MisguideVicinity(impactPoint, radius, activeSources, owner);
                }

                yield return new WaitForSeconds(0.1f);
            }

            if (fx != null) fx.Finish();
            Destroy(gameObject, 5f);
        }

        private IEnumerator FlashDecayRoutine(Light flashLight)
        {
            float elapsed = 0f;
            float duration = 0.4f;
            float initialIntensity = flashLight != null ? flashLight.intensity : 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float decay = Mathf.Clamp01(1f - (elapsed / duration));
                if (flashLight != null)
                {
                    flashLight.intensity = initialIntensity * Mathf.Pow(decay, 2.2f);
                }
                yield return null;
            }

            if (flashLight != null)
            {
                Destroy(flashLight.gameObject);
            }
        }

        private void SpawnFlares(
            Vector3 originPoint,
            float radius,
            GameObject flarePrefab,
            Aircraft candidateAircraft,
            int count,
            float minSpeed,
            float maxSpeed,
            List<IRSource> activeSources)
        {
            Transform originParent = Datum.origin != null ? Datum.origin.transform : null;

            for (int i = 0; i < count; i++)
            {
                Vector3 spherical = UnityEngine.Random.onUnitSphere;
                spherical.y = Mathf.Abs(spherical.y) * 0.85f + 0.35f;
                Vector3 dir = spherical.normalized;

                float speed = UnityEngine.Random.Range(minSpeed, maxSpeed);
                Vector3 launchVel = dir * speed;
                Vector3 spawnPos = originPoint + Vector3.up * UnityEngine.Random.Range(2f, 18f) +
                                   new Vector3(UnityEngine.Random.Range(-5f, 5f), 0f, UnityEngine.Random.Range(-5f, 5f));
                Quaternion rot = Quaternion.LookRotation(dir);

                if (flarePrefab != null)
                {
                    GameObject flareObj = UnityEngine.Object.Instantiate(flarePrefab, spawnPos, rot, originParent);
                    if (flareObj == null) continue;

                    if (fx != null) fx.Track(flareObj.transform, 12.5f);
                    var irFlare = flareObj.GetComponent<IRFlare>();
                    if (irFlare != null)
                    {
                        if (candidateAircraft != null)
                        {
                            irFlare.LaunchFlare(candidateAircraft, flareObj.transform, launchVel);
                        }
                        else
                        {
                            var irSource = new IRSource(flareObj.transform, 4.5f, true);
                            FlareIrField?.SetValue(irFlare, irSource);
                            FlareVelocityField?.SetValue(irFlare, launchVel);
                            FlareBurnTimeField?.SetValue(irFlare, UnityEngine.Random.Range(8.5f, 12.5f));
                            FlareDragField?.SetValue(irFlare, 0.0085f);
                            FlareGravityField?.SetValue(irFlare, Physics.gravity * 0.38f);
                        }

                        FlareBurnTimeField?.SetValue(irFlare, UnityEngine.Random.Range(8.5f, 12.5f));

                        if (FlareIrField?.GetValue(irFlare) is IRSource ir && ir != null)
                        {
                            activeSources.Add(ir);
                            RegisterFlareIr(originPoint, radius, ir, candidateAircraft);
                        }
                    }
                }
                else
                {
                    var flareObj = new GameObject("ProceduralFlare_" + Time.frameCount + "_" + i);
                    flareObj.transform.position = spawnPos;
                    if (originParent != null) flareObj.transform.SetParent(originParent, true);

                    if (fx != null) fx.Track(flareObj.transform, 12.5f);
                    var light = flareObj.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.85f, 0.4f);
                    light.range = 65f;
                    light.intensity = 18f;

                    var irSource = new IRSource(flareObj.transform, 5.0f, true);
                    activeSources.Add(irSource);
                    RegisterFlareIr(originPoint, radius, irSource, null);

                    var runner = flareObj.AddComponent<ProceduralFlareRunner>();
                    runner.Initialize(launchVel, UnityEngine.Random.Range(8.5f, 12.5f), light);
                }
            }
        }

        private static void MisguideVicinity(Vector3 impactPoint, float radius, List<IRSource> flareSources, FactionHQ owner)
        {
            float radiusSquared = radius * radius;
            var allUnits = UnitRegistry.allUnits;
            if (allUnits == null) return;

            for (int i = 0; i < allUnits.Count; i++)
            {
                Unit unit = allUnits[i];
                if (unit == null || unit.disabled) continue;

                if (unit is Missile missile)
                {
                    if (owner != null && missile.NetworkHQ == owner) continue;
                    float missileDistSq = (missile.transform.position - impactPoint).sqrMagnitude;
                    bool targetInRange = false;

                    Unit targetUnit = MissileTargetField?.GetValue(missile) as Unit;
                    if (targetUnit != null)
                    {
                        targetInRange = (targetUnit.transform.position - impactPoint).sqrMagnitude <= radiusSquared;
                    }

                    if (missileDistSq <= radiusSquared || targetInRange)
                    {
                        MisguideMissile(missile, impactPoint, flareSources);
                    }
                }
            }
        }

        private void RegisterFlareIr(
            Vector3 originPoint, float radius, IRSource source, Aircraft alreadyRegistered)
        {
            if (source == null) return;
            var allAircraft = UnitRegistry.allAircraft;
            if (allAircraft == null) return;
            float radiusSquared = radius * radius;
            for (int i = 0; i < allAircraft.Count; i++)
            {
                Aircraft ac = allAircraft[i];
                if (ac == null || ac.disabled || ac == alreadyRegistered) continue;
                if ((ac.transform.position - originPoint).sqrMagnitude > radiusSquared) continue;
                ac.AddIRSource(source);
                if (irRegistrations.Count < MaximumIrRegistrations)
                    irRegistrations.Add((ac, source));
            }
        }

        private void UnregisterFlareIr()
        {
            for (int i = 0; i < irRegistrations.Count; i++)
            {
                Aircraft ac = irRegistrations[i].Aircraft;
                IRSource source = irRegistrations[i].Source;
                if (ac != null && source != null)
                    ac.RemoveIRSource(source);
            }
            irRegistrations.Clear();
        }

        private static void MisguideMissile(Missile missile, Vector3 impactPoint, List<IRSource> flareSources)
        {
            if (missile == null || missile.disabled) return;

            var seeker = missile.GetComponentInChildren<IRSeeker>();
            if (seeker != null)
            {
                SeekerLoseLockMethod?.Invoke(seeker, null);

                SeekerDazzleField?.SetValue(seeker, 1500f);

                if (flareSources != null && flareSources.Count > 0)
                {
                    IRSource decoy = flareSources[UnityEngine.Random.Range(0, flareSources.Count)];
                    SeekerIrTargetField?.SetValue(seeker, decoy);

                    if (decoy != null && decoy.transform != null)
                    {
                        missile.SetAimpoint(
                            decoy.transform.position.ToGlobalPosition(),
                            UnityEngine.Random.insideUnitSphere * 80f);
                        return;
                    }
                }

                Vector3 spoofAim = impactPoint + Vector3.up * 150f + UnityEngine.Random.insideUnitSphere * 250f;
                missile.SetAimpoint(spoofAim.ToGlobalPosition(), UnityEngine.Random.insideUnitSphere * 120f);
            }
        }

        private static Aircraft FindCandidateAircraft(Vector3 impactPoint)
        {
            if (GameManager.GetLocalPlayer<Player>(out Player player) && player != null && player.Aircraft != null)
            {
                return player.Aircraft;
            }

            var allAircraft = UnitRegistry.allAircraft;
            if (allAircraft != null && allAircraft.Count > 0)
            {
                Aircraft closest = null;
                float minDistance = float.MaxValue;
                for (int i = 0; i < allAircraft.Count; i++)
                {
                    Aircraft ac = allAircraft[i];
                    if (ac == null || ac.disabled) continue;

                    float d = Vector3.Distance(ac.transform.position, impactPoint);
                    if (d < minDistance)
                    {
                        minDistance = d;
                        closest = ac;
                    }
                }
                if (closest != null) return closest;
            }

            return null;
        }

        private static GameObject ResolveFlarePrefab()
        {
            if (cachedFlarePrefab != null) return cachedFlarePrefab;
            if ((object)cachedFlarePrefab != null) { cachedFlarePrefab = null; hasSearchedPrefab = false; }
            if (hasSearchedPrefab) return null;
            hasSearchedPrefab = true;

            FieldInfo flarePrefabField = AccessTools.Field(typeof(FlareEjector), "flarePrefab");

            if (Encyclopedia.i != null && Encyclopedia.i.aircraft != null)
            {
                for (int i = 0; i < Encyclopedia.i.aircraft.Count; i++)
                {
                    var acDef = Encyclopedia.i.aircraft[i];
                    if (acDef == null || acDef.unitPrefab == null) continue;

                    var ejector = acDef.unitPrefab.GetComponentInChildren<FlareEjector>(true);
                    if (ejector != null)
                    {
                        cachedFlarePrefab = flarePrefabField?.GetValue(ejector) as GameObject;
                        if (cachedFlarePrefab != null)
                        {
                            return cachedFlarePrefab;
                        }
                    }
                }
            }

            var allEjectors = Resources.FindObjectsOfTypeAll<FlareEjector>();
            if (allEjectors != null)
            {
                for (int i = 0; i < allEjectors.Length; i++)
                {
                    if (allEjectors[i] != null)
                    {
                        cachedFlarePrefab = flarePrefabField?.GetValue(allEjectors[i]) as GameObject;
                        if (cachedFlarePrefab != null) return cachedFlarePrefab;
                    }
                }
            }

            return null;
        }

        private static void EnsureAudio()
        {
            if (burstAudioClip == null) burstAudioClip = SfxClips.Get("flare-burst-pop");
        }
    }

    internal sealed class ProceduralFlareRunner : MonoBehaviour
    {
        private Vector3 velocity;
        private float remainingBurnTime;
        private Light flareLight;

        public void Initialize(Vector3 initialVelocity, float burnDuration, Light light)
        {
            velocity = initialVelocity;
            remainingBurnTime = burnDuration;
            flareLight = light;
        }

        private void Update()
        {
            transform.position += velocity * Time.deltaTime;
            velocity += Physics.gravity * 0.38f * Time.deltaTime;
            velocity *= Mathf.Clamp01(1f - (0.009f * Time.deltaTime));

            remainingBurnTime -= Time.deltaTime;
            if (flareLight != null)
            {
                flareLight.intensity = UnityEngine.Random.Range(14f, 22f);
            }

            if (remainingBurnTime <= 0f)
            {
                Destroy(gameObject);
            }
        }
    }
}
