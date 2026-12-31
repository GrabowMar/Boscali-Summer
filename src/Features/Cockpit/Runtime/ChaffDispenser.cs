using System;
using System.Collections;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;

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

/// <summary>One bundle dropped: a joined pilot tells the host, and the host tells the others.</summary>
[NetworkMessage]
internal struct ChaffFireMessage
{
    public byte Protocol;
    public uint Unit;
}

/// <summary>
/// Fits chaff to aircraft that carry flares, fires it by key or countermeasure button, and lets the host decide which radar
/// missiles lose their target to it.
/// </summary>
internal sealed class ChaffDispenser : MonoBehaviour, ISceneService
{
    internal static ChaffDispenser Active { get; private set; }

    private const string DisplayName = "Chaff";
    internal const float ServiceSeconds = 0.5f;
    private const float BundleDrag = 0.02f;

    private const byte Version = 1;

    // A dispenser bolted to one aircraft: the local pilot's, or this machine's copy of another player's.
    private sealed class Mounted
    {
        internal Aircraft Owner;
        internal ChaffEjector Ejector;
        internal FlareEjector[] Flares;
        internal float Next;
        private int flaresBefore;
        private bool rearmPending;

        internal void Service()
        {
            int flaresNow = 0;
            foreach (FlareEjector flare in Flares) if (flare != null) flaresNow += flare.GetAmmo();
            bool pending = Owner.HasRequestedRearm;
            if (Ejector.ammo < Ejector.maxAmmo && ChaffRules.Refilled(rearmPending, pending, flaresBefore, flaresNow)) Ejector.ammo = Ejector.maxAmmo;
            rearmPending = pending;
            flaresBefore = flaresNow;
        }
    }

    private static readonly List<Missile> incoming = new List<Missile>();
    private static int incomingScanFrame = -1;
    private CockpitControlsSettings settings;
    private KeyCode chaffKey;
    private Aircraft owner;
    private Mounted mine;
    private readonly Dictionary<uint, Mounted> theirs = new Dictionary<uint, Mounted>();
    private readonly List<uint> staleTheirs = new List<uint>();
    private GameObject bundleHolder, bundle;
    private readonly ChaffVisuals visuals = new ChaffVisuals();
    private float salvoUntil, nextFire;
    private Sprite flareIcon;
    private int heldFrame = -10;

    private ChaffEjector ejector => mine?.Ejector;

    public bool Fitted => ejector != null;
    public int Ammo => ejector != null ? ejector.ammo : 0;
    public int MaxAmmo => ejector != null ? ejector.maxAmmo : 0;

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

    public void Configure(CockpitControlsSettings value)
    {
        UnsubscribeSettings();
        settings = value;
        if (settings != null && settings.ChaffKey != null)
            settings.ChaffKey.SettingChanged += OnChaffKeyChanged;
        chaffKey = settings != null && settings.ChaffKey != null ? settings.ChaffKey.Value : KeyCode.None;
        if (isActiveAndEnabled && settings != null) Active = this;
        else if (ReferenceEquals(Active, this)) Active = null;
    }

    private void OnEnable()
    {
        if (settings != null) Active = this;
    }

    private void OnDisable()
    {
        if (ReferenceEquals(Active, this)) Active = null;
    }

    private void OnChaffKeyChanged(object sender, EventArgs e) =>
        chaffKey = settings != null && settings.ChaffKey != null ? settings.ChaffKey.Value : KeyCode.None;

    private void UnsubscribeSettings()
    {
        if (settings != null && settings.ChaffKey != null)
            settings.ChaffKey.SettingChanged -= OnChaffKeyChanged;
        chaffKey = KeyCode.None;
    }

    public void Pop()
    {
        if (ejector != null && owner != null && !owner.disabled && owner.radarAlt >= 0.2f)
            salvoUntil = Time.timeSinceLevelLoad + ChaffRules.SalvoSeconds;
    }

