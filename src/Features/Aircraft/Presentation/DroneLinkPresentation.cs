using System.Collections.Generic;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.Networking;
using TMPro;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class DroneView
{
    public Missile Missile;
    public VanguardRole Role;
    public string Callsign = "", Job = "", State = "";
    public bool Occupied;
    public float RangeM, BearingDeg, HeadingDeg, AltM, SpeedMs, Quality, Age;
    public string FlightState => Occupied ? "PILOTED" : "AUTO";
}

[DefaultExecutionOrder(100)]
internal sealed class DroneLinkService : MonoBehaviour, ISceneService, AircraftCapabilityState.Drones.IHandler
{
    private const float RefreshInterval = 0.2f, WantedFor = 0.5f, LostHold = 1.6f, SlewDegPerSec = 120f;
    private static readonly float[] ZoomFov = { 50f, 20f, 8f };
    private static readonly string[] ZoomWords = { "1X", "3X", "7X" };

    private VanguardNet net;
    private readonly List<DroneRoster.Entry> entries = new List<DroneRoster.Entry>(16);
    private readonly List<DroneView> views = new List<DroneView>(16);
    private readonly FeedCamera feed = new FeedCamera("BoscaliDroneFeed", 384, 216, FeedLook.Seeker, pointFilter: false) { Fps = 15f, FieldOfView = 50f };
    private Missile linked, lensOn;
    private string linkedName = "";
    private float nextRefresh, wantedUntil, switchedAt = -9f, lostAt = -9f, nextSpi;
    private bool feedLive;
    private int zoom;
    private Quaternion lens = Quaternion.identity;

    public void Configure(VanguardNet network) => net = network;

    public int Count { get; private set; }
    public int LinkedIndex { get; private set; } = -1;
    public DroneView Linked => LinkedIndex >= 0 ? views[LinkedIndex] : null;
    public Texture Feed
    {
        get
        {
            return feedLive || Lost ? feed.Texture : null;
        }
    }
    public bool Lost => Time.unscaledTime - lostAt < LostHold;
    public string LostName { get; private set; } = "";
    public float SinceSwitch => Time.unscaledTime - switchedAt;
    public string ZoomWord => ZoomWords[zoom];
    public string LookWord => feed.Look == FeedLook.WhiteHot ? "IR WHOT" : "EO DAY";
    public bool FeedShown { get; private set; }
    public Unit Mark => net != null && Own != null && Linked != null && Linked.Missile != null && Linked.Missile.owner == Own
        ? net.Designated : null;
    public bool Tracking { get; private set; }
    public string LensWord { get; private set; } = "STARE";
    public float LensElevation { get; private set; } = -DroneLink.StareDeg;
    public float LensAzimuth { get; private set; }
    public float FieldOfView => ZoomFov[zoom];
    public bool HasSpi { get; private set; }
    public float SpiSlantM { get; private set; }
    public Vector3 SpiGlobal { get; private set; }
    public int FrameNumber => Mathf.FloorToInt(Time.unscaledTime * feed.Fps);
    public Aircraft Own { get; private set; }

    public bool Project(Vector3 world, out Vector2 viewport) => feed.Project(world, out viewport);

    public bool MarkInView(out Vector2 viewport, out string name, out float rangeM)
    {
        viewport = default;
        name = "";
        rangeM = 0f;
        Unit mark = Mark;
        DroneView v = Linked;
        if (mark == null || v == null || v.Missile == null || !Project(mark.transform.position, out viewport)) return false;
        name = mark.unitName;
        rangeM = Vector3.Distance(mark.transform.position, v.Missile.transform.position);
        return viewport.x > 0f && viewport.x < 1f && viewport.y > 0f && viewport.y < 1f;
    }

    public bool Stores(out RemoraView view)
    {
        view = default;
        DroneView v = Linked;
        return v != null && v.Role == VanguardRole.Drone && v.Missile != null &&
            RemoraBoard.Views.TryGetValue(v.Missile.persistentID.Id, out view);
    }

    public void Want() => wantedUntil = Time.unscaledTime + WantedFor;
    public Texture WantFeed() { Want(); return Feed; }

    public bool Striking => MissionProfile.AllowsModule("vanguard") && net != null && net.Striking;
    public bool CanStrike => MissionProfile.AllowsModule("vanguard") && net != null && net.CanStrike;
    public bool RamMode => MissionProfile.AllowsModule("vanguard") && net != null && net.RamMode;
    public bool HasTacticalDrones => MissionProfile.AllowsModule("vanguard") && net != null && net.HasTacticalDrones;
    public string TacticalOrderBlock(DroneTacticalOrder order) => net != null ? net.TacticalOrderBlock(order) : "DRONE LINK UNAVAILABLE";
    public void IssueTacticalOrder(DroneTacticalOrder order) { if (MissionProfile.AllowsModule("vanguard") && net != null) net.IssueTacticalOrder(order); }
    public int Ready
    {
        get
        {
            int count = 0;
            foreach (DroneRoster.Entry entry in entries)
                if (Own != null && entry.Missile != null && entry.Missile.owner == Own && entry.Role == VanguardRole.Drone) count++;
            return count;
        }
    }

    public void Strike() { if (net != null) net.Strike(); }
    public void Screen() { if (net != null) net.Screen(); }
    public void ToggleRamMode() { if (net != null) net.SetRamMode(!RamMode); }

