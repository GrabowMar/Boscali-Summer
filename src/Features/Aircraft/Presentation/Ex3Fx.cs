using System;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Dynamic runtime FX and procedural SFX for EX-3 Rys. Spawned at runtime (never in BindArt) so GroundBinding.SetWreck
// keeps charred wrecks completely free of exhaust cones, lights, and shield meshes.
internal sealed class Ex3Fx : MonoBehaviour
{
    private const string ShieldMatKey = "BoscaliSummer.Ex3Fx.Shield";
    private const int SampleRate = 22050;

    private static Mesh discMesh;
    private static Material shieldMaterial;
    private static AudioClip jetLoopClip;
    private static AudioClip dashClip;
    private static AudioClip slamClip;
    private static AudioClip stepClip;
    private static bool sharedAttempted;
    private static int contactDustId = -2;

    private const float DorsalMouthM = 0.302f, DorsalRadiusM = 0.125f, DorsalLengthM = 1.9f; // from the pivot down the nozzle's axis
    private const float HeelMouthM = 0.116f, HeelRadiusM = 0.055f, HeelLengthM = 0.75f;

    private sealed class JetVisual
    {
        public Transform Core, Outer;
        public MeshRenderer CoreRenderer, OuterRenderer;
        public MaterialPropertyBlock Block;
        public float Radius, Length, Seed;
        public bool Visible;
    }

    private JetVisual[] dorsalJets = Array.Empty<JetVisual>();
    private JetVisual[] heelJets = Array.Empty<JetVisual>();
    private Light[] dorsalLights = Array.Empty<Light>();
    private Transform shieldTransform;
    private MeshRenderer shieldRenderer;
    private MaterialPropertyBlock shieldBlock;
    private AudioSource jetAudio;
    private AudioSource oneShotAudio;
    private Transform dustOrigin;
    private float dustTimer;
    private float shieldFlash;
    private bool initialized;
    private bool headless;

    internal static void ReleaseShared()
    {
        if (discMesh != null) { Object.Destroy(discMesh); discMesh = null; }
        MaterialPool.Release(ShieldMatKey);
        shieldMaterial = null;
        if (jetLoopClip != null) { Object.Destroy(jetLoopClip); jetLoopClip = null; }
        if (dashClip != null) { Object.Destroy(dashClip); dashClip = null; }
        if (slamClip != null) { Object.Destroy(slamClip); slamClip = null; }
        if (stepClip != null) { Object.Destroy(stepClip); stepClip = null; }
        sharedAttempted = false;
        contactDustId = -2;
    }

    internal static bool IsVisualRuntime => !Application.isBatchMode && !GameManager.IsHeadless;

    internal void Setup(Transform root, Transform thrusterL, Transform thrusterR, Transform heelL, Transform heelR, Transform forearmL)
    {
        if (initialized) return;
        initialized = true;
        headless = !IsVisualRuntime;
        if (headless) return;

        EnsureSharedAssets();
        dustOrigin = root;

        dorsalJets = new[] { BuildJet(thrusterL, false), BuildJet(thrusterR, false) };
        heelJets = new[] { BuildJet(heelL, true), BuildJet(heelR, true) };
        dorsalLights = new[] { BuildJetLight(thrusterL), BuildJetLight(thrusterR) };

        // The field stands before the raised hand, square to the forearm.
        if (forearmL != null && discMesh != null && shieldMaterial != null)
        {
            var go = new GameObject("EX3_DeflectorShield") { layer = forearmL.gameObject.layer };
            go.transform.SetParent(forearmL, false);
            go.transform.SetLocalPositionAndRotation(new Vector3(0.12f, -1.25f, 0f), Quaternion.Euler(90f, 0f, 0f));
            go.AddComponent<MeshFilter>().sharedMesh = discMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = shieldMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            shieldTransform = go.transform;
            shieldRenderer = mr;
            shieldBlock = new MaterialPropertyBlock();
        }

        if (jetLoopClip != null)
        {
            jetAudio = gameObject.AddComponent<AudioSource>();
            AvAudioSynth.Configure3D(jetAudio, 8f, 220f, loop: true, priority: 110);
            jetAudio.clip = jetLoopClip;
            jetAudio.volume = 0f;
            AudioKit.Route(jetAudio, AudioMixerKind.Effects);
        }

        oneShotAudio = gameObject.AddComponent<AudioSource>();
        AvAudioSynth.Configure3D(oneShotAudio, 10f, 260f, loop: false, priority: 100);
        AudioKit.Route(oneShotAudio, AudioMixerKind.Effects);
    }

