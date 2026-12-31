using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// What the kaiju gives off, on every machine: chimney smoke, the glow it throws on the ground, the magma lance, the cinder shells
/// and where they land, dust, camera shake and its voice.
/// </summary>
internal sealed class KaijuFx : IDisposable
{
    private const float LanceRange = 5000f;
    private static readonly RaycastHit[] Hits = new RaycastHit[64];
    private static readonly Color Hot = new Color(1f, 0.42f, 0.1f);

    private struct Shell
    {
        public Vector3 From, To;   // global
        public float Start, Time;
        public Transform View;
        public bool Thrown;
    }

    private readonly KaijuBody body;
    private readonly ParticleSystem dust;
    private readonly ParticleSystem[] smoke = new ParticleSystem[6];
    private readonly Light belly, mouth, impact;
    private readonly LineRenderer core, glow, sight;
    private readonly List<Material> materials = new List<Material>();
    private readonly List<Shell> shells = new List<Shell>(48);
    private readonly AudioSource voice, limb, ground;
    private Texture2D beamTexture;
    private Transform carcass;
    private KaijuMove lastMove = (KaijuMove)255;
    private KaijuStage lastStage;
    private float nextLanceFx, nextDust;

    /// <summary>A shell has come down here. The host does the damage.</summary>
    public Action<Vector3, bool> ShellLanded;
    public int Sounds { get; private set; }
    public int ShellsUp => shells.Count;

    public KaijuFx(KaijuBody body)
    {
        this.body = body;
        if (!Application.isBatchMode)
        {
            for (int i = 0; i < smoke.Length; i++) smoke[i] = NewSmoke(body.Point("smoke" + (i + 1)), i);
            dust = NewDust(body.transform);
        }
        belly = NewLight("Furnace", body.Point("spine2"), 260f, new Vector3(0f, -25f, 0f));
        mouth = NewLight("MouthLight", body.Point("mouth"), 160f, Vector3.zero);
        impact = NewLight("LanceLight", body.transform, 280f, Vector3.zero);
        core = NewBeam("LanceCore", new Color(7f, 5f, 2.4f));
        glow = NewBeam("LanceGlow", new Color(2.6f, 0.7f, 0.1f));
        sight = NewBeam("LanceSight", new Color(1f, 0.25f, 0.06f));
        voice = NewSound("KaijuVoice", body.Point("head"), 700f);
        limb = NewSound("KaijuLimb", body.Point("spine3"), 400f);
        ground = NewSound("KaijuGround", body.transform, 500f);
    }

    public void Update(float dt, float heat)
    {
        KaijuMove move = body.Move;
        KaijuStage stage = body.Stage;
        float t = body.StageTime;
        if (move != lastMove || stage != lastStage)
        {
            Cue(move, stage, t);
            lastMove = move;
            lastStage = stage;
        }
        bool under = body.Lift < -60f;
        float day = Daylight();
        for (int i = 0; i < smoke.Length; i++)
        {
            if (smoke[i] == null) continue;
            bool gone = body.Broken != 0 && !body.Alive(i < 3 ? KaijuZone.ChimneyFore : KaijuZone.ChimneyAft);
            ParticleSystem.EmissionModule emission = smoke[i].emission;
            float rate = heat < 8f || under ? 0f : Mathf.Lerp(2f, 9f, heat / 100f);
            if (move == KaijuMove.Vent) rate = gone ? 0f : 16f;
            else if (move == KaijuMove.Barrage && stage == KaijuStage.Active && !gone) rate = 14f;
            if (KaijuDrive.Driving) rate *= 0.3f;   // the driver looks through it
            emission.rateOverTime = rate;
        }
        // The camera opens up at night, so the same fire needs far less light then.
        belly.intensity = under ? 0f : Mathf.Lerp(5f, 40f, heat / 100f) * Mathf.Lerp(0.3f, 1f, day);
        belly.enabled = belly.intensity > 0.1f;

        bool charging = move == KaijuMove.Lance && stage == KaijuStage.Windup, firing = move == KaijuMove.Lance && stage == KaijuStage.Active;
        float want = charging ? 60f * Mathf.Clamp01(t / 1.3f) : firing ? 90f + 15f * Mathf.Sin(Time.time * 37f) : move == KaijuMove.Roar ? 25f : 0f;
        mouth.intensity = Mathf.MoveTowards(mouth.intensity, want * Mathf.Lerp(0.3f, 1f, day), dt * 160f);
        mouth.enabled = mouth.intensity > 0.1f;
        Lance(charging, firing, day);
        Dig(move, stage);
        FlyShells();
        if (body.Held > 0 && carcass == null) carcass = NewShell();
        if (carcass != null) carcass.position = body.Mouth - body.transform.up * 4f;
        if (body.Held == 0 && carcass != null)
        {
            UnityEngine.Object.Destroy(carcass.gameObject);
            carcass = null;
        }
    }

