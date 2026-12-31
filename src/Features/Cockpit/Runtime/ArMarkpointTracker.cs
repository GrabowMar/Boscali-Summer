using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Drops the local player's markpoint MK1 on the ground or sea where the target camera, the pilot's view or the nose
/// points, when the mark key is pressed.
/// </summary>
internal sealed class ArMarkpointTracker : ITickRunner, ISceneService
{
    private const string MarkpointLabel = "MK1";
    private const float MaxRayDistanceM = 60000f;
    private const float MinRayDistanceM = 10f;

    private QoLSettings settings;
    private bool enabledSetting = true;
    private KeyCode markKey = KeyCode.None;
    private KeyCode overrideKey = KeyCode.None;
    private bool hasOverrideKey;
    private bool active;
    private GlobalPosition globalPos;

    public void Configure(QoLSettings qol)
    {
        UnsubscribeSettings();
        settings = qol;
        if (settings != null)
        {
            if (settings.Enabled != null) settings.Enabled.SettingChanged += OnSettingsChanged;
            if (settings.MarkCameraKey != null) settings.MarkCameraKey.SettingChanged += OnSettingsChanged;
        }
        RefreshSettings();
        hasOverrideKey = false;
        overrideKey = KeyCode.None;
    }

    public void Configure(KeyCode key)
    {
        UnsubscribeSettings();
        settings = null;
        enabledSetting = true;
        markKey = KeyCode.None;
        overrideKey = key;
        hasOverrideKey = true;
    }

    private void OnSettingsChanged(object sender, System.EventArgs e) => RefreshSettings();

    private void RefreshSettings()
    {
        enabledSetting = settings == null || settings.Enabled == null || settings.Enabled.Value;
        markKey = settings != null && settings.MarkCameraKey != null ? settings.MarkCameraKey.Value : KeyCode.None;
    }

    private void UnsubscribeSettings()
    {
        if (settings == null) return;
        if (settings.Enabled != null) settings.Enabled.SettingChanged -= OnSettingsChanged;
        if (settings.MarkCameraKey != null) settings.MarkCameraKey.SettingChanged -= OnSettingsChanged;
    }

    public void Tick(float dt)
    {
        if (!enabledSetting) return;
        KeyCode key = hasOverrideKey ? overrideKey : markKey;
        if (key == KeyCode.None || !Input.GetKeyDown(key)) return;
        if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || MapTool.Typing()) return;
        DropBoresight();
    }

    public void DropBoresight()
    {
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft aircraft, allowEjected: true)) return;
        if (!TryGetRay(aircraft, out Vector3 origin, out Vector3 direction)) return;
        if (!TryIntersectSurface(origin, direction, out Vector3 hitPoint)) return;

        globalPos = hitPoint.ToGlobalPosition();
        active = true;
    }

    public void Clear()
    {
        active = false;
        globalPos = default;
    }

    public void ResetForScene() => Clear();

    internal void Teardown()
    {
        UnsubscribeSettings();
        Clear();
        settings = null;
        enabledSetting = true;
        markKey = KeyCode.None;
    }

    internal IMarkpointPort CreatePort() => new MarkpointPortAdapter(this);

    private sealed class MarkpointPortAdapter : IMarkpointPort
    {
        private readonly ArMarkpointTracker owner;

        public MarkpointPortAdapter(ArMarkpointTracker owner) => this.owner = owner;

        public bool Active => owner.active;
        public GlobalPosition GlobalPos => owner.globalPos;
        public string Label => MarkpointLabel;
        public void DropBoresight() => owner.DropBoresight();
        public void Clear() => owner.Clear();
    }

    private static bool TryGetRay(Aircraft aircraft, out Vector3 origin, out Vector3 direction)
    {
        if (aircraft.targetCam != null && aircraft.targetCam.isActiveAndEnabled &&
            NativeCamera.ReadMode(aircraft.targetCam) != TargetCam.CamMode.landingMode)
        {
            Camera tcam = NativeCamera.ReadCamera(aircraft.targetCam);
            if (tcam != null && tcam.enabled)
            {
                origin = tcam.transform.position;
                direction = tcam.transform.forward;
                return direction.sqrMagnitude > 1e-6f;
            }
        }

        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        if (cams != null && cams.currentState == cams.cockpitState && cams.mainCamera != null)
        {
            origin = cams.mainCamera.transform.position;
            direction = cams.mainCamera.transform.forward;
            return direction.sqrMagnitude > 1e-6f;
        }

        Transform boresight = aircraft.cockpit != null && aircraft.cockpit.xform != null
            ? aircraft.cockpit.xform
            : aircraft.transform;
        origin = boresight.position;
        direction = boresight.forward;
        return direction.sqrMagnitude > 1e-6f;
    }

    private static bool TryIntersectSurface(Vector3 origin, Vector3 direction, out Vector3 hitPoint)
    {
        direction.Normalize();
        float seaY = Datum.LocalSeaY;
        float bestDist = float.PositiveInfinity;
        hitPoint = default;

        if (Physics.Raycast(origin, direction, out RaycastHit hit, MaxRayDistanceM, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.point.y >= seaY - 0.5f && hit.distance >= MinRayDistanceM)
            {
                bestDist = hit.distance;
                hitPoint = hit.point;
            }
        }

        if (direction.y < -0.001f)
        {
            float waterDist = (seaY - origin.y) / direction.y;
            if (waterDist >= MinRayDistanceM && waterDist <= MaxRayDistanceM && waterDist < bestDist)
            {
                bestDist = waterDist;
                hitPoint = origin + direction * waterDist;
            }
        }

        return float.IsFinite(bestDist);
    }
}