    internal void UpdateFx(float dt, float dorsal01, float heel01, float buckler01, Ex3FlightMode mode, float aglM, bool grounded, bool disabled)
    {
        if (headless || !initialized) return;
        if (disabled)
        {
            dorsal01 = 0f;
            heel01 = 0f;
            buckler01 = 0f;
        }

        UpdateJets(dorsalJets, dorsal01);
        UpdateJets(heelJets, heel01);

        for (int i = 0; i < dorsalLights.Length; i++)
        {
            Light l = dorsalLights[i];
            if (l == null) continue;
            bool on = dorsal01 > 0.05f;
            if (l.enabled != on) l.enabled = on;
            if (on) l.intensity = 1.6f * dorsal01 * Flicker(i * 7f);
        }

        if (shieldFlash > 0f) shieldFlash = Mathf.Max(0f, shieldFlash - dt * 2.5f);
        if (shieldRenderer != null && shieldTransform != null)
        {
            float alpha = Mathf.Clamp01(buckler01 * 0.16f + shieldFlash * 0.40f);
            bool show = alpha > 0.04f;
            if (shieldRenderer.enabled != show) shieldRenderer.enabled = show;
            if (show)
            {
                shieldBlock.SetColor(ShaderIds.BaseColor, new Color(0.55f, 0.75f, 0.9f, alpha));
                shieldRenderer.SetPropertyBlock(shieldBlock);
                float pulse = 1f + shieldFlash * 0.25f;
                shieldTransform.localScale = new Vector3(1.5f * pulse, 1.8f * pulse, 1f);
            }
        }

        if (jetAudio != null)
        {
            float level = Mathf.Clamp01(Mathf.Max(dorsal01, heel01 * 0.8f));
            if (level > 0.04f && !disabled)
            {
                if (!jetAudio.isPlaying) jetAudio.Play();
                jetAudio.volume = Mathf.Lerp(jetAudio.volume, level * 0.55f, Mathf.Clamp01(dt * 10f));
                jetAudio.pitch = Mathf.Lerp(0.75f, 1.38f, level) + (mode == Ex3FlightMode.Dash ? 0.18f : 0f);
            }
            else if (jetAudio.isPlaying)
            {
                jetAudio.volume = Mathf.Lerp(jetAudio.volume, 0f, Mathf.Clamp01(dt * 12f));
                if (jetAudio.volume < 0.01f) jetAudio.Stop();
            }
        }

        // Downwash dust when low hovering, sliding, or thrusting close to terrain.
        bool emitDust = !disabled && dustOrigin != null && aglM < 8f &&
            (mode == Ex3FlightMode.Slide || (dorsal01 > 0.35f && !grounded) || (mode == Ex3FlightMode.Hover && aglM < 7.5f));
        if (emitDust)
        {
            dustTimer -= dt;
            if (dustTimer <= 0f)
            {
                dustTimer = mode == Ex3FlightMode.Slide ? 0.06f : 0.10f;
                EmitDust(dustOrigin.position - Vector3.up * Mathf.Min(aglM, 2.2f), mode == Ex3FlightMode.Slide ? 3 : 2, 1.8f, 6f);
            }
        }
        else
        {
            dustTimer = 0f;
        }
    }

    internal void TriggerJumpBurst()
    {
        if (headless || !initialized) return;
        if (oneShotAudio != null && dashClip != null) oneShotAudio.PlayOneShot(dashClip, 0.45f);
        if (dustOrigin != null) EmitDust(dustOrigin.position - Vector3.up * 1.4f, 8, 2.6f, 11f);
    }

    internal void TriggerDashBurst()
    {
        if (headless || !initialized) return;
        if (oneShotAudio != null && dashClip != null) oneShotAudio.PlayOneShot(dashClip, 0.72f);
        if (dustOrigin != null) EmitDust(dustOrigin.position - Vector3.up * 1.0f, 6, 2.2f, 14f);
    }

    internal void TriggerSlamShockwave(Vector3 worldPos)
    {
        if (headless || !initialized) return;
        if (oneShotAudio != null && slamClip != null) oneShotAudio.PlayOneShot(slamClip, 0.95f);
        EmitDust(worldPos, 18, 4.2f, 18f);
        ParticleFx.Spawn("Shockwave", worldPos, Quaternion.identity, 0.9f);
    }

