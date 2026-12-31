using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The walk round the aircraft on the apron, in first person. It borrows the camera from the menu's own camera state, which goes
// on running underneath, and gives it back as it was.
internal sealed class HangarWalk
{
    private const float Room = 3f, Leash = 25f, Push = .25f, Slack = .01f;
    private static readonly float[] Bearings = { 35f, -35f, 0f, 90f, -90f, 145f, -145f, 180f };
    private static readonly float[] Distances = { 1f, .8f, .6f };
    private static readonly Collider[] near = new Collider[48];

    private OnFootAvatar walker;
    private OnFootCamera eyes;
    private CapsuleCollider probe;
    private Transform subject;
    private Vector3 middle, clear;
    private float pressed, far, usualFov, usualNear, usualWish;

    internal bool On => walker != null;
    internal OnFootAvatar Walker => walker;

    // On the ground a few steps off the nose, looking at the aircraft. False when there is no room to stand anywhere round it.
    internal bool Begin(AircraftSelectionMenu menu, Transform aircraft, Vector3 centre, Vector3 size)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (On || cam == null || cam.mainCamera == null || !Spot(aircraft, centre, size, out Vector3 at)) return false;
        subject = aircraft;
        middle = centre;
        far = new Vector2(size.x, size.z).magnitude * .5f + Leash;
        Vector3 look = aircraft.TransformPoint(centre) - at;
        walker = OnFootAvatar.Spawn(menu.airbase.center.transform, at, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, .45f);
        clear = walker.transform.localPosition;
        // Measures how deep the walker stands in the aircraft. The game keeps the aircraft on show out of all collisions.
        probe = new GameObject("Probe") { layer = PhysicsLayers.IgnoreCollisions }.AddComponent<CapsuleCollider>();
        probe.transform.SetParent(walker.transform, false);
        probe.isTrigger = true;
        probe.radius = .32f;
        pressed = 0f;
        eyes = new OnFootCamera(walker);
        usualFov = cam.mainCamera.fieldOfView;
        usualNear = cam.mainCamera.nearClipPlane;
        usualWish = cam.desiredFOV;
        cam.mainCamera.nearClipPlane = .05f;
        CursorManager.ForceHidden(true);
        return true;
    }

    internal void End()
    {
        if (eyes == null) return;
        if (walker != null) Object.Destroy(walker.gameObject);
        walker = null;
        eyes = null;
        CursorManager.ForceHidden(false);
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.mainCamera == null) return;
        cam.desiredFOV = usualWish;
        if (cam.currentState != cam.selectionState) return;
        cam.mainCamera.fieldOfView = usualFov;
        cam.mainCamera.nearClipPlane = usualNear;
    }

    // After the game placed the menu's camera, once a frame.
    internal void Eyes(CameraStateManager cam)
    {
        if (walker == null || subject == null) return;
        walker.InputFree = Application.isFocused && !CursorManager.GetFlag(CursorFlags.Chat | CursorFlags.GameMenu) && !Typing;
        KeepClear();
        eyes.UpdateState(cam);
    }

    private static bool Typing => EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
        EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;

    // Out of the aircraft, and not off across the airfield.
    private void KeepClear()
    {
        Transform feet = walker.transform;
        probe.height = walker.Tall;
        probe.center = Vector3.up * (walker.Tall * .5f);
        float press = Press(feet.position, out Vector3 aside);
        walker.Nudge(aside);
        // Deeper in is not allowed, further out always is. Along the edge of a low wing one of the two axes stays free.
        if (press > pressed + Slack)
        {
            Vector3 back = feet.parent.TransformPoint(clear) - feet.position, across = new(back.x, 0f, 0f), along = new(0f, 0f, back.z);
            float after = Press(feet.position + across, out _);
            if (after > pressed + Slack)
            {
                across = along;
                after = Press(feet.position + across, out _);
            }
            bool slides = after <= pressed + Slack;
            walker.Nudge(slides ? across : back);
            press = slides ? after : pressed;
        }
        clear = feet.localPosition;
        pressed = press;
        Vector3 off = feet.position - subject.TransformPoint(middle);
        off.y = 0f;
        if (off.magnitude > far) walker.Nudge(off.normalized * (far - off.magnitude));
    }

    // How deep a walker standing there is under a belly or a wing, where only back leads out, and the way out of what is beside them.
    private float Press(Vector3 at, out Vector3 aside)
    {
        aside = Vector3.zero;
        float press = 0f;
        Vector3 low = at + Vector3.up * probe.radius, high = at + Vector3.up * (walker.Tall - probe.radius);
        int count = Physics.OverlapCapsuleNonAlloc(low, high, probe.radius, near, PhysicsLayers.IgnoreCollisionsMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider thing = near[i];
            if (!Physics.ComputePenetration(probe, at, walker.transform.rotation, thing, thing.transform.position, thing.transform.rotation, out Vector3 way, out float deep)) continue;
            Vector3 flat = new(way.x, 0f, way.z);
            if (flat.magnitude < Push) press = Mathf.Max(press, deep);
            else aside += flat.normalized * Mathf.Min(deep / flat.magnitude, .3f);
        }
        aside = Vector3.ClampMagnitude(aside, .3f);
        return press;
    }

    private static bool Spot(Transform aircraft, Vector3 centre, Vector3 size, out Vector3 at)
    {
        Vector3 from = aircraft.TransformPoint(centre), nose = Vector3.ProjectOnPlane(aircraft.forward, Vector3.up).normalized;
        LayerMask ground = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;
        foreach (float distance in Distances)
            foreach (float bearing in Bearings)
            {
                Vector3 way = Quaternion.Euler(0f, bearing, 0f) * nose;
                // Round the box of the aircraft, not the circle round its longest side.
                float angle = bearing * Mathf.Deg2Rad;
                float half = Mathf.Sqrt(Mathf.Pow(size.x * .5f * Mathf.Sin(angle), 2f) + Mathf.Pow(size.z * .5f * Mathf.Cos(angle), 2f));
                Vector3 spot = from + way * ((half + Room) * distance);
                if (Physics.Linecast(from, spot, ground, QueryTriggerInteraction.Ignore)) continue;      // behind the hangar's wall
                if (!Physics.Raycast(spot, Vector3.down, out RaycastHit floor, 15f, ground, QueryTriggerInteraction.Ignore)) continue;
                at = floor.point + Vector3.up * .06f;
                if (!Physics.CheckCapsule(at + Vector3.up * .45f, at + Vector3.up * 1.45f, .36f, ~0, QueryTriggerInteraction.Ignore)) return true;
            }
        at = default;
        return false;
    }
}