    private static float Daylight()
    {
        Light sun = RenderSettings.sun;
        return sun != null && sun.isActiveAndEnabled ? Mathf.Clamp01(sun.intensity * Mathf.Clamp01(-sun.transform.forward.y * 3f)) : 0f;
    }

    private void Lance(bool charging, bool firing, float day)
    {
        core.enabled = glow.enabled = impact.enabled = firing;
        sight.enabled = charging;
        if (!charging && !firing) return;
        Vector3 from = body.Mouth, dir = body.Motion.Clamped(from, new GlobalPosition(body.ShownAim).ToLocalPosition());
        Vector3 end = LanceEnd(from, dir, out RaycastHit hit);
        if (charging)
        {
            Line(sight, from, end, 0.8f, 1.6f);
            return;
        }
        float flicker = 1f + 0.15f * Mathf.Sin(Time.time * 53f) + 0.1f * Mathf.Sin(Time.time * 17f);
        Line(core, from, end, 5f * flicker, 8f * flicker);
        Line(glow, from, end, 15f * flicker, 26f * flicker);
        glow.sharedMaterial.SetTextureOffset(ShaderIds.BaseMap, new Vector2(-Time.time * 2.2f, 0f));
        impact.transform.position = end - dir * 20f;
        impact.intensity = 90f * flicker * Mathf.Lerp(0.3f, 1f, day);
        if (hit.collider == null || Time.time < nextLanceFx) return;
        nextLanceFx = Time.time + 0.3f;
        ParticleFx.Spawn("fx-fuel-fireball", hit.point, Quaternion.identity, 1.1f);
        WorldEffectCamera.Shake(hit.point, 2500f, 0.35f);
    }

    public Vector3 LanceEnd(Vector3 from, Vector3 dir, out RaycastHit hit)
    {
        hit = default;
        float best = LanceRange;
        int n = Physics.RaycastNonAlloc(from, dir, Hits, LanceRange, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (body.Owns(Hits[i].collider) || Hits[i].distance >= best) continue;
            best = Hits[i].distance;
            hit = Hits[i];
        }
        return from + dir * best;
    }

    // Going down, coming up, and the furrow it pushes up between.
    private void Dig(KaijuMove move, KaijuStage stage)
    {
        if (move != KaijuMove.Burrow && move != KaijuMove.Rise || move == KaijuMove.Rise && stage != KaijuStage.Active || Time.time < nextDust) return;
        nextDust = Time.time + (body.Lift < -100f ? 0.45f : 0.3f);
        Vector3 at = body.transform.position + body.transform.forward * UnityEngine.Random.Range(-20f, 60f) + body.transform.right * UnityEngine.Random.Range(-25f, 25f);
        at.y = KaijuMotion.Floor(body.Position.ToLocalPosition(), body.Owns);
        Dust(at, body.Lift < -100f ? 1.2f : 2.4f);
        WorldEffectCamera.Shake(at, 2500f, 0.4f);
    }