    internal void TriggerDeflectorPulse()
    {
        if (headless || !initialized) return;
        shieldFlash = 1f;
        if (oneShotAudio != null && dashClip != null) oneShotAudio.PlayOneShot(dashClip, 0.32f);
    }

    internal void TriggerFootstep(float speed)
    {
        if (headless || !initialized || oneShotAudio == null || stepClip == null) return;
        oneShotAudio.pitch = UnityEngine.Random.Range(0.9f, 1.12f);
        oneShotAudio.PlayOneShot(stepClip, Mathf.Lerp(0.2f, 0.42f, speed / 20f));
        if (speed > 7f && dustOrigin != null) EmitDust(dustOrigin.position - Vector3.up * 1.95f, 1, 0.9f, 3f);
    }

    private void OnDestroy()
    {
        if (jetAudio != null && jetAudio.isPlaying) jetAudio.Stop();
    }

    private static float Flicker(float seed) => 0.86f + 0.14f * Mathf.PerlinNoise(Time.time * 23f, seed);

    private static void UpdateJets(JetVisual[] jets, float thrust01)
    {
        bool show = thrust01 > 0.04f;
        for (int i = 0; i < jets.Length; i++)
        {
            JetVisual jet = jets[i];
            if (jet == null) continue;
            if (jet.Visible != show) jet.CoreRenderer.enabled = jet.OuterRenderer.enabled = jet.Visible = show;
            if (!show) continue;
            float flicker = Flicker(jet.Seed), length = jet.Length * (0.25f + 0.75f * thrust01) * flicker;
            jet.Outer.localScale = new Vector3(jet.Radius * (1f + 0.35f * thrust01), jet.Radius * (1f + 0.35f * thrust01), length);
            jet.Core.localScale = new Vector3(jet.Radius * 0.72f, jet.Radius * 0.72f, length * 0.55f);
            Tint(jet, jet.OuterRenderer, new Color(0.52f, 0.58f, 0.85f, (0.10f + 0.34f * thrust01) * flicker));
            Tint(jet, jet.CoreRenderer, new Color(1f, 0.84f, 0.66f, (0.15f + 0.60f * thrust01) * flicker));
        }
    }

    private static void Tint(JetVisual jet, MeshRenderer renderer, Color colour)
    {
        jet.Block.SetColor(ShaderIds.BaseColor, colour);
        jet.Block.SetColor(ShaderIds.Color, colour);
        renderer.SetPropertyBlock(jet.Block);
    }

    // On the nozzle, so it turns with it: from its mouth along its axis.
    private static JetVisual BuildJet(Transform nozzle, bool heel)
    {
        if (nozzle == null || !AircraftThrustFx.TryGetPlume(out Mesh core, out Material coreMaterial, out Mesh outer, out Material outerMaterial)) return null;
        float[] a = heel ? Ex3Rig.HeelJetAxis : Ex3Rig.JetAxis;
        var axis = new Vector3(a[0], a[1], a[2]);
        var jet = new JetVisual
        {
            Radius = heel ? HeelRadiusM : DorsalRadiusM, Length = heel ? HeelLengthM : DorsalLengthM, Seed = nozzle.name.GetHashCode() % 97,
            Block = new MaterialPropertyBlock(),
        };
        Vector3 mouth = axis * (heel ? HeelMouthM : DorsalMouthM);
        jet.CoreRenderer = AddFlame(nozzle, "EX3_PlumeCore", core, coreMaterial, mouth, axis);
        jet.OuterRenderer = AddFlame(nozzle, "EX3_Plume", outer, outerMaterial, mouth - axis * 0.02f, axis);
        jet.Core = jet.CoreRenderer.transform;
        jet.Outer = jet.OuterRenderer.transform;
        return jet;
    }

    private static MeshRenderer AddFlame(Transform nozzle, string name, Mesh mesh, Material material, Vector3 at, Vector3 axis)
    {
        var go = new GameObject(name) { layer = nozzle.gameObject.layer };
        go.transform.SetParent(nozzle, false);
        go.transform.SetLocalPositionAndRotation(at, Quaternion.LookRotation(-axis, Vector3.right));
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        return renderer;
    }

