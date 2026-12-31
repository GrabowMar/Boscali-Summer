using System.Collections.Generic;
using BepInEx.Bootstrap;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Domain;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Saves frame time on this machine by hiding models, particles and lights of far units and, on clients, thinning far
/// tracers and skipping turret target searches.
/// </summary>
internal sealed class ClientSavings : MonoBehaviour, ISceneService
{
    internal static ClientSavings Active { get; private set; }

    private const string ForeignGuid = "Apul.NO_Optimisation";
    private const float SweepSeconds = 0.5f;
    private const int MaxChecksPerFrame = 128;

    private PerformanceSettings settings;
    private bool skipRemoteTurretSearch;
    private bool thinDistantTracers;
    private bool sleepDistantUnits;
    private bool active;
    private bool foreign;
    private readonly Dictionary<Unit, Asleep> asleep = new Dictionary<Unit, Asleep>();
    private readonly Stack<Asleep> pool = new Stack<Asleep>();
    private readonly HashSet<Unit> targetSet = new HashSet<Unit>();
    private readonly List<Unit> staleKeys = new List<Unit>(16);
    private static readonly List<Renderer> scratchRenderers = new List<Renderer>(32);
    private static readonly List<ParticleSystem> scratchParticles = new List<ParticleSystem>(16);
    private static readonly List<Light> scratchLights = new List<Light>(8);
    private int eyeFrame = -1;
    private int targetFrame = -1;
    private float nextPrune;
    private Vector3 eye;
    private uint rng = 0xA341316Cu;
    private int cursor;

    private bool Client => active && settings != null && !foreign && !GameManager.IsHeadless;
    internal bool SkipTurretSearch =>
        Client && !GameAccess.IsServer() &&
        (FxBus.Profile.SkipRemoteTurretSearch ||
         (FxBus.EffectiveOptTier == OptimizationTier.Off && skipRemoteTurretSearch));

    private float ActiveTracerThinStartM
    {
        get
        {
            float m = FxBus.Profile.TracerThinStartM;
            if (m > 0f) return m;
            return FxBus.EffectiveOptTier == OptimizationTier.Off && thinDistantTracers
                ? ClientTuningMath.ReducedMeters : 0f;
        }
    }

    private float ActiveSleepMeters
    {
        get
        {
            float m = FxBus.Profile.UnitSleepMeters;
            if (m > 0f) return m;
            return FxBus.EffectiveOptTier == OptimizationTier.Off && sleepDistantUnits
                ? ClientTuningMath.UnitSleepMeters : 0f;
        }
    }

    internal bool HasSleeping => active && asleep.Count > 0;
    internal static bool IsForeignOwned => Chainloader.PluginInfos.ContainsKey(ForeignGuid);
    internal bool Sleeping(Unit unit) => active && asleep.Count > 0 && asleep.ContainsKey(unit);

    public void Configure(PerformanceSettings config)
    {
        UnsubscribeSettings();
        settings = config;
        if (settings != null)
        {
            settings.SkipRemoteTurretSearch.SettingChanged += OnSettingsChanged;
            settings.ThinDistantTracers.SettingChanged += OnSettingsChanged;
            settings.SleepDistantUnits.SettingChanged += OnSettingsChanged;
        }
        foreign = Chainloader.PluginInfos.ContainsKey(ForeignGuid);
        active = isActiveAndEnabled && settings != null;
        if (active) Active = this;
        else if (ReferenceEquals(Active, this)) Active = null;
        RefreshSettings();
        ResetForScene();
    }

    private void OnSettingsChanged(object sender, System.EventArgs e) => RefreshSettings();

    private void RefreshSettings()
    {
        skipRemoteTurretSearch = settings != null && settings.SkipRemoteTurretSearch.Value;
        thinDistantTracers = settings != null && settings.ThinDistantTracers.Value;
        sleepDistantUnits = settings != null && settings.SleepDistantUnits.Value;
    }

    private void UnsubscribeSettings()
    {
        if (settings == null) return;
        settings.SkipRemoteTurretSearch.SettingChanged -= OnSettingsChanged;
        settings.ThinDistantTracers.SettingChanged -= OnSettingsChanged;
        settings.SleepDistantUnits.SettingChanged -= OnSettingsChanged;
    }