    public int Linkable => Count;
    public Unit Track(int index) => index >= 0 && index < Count ? views[index].Missile : null;
    public string Name(int index) => index >= 0 && index < Count ? views[index].Callsign : "";
    public string State(int index) => index >= 0 && index < Count ? views[index].State : "";
    private DroneRoster.Entry Entry(int index) => index >= 0 && index < entries.Count ? entries[index] : null;
    private static Player LocalPlayer() => GameManager.GetLocalPlayer(out Player player) ? player : null;

    public void Link(int index)
    {
        if (index < 0 || index >= Count || views[index].Missile == null) return;
        if (views[index].Missile != linked)
        {
            linked = views[index].Missile;
            linkedName = views[index].Callsign;
            switchedAt = Time.unscaledTime;
            feedLive = HasSpi = Tracking = false;
            AvUiSound.Play(AvUiCue.Navigate);
        }
        LinkedIndex = index;
        lostAt = -9f;
    }

    public bool Owns(int index) => Entry(index)?.Owner(LocalPlayer()) == true;
    public bool IsShared(int index) => Entry(index)?.Shared == true;
    public bool Piloting => DroneRoster.ControlledBy(LocalPlayer()) != null;

    public bool CanPilot(int index) => PilotBlock(index) == null;

    // Why the drone cannot be taken over right now, in words short enough for a menu row; null when it can.
    public string PilotBlock(int index)
    {
        DroneRoster.Entry entry = Entry(index);
        Player player = LocalPlayer();
        if (player == null || entry == null || !entry.VisibleTo(player)) return "NO DRONE SELECTED";
        if (!DronePilot.SupportsAircraft(player.Aircraft)) return "FLY YOUR AIRCRAFT FIRST";
        if (DroneRoster.ControlledBy(player) != null) return "ALREADY FLYING A DRONE";
        if (entry.Occupied) return "FLOWN BY A TEAMMATE";
        return DroneRoster.InRange(player, entry) ? null : "OUT OF LINK RANGE";
    }

    private static DronePilot Flown => DronePilot.Active != null && DronePilot.Active.Current != null ? DronePilot.Active : null;

    public string PilotWeapon
    {
        get
        {
            DronePilot pilot = Flown;
            string word = pilot != null ? pilot.WeaponWord : "";
            return word.Length > 0 ? word + " ×" + pilot.Ammunition() : word;
        }
    }

    public string PilotTarget
    {
        get
        {
            DronePilot pilot = Flown;
            return pilot != null && pilot.Lock != null ? (pilot.TargetHeld ? "HELD " : "AUTO ") + pilot.Lock.unitName.ToUpperInvariant() : "";
        }
    }

    public bool PilotCanSwitchWeapon => Flown != null && Flown.CanCycleWeapon;
    public bool PilotCanTarget => Flown != null && Flown.CanTarget;
    public bool PilotChase => Flown != null && Flown.ThirdPerson;
    public void PilotSwitchWeapon() { if (Flown != null) { Flown.CycleWeapon(); AvUiSound.Play(AvUiCue.Press); } }
    public void PilotNextTarget() { if (Flown != null) { Flown.NextTarget(); AvUiSound.Play(AvUiCue.Press); } }
    public void PilotSwitchView() { if (Flown != null) { Flown.SwitchView(); AvUiSound.Play(AvUiCue.Press); } }

    public void ToggleShare(int index)
    {
        DroneRoster.Entry entry = Entry(index);
        if (net != null && entry != null && entry.Owner(LocalPlayer()))
            net.SendDroneAction(entry.Missile, entry.Shared ? DroneAction.Private : DroneAction.Share);
    }

    public void Pilot(int index)
    {
        if (net == null || !CanPilot(index)) return;
        Link(index);
        net.SendDroneAction(entries[index].Missile, DroneAction.Pilot);
    }

    public void StopPiloting()
    {
        DroneRoster.Entry entry = DroneRoster.ControlledBy(LocalPlayer());
        if (entry == null) return;
        DronePilot pilot = DronePilot.Active;
        if (pilot != null && pilot.Current == entry.Missile) pilot.Release();
        else if (net != null) net.SendDroneAction(entry.Missile, DroneAction.Release);
    }

    public void ToggleFeed()
    {
        FeedShown = !FeedShown;
        if (FeedShown && Linked == null) Link(0);
        AvUiSound.Play(FeedShown ? AvUiCue.Engage : AvUiCue.Release);
    }

    public void ToggleLook()
    {
        feed.Look = feed.Look == FeedLook.WhiteHot ? FeedLook.Seeker : FeedLook.WhiteHot;
        switchedAt = Time.unscaledTime - 0.35f;
        AvUiSound.Play(AvUiCue.Press);
    }

    public void CycleZoom()
    {
        zoom = (zoom + 1) % ZoomFov.Length;
        AvUiSound.Play(AvUiCue.Press);
    }