    private static Light BuildJetLight(Transform nozzle)
    {
        if (nozzle == null) return null;
        var go = new GameObject("EX3_JetLight");
        go.transform.SetParent(nozzle, false);
        go.transform.localPosition = new Vector3(Ex3Rig.JetAxis[0], Ex3Rig.JetAxis[1], Ex3Rig.JetAxis[2]) * 0.8f;
        Light l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.86f, 0.72f, 1f);
        l.range = 5f;
        l.intensity = 0f;
        l.shadows = LightShadows.None;
        l.enabled = false;
        return l;
    }

    private static void EmitDust(Vector3 worldPos, int count, float startSize, float speed)
    {
        ParticleEffectManager mgr = ParticleEffectManager.i;
        if (mgr == null) return;
        if (contactDustId == -2) contactDustId = mgr.GetSystemID("ContactDust");
        if (contactDustId < 0) return;
        mgr.EmitParticles(contactDustId, count, worldPos.ToGlobalPosition(), Vector3.up * 0.8f, 0.9f, 0.9f, 0.35f, startSize, 0.35f, speed, 0.5f, 0.25f);
    }

    private static void EnsureSharedAssets()
    {
        if (sharedAttempted) return;
        sharedAttempted = true;

        discMesh = BuildDiscMesh(16);

        Shader particleShader = Shader.Find("CloudAware/Particles/Unlit");
        if (!MaterialPool.IsUsable(particleShader))
            particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!MaterialPool.IsUsable(particleShader))
            particleShader = Shader.Find("Universal Render Pipeline/Unlit");

        if (MaterialPool.IsUsable(particleShader))
        {
            shieldMaterial = MaterialPool.GetOrCreate(ShieldMatKey, particleShader);
            MaterialPool.ConfigureTransparent(shieldMaterial, zWrite: false, srcBlend: BlendMode.SrcAlpha, dstBlend: BlendMode.One, cull: CullMode.Off);
            shieldMaterial.SetColor(ShaderIds.BaseColor, new Color(0.32f, 0.78f, 1f, 0.45f));
        }

        jetLoopClip = BuildJetLoopClip();
        dashClip = BuildBurstClip(0.32f, 220f, 65f, 0.45f, 0x3E71u);
        slamClip = BuildBurstClip(0.55f, 110f, 34f, 0.85f, 0x91A7u);
        stepClip = BuildBurstClip(0.11f, 160f, 75f, 0.32f, 0x52B3u);
    }

    private static Mesh BuildDiscMesh(int sides)
    {
        var verts = new Vector3[sides + 1];
        var tris = new int[sides * 3];
        verts[0] = Vector3.zero;
        for (int i = 0; i < sides; i++)
        {
            float a = i * (2f * Mathf.PI / sides);
            verts[i + 1] = new Vector3(Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f, 0f);
            int next = (i + 1) % sides + 1;
            tris[i * 3] = 0;
            tris[i * 3 + 1] = i + 1;
            tris[i * 3 + 2] = next;
        }
        var mesh = new Mesh { name = "BS_Ex3ShieldDisc", hideFlags = HideFlags.HideAndDontSave, vertices = verts, triangles = tris };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static AudioClip BuildJetLoopClip()
    {
        int len = SampleRate;
        var samples = new float[len];
        uint rng = 0xE3011u;
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / SampleRate;
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lp += (n - lp) * 0.14f;
            float whine = Mathf.Sin(2f * Mathf.PI * 145f * t) * 0.18f + Mathf.Sin(2f * Mathf.PI * 290f * t) * 0.08f;
            samples[i] = lp * 0.72f + whine;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, 0.25f);
        return AudioKit.CreateMonoClip("EX3_JetLoop", samples, SampleRate);
    }

    private static AudioClip BuildBurstClip(float durationS, float startHz, float endHz, float targetRms, uint seed)
    {
        int len = Mathf.Max(256, Mathf.RoundToInt(durationS * SampleRate));
        var samples = new float[len];
        uint rng = seed;
        float phase = 0f;
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float u = (float)i / len;
            float env = (1f - u) * (1f - u);
            float hz = Mathf.Lerp(startHz, endHz, u);
            phase += 2f * Mathf.PI * hz / SampleRate;
            float n = AvAudioSynth.NextWhiteNoise(ref rng);
            lp += (n - lp) * 0.22f;
            samples[i] = (Mathf.Sin(phase) * 0.55f + lp * 0.65f) * env;
        }
        AvAudioSynth.NormalizeRmsSoftKnee(samples, targetRms);
        return AudioKit.CreateMonoClip("EX3_Burst_" + len, samples, SampleRate);
    }
}
