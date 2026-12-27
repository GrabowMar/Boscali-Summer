using System;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The interiors of ground vehicles for unit control (UnitCockpitPorts), our own vehicles and the game's. Which one a vehicle
// has is GroundCockpits' table. Its eyes are a node of our own art; on the game's models they are measured once, from the
// meshes, so that every variant of a chassis fits.
internal sealed class GroundCockpitProvider : IUnitCockpitPort
{
    private const float MinTurretTop = 0.3f, MaxTurretOver = 1f; // where the roof of a crewed turret can be: over the root, over the stated height

    public bool Has(Unit unit) => TryGet(unit, out GroundVehicle vehicle, out GroundCockpit cockpit, out GroundSeat seat) &&
        AssetStore.Has(cockpit.Model) && (seat.Kind != GroundSeatKind.Node || FindNode(vehicle.transform, seat.Node) != null);

    public UnitCockpit Open(Unit unit)
    {
        if (!TryGet(unit, out GroundVehicle vehicle, out GroundCockpit cockpit, out GroundSeat place)) return null;
        Transform seat = Seat(vehicle, place, out GameObject own);
        if (seat == null) return null;
        var set = new GroundArtSet(interior: true);
        GameObject root = GroundArt.BuildInterior(cockpit, vehicle, set);
        if (root == null)
        {
            set.Release();
            if (own != null) Object.Destroy(own);
            return null;
        }

        root.transform.localScale = Vector3.one * cockpit.Scale;
        root.AddComponent<GroundCockpitRoom>().Configure(set, own);
        var open = new UnitCockpit
        {
            Root = root,
            Seat = seat,
            Ride = cockpit.Ride,
            Scale = cockpit.Scale,
            Station = cockpit.Station,
            WheelTurnDeg = cockpit.WheelTurnDeg,
            Wheel = FindNode(root.transform, "steer"),
            LeftStick = FindNode(root.transform, "stick_l"),
            RightStick = FindNode(root.transform, "stick_r"),
            Lever = FindNode(root.transform, "lever_gear"),
        };
        Transform axis = FindNode(root.transform, "steer_axis");
        if (open.Wheel != null)
        {
            open.WheelAxis = axis != null
                ? (At(root.transform, axis) - At(root.transform, open.Wheel)).normalized
                : Vector3.back;
        }
        AddScreen(open, "screen_drive", UnitCockpitScreenUse.Drive);
        AddScreen(open, "screen_weapon", UnitCockpitScreenUse.Weapon);
        AddScreen(open, "screen_status", UnitCockpitScreenUse.Status);
        AddScreen(open, "screen_turret", UnitCockpitScreenUse.Turret);
        return open;
    }

    public void Close(UnitCockpit cockpit)
    {
        if (cockpit == null || cockpit.Root == null) return; // gone with its vehicle, which released it
        if (cockpit.Root.TryGetComponent(out GroundCockpitRoom room)) room.Release();
        Object.Destroy(cockpit.Root);
        cockpit.Root = null;
    }

    private static bool TryGet(Unit unit, out GroundVehicle vehicle, out GroundCockpit cockpit, out GroundSeat seat)
    {
        cockpit = null;
        seat = default;
        vehicle = unit as GroundVehicle;
        return vehicle != null && vehicle.definition != null && GroundCockpits.TryGet(vehicle.definition.jsonKey, out cockpit, out seat);
    }

    // The displays carry no turn of their own (BSMP keeps positions): two more nodes mark their right and upper edge.
    private static void AddScreen(UnitCockpit open, string name, UnitCockpitScreenUse use)
    {
        Transform root = open.Root.transform;
        Transform centre = FindNode(root, name), right = FindNode(root, name + "_r"), up = FindNode(root, name + "_u");
        if (centre == null || right == null || up == null) return;
        Vector3 at = At(root, centre);
        open.Screens.Add(new UnitCockpitScreen { Use = use, Centre = at, Right = At(root, right) - at, Up = At(root, up) - at });
    }

    private static Vector3 At(Transform root, Transform node) => root.InverseTransformPoint(node.position);