    public void ResetForScene()
    {
        feed.Release();
        entries.Clear();
        views.Clear();
        linked = lensOn = null;
        Own = null;
        Count = 0;
        LinkedIndex = -1;
        linkedName = LostName = "";
        FeedShown = feedLive = HasSpi = Tracking = false;
        lostAt = switchedAt = -9f;
        nextRefresh = wantedUntil = nextSpi = 0f;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    private void LateUpdate()
    {
        DroneView v = Linked;
        feedLive = v != null && v.Quality > 0f && v.Missile != null && !v.Missile.disabled &&
            (Time.unscaledTime < wantedUntil || FeedShown && !Piloting);
        if (!feedLive)
        {
            feed.Idle();
            HasSpi = Tracking = false;
            return;
        }
        Transform t = v.Missile.transform;
        Vector3 at = t.position + t.forward * (v.Missile.maxRadius + 0.6f) - t.up * 0.3f;
        Quaternion want = Aim(v, t, at);
        lens = v.Missile != lensOn ? want : Quaternion.RotateTowards(lens, want, SlewDegPerSec * Time.deltaTime);
        lensOn = v.Missile;
        Vector3 look = lens * Vector3.forward;
        LensElevation = Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
        LensAzimuth = Mathf.DeltaAngle(DroneLink.Bearing(Vector3.zero, t.forward), DroneLink.Bearing(Vector3.zero, look));
        feed.FieldOfView = FieldOfView;
        feedLive = feed.Shoot(at, lens, Time.unscaledTime);
        if (Time.unscaledTime >= nextSpi) { nextSpi = Time.unscaledTime + RefreshInterval; Spi(at, look); }
    }

    private Quaternion Aim(DroneView v, Transform t, Vector3 at)
    {
        Vector3 flat = new Vector3(t.forward.x, 0f, t.forward.z);
        Quaternion ahead = Quaternion.LookRotation(flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward);
        Unit mark = v.Occupied ? null : Mark;
        Vector3 to = mark != null ? mark.transform.position - at : Vector3.zero;
        Tracking = to.sqrMagnitude > 1f && to.sqrMagnitude < DroneLink.MaxRangeM * DroneLink.MaxRangeM;
        LensWord = Tracking ? "TRK" : v.Occupied ? "FWD" : "STARE";
        return Tracking ? Quaternion.LookRotation(to) : ahead * Quaternion.Euler(v.Occupied ? DroneLink.ForwardDeg : DroneLink.StareDeg, 0f, 0f);
    }

    private void Spi(Vector3 at, Vector3 look)
    {
        Unit mark = Tracking ? Mark : null;
        Vector3 hit;
        if (mark != null) hit = mark.transform.position;
        else if (Physics.Raycast(at, look, out RaycastHit ray, DroneLink.MaxRangeM, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) hit = ray.point;
        else
        {
            float sea = look.y < -0.01f ? (at.y - Datum.LocalSeaY) / -look.y : float.MaxValue;
            if (sea < 0f || sea >= DroneLink.MaxRangeM) { HasSpi = false; return; }
            hit = at + look * sea;
        }
        HasSpi = true;
        SpiSlantM = Vector3.Distance(at, hit);
        SpiGlobal = hit.ToGlobalPosition().AsVector3();
    }

    private void Refresh()
    {
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            Own = null;
            entries.Clear();
            Count = 0;
            LinkedIndex = -1;
            linked = null;
            return;
        }
        Player player = LocalPlayer();
        Own = player != null && player.Aircraft != null && !player.Aircraft.disabled ? player.Aircraft : null;
        DroneRoster.Visible(player, entries);
        while (views.Count < entries.Count) views.Add(new DroneView());
        Count = entries.Count;

        int found = -1;
        Vector3 self = Own != null ? Own.GlobalPosition().AsVector3() : Vector3.zero;
        float linkScale = WatchtowerPod.LinkScale(Own);
        for (int i = 0; i < Count; i++)
        {
            DroneRoster.Entry entry = entries[i];
            Missile missile = entry.Missile;
            DroneView v = views[i];
            Vector3 pos = missile.GlobalPosition().AsVector3();
            v.Missile = missile;
            v.Role = entry.Role;
            v.Callsign = entry.Callsign;
            v.Job = DroneLink.Job(entry.Role);
            v.SpeedMs = missile.speed;
            v.AltM = pos.y;
            v.HeadingDeg = DroneLink.Bearing(Vector3.zero, missile.transform.forward);
            v.RangeM = Own != null ? Vector3.Distance(self, pos) : 0f;
            v.BearingDeg = DroneLink.Bearing(self, pos);
            v.Quality = Own != null ? DroneLink.Quality(v.RangeM, linkScale) : 0f;
            v.Age = Time.time - entry.SeenAt;
            v.Occupied = entry.Occupied;
            string state = entry.ControlledBy(player) ? "YOU ARE FLYING" : v.FlightState;
            v.State = Own != null ? state + " · " + AvNum.Fixed(v.RangeM / 1000f, 1) + " KM" : state;
            if (missile == linked) found = i;
        }
        if (LinkedIndex >= 0 && found < 0)
        {
            LostName = linkedName;
            lostAt = Time.unscaledTime;
            linked = null;
        }
        LinkedIndex = found;
        if (linked == null && Count > 0 && !Lost) Link(0);
    }
}

[DefaultExecutionOrder(50)]
internal sealed class DroneFlightView : MonoBehaviour, ISceneService
{
    private const float ChaseTilt = 12f;
    private Camera lens, stockCamera, stockCockpitCamera;
    private AudioListener listener, stockListener;
    private Canvas stockHud;
    private bool stockCameraEnabled, stockCockpitEnabled, stockListenerEnabled, stockHudEnabled;
    private float pan, tilt = ChaseTilt, distance = 1f, heading;

    internal static DroneFlightView Active { get; private set; }
    internal bool Presenting => lens != null && lens.isActiveAndEnabled;
    internal Camera Camera => Presenting ? lens : null;

    private void Awake() => Active = this;

    internal void ResetOrbit()
    {
        pan = 0f;
        tilt = ChaseTilt;
        distance = 1f;
    }

    internal void Orbit(Vector2 motion, float wheelSteps)
    {
        pan = Mathf.Repeat(pan + motion.x, 360f);
        tilt = Mathf.Clamp(tilt + motion.y, -75f, 75f);
        distance = Mathf.Clamp(distance - wheelSteps * 0.12f, 0.6f, 3f);
    }

