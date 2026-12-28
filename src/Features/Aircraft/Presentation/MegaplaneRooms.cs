using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Switches the rooms behind shut doors off (MegaplaneRoomDomain decides); how far off an open one is drawn stays with its LOD group.
// The flags are looked over a few times a second, because a unit that slept in the distance wakes with its old ones (ClientSavings).
[DefaultExecutionOrder(1000)]       // after everything that moves a door
internal sealed class MegaplaneRooms : MonoBehaviour
{
    private const float Period = .25f;
    private readonly List<(Renderer Part, GrozaRooms Room)> insides = new();
    private readonly List<(Transform Leaf, Quaternion Shut, GrozaRooms Room)> doors = new();
    private Aircraft aircraft;
    private MegaplaneDamage damage;
    private Renderer hull;
    private GrozaRooms shown = GrozaRooms.All;
    private float nextLook;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        damage = GetComponent<MegaplaneDamage>();
        foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>(true))
        {
            GrozaRooms room = MegaplaneRoomDomain.RoomOf(part.name), door = MegaplaneRoomDomain.DoorOf(part.name);
            if (room != GrozaRooms.None) insides.Add((part, room));
            else if (door != GrozaRooms.None) doors.Add((part.transform, part.transform.localRotation, door));
            else if (part.name == "Fuselage_Center") hull = part;
        }
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.mainCamera == null || hull == null || hull.forceRenderingOff) return;       // no eye, or asleep in the distance
        Vector3 eye = transform.InverseTransformPoint(cam.mainCamera.transform.position);
        bool seated = CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
        GrozaRooms open = GrozaRooms.None;
        foreach ((Transform leaf, Quaternion shut, GrozaRooms room) in doors)
            if (leaf != null && leaf.localRotation != shut) open |= room;
        GrozaRooms seen = MegaplaneRoomDomain.Seen(open, MegaplaneRoomDomain.Around(eye.x, eye.y, eye.z, seated), damage != null && damage.DetachedMass > 0f);
        if (seen == shown && Time.unscaledTime < nextLook) return;
        shown = seen;
        nextLook = Time.unscaledTime + Period;
        foreach ((Renderer part, GrozaRooms room) in insides)
        {
            bool off = (seen & room) == 0;
            if (part != null && part.forceRenderingOff != off) part.forceRenderingOff = off;
        }
    }
}