    private static Transform FindNode(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    // own: the point made for a vehicle that has no node for it, removed with the interior.
    private static Transform Seat(GroundVehicle vehicle, GroundSeat seat, out GameObject own)
    {
        own = null;
        if (seat.Kind == GroundSeatKind.Node) return FindNode(vehicle.transform, seat.Node);
        Transform root = vehicle.transform, on = root;
        Vector3 at;
        if (seat.Kind == GroundSeatKind.Turret && TryTurret(vehicle, out Transform turret, out Bounds body))
        {
            on = turret;
            at = new Vector3(body.center.x + seat.X * body.extents.x, body.min.y + seat.Y * body.size.y, body.center.z + seat.Z);
        }
        else
        {
            Bounds hull = Hull(vehicle);
            at = seat.Kind switch
            {
                GroundSeatKind.Cab => new Vector3(seat.X, seat.Y - vehicle.definition.spawnOffset.y, hull.max.z - seat.Z),
                GroundSeatKind.Hull => new Vector3(hull.center.x + seat.X * hull.extents.x, hull.max.y + seat.Y, hull.max.z - seat.Z * hull.size.z),
                _ => new Vector3(hull.center.x, hull.max.y + 0.4f, hull.center.z), // a turret of unknown shape: a head out of the hatch
            };
        }
        own = new GameObject("BoscaliSeat");
        own.transform.SetParent(on, false);
        own.transform.localPosition = at;
        return own.transform;
    }

    // The body of the vehicle's main turret in the turret's own frame, without its gun: the largest one that stands on the hull.
    private static bool TryTurret(GroundVehicle vehicle, out Transform turret, out Bounds body)
    {
        turret = null;
        body = default;
        float best = 0f;
        Transform root = vehicle.transform;
        foreach (Turret candidate in vehicle.GetComponentsInChildren<Turret>(true))
        {
            Transform t = candidate.transform;
            if (t == root || t.parent == null || t.parent.GetComponentInParent<Turret>(true) != null) continue;
            Transform gun = GameRefs.GroundRefs.TurretElevationTransformRef != null
                ? GameRefs.GroundRefs.TurretElevationTransformRef(candidate)
                : null;
            foreach (MeshRenderer r in t.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || (gun != null && gun != t && r.transform.IsChildOf(gun)) || r.GetComponentInParent<Turret>(true) != candidate) continue;
                if (!TryBounds(r, t, out Bounds b) || b.size.x * b.size.z <= best) continue;
                best = b.size.x * b.size.z;
                turret = t;
                body = b;
            }
        }
        if (turret == null) return false;
        float top = root.InverseTransformPoint(turret.TransformPoint(new Vector3(body.center.x, body.max.y, body.center.z))).y;
        return top > MinTurretTop && top < vehicle.definition.height + MaxTurretOver;
    }

    // The largest body that does not stand on a turret, in the vehicle's frame.
    private static Bounds Hull(GroundVehicle vehicle)
    {
        Transform root = vehicle.transform;
        UnitDefinition stated = vehicle.definition;
        var hull = new Bounds(new Vector3(0f, stated.height * 0.5f - stated.spawnOffset.y, 0f), new Vector3(stated.width, stated.height, stated.length));
        float best = 0f;
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!r.enabled || r.GetComponentInParent<Turret>(true) != null) continue;
            if (!TryBounds(r, root, out Bounds b) || b.size.x * b.size.y * b.size.z <= best) continue;
            best = b.size.x * b.size.y * b.size.z;
            hull = b;
        }
        return hull;
    }

    private static bool TryBounds(MeshRenderer renderer, Transform frame, out Bounds bounds)
    {
        bounds = default;
        if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return false;
        Bounds mesh = filter.sharedMesh.bounds;
        Matrix4x4 to = frame.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
        bounds = new Bounds(to.MultiplyPoint3x4(mesh.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
            bounds.Encapsulate(to.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, corner)));
        }
        return true;
    }
}

// Keeps an open interior. Its light goes by the hour: its walls do not shut the sky out, so it glows by itself (GroundArt.Room).
// It is drawn for the player's own camera and no other, so that a missile's or a drone's picture of the vehicle shows none of
// it. And it holds what the interior loaded, and lets go of it when the interior is closed or its vehicle is gone.
internal sealed class GroundCockpitRoom : MonoBehaviour
{
    private const float Day = 0.6f, Night = 0.05f, StepSeconds = 0.25f; // Day is _kit/cockpit.py's DAY
    private GroundArtSet set;
    private GameObject seat;
    private MeshRenderer[] parts = Array.Empty<MeshRenderer>();
    private Camera eyes;
    private bool hidden;
    private float next, shown = -1f;

    internal void Configure(GroundArtSet art, GameObject ownSeat)
    {
        set = art;
        seat = ownSeat;
        parts = GetComponentsInChildren<MeshRenderer>(true);
    }

    internal void Release()
    {
        if (set != null) set.Release();
        set = null;
        if (seat != null) Destroy(seat);
        seat = null;
    }

    private void OnEnable()
    {
        next = 0f;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        eyes = cameras != null ? cameras.mainCamera : null;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        Hide(false);
    }

    private void OnDestroy() => Release();

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering) => Hide(eyes != null && rendering != eyes);

    private void Hide(bool hide)
    {
        if (hide == hidden) return;
        hidden = hide;
        foreach (MeshRenderer r in parts)
            if (r != null) r.forceRenderingOff = hide;
    }

    private void Update()
    {
        if (set == null || Time.unscaledTime < next) return;
        next = Time.unscaledTime + StepSeconds;
        float glow = Mathf.Lerp(Night, Day, AircraftCockpitUiKit.Daylight());
        if (Mathf.Abs(glow - shown) < 0.002f) return;
        shown = glow;
        foreach (Material m in set.Materials.Values)
            if (m.GetTexture(ShaderIds.EmissionMap) != null) m.SetColor(ShaderIds.EmissionColor, new Color(glow, glow, glow, 1f));
    }
}
