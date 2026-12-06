using System.Collections.Generic;
using BepInEx.Bootstrap;
using UnityEngine;
using BoscaliSummer.Features.Cockpit.Domain;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal sealed class ClientSavings : MonoBehaviour, ISceneService
{
    private const string ForeignGuid = "Apul.NO_Optimisation";
    private const float SweepSeconds = 0.5f;
    private const int MaxChecksPerFrame = 128;

    private PerformanceSettings settings;
    private bool active;
    private bool foreign;
    private readonly Dictionary<Unit, Asleep> asleep = new Dictionary<Unit, Asleep>();
    private int eyeFrame = -1;
    private Vector3 eye;
    private uint rng = 0xA341316Cu;
    private int cursor;

    private bool Client => active && settings != null && !foreign && !GameManager.IsHeadless;
    internal bool SkipTurretSearch =>
        Client && settings.SkipRemoteTurretSearch.Value && !GameAccess.IsServer();
    private bool ThinTracers =>
        Client && settings.ThinDistantTracers.Value && !GameAccess.IsServer();

    internal bool HasSleeping => active && asleep.Count > 0;
    internal static bool IsForeignOwned => Chainloader.PluginInfos.ContainsKey(ForeignGuid);
    internal bool Sleeping(Unit unit) => active && asleep.Count > 0 && asleep.ContainsKey(unit);

    public void Configure(PerformanceSettings config)
    {
        settings = config;
        foreign = Chainloader.PluginInfos.ContainsKey(ForeignGuid);
        active = isActiveAndEnabled && settings != null;
        ResetForScene();
    }

    public void ResetForScene()
    {
        WakeAll();
        cursor = 0;
        eyeFrame = -1;

        bool found = Chainloader.PluginInfos.ContainsKey(ForeignGuid);
        if (found && !foreign)
            Plugin.Logger?.LogInfo("Performance: NO_Optimisation is installed; its client patches are used instead of the built-in ones.");
        foreign = found;
    }

    private void OnEnable() => active = isActiveAndEnabled && settings != null;

    private void OnDisable()
    {
        active = false;
        WakeAll();
    }

    private void OnDestroy()
    {
        active = false;
        WakeAll();
        settings = null;
    }

    private void Update()
    {
        if (!Client || !settings.SleepDistantUnits.Value)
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
            if (unit != null) Check(unit, from, cams);
        }
    }

    private void Check(Unit unit, Vector3 from, CameraStateManager cams)
    {
        bool sleeping = asleep.ContainsKey(unit);
        bool far = !unit.disabled && (unit is Aircraft || unit is GroundVehicle || unit is Ship) && !Promoted(unit, cams) &&
            ClientTuningMath.ShouldSleep((unit.transform.position - from).sqrMagnitude, sleeping);
        if (far == sleeping) return;
        if (far) asleep[unit] = new Asleep(this, unit);
        else Wake(unit);
    }

    private void Wake(Unit unit)
    {
        if (!asleep.TryGetValue(unit, out Asleep state)) return;
        asleep.Remove(unit);
        state.Wake();
    }

    private static bool Promoted(Unit unit, CameraStateManager cams)
    {
        if (cams.followingUnit == unit || GameManager.IsLocalAircraft(unit)) return true;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        List<Unit> targets = hud != null ? hud.GetTargetList() : null;
        return targets != null && targets.Contains(unit);
    }

    private void WakeAll()
    {
        foreach (Asleep state in asleep.Values) state.Wake();
        asleep.Clear();
    }

    internal bool KeepTracer(Vector3 muzzle, bool tracer)
    {
        if (!ThinTracers) return true;
        if (eyeFrame != Time.frameCount)
        {
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            if (cams == null) return true;
            eyeFrame = Time.frameCount;
            eye = cams.transform.position;
        }
        float keep = ClientTuningMath.TracerKeep((muzzle - eye).sqrMagnitude, tracer);
        if (keep >= 1f) return true;
        if (keep <= 0f) return false;

        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
        return (rng & 0x00FFFFFFu) * (1f / 16777216f) < keep;
    }

    private sealed class Asleep
    {
        private readonly ClientSavings host;
        private readonly Unit owner;
        private readonly Renderer[] renderers;
        private readonly bool[] hidden;
        private readonly ParticleSystem[] particles;
        private readonly bool[] playing;
        private readonly Light[] lights;
        private readonly bool[] lit;

        public Asleep(ClientSavings host, Unit unit)
        {
            this.host = host;
            owner = unit;
            renderers = unit.GetComponentsInChildren<Renderer>(true);
            particles = unit.GetComponentsInChildren<ParticleSystem>(true);
            lights = unit.GetComponentsInChildren<Light>(true);
            hidden = new bool[renderers.Length];
            playing = new bool[particles.Length];
            lit = new bool[lights.Length];
            for (int i = 0; i < renderers.Length; i++) hidden[i] = renderers[i].forceRenderingOff;
            for (int i = 0; i < particles.Length; i++) playing[i] = particles[i].isPlaying;
            for (int i = 0; i < lights.Length; i++) lit[i] = lights[i].enabled;
            foreach (Renderer renderer in renderers) renderer.forceRenderingOff = true;
            foreach (ParticleSystem system in particles) if (system.isPlaying) system.Pause(false);
            foreach (Light light in lights) light.enabled = false;
            owner.onDisableUnit += host.Wake;
        }

        public void Wake()
        {
            if (owner != null) owner.onDisableUnit -= host.Wake;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) renderers[i].forceRenderingOff = hidden[i];
            for (int i = 0; i < particles.Length; i++)
                if (particles[i] != null && playing[i] && particles[i].isPaused) particles[i].Play(false);
            for (int i = 0; i < lights.Length; i++)
                if (lights[i] != null) lights[i].enabled = lit[i];
        }
    }
}
