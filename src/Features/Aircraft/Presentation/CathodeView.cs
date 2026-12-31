using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Shows one XPB-7 Cathode at work: the faint channel growing towards the target, the flickering burst, a short glint at
/// both ends, the trace that fades afterwards, the sounds, and the beam's reach on the pilot's own weapon sight.
/// </summary>
internal sealed class CathodeView : MonoBehaviour
{
    private const float ViewRange = 12000f;
    private const float HearRange = 1200f;
    private const float ThunderRange = 6000f;
    private const float TraceSeconds = 1.1f;
    private const float MinPixels = 1.3f;
    private const float GlintPixels = 16f;
    private const float NightGlow = 0.35f;
    private const float DayGlow = 2f;
    private static readonly Color Nitrogen = new Color(0.60f, 0.57f, 1f);
    private static readonly Color Spent = new Color(0.62f, 0.52f, 0.72f);
    private static readonly Color Glint = new Color(0.92f, 0.92f, 1f);
    private static Material beamMaterial, glintMaterial;
    private static Texture2D beamTexture, glintTexture;

    private struct Spark
    {
        public Transform At;
        public Renderer Quad;
        public Light Lamp;
    }

    private CathodePod pod;
    private LineRenderer line;
    private Spark muzzle, impact;
    private MaterialPropertyBlock block;
    private AudioSource whine, crack;
    private string voiceId;
    private CathodePhase shown;
    private GlobalPosition traceFrom, traceTo;
    private float traceAt = -99f;
    private bool loopActive, idle = true, hitSparks;

    internal static void ReleaseShared()
    {
        Destroy(beamMaterial);
        Destroy(glintMaterial);
        Destroy(beamTexture);
        Destroy(glintTexture);
        beamMaterial = glintMaterial = null;
        beamTexture = glintTexture = null;
    }

    private void Awake()
    {
        pod = GetComponent<CathodePod>();
        voiceId = "cathode-" + GetInstanceID();
    }

    private void LateUpdate()
    {
        if (pod == null) return;
        PushReach();
        CathodePhase phase = pod.Phase;
        CathodePhase before = shown;
        shown = phase;
        bool live = phase == CathodePhase.Boring || phase == CathodePhase.Burst;
        float traceAge = Time.time - traceAt;
        if (!live && before != CathodePhase.Burst && traceAge > TraceSeconds)
        {
            if (!idle) Rest();
            return;
        }
        Camera camera = SceneSingleton<CameraStateManager>.i != null ? SceneSingleton<CameraStateManager>.i.mainCamera : null;
        if (camera == null || (camera.transform.position - transform.position).sqrMagnitude > ViewRange * ViewRange || !Build())
        {
            if (!idle) Rest();
            return;
        }
        idle = false;
        bool reduced = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        Vector3 from = pod.Muzzle, to = pod.BeamEnd.ToLocalPosition();
        PushSound(phase, before, camera.transform.position, from, to);
        if (phase == CathodePhase.Boring)
        {
            // The channel is eaten into the air bit by bit; the burst can only follow once it is through.
            float bore = pod.Progress;
            float glow = (0.05f + 0.07f * bore) * (reduced ? 1f : 0.6f + 0.4f * Mathf.PerlinNoise(Time.time * 26f, 0.5f));
            PushLine(camera, from, Vector3.Lerp(from, to, bore), Nitrogen, glow, 1f);
            PushSpark(muzzle, camera, from, 0.12f * bore, 0.2f);
            PushSpark(impact, camera, to, 0f, 0f);
            hitSparks = false;
            return;
        }
        if (phase == CathodePhase.Burst)
        {
            float glow = CathodeProfile.PulseGlow(pod.Progress, reduced);
            PushLine(camera, from, to, Nitrogen, 0.2f + 0.8f * glow, 1f);
            PushSpark(muzzle, camera, from, glow, 0.42f);
            PushSpark(impact, camera, to, pod.BeamHits ? glow : 0f, 1.3f);
            if (pod.BeamHits && !hitSparks)
            {
                hitSparks = true;
                ParticleFx.Spawn("fx-hit-sparks", to, Quaternion.LookRotation(from - to));
            }
            traceFrom = from.ToGlobalPosition();
            traceTo = pod.BeamEnd;
            traceAt = Time.time;
            return;
        }
        PushSpark(muzzle, camera, from, 0f, 0f);
        PushSpark(impact, camera, to, 0f, 0f);
        float fade = 1f - Mathf.Clamp01((Time.time - traceAt) / TraceSeconds);
        PushLine(camera, traceFrom.ToLocalPosition(), traceTo.ToLocalPosition(), Spent, 0.1f * fade * fade, 2.4f - 1.4f * fade);
    }