    public void ResetForScene()
    {
        WakeAll();
        targetSet.Clear();
        staleKeys.Clear();
        cursor = 0;
        eyeFrame = -1;
        targetFrame = -1;
        nextPrune = 0f;

        bool found = Chainloader.PluginInfos.ContainsKey(ForeignGuid);
        if (found && !foreign)
            Plugin.Logger?.LogInfo("Performance: NO_Optimisation is installed; its client patches are used instead of the built-in ones.");
        foreign = found;
    }

    private void OnEnable()
    {
        active = isActiveAndEnabled && settings != null;
        if (active) Active = this;
    }

    private void OnDisable()
    {
        active = false;
        if (ReferenceEquals(Active, this)) Active = null;
        WakeAll();
    }

    private void OnDestroy()
    {
        active = false;
        if (ReferenceEquals(Active, this)) Active = null;
        WakeAll();
        pool.Clear();
        targetSet.Clear();
        staleKeys.Clear();
        UnsubscribeSettings();
        settings = null;
    }

    private void Update()
    {
        float sleepMeters = Client ? ActiveSleepMeters : 0f;
        if (sleepMeters <= 0f)
        {
            if (asleep.Count > 0) WakeAll();
            return;
        }
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        List<Unit> units = UnitRegistry.allUnits;
        if (cams == null || cams.mainCamera == null || units == null || units.Count == 0)
        {
            WakeAll();
            return;
        }
        Vector3 from = cams.transform.position;

        int checks = Mathf.Clamp(Mathf.CeilToInt(units.Count * Time.unscaledDeltaTime / SweepSeconds),
            1, Mathf.Min(MaxChecksPerFrame, units.Count));
        for (int i = 0; i < checks; i++)
        {
            if (cursor >= units.Count) cursor = 0;
            Unit unit = units[cursor++];
            if (unit != null) Check(unit, from, cams, sleepMeters);
        }

        if (asleep.Count > 0 && Time.unscaledTime >= nextPrune)
        {
            nextPrune = Time.unscaledTime + 1f;
            PruneDead();
        }
    }

    private void Check(Unit unit, Vector3 from, CameraStateManager cams, float sleepMeters)
    {
        bool sleeping = asleep.ContainsKey(unit);
        bool far = !unit.disabled && (unit is Aircraft || unit is GroundVehicle || unit is Ship) && !Promoted(unit, cams) &&
            ClientTuningMath.ShouldSleep((unit.transform.position - from).sqrMagnitude, sleeping, sleepMeters);
        if (far == sleeping) return;
        if (far)
        {
            Asleep state = pool.Count > 0 ? pool.Pop() : new Asleep();
            state.Sleep(this, unit);
            asleep[unit] = state;
        }
        else Wake(unit);
    }

    private void Wake(Unit unit)
    {
        if (!asleep.TryGetValue(unit, out Asleep state)) return;
        asleep.Remove(unit);
        state.Wake();
        pool.Push(state);
    }

