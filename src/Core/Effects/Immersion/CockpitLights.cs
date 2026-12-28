using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Lights the cockpit interior: warm flood light at night (off, auto or on), red pulse while a missile is inbound, and
/// bounces of explosions and lightning; dims under night vision.
/// </summary>
internal sealed class CockpitLights
{
    private static readonly Vector3 FloodOffset = new Vector3(0f, 0.3f, -0.05f);
    private static readonly Color FloodColour = new Color(1f, 0.74f, 0.48f);
    private const float FloodPeak = 0.35f, FloodRange = 1.4f, FloodAngle = 95f;

    private static readonly Color CautionColour = new Color(1f, 0.08f, 0.04f);
    private static readonly Color LightningColour = new Color(0.68f, 0.82f, 1f);
    private const float CautionPeak = 0.5f;
    private const float LightningReach = 18000f;
    private MissileWarning warning;
    private Aircraft warnedFor;
    private const float FlashPeak = 2.2f, FlashRange = 4f;

    private Aircraft bound;
    private Light flood, flash;
    private float flicker, level = 1f;
    private int mode = 1;

    public float Intensity { get; private set; }

    public void Tick(Aircraft aircraft, Camera camera, float sunHeight, bool enabled, float dt,
        Vector4 stormFlashGlobal = default, bool reducedFlashes = false)
    {
        float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0f, sunHeight));
        float floodLevel = mode == 0 ? 0f : mode == 2 ? 1f : night;
        float burst = ExplosionFlash.Sample(Time.time, out Vector3 burstAt, out Color burstColor);
        float storm = 0f;
        Vector3 stormAt = Vector3.zero;
        if (!reducedFlashes && stormFlashGlobal.w > 0.01f && camera != null && Datum.origin != null)
        {
            stormAt = new GlobalPosition(stormFlashGlobal.x, stormFlashGlobal.y, stormFlashGlobal.z).ToLocalPosition();
            storm = StormBounceLevel(Vector3.Distance(stormAt, camera.transform.position), stormFlashGlobal.w);
        }

        if (aircraft != warnedFor) { warnedFor = aircraft; warning = aircraft != null ? aircraft.GetComponent<MissileWarning>() : null; }
        bool inbound = warning != null && warning.knownMissiles != null && warning.knownMissiles.Count > 0;
        if (!enabled || aircraft == null || camera == null || (floodLevel <= 0.001f && burst <= 0.001f && storm <= 0.001f && !inbound)) { ReleaseLights(); return; }
        if (aircraft != bound) Bind(aircraft, camera);
        if (flood == null) { ReleaseLights(); return; }

        float caution = inbound ? CautionPeak * (0.55f + 0.45f * Mathf.Sin(Time.time * Mathf.PI * 4f)) : 0f;
        float combined = Mathf.Max(burst, storm);
        float blast = FlashPeak * combined;
        flash.enabled = blast > 0.001f;
        if (flash.enabled)
        {
            bool useStorm = storm > burst;
            Vector3 sourceAt = useStorm ? stormAt : burstAt;
            Vector3 toward = sourceAt - camera.transform.position;
            flash.transform.position = camera.transform.position + (toward.sqrMagnitude > 0.04f ? toward.normalized : Vector3.up) * 1.6f;
            flash.color = useStorm ? LightningColour : burstColor;
            flash.intensity = blast * Mathf.Lerp(0.45f, 1f, night);
        }

        bool goggles = GameAccess.TryGetNightVisionState(out _, out bool nvg) && nvg;
        level = Mathf.MoveTowards(level, goggles ? 0f : 1f, dt * 2f);
        float stutter = 1f;
        if (flicker > 0f)
        {
            flicker -= dt;
            stutter = Random.value < 0.35f ? 0.1f : 1f;
        }
        Intensity = floodLevel * level * stutter;
        float warm = FloodPeak * Intensity, red = caution * level;
        flood.color = red > warm ? CautionColour : FloodColour;
        flood.intensity = Mathf.Max(warm, red);
        flood.enabled = flood.intensity > 0.001f;
    }

    internal static float StormBounceLevel(float distanceM, float flashGain)
    {
        if (flashGain <= 0.01f || distanceM >= LightningReach) return 0f;
        float proximity = 1f - distanceM / LightningReach;
        return Scalar.Clamp01(proximity * proximity * flashGain * 0.85f);
    }

    public void Kick(float seconds) => flicker = Mathf.Max(flicker, seconds);

    public void Release()
    {
        ReleaseLights();
        mode = 1;
    }

    private void ReleaseLights()
    {
        if (flood != null) Object.Destroy(flood.gameObject);
        if (flash != null) Object.Destroy(flash.gameObject);
        flood = flash = null;
        bound = null;
        flicker = 0f;
        level = 1f;
        Intensity = 0f;
    }

    internal ILightingPort CreatePort() => new LightingPortAdapter(this);

    private void CycleMode() => mode = (mode + 1) % 3;

    private sealed class LightingPortAdapter : ILightingPort
    {
        private readonly CockpitLights owner;

        public LightingPortAdapter(CockpitLights owner) => this.owner = owner;

        public int Mode => owner.mode;
        public void CycleMode() => owner.CycleMode();
    }

    private void Bind(Aircraft aircraft, Camera camera)
    {
        ReleaseLights();
        bound = aircraft;
        Transform frame = aircraft.transform;
        var go = new GameObject("BoscaliCockpitFlood");
        go.transform.SetParent(frame, false);
        go.transform.SetLocalPositionAndRotation(frame.InverseTransformPoint(camera.transform.position) + FloodOffset, Quaternion.LookRotation(new Vector3(0f, -1f, 0.35f), Vector3.forward));
        flood = go.AddComponent<Light>();
        flood.type = LightType.Spot;
        flood.spotAngle = FloodAngle;
        flood.innerSpotAngle = FloodAngle * 0.4f;
        flood.color = FloodColour;
        flood.range = FloodRange;
        flood.intensity = 0f;
        flood.shadows = LightShadows.None;
        flood.renderMode = LightRenderMode.ForcePixel;
        var burst = new GameObject("BoscaliCockpitFlash");
        burst.transform.SetParent(frame, false);
        flash = burst.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = ExplosionFlash.BlastColour;
        flash.range = FlashRange;
        flash.shadows = LightShadows.None;
        flash.renderMode = LightRenderMode.ForcePixel;
        flash.enabled = false;
    }
}