    public void ResetForScene()
    {
        Drop();
        foreach (Mounted other in theirs.Values) if (other.Ejector != null) Destroy(other.Ejector.gameObject);
        theirs.Clear();
        staleTheirs.Clear();
        incoming.Clear();
        incomingScanFrame = -1;
        heldFrame = -10;
        if (bundleHolder != null) Destroy(bundleHolder);
        bundleHolder = null;
        bundle = null;
        visuals.Clear();
        Seduced = 0;
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        UnsubscribeSettings();
        ResetForScene();
        settings = null;
    }

    private void Update()
    {
        // A dedicated server is never configured: it only keeps the joined pilots' loads via CoreLoop ServiceAll.
        if (settings == null || !GameAccess.TryGetLiveLocalAircraft(out Aircraft aircraft, allowEjected: true)) return;
        if (aircraft != owner) Fit(aircraft);
        if (ejector == null) return;

        if (KeyPressed()) Pop();

        float now = Time.timeSinceLevelLoad;
        bool chosen = Selected && Time.frameCount - heldFrame <= 1;
        if (!ChaffRules.ShouldRun(now < salvoUntil, chosen, ejector.ammo) || now < nextFire) return;
        nextFire = now + ChaffRules.Interval;
        ejector.Fire();
        Tell(aircraft);
        if (GameAccess.IsServer()) Seduce(aircraft, false);
        aircraft.RequestRearm(); // The pilot's own flag too: the rearm that clears it refills the chaff.

        CountermeasureManager manager = aircraft.countermeasureManager;
        if (Selected) ShowSelected();
        else if (manager != null && manager.activeIndex.HasValue) manager.UpdateHUD();
    }

    internal void ServiceAll()
    {
        if (ejector != null && owner != null)
        {
            mine.Service();
            if (Selected) ShowSelected();
        }
        if (!GameAccess.IsServer()) return;
        if (theirs.Count == 0) return;
        staleTheirs.Clear();
        foreach (KeyValuePair<uint, Mounted> pair in theirs)
        {
            Mounted other = pair.Value;
            if (other == null || other.Owner == null || other.Owner.disabled || other.Ejector == null ||
                (other.Owner.Owner != null && !other.Owner.Owner.IsConnected))
                staleTheirs.Add(pair.Key);
            else
                other.Service();
        }
        for (int i = 0; i < staleTheirs.Count; i++)
        {
            uint key = staleTheirs[i];
            if (theirs.TryGetValue(key, out Mounted gone) && gone?.Ejector != null)
                Destroy(gone.Ejector.gameObject);
            theirs.Remove(key);
        }
        staleTheirs.Clear();
    }

    // Missiles are the host's to steer, so it hears of every bundle a joined pilot drops; the others only see it.
    private static void Tell(Aircraft aircraft)
    {
        NetHub net = NetHub.Live;
        if (net == null || !aircraft.persistentID.IsValid) return;
        var message = new ChaffFireMessage { Protocol = Version, Unit = aircraft.persistentID.Id };
        if (GameAccess.IsServer()) net.Broadcast(message);
        else net.SendToServer(message);
    }