    public void Launch(Vector3 target, Vector3 velocity, int count, float elapsed)
    {
        if (count == 0)
        {
            Vector3 mouthAt = body.Mouth.ToGlobalPosition().AsVector3();
            shells.Add(new Shell { From = mouthAt, To = target, Start = Time.time - elapsed, Time = Mathf.Clamp(Vector3.Distance(mouthAt, target) / 170f, 1f, 9f), Thrown = true });
            Play(limb, "kaiju-swipe", 0.8f);
            return;
        }
        int first = body.Alive(KaijuZone.ChimneyFore) ? 0 : 3, chimneys = body.Alive(KaijuZone.ChimneyAft) ? 6 - first : 3;
        for (int i = 0; i < count; i++)
        {
            Vector3 from = body.Point("smoke" + (first + i % chimneys + 1)).position.ToGlobalPosition().AsVector3();
            float time = Mathf.Clamp(Vector3.Distance(from, target) / 330f, 2.5f, 16f);
            // A sunflower of hits: even cover without two shells in one hole.
            float angle = i * 2.39996f, radius = 24f * Mathf.Sqrt(i + 0.5f);
            Vector3 to = target + velocity * time + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            shells.Add(new Shell { From = from, To = to, Start = Time.time - elapsed + i * 1.8f / Mathf.Max(1, count), Time = time });
        }
    }

    private void FlyShells()
    {
        for (int i = shells.Count - 1; i >= 0; i--)
        {
            Shell s = shells[i];
            float u = (Time.time - s.Start) / s.Time;
            if (u < 0f) continue;
            if (u >= 1f)
            {
                Vector3 at = new GlobalPosition(s.To).ToLocalPosition();
                float floor = KaijuMotion.Floor(at, body.Owns);
                if (at.y < floor + 15f) at.y = floor;
                ParticleFx.Spawn("fx-fuel-fireball", at, Quaternion.identity, s.Thrown ? 2.2f : 1.5f);
                WorldEffectCamera.Shake(at, 1500f, 0.4f);
                if (s.View != null) UnityEngine.Object.Destroy(s.View.gameObject);
                shells.RemoveAt(i);
                ShellLanded?.Invoke(at, s.Thrown);
                continue;
            }
            if (s.View == null)
            {
                s.View = NewShell();
                if (i % 4 == 0) Play(limb, "kaiju-spike", UnityEngine.Random.Range(0.85f, 1.1f));
            }
            if (s.View != null)
            {
                Vector3 p = Vector3.Lerp(s.From, s.To, u);
                p.y += 4f * u * (1f - u) * (60f + 0.24f * Vector3.Distance(s.From, s.To));
                s.View.position = new GlobalPosition(p).ToLocalPosition();
                s.View.Rotate(new Vector3(190f, 90f, 40f) * Time.deltaTime);
            }
            shells[i] = s;
        }
    }

    private Transform NewShell()
    {
        if (KaijuAssets.Shell == null || Datum.origin == null) return null;
        GameObject go = UnityEngine.Object.Instantiate(KaijuAssets.Shell, Datum.origin, false);
        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.sharedMaterial = glow.sharedMaterial;
        trail.time = 0.9f;
        trail.startWidth = 3f;
        trail.endWidth = 0f;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        return go.transform;
    }

    /// <summary>A zone bursts, or the beast lands from a leap.</summary>
    public void Burst(Vector3 at, float size)
    {
        ParticleFx.Spawn("ops-rod-impact", at, Quaternion.identity, 0.45f * size);
        ParticleFx.Spawn("fx-fuel-fireball", at, Quaternion.identity, 1.6f * size);
        WorldEffectCamera.Shake(at, 6000f, 0.8f);
        if (body.Broken != 0) Play(voice, "kaiju-shriek", UnityEngine.Random.Range(0.9f, 1.05f));
    }

    public void Step(Vector3 at, float speed)
    {
        float weight = Mathf.InverseLerp(0f, 47f, speed);
        Dust(at, Mathf.Lerp(0.7f, 1.5f, weight));
        WorldEffectCamera.Shake(at, 2500f, Mathf.Lerp(0.3f, 0.7f, weight));
        AudioClip clip = SfxClips.Get("kaiju-step");
        if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
        ground.transform.position = at;
        ground.pitch = UnityEngine.Random.Range(0.85f, 1.1f);
        ground.PlayOneShot(clip, Mathf.Lerp(0.6f, 1f, weight));
        Sounds++;
    }