    // The game's missile sight shows a fixed range; the beam's reach changes with height, so it is written in here.
    private void PushReach()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || hud.aircraft == null || hud.aircraft != pod.Carrier || CathodePod.Selected(hud.aircraft) != pod) return;
        if (hud.weaponState is HUDMissileState sight) sight.maxRange = sight.noEscapeRange = pod.ReachM;
        else if (hud.weaponState is PhysicalHUDMissileState glass) glass.maxRange = glass.noEscapeRange = pod.ReachM;
    }

    private bool Build()
    {
        if (line != null) return true;
        if (beamMaterial == null)
        {
            // The game's own particle shader. The mod's plain unlit helper falls back to a sprite shader that cannot add light.
            Shader shader = Shader.Find("CloudAware/Particles/Unlit");
            if (!MaterialPool.IsUsable(shader)) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (!MaterialPool.IsUsable(shader)) return false;
            // Along the beam: a tight core at the muzzle that spreads, softens and grows patchy towards the target.
            beamTexture = TextureBake.Make("CathodeBeam", 256, 64, (x, y) =>
            {
                float along = x / 255f, across = Mathf.Abs(y / 63f * 2f - 1f);
                float core = Mathf.Exp(-Mathf.Pow(across / Mathf.Lerp(0.16f, 0.42f, along), 2f));
                float patchy = 0.6f + 0.4f * Mathf.PerlinNoise(x * 0.19f, 3.7f);
                return Coverage((0.72f * core + 0.28f * Mathf.Pow(1f - across, 2f)) * patchy * Mathf.Lerp(1f, 0.45f, along));
            }, mips: true);
            glintTexture = TextureBake.Make("CathodeGlint", 64, 64, (x, y) =>
            {
                float r = new Vector2(x / 63f * 2f - 1f, y / 63f * 2f - 1f).magnitude;
                return Coverage(0.7f * Mathf.Exp(-r * r * 60f) + 0.3f * Mathf.Pow(Mathf.Clamp01(1f - r), 3f));
            }, mips: true);
            beamMaterial = MakeMaterial(shader, beamTexture);
            glintMaterial = MakeMaterial(shader, glintTexture);
        }
        block = new MaterialPropertyBlock();
        line = VfxBuild.CreateLine("CathodeBeam", transform, beamMaterial, 2, worldSpace: true, enabled: false);
        muzzle = MakeSpark("CathodeMuzzleGlint", 9f);
        impact = MakeSpark("CathodeHitGlint", 22f);
        whine = MakeVoice("CathodeWhine", HearRange, SfxClips.Get("lance-charge"), loop: true);
        crack = MakeVoice("CathodeCrack", ThunderRange, null, loop: false);
        return true;
    }

    private static Material MakeMaterial(Shader shader, Texture2D texture)
    {
        var material = new Material(shader);
        MaterialPool.ConfigureTransparent(material, dstBlend: BlendMode.One);
        if (material.HasProperty(ShaderIds.BaseMap)) material.SetTexture(ShaderIds.BaseMap, texture);
        if (material.HasProperty(ShaderIds.MainTex)) material.SetTexture(ShaderIds.MainTex, texture);
        return material;
    }

    // The shader mixes fog into the colour, so the shape has to be in the alpha: a black edge would come out as grey fog.
    private static Color32 Coverage(float level) => new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(level)));

    private Spark MakeSpark(string name, float lampRange)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        DestroyImmediate(quad.GetComponent<Collider>());
        quad.transform.SetParent(transform, false);
        var renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = glintMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        var lamp = quad.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.color = Glint;
        lamp.range = lampRange;
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
        return new Spark { At = quad.transform, Quad = renderer, Lamp = lamp };
    }

    private AudioSource MakeVoice(string name, float range, AudioClip clip, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource voice = go.AddComponent<AudioSource>();
        voice.clip = clip;
        voice.loop = loop;
        voice.playOnAwake = false;
        voice.dopplerLevel = 0f;
        voice.minDistance = 25f;
        voice.maxDistance = range;
        voice.rolloffMode = AudioRolloffMode.Linear;
        AudioKit.Route(voice, AudioMixerKind.Effects);
        return voice;
    }

    private void PushLine(Camera camera, Vector3 from, Vector3 to, Color color, float strength, float spread)
    {
        // A thread a hand wide would break up into dots far away.
        float pixel = PixelAtOneMetre(camera) * MinPixels / 0.3f;
        Vector3 eye = camera.transform.position;
        line.enabled = true;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.startWidth = Mathf.Max(0.16f * spread, (from - eye).magnitude * pixel);
        line.endWidth = Mathf.Max(0.7f * spread, (to - eye).magnitude * pixel);
        // The eye adapts to the light, the game's picture does not: what shows on sunlit sand would look like neon by night.
        Tint(line, color, strength * Mathf.Lerp(NightGlow, DayGlow, AircraftCockpitUiKit.Daylight()));
    }

    private static float PixelAtOneMetre(Camera camera) =>
        2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, camera.pixelHeight);

    private void PushSpark(Spark spark, Camera camera, Vector3 at, float glow, float sizeM)
    {
        bool on = glow > 0.02f;
        spark.Quad.enabled = spark.Lamp.enabled = on;
        if (!on) return;
        spark.At.SetPositionAndRotation(at, camera.transform.rotation);
        float parent = Mathf.Max(0.001f, transform.lossyScale.x);
        // From the seat the beam points away from the eye, so the glint at the far end is what tells the pilot of a hit.
        float size = Mathf.Max(sizeM, (at - camera.transform.position).magnitude * PixelAtOneMetre(camera) * GlintPixels);
        spark.At.localScale = Vector3.one * (size * (0.5f + 0.5f * glow) / parent);
        spark.Lamp.intensity = 1.6f * glow;
        Tint(spark.Quad, Glint, glow * Mathf.Lerp(1.2f, 3f, AircraftCockpitUiKit.Daylight()));
    }

    private void Tint(Renderer renderer, Color color, float strength)
    {
        color *= Mathf.Max(1f, strength);
        color.a = Mathf.Clamp01(strength);
        block.SetColor(ShaderIds.BaseColor, color);
        block.SetColor(ShaderIds.Color, color);
        renderer.SetPropertyBlock(block);
    }

    private void PushSound(CathodePhase phase, CathodePhase before, Vector3 ear, Vector3 from, Vector3 to)
    {
        bool mine = SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.aircraft == pod.Carrier;
        if (phase == CathodePhase.Boring && whine.clip != null && (mine || (ear - from).sqrMagnitude < HearRange * HearRange))
        {
            whine.spatialBlend = mine ? 0f : 1f;
            whine.pitch = 0.7f + 0.9f * pod.Progress;
            whine.volume = (mine ? 0.16f : 0.3f) + 0.2f * pod.Progress;
            if (!whine.isPlaying && FxVoiceBus.TryStartLoop(voiceId))
            {
                loopActive = true;
                whine.Play();
            }
        }
        else StopWhine();

        if (phase != CathodePhase.Burst || before == CathodePhase.Burst) return;
        // The channel collapses along its whole length, so the crack comes from wherever it passes closest to the listener.
        Vector3 along = to - from;
        Vector3 nearest = from + along * Mathf.Clamp01(Vector3.Dot(ear - from, along) / Mathf.Max(1f, along.sqrMagnitude));
        if (!mine && (ear - nearest).sqrMagnitude > ThunderRange * ThunderRange) return;
        crack.transform.position = nearest;
        crack.spatialBlend = mine ? 0f : 1f;
        AudioClip snap = SfxClips.Get("emp-crack"), thunder = SfxClips.Get("weather-thunder-" + UnityEngine.Random.Range(0, 2));
        if (snap != null && FxVoiceBus.TryOneShot(snap.length)) crack.PlayOneShot(snap, mine ? 0.45f : 0.8f);
        if (thunder != null && FxVoiceBus.TryOneShot(thunder.length)) crack.PlayOneShot(thunder, mine ? 0.22f : 0.7f);
    }

    private void Rest()
    {
        idle = true;
        if (line == null) return;
        line.enabled = false;
        muzzle.Quad.enabled = muzzle.Lamp.enabled = impact.Quad.enabled = impact.Lamp.enabled = false;
        StopWhine();
    }

    private void StopWhine()
    {
        if (whine != null) whine.Stop();
        if (loopActive) FxVoiceBus.EndLoop(voiceId);
        loopActive = false;
    }

    private void OnDisable() => Rest();

    private void OnDestroy() => StopWhine();
}