    public static void Write(NetworkWriter w, ChaffFireMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Unit);
    }

    public static ChaffFireMessage Read(NetworkReader r)
    {
        var m = new ChaffFireMessage { Protocol = r.ReadByte() };
        if (m.Protocol == Version) m.Unit = r.ReadPackedUInt32();
        return m;
    }

    // Only for the aircraft the sender flies; the host counts its own load, so a client cannot drop more than it carries.
    internal void FromPilot(INetworkPlayer sender, ChaffFireMessage m)
    {
        if (!GameAccess.IsServer() || m.Protocol != Version || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.persistentID.Id != m.Unit || aircraft.Owner != sender || aircraft.disabled ||
            aircraft.radarAlt < 0.2f) return;
        Mounted other = Theirs(aircraft);
        if (other == null || other.Ejector.ammo <= 0 || Time.timeSinceLevelLoad < other.Next) return;
        other.Next = Time.timeSinceLevelLoad + ChaffRules.Interval * 0.5f;
        other.Ejector.Fire();
        Seduce(aircraft, true);
        aircraft.RequestRearm();
        NetHub net = NetHub.Live;
        if (net != null) net.Broadcast(m);
    }

    internal void FromHost(INetworkPlayer sender, ChaffFireMessage m)
    {
        if (GameAccess.IsServer() || m.Protocol != Version || !NetHub.IsCurrentServerPeer(sender) ||
            !new PersistentID { Id = m.Unit }.TryGetUnit(out Unit unit) || !(unit is Aircraft aircraft) ||
            GameManager.IsLocalAircraft(aircraft)) return;
        Mounted other = Theirs(aircraft);
        if (other == null) return;
        other.Ejector.ammo = other.Ejector.maxAmmo;
        other.Ejector.Fire();
    }

    private Mounted Theirs(Aircraft aircraft)
    {
        uint id = aircraft.persistentID.Id;
        if (theirs.TryGetValue(id, out Mounted other) && other.Ejector != null && other.Owner == aircraft) return other;
        other = Mount(aircraft);
        if (other == null) theirs.Remove(id);
        else theirs[id] = other;
        return other;
    }

    private bool KeyPressed() =>
        chaffKey != KeyCode.None && Input.GetKeyDown(chaffKey) && !GameplayUI.GameIsPaused && !InputFieldChecker.InsideInputField;

    private static void Seduce(Aircraft aircraft, bool remote)
    {
        List<Missile> known = null;
        if (remote)
        {
            int frame = Time.frameCount;
            if (incomingScanFrame != frame)
            {
                incomingScanFrame = frame;
                incoming.Clear();
                foreach (Unit unit in UnitRegistry.allUnits)
                    if (unit is Missile missile && missile != null && !missile.disabled) incoming.Add(missile);
            }
            known = incoming;
        }
        else
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (warning != null) known = warning.knownMissiles;
        }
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
                if (seeker == null) continue;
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

    private void Fit(Aircraft aircraft)
    {
        Drop();
        owner = aircraft;
        if (!aircraft.LocalSim) return;
        mine = Mount(aircraft);
        if (mine != null) flareIcon = mine.Ejector.displayImage;
    }

    private Mounted Mount(Aircraft aircraft)
    {
        // The fitted chaff is extra kit, so it rides with the Vanguard switch.
        if (!MissionProfile.AllowsModule("vanguard")) return null;
        GameObject go = null;
        try
        {
            FlareEjector[] flares = AircraftParts.Find<FlareEjector>(aircraft).ToArray();
            if (flares.Length == 0) return null;
            FlareEjector flare = flares[0];
            FlareEjector.EjectionPoint[] ports = flare.ejectionPoints;
            GameObject round = Bundle();
            if (ports == null || ports.Length == 0 || round == null) return null;

            var chaffPorts = new ChaffEjector.EjectionPoint[ports.Length];
            for (int i = 0; i < ports.Length; i++) chaffPorts[i] = new ChaffEjector.EjectionPoint { part = ports[i].part, transform = ports[i].transform };
            int flaresMax = 0;
            foreach (FlareEjector f in flares) if (f != null) flaresMax += f.GetMaxAmmo();
            if (flaresMax <= 0) return null; // an airframe without flares (the Palaglider) gets no chaff either
            int load = ChaffRules.Load(flaresMax);

            go = new GameObject("Boscali / Chaff");
            go.transform.SetParent(aircraft.transform, false);

            ChaffEjector fitted = go.AddComponent<ChaffEjector>();
            fitted.displayName = DisplayName;
            fitted.displayImage = flare.displayImage;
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
            var mounted = new Mounted { Owner = aircraft, Ejector = fitted, Flares = flares };
            mounted.Service();
            return mounted;
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("Autopilot: chaff dispenser not fitted (" + e.Message + ")");
            if (go != null) Destroy(go);
            return null;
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
        mine = null;
        owner = null;
        Selected = false;
        flareIcon = null;
        salvoUntil = nextFire = 0f;
    }
}