/// <summary>
/// Remembers the brightest recent flash from an explosion, own gunfire or a nuclear burst and how fast it fades; the
/// cockpit light and the visor tint read it.
/// </summary>
internal static class ExplosionFlash
{
    internal static readonly Color BlastColour = new Color(1f, 0.62f, 0.3f);
    internal static readonly Color GunColour = new Color(1f, 0.74f, 0.34f);
    internal static readonly Color NuclearColour = new Color(1f, 0.94f, 0.82f);

    private const float Reach = 1800f, Decay = 0.18f;
    private const float GunDecay = 0.065f;
    private const float NuclearReach = 35000f, NuclearDecay = 1.1f;

    private static float strength, decay = Decay, time = -10f;
    private static Color colour = BlastColour;

    internal static Vector3 At { get; private set; }

    internal static void Report(Vector3 position, Vector3 eye)
    {
        float d = Vector3.Distance(position, eye);
        if (d >= Reach) return;
        float s = (1f - d / Reach) * (1f - d / Reach);
        Push(position, s, Decay, BlastColour, Time.time);
    }

    internal static void ReportGun(Vector3 position, float impulse)
    {
        float s = GunStrength(impulse);
        if (s <= 0.01f) return;
        Push(position, s, GunDecay, GunColour, Time.time);
    }

    internal static void ReportNuclear(Vector3 position, Vector3 eye, float yieldKt)
    {
        float s = NuclearStrength(Vector3.Distance(position, eye), yieldKt);
        if (s <= 0.01f) return;
        Push(position, s, NuclearDecay, NuclearColour, Time.time);
    }

    internal static float GunStrength(float impulse)
    {
        if (impulse <= 0f || !Scalar.IsFinite(impulse)) return 0f;
        return Scalar.Clamp(0.18f + 0.32f * Scalar.Clamp01(impulse / 180f), 0.18f, 0.50f);
    }

    internal static float NuclearStrength(float distanceM, float yieldKt)
    {
        if (yieldKt < NuclearBlastMath.MinYieldKt || distanceM >= NuclearReach) return 0f;
        float proximity = 1f - distanceM / NuclearReach;
        float yieldBoost = Scalar.Clamp(0.75f + NuclearBlastMath.BlastScale(yieldKt) / 1000f, 0.75f, 1.5f);
        return Scalar.Clamp01(proximity * proximity * yieldBoost);
    }

    private static void Push(Vector3 position, float s, float tau, Color tint, float now)
    {
        if (s < Level(now)) return;
        strength = s;
        decay = tau;
        colour = tint;
        time = now;
        At = position;
    }

    internal static float Level(float now) => now < time ? 0f : strength * Mathf.Exp(-(now - time) / decay);

    internal static float Sample(float now, out Vector3 at, out Color tint)
    {
        at = At;
        tint = colour;
        return Level(now);
    }

    internal static void Reset()
    {
        strength = 0f;
        decay = Decay;
        time = -10f;
        colour = BlastColour;
        At = Vector3.zero;
    }
}