    private void LateUpdate()
    {
        try { UpdateView(); }
        catch (System.Exception error)
        {
            End();
            PatchGuard.Report("DroneFlightView.LateUpdate", error);
            DronePilot pilot = DronePilot.Active;
            if (pilot != null) pilot.Release();
        }
    }

    private void UpdateView()
    {
        DronePilot pilot = DronePilot.Active;
        Missile drone = pilot != null ? pilot.Current : null;
        CameraStateManager scene = SceneSingleton<CameraStateManager>.i;
        Camera source = scene != null ? scene.mainCamera : null;
        if (Application.isBatchMode || drone == null || drone.disabled || source == null ||
            DynamicMap.mapMaximized || GameplayUI.GameIsPaused)
        {
            End();
            return;
        }

        if (stockCamera != source || lens == null)
        {
            End();
            Begin(scene, source);
        }

        Position(pilot, drone);

        if (stockHud != null && stockHud.enabled)
        {
            stockHudEnabled = true;
            stockHud.enabled = false;
        }
    }

    private void Begin(CameraStateManager scene, Camera source)
    {
        if (lens == null)
        {
            var eye = new GameObject("BoscaliDroneFlightCamera");
            eye.SetActive(false);
            eye.tag = "MainCamera";
            eye.transform.SetParent(transform, false);
            lens = eye.AddComponent<Camera>();
            listener = eye.AddComponent<AudioListener>();
            lens.enabled = false;
            listener.enabled = false;
            eye.SetActive(true);
        }
        lens.CopyFrom(source);
        lens.enabled = false;
        lens.targetTexture = null;
        lens.nearClipPlane = 0.3f;
        lens.cullingMask &= ~(PhysicsLayers.HUDMask.value | PhysicsLayers.CockpitMask.value);

        UniversalAdditionalCameraData data = lens.GetUniversalAdditionalCameraData();
        if (source.TryGetComponent(out UniversalAdditionalCameraData sourceData))
        {
            data.renderPostProcessing = sourceData.renderPostProcessing;
            data.volumeLayerMask = sourceData.volumeLayerMask;
            data.renderShadows = sourceData.renderShadows;
            data.requiresDepthOption = sourceData.requiresDepthOption;
            data.requiresColorOption = sourceData.requiresColorOption;
            data.antialiasing = sourceData.antialiasing;
            data.antialiasingQuality = sourceData.antialiasingQuality;
        }
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level != null && level.PostProcessing != null)
        {
            data.renderPostProcessing = true;
            data.volumeLayerMask = data.volumeLayerMask.value | (1 << level.PostProcessing.gameObject.layer);
        }

        stockCamera = source;
        stockCameraEnabled = source.enabled;
        source.enabled = false;
        Camera cockpit = scene.cockpitCamRender;
        if (cockpit != null && cockpit != source &&
            (!cockpit.TryGetComponent(out UniversalAdditionalCameraData cockpitData) || cockpitData.renderType == CameraRenderType.Base))
        {
            stockCockpitCamera = cockpit;
            stockCockpitEnabled = cockpit.enabled;
            cockpit.enabled = false;
        }
        stockListener = source.GetComponent<AudioListener>();
        if (stockListener != null)
        {
            stockListenerEnabled = stockListener.enabled;
            stockListener.enabled = false;
        }
        FlightHud hud = SceneSingleton<FlightHud>.i;
        Transform center = hud != null ? hud.GetHUDCenter() : null;
        stockHud = center != null ? center.GetComponentInParent<Canvas>(true) : null;
        stockHudEnabled = stockHud != null && stockHud.enabled;
        listener.enabled = stockListenerEnabled;
        lens.enabled = true;
    }

    private void Position(DronePilot pilot, Missile drone)
    {
        Transform model = drone.transform;
        float radius = Mathf.Max(0.5f, drone.maxRadius);
        Vector3 forward = model.forward;
        if (forward.x * forward.x + forward.z * forward.z > 0.001f)
            heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        if (!pilot.ThirdPerson)
        {
            Transform mount = pilot.WeaponMount;
            bool gun = pilot.GunView && mount != null;
            Transform sight = gun ? mount : model;
            lens.fieldOfView = 62f;
            lens.transform.SetPositionAndRotation(sight.position + sight.forward * (gun ? 0.5f : radius + 0.5f), sight.rotation);
            return;
        }

        Quaternion orbit = Quaternion.Euler(tilt, heading + pan, 0f);
        Vector3 pivot = model.position + Vector3.up * Mathf.Max(0.5f, radius * 0.45f);
        Vector3 eye = pivot - orbit * Vector3.forward * Mathf.Max(6f, radius * 3.5f) * distance;
        if (Physics.Linecast(pivot, eye, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            eye = hit.point + hit.normal * 0.4f;
        lens.fieldOfView = 68f;
        lens.transform.SetPositionAndRotation(eye, orbit);
    }

    internal void End()
    {
        if (lens != null) lens.enabled = false;
        if (listener != null) listener.enabled = false;
        if (stockCamera != null) stockCamera.enabled = stockCameraEnabled;
        if (stockCockpitCamera != null) stockCockpitCamera.enabled = stockCockpitEnabled;
        if (stockListener != null) stockListener.enabled = stockListenerEnabled;
        if (stockHud != null) stockHud.enabled = stockHudEnabled;
        stockCamera = stockCockpitCamera = null;
        stockListener = null;
        stockHud = null;
        stockCameraEnabled = stockCockpitEnabled = stockListenerEnabled = stockHudEnabled = false;
    }

    internal void HandBack(Aircraft aircraft)
    {
        End();
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (aircraft == null || aircraft.disabled || aircraft.HasEjected() || cameras == null ||
            cameras.followingUnit == aircraft || cameras.currentState == null || NetworkSceneSingleton<LevelInfo>.i == null ||
            !GameManager.GetLocalAircraft(out Aircraft local) || local != aircraft) return;

        bool wasOpen = DynamicMap.mapMaximized;
        try
        {
            cameras.SetFollowingUnit(aircraft);
            cameras.SwitchState(cameras.cockpitState);
        }
        catch (System.Exception error) { PatchGuard.Report("DroneFlightView.HandBack", error); }
        finally
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (wasOpen && !DynamicMap.mapMaximized && map != null) map.Maximize();
        }
    }

    public void ResetForScene()
    {
        End();
        if (lens != null) Destroy(lens.gameObject);
        lens = null;
        listener = null;
        ResetOrbit();
        heading = 0f;
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (Active == this) Active = null;
    }

    private void OnDisable() => End();
}

[DefaultExecutionOrder(51)]
internal sealed class DroneFlightHud : MonoBehaviour, ISceneService
{
    private const CursorFlags HudPointer = (CursorFlags)(1 << 16);
    private const float ImpactHorizon = 4f;
    private static readonly Color ButtonFill = new Color32(12, 23, 22, 235);

