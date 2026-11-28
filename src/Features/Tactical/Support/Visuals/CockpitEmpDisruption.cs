using System.Collections;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class CockpitEmpDisruption : MonoBehaviour
    {
        private const string VoiceId = "cockpit-emp";
        private const float E1Window = 0.3f;
        private const float E2Window = 2.6f;
        private static AudioClip staticAudioClip;

        public static void TriggerForPlayer(Aircraft aircraft, float severity)
        {
            if (aircraft == null || GameManager.IsHeadless) return;

            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.Aircraft != aircraft) return;

            var disruption = aircraft.gameObject.GetComponent<CockpitEmpDisruption>();
            if (disruption == null) disruption = aircraft.gameObject.AddComponent<CockpitEmpDisruption>();
            disruption.Disrupt(severity);
        }

        public static void CheckLocalDisruption(Vector3 burstPoint, float radius, FactionHQ owner = null)
        {
            if (GameManager.IsHeadless) return;
            if (GameManager.GetLocalPlayer<Player>(out Player localPlayer) && localPlayer != null && localPlayer.Aircraft != null)
            {
                if (owner != null && localPlayer.HQ == owner) return;
                Vector3 delta = localPlayer.Aircraft.transform.position - burstPoint;
                float dist = new Vector2(delta.x, delta.z).magnitude;
                if (dist <= radius && localPlayer.Aircraft.transform.position.y <= Datum.LocalSeaY + 25000f)
                    TriggerForPlayer(localPlayer.Aircraft, Mathf.Lerp(0.5f, 1.5f, Runtime.SupportEffectPolicy.EmpField(delta.x, delta.z, radius)));
            }
        }

        private float endTime;
        private float disruptionDuration;
        private float currentSeverity;
        private AudioSource staticSource;
        private bool loopActive;
        private Light cockpitSparkLight;
        private VirtualMFD virtualMfd;
        private Coroutine disruptionRoutine;

        private void Disrupt(float severity)
        {
            if (disruptionRoutine != null) return;
            currentSeverity = severity;
            disruptionDuration = Mathf.Clamp(severity * 5.5f, 4f, 10f);
            endTime = Time.time + disruptionDuration;
            BoscaliSummer.Core.Game.VisorEvents.EmpUntil = endTime;
            virtualMfd = GetComponentInChildren<VirtualMFD>();

            EnsureAudio();

            if (cockpitSparkLight == null)
            {
                var sparkObj = new GameObject("CockpitSparkLight");
                sparkObj.transform.SetParent(transform, false);
                sparkObj.transform.localPosition = new Vector3(0f, 0.45f, 0.7f);
                cockpitSparkLight = sparkObj.AddComponent<Light>();
                cockpitSparkLight.type = LightType.Point;
                cockpitSparkLight.color = new Color(0.6f, 0.85f, 1.0f);
                cockpitSparkLight.range = 3.5f;
                cockpitSparkLight.intensity = 0f;
                cockpitSparkLight.shadows = LightShadows.None;
            }

            if (staticSource == null)
            {
                staticSource = gameObject.AddComponent<AudioSource>();
                staticSource.clip = staticAudioClip;
                staticSource.spatialBlend = 0f;
                staticSource.playOnAwake = false;
                staticSource.volume = 0.85f;
                staticSource.loop = true;
            }

            var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (staticAudioClip != null && mixer != null && !staticSource.isPlaying && FxVoiceBus.TryStartLoop(VoiceId))
            {
                staticSource.outputAudioMixerGroup = mixer;
                loopActive = true;
                staticSource.Play();
            }

            var csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null)
            {
                csm.ShakeCamera(0.9f * severity, 1.8f * severity);
            }

            if (disruptionRoutine == null)
            {
                disruptionRoutine = StartCoroutine(DisruptionRoutine());
            }
        }

        private IEnumerator DisruptionRoutine()
        {
            float mfdGlitchTimer = 0.1f;
            var csm = SceneSingleton<CameraStateManager>.i;
            Image blackout = csm != null ? csm.GetBlackoutImage() : null;
            Color originalBlackout = blackout != null ? blackout.color : Color.clear;

            try
            {
                while (Time.time < endTime)
                {
                    float remaining = endTime - Time.time;
                    float elapsed = disruptionDuration - remaining;
                    float decay = Mathf.Clamp01(remaining / disruptionDuration);
                    float prompt = Mathf.Clamp01(1f - elapsed / E1Window);
                    float intermediate = elapsed < E2Window
                        ? Mathf.Clamp01(1f - (elapsed - E1Window) / (E2Window - E1Window))
                        : 0f;
                    float late = Mathf.Clamp01(1f - (elapsed - E2Window) /
                        Mathf.Max(0.1f, disruptionDuration - E2Window));

                    if (blackout != null)
                    {
                        float flicker = 0.5f + Mathf.Sin(Time.time * 50f) * 0.5f;
                        float pulse = prompt * 0.55f + intermediate * 0.3f * flicker + late * 0.08f;
                        blackout.color = new Color(0.25f, 0.65f, 1f, pulse);
                    }

                    var combatHud = SceneSingleton<CombatHUD>.i;
                    if (combatHud != null)
                    {
                        float strength = currentSeverity * (prompt * 5f + intermediate * 2.6f + late * 0.8f);
                        combatHud.jamAccumulation = Mathf.Max(combatHud.jamAccumulation, strength);
                    }

                    if (elapsed < E2Window && virtualMfd != null)
                    {
                        mfdGlitchTimer -= Time.deltaTime;
                        if (mfdGlitchTimer <= 0f)
                        {
                            mfdGlitchTimer = UnityEngine.Random.Range(0.08f, 0.28f);
                            bool screenPowerOff = UnityEngine.Random.value > 0.4f;
                            if (virtualMfd.gameObject.activeSelf == screenPowerOff)
                            {
                                virtualMfd.gameObject.SetActive(!screenPowerOff);
                            }
                        }
                    }
                    else if (virtualMfd != null && !virtualMfd.gameObject.activeSelf)
                    {
                        virtualMfd.gameObject.SetActive(true);
                    }

                    if (cockpitSparkLight != null)
                    {
                        float sparkChance = prompt > 0f ? 0.2f : intermediate > 0.3f ? 0.55f : 0.8f;
                        if (elapsed < E2Window + 1.5f && UnityEngine.Random.value > sparkChance)
                        {
                            cockpitSparkLight.enabled = true;
                            cockpitSparkLight.intensity = UnityEngine.Random.Range(1.8f, 5.0f) *
                                (0.4f + 0.6f * decay);
                        }
                        else
                        {
                            cockpitSparkLight.enabled = false;
                        }
                    }

                    if (csm != null)
                    {
                        float jitter = prompt * 0.9f + intermediate * 0.35f + late * 0.08f;
                        if (jitter > 0.02f)
                        {
                            csm.ShakeCamera(jitter * currentSeverity, jitter * 1.4f * currentSeverity);
                        }
                    }

                    if (staticSource != null)
                    {
                        staticSource.volume = 0.85f * (0.35f + 0.65f * Mathf.Max(prompt, intermediate));
                    }

                    yield return null;
                }
            }
            finally
            {
                if (blackout != null)
                {
                    blackout.color = originalBlackout;
                }

                if (virtualMfd != null && !virtualMfd.gameObject.activeSelf)
                {
                    virtualMfd.gameObject.SetActive(true);
                }
            }

            StopAudio();

            if (cockpitSparkLight != null)
            {
                cockpitSparkLight.enabled = false;
            }
            disruptionRoutine = null;
        }

        private static void EnsureAudio()
        {
            if (staticAudioClip == null) staticAudioClip = SfxClips.Get("emp-cockpit-static");
        }

        private void StopAudio()
        {
            if (staticSource != null) staticSource.Stop();
            if (loopActive) FxVoiceBus.EndLoop(VoiceId);
            loopActive = false;
        }

        private void OnDisable() => StopAudio();

        private void OnDestroy()
        {
            StopAudio();
            if (cockpitSparkLight != null) Destroy(cockpitSparkLight.gameObject);
        }
    }
}
