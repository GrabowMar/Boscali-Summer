using System;
using System.Linq;
using BoscaliSummer.Core.Fx;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarPlumes : MonoBehaviour
    {
        [SerializeField] private MeshRenderer[] jets;
        [SerializeField] private AudioSource roar;
        private MaterialPropertyBlock tint;
        // The inactive template owns the shared GPU assets. Its spawned copies own only their property blocks.
        private Mesh templateMesh;
        private Texture2D templateTexture;
        private Material templateMaterial;
        private bool lit;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColor = Shader.PropertyToID("_Color");

        internal static void Install(Transform art, Aircraft aircraft)
        {
            if (GameManager.IsHeadless) return;
            var fx = art.gameObject.AddComponent<NightjarPlumes>();
            fx.templateMesh = NightjarJetMesh.Build();
            fx.templateTexture = NightjarJetMesh.Texture();
            fx.templateMaterial = new Material(GlowFx.Glow) { name = "Apogee jet emission" };
            foreach (string key in new[] { "_BaseMap", "_MainTex" })
                if (fx.templateMaterial.HasProperty(key)) fx.templateMaterial.SetTexture(key, fx.templateTexture);
            fx.jets = new[] { fx.MakeJet(art, "Nozzle_L"), fx.MakeJet(art, "Nozzle_R") };

            var stage = aircraft.GetComponentsInChildren<JetNozzle>(true)
                .Where(n => n.afterburners != null).SelectMany(n => n.afterburners)
                .FirstOrDefault(s => s != null && s.source != null && s.source.clip != null);
            if (stage == null) return;
            AudioSource source = stage.source;
            fx.roar = art.gameObject.AddComponent<AudioSource>();
            fx.roar.clip = source.clip;
            fx.roar.outputAudioMixerGroup = source.outputAudioMixerGroup;
            fx.roar.playOnAwake = false;
            fx.roar.spatialBlend = 1f;
            fx.roar.rolloffMode = source.rolloffMode;
            fx.roar.minDistance = source.minDistance;
            fx.roar.maxDistance = source.maxDistance;
            fx.roar.loop = true;
            fx.roar.pitch = .76f;
        }

        private MeshRenderer MakeJet(Transform art, string nozzleName)
        {
            Transform nozzle = art.Find(nozzleName);
            if (nozzle == null) throw new InvalidOperationException("Apogee artwork is missing " + nozzleName);
            var emitter = new GameObject("Apogee exhaust");
            emitter.transform.SetParent(nozzle, false);
            emitter.layer = nozzle.gameObject.layer;
            emitter.AddComponent<MeshFilter>().sharedMesh = templateMesh;
            var renderer = emitter.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = templateMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = false;
            return renderer;
        }

        internal void SetPower(float power)
        {
            if (power <= 0f && !lit) return;
            bool on = power > 0f;
            for (int i = 0; i < jets.Length; i++)
            {
                MeshRenderer jet = jets[i];
                jet.enabled = on;
                if (!on) continue;
                float phase = Time.time * 17f + i * 2.6f;
                float flicker = Mathf.Sin(phase) * .023f + Mathf.Sin(phase * 1.71f) * .017f;
                jet.transform.localScale = new Vector3(1f, 1f, (.13f + .87f * power) * (1f + flicker));
                if (tint == null) tint = new MaterialPropertyBlock();
                float intensity = (2.12f + flicker * 2f) * Mathf.Sqrt(power);
                var white = new Color(intensity, intensity, intensity, .92f * power);
                tint.SetColor(BaseColor, white);
                tint.SetColor(LegacyColor, white);
                jet.SetPropertyBlock(tint);
            }
            if (roar != null)
            {
                roar.volume = power * .7f;
                if (on && !lit) roar.Play();
                if (!on && lit) roar.Stop();
            }
            lit = on;
        }

        internal void Release()
        {
            if (templateMesh != null) Destroy(templateMesh);
            if (templateTexture != null) Destroy(templateTexture);
            if (templateMaterial != null) Destroy(templateMaterial);
            templateMesh = null;
            templateTexture = null;
            templateMaterial = null;
        }
    }
}