    private RectTransform surface, attitude, ladder, instruments;
    private TMP_Text speed, altitude, heading, throttle, verticalSpeed, stores, target, keys, viewMode, sight, lockMark, returnHint,
        pathMark, leadMark, offScreen, link, warning;
    private DroneAttitudeLadder attitudeInk;
    private Image returnButton;
    private DroneControlSettings bindings;
    private TMP_FontAsset font;
    private Material material;
    private bool pointer, returnPressed;
    private float nextReadout;
    private bool? shownMetric;
    private int shownSpeed, shownAltitude, shownHeading, shownThrottle, shownVerticalSpeed, shownLink, shownRange;
    private DroneWeapon shownWeapon;
    private int shownAmmo = -1;
    private Unit shownLock;
    private bool shownSearching, shownWeak;
    private int shownTargetState = -1;
    private KeyCode shownReturnKey;

    internal void Configure(DroneControlSettings settings) => bindings = settings;

    internal bool Visible => surface != null && surface.gameObject.activeInHierarchy;

    public void ResetForScene()
    {
        SetPointer(false);
        if (surface != null) Destroy(surface.gameObject);
        surface = null;
        font = null;
        material = null;
        shownLock = null;
        shownMetric = null;
    }

    private void OnDisable() => SetPointer(false);
    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        DronePilot pilot = DronePilot.Active;
        DroneFlightView presentation = DroneFlightView.Active;
        Camera camera = presentation != null ? presentation.Camera : null;
        Missile drone = pilot != null ? pilot.Current : null;
        if (drone == null || drone.disabled || camera == null || !DronePilotInput.CanReturn || PlayerSettings.cinematicMode)
        {
            SetPointer(false);
            if (Visible) surface.gameObject.SetActive(false);
            return;
        }

        if (surface == null) Build();
        if (!Visible)
        {
            surface.gameObject.SetActive(true);
            nextReadout = 0f;
            shownAmmo = -1;
        }

        bool focused = Application.isFocused;
        SetPointer(focused && DronePilotInput.PointerHeld && DronePilotInput.CanUseHudPointer);
        if (pointer && UpdatePointer(Input.mousePosition, Input.GetMouseButtonDown(0), Input.GetMouseButtonUp(0))) return;
        Transform body = drone.transform;
        Transform mount = pilot.WeaponMount;
        Vector3 aim = pilot.Weapon == DroneWeapon.Gun && mount != null
            ? mount.position + pilot.GunDirection * 800f
            : body.position + body.forward * 800f;
        Project(sight, camera, aim);
        Vector3 velocity = drone.rb != null ? drone.rb.velocity : Vector3.zero;
        if (velocity.sqrMagnitude > 1f) Project(pathMark, camera, body.position + velocity.normalized * 800f);
        else SetActive(pathMark.gameObject, false);
        Unit locked = pilot.Lock != null && !pilot.Lock.disabled ? pilot.Lock : null;
        Vector3 lockAt = locked != null ? pilot.LockPoint.ToLocalPosition() : Vector3.zero;
        bool boxed = locked != null && Project(lockMark, camera, lockAt);
        if (locked == null) SetActive(lockMark.gameObject, false);
        SetActive(offScreen.gameObject, locked != null && !boxed);
        if (locked != null && !boxed) PointTo(camera, lockAt);
        // The gun's lead: put the sight in it to hit. Rounds inherit the drone's velocity, so only the closing velocity counts.
        if (pilot.Weapon == DroneWeapon.Gun && mount != null && locked != null && pilot.LockReady)
            Project(leadMark, camera, mount.position + SentinelProfile.Lead(locked.transform.position - mount.position,
                (locked.rb != null ? locked.rb.velocity : Vector3.zero) - velocity, pilot.MuzzleSpeed, Physics.gravity));
        else SetActive(leadMark.gameObject, false);

