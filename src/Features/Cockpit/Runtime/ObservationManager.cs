using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal sealed class ObservationManager : MonoBehaviour, ISceneService
{
    private const float LifetimeSeconds = 120f;

    private ObservationPoint? current;
    private readonly RaycastHit[] hits = new RaycastHit[64];
    private QoLSettings settings;
    private Aircraft owner;
    private FactionHQ faction;
    public string Status { get; private set; } = "No camera mark.";

    public void Configure(QoLSettings config) => settings = config;

    public bool CanCapture => TryOwnship(out Aircraft aircraft) &&
        NativeCamera.TryGet(aircraft, out _, out _);

    private bool Enabled => settings != null && settings.Enabled.Value && settings.ObservationEnabled.Value &&
        MissionProfile.AllowsModule("qol");

    private bool TryOwnship(out Aircraft aircraft)
    {
        aircraft = null;
        if (!Enabled || Application.isBatchMode ||
            GameplayUI.GameIsPaused || !GameManager.GetLocalAircraft(out aircraft) || aircraft == null ||
            aircraft.disabled || aircraft.HasEjected() || aircraft.Player == null || !aircraft.Player.IsLocalPlayer ||
            aircraft.cockpit == null || aircraft.cockpit.IsDetached()) return false;
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        return view != null && view.followingUnit == aircraft;
    }

    private void Update()
    {
        TryGet(out _);
        if (Enabled && !InputFieldChecker.InsideInputField && !GameplayUI.GameIsPaused &&
            ForeignMods.KeyDown(settings.MarkCameraKey.Value)) Capture();
    }

    public bool Capture()
    {
        Clear();
        if (!TryOwnship(out Aircraft aircraft) || !NativeCamera.TryGet(aircraft, out Camera camera, out string mode))
        {
            Status = "Native camera unavailable.";
            return false;
        }

        float range = Mathf.Min(60000f, camera.farClipPlane);
        if (!float.IsFinite(range) || range <= 0f)
        {
            Status = "Camera range unavailable.";
            return false;
        }
        Ray ray = new Ray(camera.transform.position, camera.transform.forward);
        int count = Physics.RaycastNonAlloc(ray, hits, range, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        if (count == hits.Length)
        {
            Status = "View obstructed: mark not resolved.";
            return false;
        }
        int nearest = -1;
        for (int i = 0; i < count; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null || collider.transform.IsChildOf(aircraft.transform)) continue;
            UnitPart part = collider.GetComponentInParent<UnitPart>();
            if (part != null && part.parentUnit == aircraft) continue;
            if (nearest < 0 || hits[i].distance < hits[nearest].distance) nearest = i;
        }
        if (nearest < 0)
        {
            Status = "No surface in camera view.";
            return false;
        }
        GlobalPosition position = hits[nearest].point.ToGlobalPosition();
        if (!StoreSet(new ObservationPoint(position.x, position.y, position.z,
            Time.unscaledTime, hits[nearest].distance, mode)))
        {
            Status = "Camera mark invalid.";
            return false;
        }
        owner = aircraft;
        faction = aircraft.NetworkHQ;
        Status = "Camera point marked. Select support, then CALL AT MARK.";
        return true;
    }

    public bool TryGet(out ObservationPoint point)
    {
        point = default;

        if (owner == null)
        {
            if (!ReferenceEquals(owner, null)) Clear();
            return false;
        }
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        if (!Enabled || owner.disabled ||
            !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft != owner ||
            view == null || view.followingUnit != owner || aircraft.HasEjected() ||
            aircraft.Player == null || !aircraft.Player.IsLocalPlayer || aircraft.NetworkHQ != faction ||
            aircraft.cockpit == null || aircraft.cockpit.IsDetached())
        {
            Clear();
            return false;
        }
        if (StoreTryGet(Time.unscaledTime, out point)) return true;
        Clear();
        Status = "Camera mark expired. Mark again.";
        return false;
    }

    public void Clear()
    {
        current = null;
        System.Array.Clear(hits, 0, hits.Length);
        owner = null;
        faction = null;
        Status = "No camera mark.";
    }

    public void ResetForScene() => Clear();
    private void OnDisable() => Clear();

    private bool StoreSet(ObservationPoint point)
    {
        current = null;
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) ||
            !float.IsFinite(point.RecordedAt) || point.RecordedAt < 0f ||
            !float.IsFinite(point.Range) || point.Range <= 0f || point.Range > 60000f ||
            string.IsNullOrEmpty(point.Source)) return false;
        current = point;
        return true;
    }

    private bool StoreTryGet(float now, out ObservationPoint point)
    {
        point = default;
        if (!current.HasValue) return false;
        float age = now - current.Value.RecordedAt;
        if (!float.IsFinite(age) || age < 0f || age >= LifetimeSeconds)
        {
            current = null;
            return false;
        }
        point = current.Value;
        return true;
    }
}
