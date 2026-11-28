using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.CockpitControls.Configuration;
using BoscaliSummer.Features.CockpitControls.Domain;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal sealed class ChaffDispenser : MonoBehaviour, ISceneService
    {
        private const string DisplayName = "Chaff";
        private const float ServiceSeconds = 0.5f, BundleDrag = 0.02f;

        private static readonly FieldInfo FlarePorts = AccessTools.Field(typeof(FlareEjector), "ejectionPoints");
        private static readonly FieldInfo FlareVelocity = AccessTools.Field(typeof(FlareEjector), "ejectionVelocity");
        private static readonly FieldInfo FlareVariance = AccessTools.Field(typeof(FlareEjector), "ejectionVelocityVariance");
        private static readonly FieldInfo FlareSound = AccessTools.Field(typeof(FlareEjector), "ejectionSound");
        private static readonly FieldInfo FlareVolume = AccessTools.Field(typeof(FlareEjector), "ejectionVolume");
        private static readonly FieldInfo ChaffPorts = AccessTools.Field(typeof(ChaffEjector), "ejectionPoints");
        private static readonly FieldInfo ChaffPrefab = AccessTools.Field(typeof(ChaffEjector), "chaffPrefab");
        private static readonly FieldInfo ChaffVelocity = AccessTools.Field(typeof(ChaffEjector), "ejectionVelocity");
        private static readonly FieldInfo ChaffVariance = AccessTools.Field(typeof(ChaffEjector), "ejectionVelocityVariance");
        private static readonly FieldInfo ChaffSound = AccessTools.Field(typeof(ChaffEjector), "ejectionSound");
        private static readonly FieldInfo ChaffVolume = AccessTools.Field(typeof(ChaffEjector), "ejectionVolume");
        private static readonly FieldInfo ChaffDoors = AccessTools.Field(typeof(ChaffEjector), "flareDoors");
        private static readonly FieldInfo ChaffInterval = AccessTools.Field(typeof(ChaffEjector), "ejectionInterval");
        private static readonly FieldInfo ChaffGrouping = AccessTools.Field(typeof(ChaffEjector), "ejectionGrouping");
        private static readonly FieldInfo ChaffMax = AccessTools.Field(typeof(ChaffEjector), "maxAmmo");
        private static readonly FieldInfo BundleTime = AccessTools.Field(typeof(RadarChaff), "chaffTime");
        private static readonly FieldInfo BundleDragField = AccessTools.Field(typeof(RadarChaff), "drag");
        private static readonly FieldInfo BundleParticles = AccessTools.Field(typeof(RadarChaff), "chaffParticles");
        private static readonly FieldInfo Stations = AccessTools.Field(typeof(CountermeasureManager), "countermeasureStations");

        private static readonly bool Supported =
            FlarePorts != null && FlareVelocity != null && FlareVariance != null && FlareSound != null && FlareVolume != null &&
            ChaffPorts != null && ChaffPrefab != null && ChaffVelocity != null && ChaffVariance != null && ChaffSound != null && ChaffVolume != null &&
            ChaffDoors != null && ChaffInterval != null && ChaffGrouping != null && ChaffMax != null &&
            BundleTime != null && BundleDragField != null && BundleParticles != null;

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

        public static ChaffDispenser Instance { get; private set; }

        public bool Fitted => ejector != null;
        public int Ammo => ejector != null ? ejector.ammo : 0;
        public int MaxAmmo => load;

        public static int Seduced { get; private set; }

        public bool Selected { get; private set; }

        public bool TakeNext(CountermeasureManager manager)
        {
            if (ejector == null || owner == null || manager != owner.countermeasureManager) return false;
            if (Selected) { Selected = false; return false; }
            if (!(Stations?.GetValue(manager) is ICollection stations) || !ChaffRules.NextIsChaff(manager.activeIndex, stations.Count)) return false;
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

        public void Configure(CockpitControlsSettings value)
        {
            settings = value;
            if (!Supported) Plugin.Logger?.LogWarning("Cockpit: the game's chaff classes changed; the chaff dispenser is off.");
        }

        public void Pop()
        {
            if (ejector != null) salvoUntil = Time.timeSinceLevelLoad + ChaffRules.SalvoSeconds;
        }

        public void ResetForScene()
        {
            Drop();
            if (bundleHolder != null) Destroy(bundleHolder);
            bundleHolder = null;
            bundle = null;
            visuals.Clear();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            ResetForScene();
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!Supported || settings == null) return;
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
            aircraft.RequestRearm();

            CountermeasureManager manager = aircraft.countermeasureManager;
            if (Selected) ShowSelected();
            else if (manager != null && manager.activeIndex != byte.MaxValue) manager.UpdateHUD();
        }

        private bool KeyPressed()
        {
            KeyCode key = settings.ChaffKey.Value;
            return key != KeyCode.None && Input.GetKeyDown(key) && !GameplayUI.GameIsPaused && !InputFieldChecker.InsideInputField;
        }

        private static void Seduce(Aircraft aircraft)
        {
            if (MissileSeekerField == null || SeekerTarget == null) return;
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            List<Missile> known = warning != null ? warning.knownMissiles : null;
            Vector3 track = aircraft.rb != null ? aircraft.rb.velocity.normalized : aircraft.transform.forward;
            for (int i = 0; known != null && i < known.Count; i++)
            {
                Missile m = known[i];
                if (m == null || m.disabled || m.targetID != aircraft.persistentID || !ChaffRules.IsRadarSeeker(m.GetSeekerType())) continue;
                Vector3 los = aircraft.transform.position - m.transform.position;
                float beam = 1f - Mathf.Abs(Vector3.Dot(los.normalized, track));
                if (UnityEngine.Random.value >= ChaffRules.SeduceChance(los.magnitude, beam)) continue;
                try
                {
                    var seeker = MissileSeekerField.GetValue(m) as MissileSeeker;
                    if (seeker is SARHSeeker) SarhTransform?.SetValue(seeker, null);
                    SeekerTarget.SetValue(seeker, null);
                    m.SetTarget(null);
                    m.SetProxyFuse(null, null);
                    Seduced++;
                    Plugin.Logger?.LogInfo("Chaff: " + m.GetSeekerType() + " missile seduced at " + Mathf.RoundToInt(los.magnitude) + " m, beam " + beam.ToString("F2"));
                }
                catch (Exception e) { Plugin.Logger?.LogDebug("Chaff: seduction failed (" + e.Message + ")"); }
            }
        }

        private static readonly FieldInfo MissileSeekerField = AccessTools.Field(typeof(Missile), "seeker");
        private static readonly FieldInfo SeekerTarget = AccessTools.Field(typeof(MissileSeeker), "targetUnit");
        private static readonly FieldInfo SarhTransform = AccessTools.Field(typeof(SARHSeeker), "targetTransform");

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
            if (!aircraft.IsServer) return;
            try
            {
                flares = aircraft.GetComponentsInChildren<FlareEjector>(true);
                if (flares.Length == 0) return;
                FlareEjector flare = flares[0];
                flareIcon = flare.displayImage;
                var ports = FlarePorts.GetValue(flare) as FlareEjector.EjectionPoint[];
                GameObject round = Bundle();
                if (ports == null || ports.Length == 0 || round == null) return;

                var chaffPorts = new ChaffEjector.EjectionPoint[ports.Length];
                for (int i = 0; i < ports.Length; i++) chaffPorts[i] = new ChaffEjector.EjectionPoint { part = ports[i].part, transform = ports[i].transform };
                int flaresMax = 0;
                foreach (FlareEjector f in flares) if (f != null) { flaresMax += f.GetMaxAmmo(); flaresBefore += f.GetAmmo(); }
                load = ChaffRules.Load(flaresMax);

                var go = new GameObject("Boscali / Chaff");
                go.transform.SetParent(aircraft.transform, false);

                ChaffEjector fitted = go.AddComponent<ChaffEjector>();
                fitted.displayName = DisplayName;
                fitted.displayImage = flareIcon;
                fitted.ammo = load;
                ChaffMax.SetValue(fitted, load);
                ChaffPorts.SetValue(fitted, chaffPorts);
                ChaffPrefab.SetValue(fitted, round);
                ChaffDoors.SetValue(fitted, Array.CreateInstance(ChaffDoors.FieldType.GetElementType(), 0));
                ChaffVelocity.SetValue(fitted, FlareVelocity.GetValue(flare));
                ChaffVariance.SetValue(fitted, FlareVariance.GetValue(flare));
                ChaffSound.SetValue(fitted, FlareSound.GetValue(flare));
                ChaffVolume.SetValue(fitted, FlareVolume.GetValue(flare));
                ChaffInterval.SetValue(fitted, ChaffRules.Interval * 0.5f);
                ChaffGrouping.SetValue(fitted, ChaffRules.Grouping);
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
            BundleTime.SetValue(chaff, ChaffRules.BundleSeconds);
            BundleDragField.SetValue(chaff, BundleDrag);
            BundleParticles.SetValue(chaff, particles);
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
}