        bool horizon = !pilot.ThirdPerson && !pilot.GunView;
        SetActive(attitude.gameObject, horizon);
        if (horizon)
        {
            Vector3 up = body.InverseTransformDirection(Vector3.up);
            float pitch = Mathf.Asin(Mathf.Clamp(up.z, -1f, 1f)) * Mathf.Rad2Deg;
            float bank = Mathf.Atan2(up.x, up.y) * Mathf.Rad2Deg;
            attitude.localRotation = Quaternion.Euler(0f, 0f, -bank);
            ladder.anchoredPosition = new Vector2(0f, -pitch * DroneAttitudeLadder.PixelsPerDegree);
        }

        if (Time.unscaledTime < nextReadout) return;
        nextReadout = Time.unscaledTime + 0.1f;
        UpdateReadouts(pilot, drone, locked);
    }

    private void UpdateReadouts(DronePilot pilot, Missile drone, Unit locked)
    {
        var palette = VanillaHudStyle.Colours;
        Color clear = palette.AllClear;
        AvBind.Color(speed, clear);
        AvBind.Color(altitude, clear);
        AvBind.Color(heading, clear);
        AvBind.Color(throttle, clear);
        AvBind.Color(verticalSpeed, clear);
        AvBind.Color(stores, clear);
        AvBind.Color(keys, clear);
        AvBind.Color(viewMode, clear);
        AvBind.Color(sight, clear);
        AvBind.Color(attitudeInk, clear);
        bool ready = locked != null && pilot.LockReady;
        Color lockColor = ready ? palette.Warning : clear;
        AvBind.Color(lockMark, lockColor);
        AvBind.Color(target, lockColor);

        bool metric = VanillaHudStyle.Metric;
        Vector3 velocity = drone.rb != null ? drone.rb.velocity : Vector3.zero;
        float speedMs = drone.LocalSim ? drone.speed : velocity.magnitude;
        bool unitsChanged = shownMetric != metric;
        shownMetric = metric;
        SetNumber(speed, ref shownSpeed, speedMs * (metric ? 3.6f : 1.944f), metric ? "{0:0} KM/H" : "{0:0} KT", unitsChanged);
        SetNumber(altitude, ref shownAltitude, drone.GlobalPosition().y * (metric ? 1f : 3.281f), metric ? "{0:0} M" : "{0:0} FT", unitsChanged);
        int bearing = Mathf.RoundToInt(DroneLink.Bearing(Vector3.zero, drone.transform.forward)) % 360;
        if (unitsChanged || shownHeading != bearing)
        {
            shownHeading = bearing;
            AvText.Set(heading, bearing.ToString("000"));
        }
        SetNumber(throttle, ref shownThrottle, pilot.Throttle * 100f, "THR {0:0}%", unitsChanged);
        // The link drops at its edge and the drone flies on without the pilot, so warn on the last fifth.
        float quality = pilot.LinkQuality;
        bool weak = quality < 0.2f;
        AvBind.Color(link, weak ? palette.Alert : clear);
        SetNumber(link, ref shownLink, quality * 100f, weak ? "LINK WEAK {0:0}%" : "LINK {0:0}%", unitsChanged || weak != shownWeak);
        shownWeak = weak;
        float toGround = SecondsToGround(drone.transform.position, velocity, speedMs);
        float toTarget = locked != null ? SecondsToTarget(drone.transform.position, velocity, locked) : float.PositiveInfinity;
        bool onTarget = toTarget < ImpactHorizon && toTarget <= toGround + 0.5f;
        float impactIn = onTarget ? toTarget : toGround;
        SetActive(warning.gameObject, impactIn < ImpactHorizon);
        if (impactIn < ImpactHorizon)
        {
            AvBind.Color(warning, onTarget ? palette.Warning : palette.Alert);
            warning.SetText(onTarget ? "IMPACT {0:0.0} S" : "PULL UP {0:0.0} S", impactIn);
        }
        float vertical = velocity.y * (metric ? 10f : 196.85f);
        int roundedVertical = Mathf.RoundToInt(vertical);
        if (unitsChanged || shownVerticalSpeed != roundedVertical)
        {
            shownVerticalSpeed = roundedVertical;
            verticalSpeed.SetText(metric ? "{0:0.0} M/S" : "{0:0} FT/MIN", roundedVertical * (metric ? 0.1f : 1f));
        }
        AvText.Set(viewMode, pilot.ThirdPerson ? "CHASE" : pilot.GunView ? "GUN VIEW" : string.Empty);

        int ammo = pilot.Ammunition();
        if (shownWeapon != pilot.Weapon || shownAmmo < 0) AvText.Set(keys, Legend(pilot));
        if (shownWeapon != pilot.Weapon || shownAmmo != ammo)
        {
            shownWeapon = pilot.Weapon;
            shownAmmo = ammo;
            string weapon = pilot.WeaponWord;
            AvText.Set(stores, weapon.Length > 0 ? weapon + "  " + ammo : "UNARMED");
        }
        bool searching = pilot.CanTarget;
        int range = locked != null ? Mathf.RoundToInt(FastMath.Distance(pilot.LockPoint, drone.GlobalPosition()) / 100f) : 0;
        int targetState = (pilot.TargetHeld ? 1 : 0) | (ready ? 2 : 0) | pilot.TargetIndex << 2 | pilot.TargetCount << 12 | (int)pilot.Weapon << 28;

        if (!ReferenceEquals(shownLock, locked) || shownSearching != searching || shownTargetState != targetState || shownRange != range)
        {
            shownLock = locked;
            shownSearching = searching;
            shownTargetState = targetState;
            shownRange = range;
            // HELD is the pilot's own pick, AUTO the nearest ahead; TRACK means turn onto it, or close in, before it can be fired at.
            string state = pilot.Weapon == DroneWeapon.None ? "MARK  " : !ready ? "TRACK  " : pilot.Weapon == DroneWeapon.Gun ? "IN RANGE  " : "LOCK  ";
            AvText.Set(target, locked != null
                ? (pilot.TargetHeld ? "HELD " : "AUTO ") + state + locked.unitName.ToUpperInvariant() +
                    "  " + AvNum.Fixed(range / 10f, 1) + " KM  " + pilot.TargetIndex + "/" + pilot.TargetCount
                : searching ? (pilot.TargetCount > 0 ? "SEARCHING  " + pilot.TargetCount + (pilot.HasPortGun ? " OFF GUN" : " OFF NOSE") : "SEARCHING")
                : string.Empty);
        }
        KeyCode key = bindings != null ? bindings.Release.Value : KeyCode.Backspace;
        if (shownReturnKey != key)
        {
            shownReturnKey = key;
            AvText.Set(returnHint, key == KeyCode.None ? "HOLD LEFT ALT TO CLICK" :
                "HOLD LEFT ALT TO CLICK   /   " + key.ToString().ToUpperInvariant());
        }
    }