    private void Ring(float size)
    {
        Vector3 centre = body.transform.position;
        for (int i = 0; i < 8; i++)
        {
            Vector3 at = centre + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * 55f;
            at.y = KaijuMotion.Floor(at, body.Owns);
            Dust(at, size);
        }
        WorldEffectCamera.Shake(centre, 7000f, 1.3f);
        Play(ground, "building-collapse", 0.6f);
    }

    private void Dust(Vector3 at, float scale)
    {
        if (at.y < Datum.LocalSeaY + 0.5f)
        {
            if (GameAssets.i != null && GameAssets.i.splash_large != null && SceneSingleton<ParticleEffectManager>.i != null)
                SceneSingleton<ParticleEffectManager>.i.GetPrefabEffect(GameAssets.i.splash_large)
                    .Play(new Vector3(at.x, Datum.LocalSeaY, at.z), Quaternion.LookRotation(Vector3.up));
            return;
        }
        if (dust == null) return;
        // Low rolling sand that goes outwards: the paws stay in sight, and so does the way ahead of a player who drives.
        int puffs = Mathf.RoundToInt(7f * scale);
        for (int i = 0; i < puffs; i++)
        {
            Vector3 way = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward;
            dust.Emit(new ParticleSystem.EmitParams
            {
                position = Datum.origin.InverseTransformPoint(at + way * (10f * scale) + Vector3.up * 3f),
                velocity = way * UnityEngine.Random.Range(9f, 20f) * Mathf.Sqrt(scale) + Vector3.up * UnityEngine.Random.Range(1f, 5f),
                startSize = UnityEngine.Random.Range(8f, 14f) * Mathf.Sqrt(scale),
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void Cue(KaijuMove move, KaijuStage stage, float elapsed)
    {
        if (voice.loop)
        {
            voice.loop = false;
            voice.Stop();
        }
        if (elapsed > 0.8f) return;   // joined in the middle of it
        bool wind = stage == KaijuStage.Windup, act = stage == KaijuStage.Active;
        switch (move)
        {
            case KaijuMove.Claw when wind: Play(limb, "kaiju-swipe", 1f); break;
            case KaijuMove.Claw when stage == KaijuStage.Recover:
                Dust(body.Motion.StrikePoint(body.Combo == 1 ? 0 : 1), body.Combo == 2 ? 3f : 1.8f);
                if (body.Combo == 2) Dust(body.Motion.StrikePoint(0), 3f);
                WorldEffectCamera.Shake(body.Motion.StrikePoint(1), 3000f, body.Combo == 2 ? 1.2f : 0.7f);
                break;
            case KaijuMove.Tail when act: Play(limb, "kaiju-swipe", 0.75f); break;
            case KaijuMove.Jaws when wind: Play(voice, "kaiju-shriek", 0.7f); break;
            case KaijuMove.Lance when wind: Play(voice, "kaiju-charge", 1.6f); break;
            case KaijuMove.Lance when act:
                Play(voice, "kaiju-beam", 0.75f);
                voice.loop = true;
                break;
            case KaijuMove.Roar when act:
                Play(voice, "kaiju-roar", 0.75f);
                Ring(1.2f);
                break;
            case KaijuMove.Rise when act: Play(voice, "kaiju-bellow", 0.8f); break;
            case KaijuMove.Vent when act: Play(voice, "kaiju-shriek", 0.55f); break;
            case KaijuMove.Pounce when act: Ring(1.4f); break;
            case KaijuMove.Pounce when stage == KaijuStage.Recover: Ring(2.6f); break;
            case KaijuMove.Burrow when stage == KaijuStage.Recover:
                Burst(body.transform.position + Vector3.up * -body.Lift, 1.6f);
                Ring(3f);
                Play(voice, "kaiju-roar", 0.9f);
                break;
            case KaijuMove.Death:
                Play(voice, "kaiju-bellow", 0.6f);
                break;
        }
    }

    private void Play(AudioSource source, string name, float pitch)
    {
        AudioClip clip = SfxClips.Get(name);
        if (clip == null) return;
        source.Stop();
        source.clip = clip;
        source.pitch = pitch;
        source.Play();
        Sounds++;
    }

    private static AudioSource NewSound(string name, Transform parent, float near)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.priority = 0;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = near;
        source.maxDistance = 25000f;
        AudioKit.Route(source, AudioMixerKind.Effects);
        return source;
    }

    private static Light NewLight(string name, Transform parent, float range, Vector3 at)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = Hot;
        light.range = range;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.enabled = false;
        return light;
    }

    private static ParticleSystem NewDust(Transform at)
    {
        ParticleSystem ps = NewSmoke(at, 98);
        ps.gameObject.name = "PawDust";
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 5f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.62f, 0.52f, 0.4f, 0.4f), new Color(0.5f, 0.42f, 0.33f, 0.28f));
        main.maxParticles = 400;
        ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.limit = 4f;
        drag.dampen = 0.06f;
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.7f, 1f, 2.6f));
        return ps;
    }

    private static ParticleSystem NewSmoke(Transform at, int i)
    {
        var go = new GameObject("ChimneySmoke");
        go.transform.SetParent(at, false);
        go.transform.rotation = Quaternion.LookRotation(Vector3.up);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 12f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(14f, 24f);
        main.startSize = new ParticleSystem.MinMaxCurve(13f, 20f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.09f, 0.08f, 0.075f, 0.75f), new Color(0.2f, 0.18f, 0.17f, 0.6f));
        main.maxParticles = 160;
        main.loop = true;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 7f;
        shape.radius = 2.5f;
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 4.5f));
        ParticleSystem.VelocityOverLifetimeModule drift = ps.velocityOverLifetime;
        drift.enabled = true;
        drift.space = ParticleSystemSimulationSpace.World;
        drift.x = new ParticleSystem.MinMaxCurve(3f, 7f);
        drift.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        drift.z = new ParticleSystem.MinMaxCurve(1f, 4f);
        ParticleSystem.ColorOverLifetimeModule colour = ps.colorOverLifetime;
        colour.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.7f, 0.12f), new GradientAlphaKey(0.4f, 0.5f), new GradientAlphaKey(0f, 1f) });
        colour.color = fade;
        SmokeFx.Bind(go.GetComponent<ParticleSystemRenderer>(), SmokeFx.Puff);
        ps.randomSeed = (uint)(i + 1);
        ps.Play();
        return ps;
    }

    private static void Line(LineRenderer line, Vector3 from, Vector3 to, float start, float end)
    {
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.startWidth = start;
        line.endWidth = end;
    }

    private LineRenderer NewBeam(string name, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(body.transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.numCapVertices = 6;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            line.enabled = false;
            return line;
        }
        var m = new Material(shader);
        m.SetFloat(ShaderIds.Surface, 1f);
        m.SetFloat(ShaderIds.Blend, 2f);
        m.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.One);
        m.SetFloat(ShaderIds.DstBlend, (float)BlendMode.One);
        m.SetFloat(ShaderIds.ZWrite, 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.SetTexture(ShaderIds.BaseMap, beamTexture != null ? beamTexture : beamTexture = BeamTexture());
        m.SetColor(ShaderIds.BaseColor, color);
        materials.Add(m);
        line.sharedMaterial = m;
        line.enabled = false;
        return line;
    }

    // Bright in the middle, nothing at the edges, waves along it.
    private static Texture2D BeamTexture()
    {
        const int w = 64, h = 16;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = Color.white * (Mathf.Pow(Mathf.Sin((y + 0.5f) / h * Mathf.PI), 1.8f) * (0.78f + 0.22f * Mathf.Sin(x * 4f * Mathf.PI / w)));
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    public void Dispose()
    {
        foreach (Shell s in shells)
            if (s.View != null) UnityEngine.Object.Destroy(s.View.gameObject);
        shells.Clear();
        if (carcass != null) UnityEngine.Object.Destroy(carcass.gameObject);
        foreach (Material m in materials)
            if (m != null) UnityEngine.Object.Destroy(m);
        materials.Clear();
        if (beamTexture != null)
        {
            UnityEngine.Object.Destroy(beamTexture);
            beamTexture = null;
        }
    }
}
