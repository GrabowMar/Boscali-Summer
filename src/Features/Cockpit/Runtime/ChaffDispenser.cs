using System;
using System.Collections;
using System.Collections.Generic;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class ChaffRules
{
    public const int MinLoad = 32;
    public const int Grouping = 2;
    public const float Interval = 0.08f, SalvoSeconds = 0.3f, BundleSeconds = 6f;

    public static int Load(int flaresMax) => flaresMax > MinLoad ? flaresMax : MinLoad;

    public static bool NextIsChaff(int activeIndex, int stationCount) =>
        stationCount > 0 && activeIndex >= stationCount - 1;

    public static bool ShouldRun(bool salvo, bool selectedAndHeld, int ammo) =>
        (salvo || selectedAndHeld) && ammo > 0;

    public static bool IsRadarSeeker(string seekerType)
    {
        if (string.IsNullOrEmpty(seekerType)) return false;
        return seekerType.IndexOf("SARH", StringComparison.OrdinalIgnoreCase) >= 0
            || seekerType.IndexOf("ARH", StringComparison.OrdinalIgnoreCase) >= 0
            || seekerType.IndexOf("Radar", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static float SeduceChance(float rangeM, float beam)
    {
        if (float.IsNaN(rangeM) || float.IsNaN(beam) || rangeM <= 0f) return 0f;
        float range = Mathf.Clamp(rangeM / 6000f, 0.2f, 1.3f);
        float aspect = 0.35f + 0.65f * Mathf.Clamp01(beam);
        return Mathf.Clamp(0.22f * range * aspect, 0.03f, 0.38f);
    }

    public static bool Refilled(bool wasPending, bool pending, int flaresBefore, int flaresNow) =>
        (wasPending && !pending) || flaresNow > flaresBefore;
}

internal sealed class ChaffDispenser : MonoBehaviour, ISceneService
{
    private const string DisplayName = "Chaff";
    private const float ServiceSeconds = 0.5f, BundleDrag = 0.02f;

    private CockpitControlsSettings settings;
    private Aircraft owner;
    private ChaffEjector ejector;
    private FlareEjector[] flares = Array.Empty<FlareEjector>();
    private GameObject bundleHolder, bundle;
    private readonly ChaffVisuals visuals = new ChaffVisuals();
    private int load, flaresBefore;
    private bool rearmPending;
    private float salvoUntil, nextFire, nextService;
    private Sprite flareIcon;
    private int heldFrame = -10;

    public bool Fitted => ejector != null;
    public int Ammo => ejector != null ? ejector.ammo : 0;
    public int MaxAmmo => load;

    public static int Seduced { get; private set; }

    public bool Selected { get; private set; }

    public bool TakeNext(CountermeasureManager manager)
    {
        if (ejector == null || owner == null || manager != owner.countermeasureManager) return false;
        if (Selected) { Selected = false; return false; }
        if (!(AircraftReadout.Stations(manager) is ICollection stations) || !ChaffRules.NextIsChaff(manager.activeIndex ?? byte.MaxValue, stations.Count)) return false;
        if (owner.countermeasureTrigger) owner.Countermeasures(false, manager.activeIndex);
        Selected = true;
        ShowSelected();
        return true;
    }

    public bool TakeTrigger(Aircraft aircraft, bool active)
    {
        if (!Selected || !active || aircraft != owner) return false;
        heldFrame = Time.frameCount;
        return true;
    }

    public Countermeasure SelectedFor(CountermeasureManager manager) =>
        Selected && owner != null && manager == owner.countermeasureManager ? ejector : null;

    public void Deselect() => Selected = false;

    private void ShowSelected()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || ejector == null || hud.aircraft != owner) return;
        hud.DisplayCountermeasures(DisplayName, flareIcon, ejector.ammo);
        hud.DisplayCountermeasureAmmo(ejector.ammo);
    }

    public void Configure(CockpitControlsSettings value) => settings = value;

    public void Pop()
    {
        if (ejector != null && owner != null && !owner.disabled && owner.radarAlt >= 0.2f)
            salvoUntil = Time.timeSinceLevelLoad + ChaffRules.SalvoSeconds;
    }

    public void ResetForScene()
    {
        Drop();
        if (bundleHolder != null) Destroy(bundleHolder);
        bundleHolder = null;
        bundle = null;
        visuals.Clear();
        Seduced = 0;
    }

    private void OnDestroy()
    {
        ResetForScene();
        settings = null;
    }

    private void Update()
    {
        if (settings == null) return;
        if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
        if (aircraft != owner) Fit(aircraft);
        if (ejector == null) return;

        float now = Time.timeSinceLevelLoad;
        if (now >= nextService) { nextService = now + ServiceSeconds; Service(aircraft); }
        if (KeyPressed()) Pop();

        bool chosen = Selected && Time.frameCount - heldFrame <= 1;
        if (!ChaffRules.ShouldRun(now < salvoUntil, chosen, ejector.ammo) || now < nextFire) return;
        nextFire = now + ChaffRules.Interval;
        ejector.Fire();
        Seduce(aircraft);
        if (GameAccess.IsServer()) aircraft.RequestRearm();

        CountermeasureManager manager = aircraft.countermeasureManager;
        if (Selected) ShowSelected();
        else if (manager != null && manager.activeIndex.HasValue) manager.UpdateHUD();
    }

    private bool KeyPressed()
    {
        KeyCode key = settings.ChaffKey.Value;
        return key != KeyCode.None && Input.GetKeyDown(key) && !GameplayUI.GameIsPaused && !InputFieldChecker.InsideInputField;
    }

    private static void Seduce(Aircraft aircraft)
    {
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        List<Missile> known = warning != null ? warning.knownMissiles : null;
        Vector3 track = aircraft.rb != null ? aircraft.rb.linearVelocity.normalized : aircraft.transform.forward;
        for (int i = 0; known != null && i < known.Count; i++)
        {
            Missile m = known[i];
            if (m == null || m.disabled || m.targetID != aircraft.persistentID || !ChaffRules.IsRadarSeeker(m.GetSeekerType())) continue;
            Vector3 los = aircraft.transform.position - m.transform.position;
            float beam = 1f - Mathf.Abs(Vector3.Dot(los.normalized, track));
            if (UnityEngine.Random.value >= ChaffRules.SeduceChance(los.magnitude, beam)) continue;
            try
            {
                MissileSeeker seeker = m.seeker;
                if (seeker is SARHSeeker sarh) sarh.targetTransform = null;
                seeker.targetUnit = null;
                m.SetTarget(null);
                m.SetProxyFuse(null, null);
                Seduced++;
                Plugin.Logger?.LogInfo("Chaff: " + m.GetSeekerType() + " missile seduced at " + Mathf.RoundToInt(los.magnitude) + " m, beam " + beam.ToString("F2"));
            }
            catch (Exception e) { Plugin.Logger?.LogDebug("Chaff: seduction failed (" + e.Message + ")"); }
        }
    }

    private void Service(Aircraft aircraft)
    {
        int flaresNow = 0;
        foreach (FlareEjector flare in flares) if (flare != null) flaresNow += flare.GetAmmo();
        bool pending = aircraft.HasRequestedRearm;
        if (ejector.ammo < load && ChaffRules.Refilled(rearmPending, pending, flaresBefore, flaresNow)) ejector.ammo = load;
        rearmPending = pending;
        flaresBefore = flaresNow;
        if (Selected) ShowSelected();
    }

    private void Fit(Aircraft aircraft)
    {
        Drop();
        owner = aircraft;
        // The fitted chaff is extra kit, so it rides with the Vanguard switch.
        if (!aircraft.IsServer || !MissionProfile.AllowsModule("vanguard")) return;
        try
        {
            flares = AircraftParts.Find<FlareEjector>(aircraft).ToArray();
            if (flares.Length == 0) return;
            FlareEjector flare = flares[0];
            flareIcon = flare.displayImage;
            FlareEjector.EjectionPoint[] ports = flare.ejectionPoints;
            GameObject round = Bundle();
            if (ports == null || ports.Length == 0 || round == null) return;

            var chaffPorts = new ChaffEjector.EjectionPoint[ports.Length];
            for (int i = 0; i < ports.Length; i++) chaffPorts[i] = new ChaffEjector.EjectionPoint { part = ports[i].part, transform = ports[i].transform };
            int flaresMax = 0;
            foreach (FlareEjector f in flares) if (f != null) { flaresMax += f.GetMaxAmmo(); flaresBefore += f.GetAmmo(); }
            if (flaresMax <= 0) return; // an airframe without flares (the Palaglider) gets no chaff either
            load = ChaffRules.Load(flaresMax);

            var go = new GameObject("Boscali / Chaff");
            go.transform.SetParent(aircraft.transform, false);

            ChaffEjector fitted = go.AddComponent<ChaffEjector>();
            fitted.displayName = DisplayName;
            fitted.displayImage = flareIcon;
            fitted.ammo = load;
            fitted.maxAmmo = load;
            fitted.ejectionPoints = chaffPorts;
            fitted.chaffPrefab = round;
            fitted.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
            fitted.ejectionVelocity = flare.ejectionVelocity;
            fitted.ejectionVelocityVariance = flare.ejectionVelocityVariance;
            fitted.ejectionSound = flare.ejectionSound;
            fitted.ejectionVolume = flare.ejectionVolume;
            fitted.ejectionInterval = ChaffRules.Interval * 0.5f;
            fitted.ejectionGrouping = ChaffRules.Grouping;
            fitted.aircraft = aircraft;
            ejector = fitted;
            rearmPending = aircraft.HasRequestedRearm;
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("Autopilot: chaff dispenser not fitted (" + e.Message + ")");
            Drop();
            owner = aircraft;
        }
    }

    private GameObject Bundle()
    {
        if (bundle != null) return bundle;
        if (Datum.origin == null) return null;

        bundleHolder = new GameObject("Boscali / Chaff Bundle Holder");
        bundleHolder.SetActive(false);
        bundleHolder.transform.SetParent(transform, false);
        var go = new GameObject("Boscali Chaff Bundle");
        go.transform.SetParent(bundleHolder.transform, false);

        ParticleSystem particles = go.AddComponent<ParticleSystem>();

        visuals.Configure(particles, Datum.origin, ChaffRules.BundleSeconds);

        RadarChaff chaff = go.AddComponent<RadarChaff>();
        chaff.chaffTime = ChaffRules.BundleSeconds;
        chaff.drag = BundleDrag;
        chaff.chaffParticles = particles;
        bundle = go;
        return bundle;
    }

    private void Drop()
    {
        if (ejector != null) Destroy(ejector.gameObject);
        ejector = null;
        owner = null;
        Selected = false;
        flareIcon = null;
        flares = Array.Empty<FlareEjector>();
        load = 0;
        flaresBefore = 0;
        rearmPending = false;
        salvoUntil = nextFire = nextService = 0f;
    }
}