    private string Legend(DronePilot pilot)
    {
        if (bindings == null) return string.Empty;
        string legend = pilot.Weapon == DroneWeapon.None ? string.Empty : "FIRE " + KeyName(bindings.Fire.Value) + "   ";
        if (pilot.CanCycleWeapon) legend += "WEAPON " + KeyName(bindings.CycleWeapon.Value) + "   ";
        if (pilot.CanTarget) legend += "TARGET " + KeyName(bindings.NextTarget.Value);
        return legend.TrimEnd();
    }

    // Seconds until the drone's straight path meets terrain, a structure or the sea.
    // shortcut: a straight line, no turn or gravity, so a hard pull can still show PULL UP briefly; curve it if pilots call it false.
    private static float SecondsToGround(Vector3 from, Vector3 velocity, float speed)
    {
        if (speed < 1f) return float.PositiveInfinity;
        float seconds = velocity.y < 0f ? (from.y - Datum.LocalSeaY) / -velocity.y : float.PositiveInfinity;
        return Physics.Raycast(from, velocity, out RaycastHit hit, speed * ImpactHorizon, (int)PhysicsLayers.StaticsMask)
            ? Mathf.Min(seconds, hit.distance / speed) : seconds;
    }

    // Seconds to the drone's closest pass on the marked target, when that pass would strike it.
    private static float SecondsToTarget(Vector3 from, Vector3 velocity, Unit target)
    {
        Vector3 to = target.transform.position - from;
        Vector3 closing = velocity - (target.rb != null ? target.rb.velocity : Vector3.zero);
        float t = Vector3.Dot(to, closing) / Mathf.Max(closing.sqrMagnitude, 1f), reach = target.maxRadius + 10f;
        return t > 0f && (to - closing * t).sqrMagnitude <= reach * reach ? t : float.PositiveInfinity;
    }

