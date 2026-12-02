using BoscaliSummer.Core.Fx;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Megaplane
{
    // What a Trident shot looks and sounds like, on every client: arcs crawl up the barrel as the coils fill, then a
    // muzzle flash, shock rings off the muzzle, an ionised wake along the slug's path, a crack and a camera kick.
    internal sealed class MegaplaneRailShot : MonoBehaviour
    {
        private const float WakeLength = 4500f, WakeSeconds = 1.3f, RingSeconds = .55f, ArcSeconds = .4f;
        private const int Rings = 3, RingPoints = 40, Arcs = 3, ArcPoints = 9;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), Color0 = Shader.PropertyToID("_Color");
        private static readonly Color Hot = new Color(.5f, .85f, 1.7f);

        private MegaplaneRailgun rail;
        private Aircraft aircraft;
        private float barrel;
        private Material additive;
        private MaterialPropertyBlock block;
        private LineRenderer core, halo;
        private readonly LineRenderer[] rings = new LineRenderer[Rings], arcs = new LineRenderer[Arcs];
        private ParticleSystem flash;
        private AudioSource whine, crack;
        private AudioClip crackClip, thumpClip;
        private GlobalPosition from, to;
        private float shotAt = -99f;

        internal static MegaplaneRailShot Fit(MegaplaneRailgun rail, Aircraft aircraft, Transform muzzle, float barrel)
        {
            if (GameManager.IsHeadless || muzzle == null) return null;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;
            var go = new GameObject("RailShotFx");
            go.transform.SetParent(muzzle, false);
            var shot = go.AddComponent<MegaplaneRailShot>();
            shot.rail = rail;
            shot.aircraft = aircraft;
            shot.barrel = barrel;
            shot.Build(shader);
            return shot;
        }

        private void Build(Shader shader)
        {
            additive = new Material(shader) { name = "BS_Megaplane_RailShot" };
            if (shader.name.StartsWith("Universal Render Pipeline", System.StringComparison.Ordinal))
            {
                additive.SetFloat("_Surface", 1f);
                additive.SetFloat("_Blend", 2f);
                additive.SetFloat("_SrcBlend", (float)BlendMode.One);
                additive.SetFloat("_DstBlend", (float)BlendMode.One);
                additive.SetFloat("_ZWrite", 0f);
                additive.SetOverrideTag("RenderType", "Transparent");
                additive.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                additive.renderQueue = (int)RenderQueue.Transparent;
            }
            block = new MaterialPropertyBlock();
            core = Line("Wake", 2, false, true);
            halo = Line("WakeHalo", 2, false, true);
            for (int i = 0; i < Rings; i++) rings[i] = Line("Ring" + i, RingPoints, true, false);
            for (int i = 0; i < Arcs; i++) arcs[i] = Line("Arc" + i, ArcPoints, false, false);
            flash = Burst();
            whine = Voice(SfxClips.Get("lance-charge"), 30f, 700f);
            crackClip = SfxClips.Get("emp-crack");
            thumpClip = SfxClips.Get("rod-impact");
            crack = Voice(crackClip, 80f, 8000f);
            if (whine != null) whine.loop = true;
        }

        private void OnDestroy() { if (additive != null) Destroy(additive); }

        private LineRenderer Line(string name, int points, bool loop, bool world)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.positionCount = points;
            line.loop = loop;
            line.useWorldSpace = world;
            line.sharedMaterial = additive;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }

        // Emitted by hand in Fire: one big bloom, a white core and a cone of sparks thrown down the line of fire.
        private ParticleSystem Burst()
        {
            if (GlowFx.Glow == null) return null;
            var go = new GameObject("Flash");
            go.transform.SetParent(transform, false);
            ParticleSystem particles = go.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = particles.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 96;
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = particles.shape;
            shape.enabled = false;
            ParticleSystem.ColorOverLifetimeModule fade = particles.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(.3f, .6f, 1f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = GlowFx.Glow;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return particles;
        }

        private void Emit(Vector3 velocity, float size, float life, Color color) =>
            flash.Emit(new ParticleSystem.EmitParams { position = Vector3.zero, velocity = velocity, startSize = size, startLifetime = life, startColor = color }, 1);

        private AudioSource Voice(AudioClip clip, float near, float far)
        {
            if (clip == null || SoundManager.i == null) return null;
            AudioSource audio = gameObject.AddComponent<AudioSource>();
            audio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            audio.clip = clip;
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.dopplerLevel = 0f;
            audio.rolloffMode = AudioRolloffMode.Linear;
            audio.minDistance = near;
            audio.maxDistance = far;
            return audio;
        }

        internal void Fire()
        {
            shotAt = Time.time;
            from = transform.position.ToGlobalPosition();
            to = (transform.position + transform.forward * WakeLength).ToGlobalPosition();
            aircraft.ShakeAircraft(.7f, .35f);
            if (flash != null)
            {
                Emit(Vector3.zero, 46f, .4f, new Color(.45f, .75f, 1f));
                Emit(Vector3.zero, 16f, .22f, Color.white);
                for (int i = 0; i < 48; i++)
                    Emit(Vector3.forward * Random.Range(50f, 260f) + Random.insideUnitSphere * 40f, Random.Range(.5f, 1.8f), Random.Range(.3f, .9f), Color.white);
            }
            if (crack == null || aircraft.displayDetail < 1f) return;
            crack.pitch = Random.Range(.72f, .82f);
            crack.PlayOneShot(crackClip, 1f);
            if (thumpClip != null) crack.PlayOneShot(thumpClip, .8f);
        }

        private void LateUpdate()
        {
            float age = Time.time - shotAt, charge = rail.Charge;
            bool live = rail.Live;

            float wake = Mathf.Clamp01(1f - age / WakeSeconds); // clamped: the fades below are squared
            if (wake > 0f)
            {
                Vector3 a = from.ToLocalPosition(), b = to.ToLocalPosition();
                core.SetPosition(0, a); core.SetPosition(1, b);
                halo.SetPosition(0, a); halo.SetPosition(1, b);
            }
            Paint(core, .9f * wake, 6f * wake * wake);
            Paint(halo, 2f + 9f * (1f - wake), .45f * wake * wake); // the wake swells as it cools

            for (int i = 0; i < Rings; i++)
            {
                float t = Mathf.Min(age / (RingSeconds * (1f + .4f * i)), 1f);
                if (t < 1f)
                {
                    float radius = Mathf.Lerp(1.2f, 7f + 5f * i, Mathf.Sqrt(t)), slide = (4f + 10f * i) * t;
                    for (int p = 0; p < RingPoints; p++)
                    {
                        float angle = p * 2f * Mathf.PI / RingPoints;
                        rings[i].SetPosition(p, new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, slide));
                    }
                }
                Paint(rings[i], .15f + .9f * t, 3f * (1f - t) * (1f - t));
            }

            // Full crackle on the shot, a fainter one as the coils near full charge: the tell that it is about to fire.
            float crackle = Mathf.Max(1f - age / ArcSeconds, live && charge < 1f ? .35f * Mathf.InverseLerp(.7f, 1f, charge) : 0f);
            foreach (LineRenderer arc in arcs)
            {
                if (crackle > 0f)
                    for (int p = 0; p < ArcPoints; p++)
                    {
                        float along = p / (ArcPoints - 1f);
                        Vector2 off = Random.insideUnitCircle.normalized * Random.Range(.5f, 1.1f);
                        arc.SetPosition(p, new Vector3(off.x, off.y, -barrel * (1f - along)));
                    }
                Paint(arc, .12f, 5f * crackle);
            }

            if (whine == null) return;
            float hum = live && aircraft.displayDetail >= 1f ? (charge < 1f ? .15f + .55f * charge : .2f) : 0f;
            whine.volume = hum;
            whine.pitch = .5f + charge;
            if (hum > 0f && !whine.isPlaying) whine.Play();
            else if (hum <= 0f && whine.isPlaying) whine.Stop();
        }

        private void Paint(LineRenderer line, float width, float strength)
        {
            line.enabled = strength > 0f;
            if (!line.enabled) return;
            line.widthMultiplier = width;
            Color color = Hot * strength;
            color.a = Mathf.Clamp01(strength);
            block.SetColor(BaseColor, color);
            block.SetColor(Color0, color);
            line.SetPropertyBlock(block);
        }

    }
}