    private bool Promoted(Unit unit, CameraStateManager cams)
    {
        if (cams.followingUnit == unit || GameManager.IsLocalAircraft(unit)) return true;
        if (targetFrame != Time.frameCount)
        {
            targetFrame = Time.frameCount;
            targetSet.Clear();
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            List<Unit> targets = hud != null ? hud.GetTargetList() : null;
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Unit target = targets[i];
                    if (target != null) targetSet.Add(target);
                }
            }
        }
        return targetSet.Contains(unit);
    }

    private void PruneDead()
    {
        staleKeys.Clear();
        foreach (Unit key in asleep.Keys)
            if (key == null) staleKeys.Add(key);
        for (int i = 0; i < staleKeys.Count; i++)
        {
            Unit key = staleKeys[i];
            if (asleep.TryGetValue(key, out Asleep state))
            {
                asleep.Remove(key);
                state.Wake();
                pool.Push(state);
            }
        }
        staleKeys.Clear();
    }

    private void WakeAll()
    {
        foreach (Asleep state in asleep.Values)
        {
            state.Wake();
            pool.Push(state);
        }
        asleep.Clear();
    }

    internal bool KeepTracer(Vector3 muzzle, bool tracer)
    {
        if (!Client || GameAccess.IsServer()) return true;
        float thinM = ActiveTracerThinStartM;
        if (thinM <= 0f) return true;
        if (eyeFrame != Time.frameCount)
        {
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            if (cams == null) return true;
            eyeFrame = Time.frameCount;
            eye = cams.transform.position;
        }
        float keep = ClientTuningMath.TracerKeep((muzzle - eye).sqrMagnitude, tracer, thinM);
        if (keep >= 1f) return true;
        if (keep <= 0f) return false;

        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
        return (rng & 0x00FFFFFFu) * (1f / 16777216f) < keep;
    }

    /// <summary>
    /// Safe single-player / host / client tracer-mesh thinning: only clears the visual-only TracerView flag
    /// for distant non-player fire while keeping 100% of bullet ballistics and ACMI telemetry intact.
    /// </summary>
    internal bool KeepVisualTracerOnly(Vector3 muzzle, Unit owner)
    {
        if (!Client) return true;
        float thinM = FxBus.Profile.TracerThinStartM;
        if (thinM <= 0f || ACMITelemetryManager.IsRecording) return true;
        if (owner != null && (GameManager.IsLocalAircraft(owner) || ReferenceEquals(owner, FxFrame.FollowingUnit)))
            return true;
        float distSq = FxFrame.SqrDistanceToCamera(muzzle);
        float keep = ClientTuningMath.TracerKeep(distSq, tracer: true, thinM);
        if (keep >= 1f) return true;
        if (keep <= 0f) return false;

        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
        return (rng & 0x00FFFFFFu) * (1f / 16777216f) < keep;
    }

    private sealed class Asleep
    {
        private ClientSavings host;
        private Unit owner;
        private readonly List<Renderer> renderers = new List<Renderer>(16);
        private readonly List<bool> hidden = new List<bool>(16);
        private readonly List<ParticleSystem> particles = new List<ParticleSystem>(8);
        private readonly List<bool> playing = new List<bool>(8);
        private readonly List<Light> lights = new List<Light>(4);
        private readonly List<bool> lit = new List<bool>(4);

        public void Sleep(ClientSavings ownerHost, Unit unit)
        {
            host = ownerHost;
            owner = unit;
            renderers.Clear();
            hidden.Clear();
            particles.Clear();
            playing.Clear();
            lights.Clear();
            lit.Clear();

            scratchRenderers.Clear();
            unit.GetComponentsInChildren(true, scratchRenderers);
            for (int i = 0; i < scratchRenderers.Count; i++)
            {
                Renderer renderer = scratchRenderers[i];
                if (renderer == null) continue;
                renderers.Add(renderer);
                hidden.Add(renderer.forceRenderingOff);
                renderer.forceRenderingOff = true;
            }
            scratchRenderers.Clear();

            scratchParticles.Clear();
            unit.GetComponentsInChildren(true, scratchParticles);
            for (int i = 0; i < scratchParticles.Count; i++)
            {
                ParticleSystem system = scratchParticles[i];
                if (system == null) continue;
                particles.Add(system);
                bool activeSystem = system.isPlaying;
                playing.Add(activeSystem);
                if (activeSystem) system.Pause(false);
            }
            scratchParticles.Clear();

            scratchLights.Clear();
            unit.GetComponentsInChildren(true, scratchLights);
            for (int i = 0; i < scratchLights.Count; i++)
            {
                Light light = scratchLights[i];
                if (light == null) continue;
                lights.Add(light);
                lit.Add(light.enabled);
                light.enabled = false;
            }
            scratchLights.Clear();

            owner.onDisableUnit += host.Wake;
        }

        public void Wake()
        {
            if (owner != null && host != null) owner.onDisableUnit -= host.Wake;
            for (int i = 0; i < renderers.Count; i++)
                if (renderers[i] != null) renderers[i].forceRenderingOff = hidden[i];
            for (int i = 0; i < particles.Count; i++)
                if (particles[i] != null && playing[i] && particles[i].isPaused) particles[i].Play(false);
            for (int i = 0; i < lights.Count; i++)
                if (lights[i] != null) lights[i].enabled = lit[i];
            renderers.Clear();
            hidden.Clear();
            particles.Clear();
            playing.Clear();
            lights.Clear();
            lit.Clear();
            owner = null;
            host = null;
        }
    }
}