    // An arrow on an ellipse round the sight, turned towards a marked target that is off screen or behind.
    private void PointTo(Camera camera, Vector3 world)
    {
        Vector3 local = camera.transform.InverseTransformPoint(world);
        Vector2 way = new Vector2(local.x, local.y);
        way = way.sqrMagnitude > 1e-4f ? way.normalized : Vector2.down;
        offScreen.rectTransform.anchoredPosition = new Vector2(way.x * 400f, way.y * 150f);
        offScreen.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg);
    }

    private static string KeyName(KeyCode key) => key == KeyCode.Mouse0 ? "LMB" : key == KeyCode.Mouse1 ? "RMB" :
        key == KeyCode.Mouse2 ? "MMB" : key == KeyCode.None ? "GAME BIND" : key.ToString().ToUpperInvariant();

    private static void SetNumber(TMP_Text label, ref int previous, float reading, string format, bool force)
    {
        int rounded = Mathf.RoundToInt(reading);
        if (!force && previous == rounded) return;
        previous = rounded;
        label.SetText(format, rounded);
    }

    private void SetPointer(bool enable)
    {
        if (pointer == enable) return;
        pointer = enable;
        CursorManager.SetFlag(HudPointer, enable);
        returnPressed = false;
        AvBind.Color(returnButton, ButtonFill);
    }

    private bool UpdatePointer(Vector2 position, bool down, bool up)
    {
        bool overButton = RectTransformUtility.RectangleContainsScreenPoint(returnButton.rectTransform, position);
        if (down) returnPressed = overButton;
        bool click = returnPressed && overButton && up;
        if (up) returnPressed = false;
        AvBind.Color(returnButton, overButton ? (returnPressed ? new Color32(44, 94, 65, 249) : new Color32(25, 59, 45, 244)) : ButtonFill);
        DronePilot pilot = DronePilot.Active;
        if (!click || pilot == null || !pilot.RequestReturn()) return false;
        SetPointer(false);
        surface.gameObject.SetActive(false);
        return true;
    }

    private void Build()
    {
        var root = new GameObject("BoscaliDroneFlightHud", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(transform, false);
        surface = (RectTransform)root.transform;
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 112;
        canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        VanillaHudStyle.TryHudFont(out font, out material);

        instruments = Rect(surface, "Flight instruments", new Vector2(1400f, 700f), Vector2.zero);
        RectTransform attitudeMask = Rect(instruments, "Pitch limits", new Vector2(480f, 335f), Vector2.zero);
        attitudeMask.gameObject.AddComponent<RectMask2D>();
        attitude = Rect(attitudeMask, "Bank", Vector2.zero, Vector2.zero);
        ladder = Rect(attitude, "Pitch ladder", new Vector2(420f, 490f), Vector2.zero);
        attitudeInk = ladder.gameObject.AddComponent<DroneAttitudeLadder>();
        attitudeInk.raycastTarget = false;

        heading = Label(instruments, "Heading", string.Empty, 25f, 95f, 0f, 204f);
        Label(instruments, "Heading index", "-   |   -   |   V   |   -   |   -", 16f, 370f, 0f, 177f);
        viewMode = Label(instruments, "View", string.Empty, 14f, 190f, 0f, 238f);
        speed = Label(instruments, "Speed", string.Empty, 23f, 150f, -278f, 7f);
        altitude = Label(instruments, "Altitude", string.Empty, 23f, 150f, 278f, 7f);
        throttle = Label(instruments, "Throttle", string.Empty, 17f, 155f, -278f, -32f);
        verticalSpeed = Label(instruments, "Vertical speed", string.Empty, 17f, 160f, 278f, -32f);
        Label(instruments, "Speed index", "--", 22f, 30f, -187f, 7f);
        Label(instruments, "Altitude index", "--", 22f, 30f, 187f, 7f);
        stores = Label(instruments, "Selected weapon", string.Empty, 20f, 330f, 465f, 234f);
        target = Label(instruments, "Target", string.Empty, 16f, 450f, 465f, 205f);
        keys = Label(instruments, "Weapon keys", string.Empty, 13f, 450f, 465f, 179f);
        link = Label(instruments, "Link", string.Empty, 17f, 260f, -465f, 234f);
        warning = Label(instruments, "Impact warning", string.Empty, 24f, 300f, 0f, -110f);
        sight = Label(instruments, "Sight", "+", 27f, 90f, 0f, 0f);
        pathMark = Label(instruments, "Flight path", "-o-", 22f, 90f, 0f, 0f);
        lockMark = Label(instruments, "Lock", "<   >", 27f, 90f, 0f, 0f);
        leadMark = Label(instruments, "Gun lead", "(   )", 27f, 90f, 0f, 0f);
        offScreen = Label(instruments, "Target direction", ">", 34f, 60f, 0f, 0f);

        RectTransform menu = Rect(surface, "Aircraft handback", new Vector2(344f, 61f), new Vector2(0f, 33f));
        menu.anchorMin = menu.anchorMax = menu.pivot = new Vector2(0.5f, 0f);
        var menuCanvas = menu.gameObject.AddComponent<Canvas>();
        menuCanvas.overrideSorting = true;
        menuCanvas.sortingOrder = canvas.sortingOrder + 1;
        menuCanvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        returnButton = AvLay.Solid(menu, "Return to Aircraft", ButtonFill);
        RectTransform button = returnButton.rectTransform;
        button.anchorMin = Vector2.zero;
        button.anchorMax = Vector2.one;
        button.offsetMin = button.offsetMax = Vector2.zero;
        Label(button, "Label", "RETURN TO AIRCRAFT", 21f, 330f, 0f, 10f);
        returnHint = Label(button, "Shortcut", "HOLD LEFT ALT TO CLICK   /   BACKSPACE", 15f, 340f, 0f, -15f);
        shownReturnKey = KeyCode.Backspace;
        shownAmmo = -1;
        nextReadout = 0f;
    }

    private static RectTransform Rect(RectTransform parent, string name, Vector2 size, Vector2 position)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return rect;
    }

    private TMP_Text Label(RectTransform parent, string name, string value, float size, float width, float x, float y)
    {
        TMP_Text label = AvText.Make(parent, name, AvTextRole.DataSmall, value, TextAlignmentOptions.Center);
        if (font != null) label.font = font;
        if (material != null) label.fontSharedMaterial = material;
        label.raycastTarget = false;
        label.color = VanillaHudStyle.Colours.AllClear;
        AvText.Size(label, size);
        label.rectTransform.sizeDelta = new Vector2(width, 33f);
        label.rectTransform.anchoredPosition = new Vector2(x, y);
        return label;
    }

    private bool Project(TMP_Text marker, Camera camera, Vector3 world)
    {
        Vector3 point = camera.WorldToScreenPoint(world);
        Vector2 local = default;
        bool visible = point.z > 0f && point.x >= 0f && point.x <= Screen.width && point.y >= 0f && point.y <= Screen.height &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(instruments, point, null, out local);
        SetActive(marker.gameObject, visible);
        if (visible) marker.rectTransform.anchoredPosition = local;
        return visible;
    }

    private static void SetActive(GameObject item, bool visible)
    {
        if (item.activeSelf != visible) item.SetActive(visible);
    }

}

internal sealed class DroneAttitudeLadder : MaskableGraphic
{
    internal const float PixelsPerDegree = 7f;

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        for (int degrees = -30; degrees <= 30; degrees += 5)
        {
            float y = degrees * PixelsPerDegree;
            float inner = degrees == 0 ? 58f : 79f;
            float width = degrees == 0 ? 120f : degrees % 10 == 0 ? 55f : 25f;
            Bar(mesh, -inner - width, -inner, y);
            Bar(mesh, inner, inner + width, y);
        }
    }

    private void Bar(VertexHelper mesh, float left, float right, float y)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(new Vector3(left, y - 0.75f), color, Vector2.zero);
        mesh.AddVert(new Vector3(left, y + 0.75f), color, Vector2.zero);
        mesh.AddVert(new Vector3(right, y + 0.75f), color, Vector2.zero);
        mesh.AddVert(new Vector3(right, y - 0.75f), color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }
}
