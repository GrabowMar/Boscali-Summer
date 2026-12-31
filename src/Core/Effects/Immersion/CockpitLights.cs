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
    private static readonly Color LightningColour = new Color(0.66f, 0.80f, 1f);
    private const float CautionPeak = 0.5f;
    private const float LightningReach = 18000f;
    private MissileWarning warning;
    private Aircraft warnedFor;
    private const float FlashPeak = 2.2f, FlashRange = 4f, ScatterRange = 3.2f;

    private Aircraft bound;
    private Light flood, flash;
    private float flicker, level = 1f;
    private float smoothScatter;
    private Color smoothScatterColor = Color.white;
    private int mode = 1;

    private static float empTotal, empRemaining;
    private static uint empSeed;

    public float Intensity { get; private set; }
    public float ScatterIntensity => smoothScatter;

    internal static void TriggerEmpFlicker(float seconds, uint seed = 7400u)
    {
        if (!Scalar.IsFinite(seconds) || seconds <= 0.05f) return;
        if (seconds >= empRemaining)
        {
            empTotal = seconds;
            empRemaining = seconds;
            empSeed = seed;
        }
    }

    internal static void ClearEmpFlicker()
    {
        empTotal = empRemaining = 0f;
    }

    public void Tick(Aircraft aircraft, Camera camera, float sunHeight, bool enabled, float dt,
        Vector4 stormFlashGlobal = default, bool reducedFlashes = false,
        float ambient01 = 1f, float cloudDensity01 = 0f, float cloudShade01 = 0f, float precipitation01 = 0f,
        float directTrans01 = 1f, float sunFacing01 = 0f, Vector3 toSunWorld = default, float afterburner01 = 0f)
    {
        float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0f, sunHeight));
        CockpitAtmosphereMath.EvaluateCockpitScatter(
            sunHeight, ambient01, cloudDensity01, cloudShade01, precipitation01,
            directTrans01, sunFacing01, afterburner01,
            out float targetScatter, out float sr, out float sg, out float sb,
            out float overcastGloom, out float cloudWeight);

        float scatterAlpha = dt > 0f ? 1f - Mathf.Exp(-dt / 0.35f) : 1f;
        smoothScatter += (targetScatter - smoothScatter) * scatterAlpha;
        if (smoothScatter < 0.002f && targetScatter <= 0.002f) smoothScatter = 0f;
        smoothScatterColor = Color.Lerp(smoothScatterColor, new Color(sr, sg, sb), scatterAlpha);

        float floodLevel = mode == 0 ? 0f : mode == 2 ? 1f : CockpitAtmosphereMath.AutoFloodLevel(night, overcastGloom);
        float now = Time.time;
        Vector3 camPos = camera != null ? camera.transform.position : Vector3.zero;
        float burst = ExplosionFlash.Sample(now, out Vector3 burstAt, out Color burstColor);
        float storm = 0f;
        Vector3 stormAt = Vector3.zero;
        if (!reducedFlashes && stormFlashGlobal.w > 0.01f && camera != null && Datum.origin != null)
        {
            stormAt = new GlobalPosition(stormFlashGlobal.x, stormFlashGlobal.y, stormFlashGlobal.z).ToLocalPosition();
            float cloudBounce = CockpitAtmosphereMath.StormCloudBounceScale(cloudDensity01, cloudShade01);
            storm = Mathf.Clamp01(StormBounceLevel(Vector3.Distance(stormAt, camPos), stormFlashGlobal.w) * cloudBounce);
        }

        // SA-74N thermonuclear interior cabin bounce: actinic white -> molten gold -> firestorm crimson glow.
        float nukeBounce = 0f;
        Vector3 nukeAt = Vector3.zero;
        Color nukeColor = ExplosionFlash.NuclearColour;
        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        if (nuke.Active && camera != null)
        {
            float pulse = Mathf.Max(nuke.Flash01, nuke.Thermal01 * 0.90f);
            float glow = nuke.Firestorm01 * 0.35f;
            float drive = Mathf.Max(pulse, glow);
            if (drive > 0.01f)
            {
                nukeAt = nuke.PrimarySiteLocalPos + Vector3.up * Mathf.Max(nuke.PrimaryFireballAltM, 250f);
                float dist = Vector3.Distance(nukeAt, camPos);
                float reach = 95000f * Mathf.Clamp(nuke.PrimaryYieldScale, 0.45f, 1.45f);
                float falloff = 1f / (1f + (dist / reach) * (dist / reach));
                nukeBounce = Mathf.Clamp01(drive * falloff * (reducedFlashes ? 0.25f : 1.15f));
                Color actinic = new Color(0.76f, 0.91f, 1f);
                Color gold = nuke.PrimaryFireballColor.maxColorComponent > 0.05f ? nuke.PrimaryFireballColor : ExplosionFlash.NuclearColour;
                Color ember = new Color(1f, 0.36f, 0.12f);
                nukeColor = pulse >= glow ? Color.Lerp(gold, actinic, Mathf.Clamp01(nuke.Ion01 * 1.4f)) : ember;
            }
        }

        if (aircraft != warnedFor) { warnedFor = aircraft; warning = aircraft != null ? aircraft.GetComponent<MissileWarning>() : null; }
        bool inbound = warning != null && warning.knownMissiles != null && warning.knownMissiles.Count > 0;
        if (empRemaining > 0f) empRemaining = Mathf.Max(0f, empRemaining - dt);
        if (!enabled || aircraft == null || camera == null) { ReleaseLights(); return; }
        bool anyLight = floodLevel > 0.001f || burst > 0.001f || storm > 0.001f || nukeBounce > 0.001f || smoothScatter > 0.003f || inbound;
        if (!anyLight)
        {
            if (aircraft != bound) { ReleaseLights(); return; }
            if (flood != null && flood.enabled) flood.enabled = false;
            if (flash != null && flash.enabled) flash.enabled = false;
            Intensity = 0f;
            return;
        }
        if (aircraft != bound || flood == null) Bind(aircraft, camera);
        if (flood == null) { ReleaseLights(); return; }

        bool goggles = GameAccess.TryGetNightVisionState(out _, out bool nvg) && nvg;
        level = Mathf.MoveTowards(level, goggles ? 0f : 1f, dt * 2f);

        float caution = inbound ? CautionPeak * (0.55f + 0.45f * Mathf.Sin(now * Mathf.PI * 4f)) : 0f;
        float combined = Mathf.Max(nukeBounce, Mathf.Max(burst, storm));
        float blast = FlashPeak * combined;
        if (blast > 0.005f)
        {
            bool useNuke = nukeBounce >= burst && nukeBounce >= storm;
            bool useStorm = !useNuke && storm > burst;
            Vector3 sourceAt = useNuke ? nukeAt : useStorm ? stormAt : burstAt;
            Vector3 toward = sourceAt - camPos;
            flash.transform.position = camPos + (toward.sqrMagnitude > 0.04f ? toward.normalized : Vector3.up) * 1.6f;
            flash.color = useNuke ? nukeColor : useStorm ? LightningColour : burstColor;
            flash.range = FlashRange;
            // Under dark daytime storms or in-cloud lightning, keep crisp blue-violet dash bounce legible.
            float darkContrast = useStorm ? Mathf.Max(night, overcastGloom * 0.85f) : night;
            flash.intensity = blast * (useNuke ? Mathf.Lerp(0.75f, 1.2f, night) : Mathf.Lerp(0.42f, 1f, darkContrast));
            if (!flash.enabled) flash.enabled = true;
        }
        else if (smoothScatter * level > 0.003f)
        {
            // Reuse the cockpit flash point light for zero-extra-light atmospheric cloud scatter & golden sun bounce.
            Vector3 sunDir = toSunWorld.sqrMagnitude > 0.01f ? toSunWorld.normalized : Vector3.up;
            Vector3 scatterDir = Vector3.Lerp(sunDir, Vector3.up, cloudWeight);
            if (scatterDir.sqrMagnitude < 0.01f) scatterDir = Vector3.up;
            else scatterDir.Normalize();
            flash.transform.position = camPos + scatterDir * 1.8f;
            flash.color = smoothScatterColor;
            flash.range = ScatterRange;
            flash.intensity = smoothScatter * level;
            if (!flash.enabled) flash.enabled = true;
        }
        else if (flash.enabled)
        {
            flash.enabled = false;
        }

        float stutter = 1f;
        if (empRemaining > 0f && empTotal > 0.05f)
        {
            stutter = EmpBrownoutFactor(empTotal - empRemaining, empTotal, empSeed);
        }
        else if (flicker > 0f)
        {
            flicker -= dt;
            stutter = EmpBrownoutFactor(Mathf.Max(0f, 0.6f - flicker), 0.6f, 9137u);
        }
        Intensity = floodLevel * level * stutter;
        float warm = FloodPeak * Intensity, red = caution * level * stutter;
        flood.color = red > warm ? CautionColour : FloodColour;
        flood.intensity = Mathf.Max(warm, red);
        flood.enabled = flood.intensity > 0.001f;
    }

    private static float EmpBrownoutFactor(float elapsed, float duration, uint seed)
    {
        if (duration <= 0.05f || elapsed < 0f || elapsed >= duration) return 1f;
        float u = elapsed / duration;
        if (u < 0.18f) return 0.06f;
        uint bucket = (uint)(elapsed * 24f);
        float h = (Deterministic.Avalanche(unchecked(seed * 2654435761u + bucket * 7919u)) & 0xFFFFu) / 65535f;
        float recovery = Scalar.SmoothStep(0.68f, 1f, u);
        float sputter = h < Mathf.Lerp(0.48f, 0.14f, recovery) ? 0.12f : h > 0.86f ? 1f : Mathf.Lerp(0.42f, 0.92f, recovery);
        return Mathf.Clamp01(Mathf.Lerp(sputter, 1f, recovery * recovery));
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
        ClearEmpFlicker();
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
        smoothScatter = 0f;
        smoothScatterColor = Color.white;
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
    private const float NuclearReach = 115000f, NuclearDecay = 2.2f;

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
