using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The jumper's own eyes, and on the game's view key a look from behind. The body only carries the head along; which way it looks
// is the player's alone, by the same axes and settings as in a cockpit.
internal sealed class PalagliderJumpView : CameraBaseState
{
    private const float NearClip = .1f, Aside = 115f, UpDown = 85f, MinFov = 20f, MaxFov = 120f, LeansAlong = .7f;
    private readonly PalagliderJumper jumper;
    private float pan, tilt, shownPan, shownTilt, zoom, nose, savedNear = -1f;
    private bool active, behind;

    internal PalagliderJumpView(PalagliderJumper jumper) => this.jumper = jumper;

    internal bool Inside => active && !behind;
    internal float Yaw => jumper.transform.eulerAngles.y + (behind ? 0f : shownPan);

    public override void EnterState(CameraStateManager cam)
    {
        active = true;
        cam.cameraPivot.SetParent(null); // the game may have it on the pilot, who will not live for ever
        cam.transform.SetParent(null);
        if (savedNear < 0f) savedNear = cam.mainCamera.nearClipPlane;
        cam.mainCamera.nearClipPlane = NearClip;
        FlightHud.EnableCanvas(false);
        CameraStateManager.cameraMode = CameraMode.orbit;
        Reset(cam);
    }

    // The game calls this twice when it changes who is followed.
    public override void LeaveState(CameraStateManager cam)
    {
        active = false;
        if (savedNear > 0f) cam.mainCamera.nearClipPlane = savedNear;
        savedNear = -1f;
        cam.cameraVelocity = Vector3.zero;
    }

    public override void ChangeState(CameraStateManager cam)
    {
        behind = !behind;
        Reset(cam);
    }

    private void Reset(CameraStateManager cam)
    {
        pan = tilt = shownPan = shownTilt = zoom = 0f;
        float fov = behind ? PlayerSettings.defaultExternalFoV : PlayerSettings.defaultFoV;
        cam.SetDesiredFoV(fov, fov);
    }

    public override void FixedUpdateState(CameraStateManager cam)
    {
        if (jumper != null) cam.cameraVelocity = jumper.Pilot.rb.linearVelocity;
    }

    public override void UpdateState(CameraStateManager cam)
    {
        if (jumper == null || jumper.Suit == null) return;
        float dt = Time.unscaledDeltaTime;
        if (GameManager.flightControlsEnabled) Look(cam, dt);
        float ease = Mathf.Min(2f * dt / Mathf.Max(PlayerSettings.viewSmoothing, .01f), 1f);
        shownPan = Mathf.Lerp(shownPan, pan, ease);
        shownTilt = Mathf.Lerp(shownTilt, tilt, ease);

        WingsuitFlight flight = jumper.Flight;
        Vector3 body = jumper.transform.eulerAngles;
        float open = flight.Open, heading = body.y;
        nose = Mathf.Lerp(nose, flight.Trim * Mathf.Rad2Deg * .8f * (1f - open), 1f - Mathf.Exp(-dt / .15f));
        if (behind)
        {
            Quaternion from = Quaternion.Euler(14f + shownTilt, heading + shownPan, 0f);
            Vector3 middle = jumper.transform.position + Vector3.up * Mathf.Lerp(.3f, 2.2f, open), back = from * Vector3.back;
            float far = Mathf.Lerp(4f, 10f, open);
            if (Physics.SphereCast(middle, .3f, back, out RaycastHit hit, far, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) far = hit.distance;
            cam.transform.SetPositionAndRotation(middle + back * far, from);
            return;
        }
        Quaternion carried = Quaternion.Euler(-nose, heading, Mathf.DeltaAngle(0f, body.z) * Mathf.Lerp(LeansAlong, 1f, open)), look = Quaternion.Euler(shownTilt, shownPan, 0f);
        Vector3 shift = Vector3.zero;
        if (PlayerSettings.useTrackIR && PlayerSettings.headTrackerType != HeadTrackerType.None) (shift, look) = HeadTrackerManager.GetOffset(Vector3.zero, look);
        Quaternion view = carried * look;
        cam.transform.SetPositionAndRotation(jumper.Suit.Eye(view) + carried * Vector3.ClampMagnitude(shift, .15f), view);
    }

    private void Look(CameraStateManager cam, float dt)
    {
        Rewired.Player keys = GameManager.playerInput;
        if (!DynamicMap.mapMaximized) zoom -= 5f * keys.GetAxis("Zoom View");
        zoom = Mathf.Clamp(zoom, MinFov - cam.desiredFOV, MaxFov - cam.desiredFOV);
        cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, cam.desiredFOV + zoom, .2f);
        // Whoever steers with the mouse looks round with the free look key held, as in the cockpit.
        bool free = PlayerSettings.virtualJoystickEnabled ? keys.GetButton("Free Look") : !Cursor.visible && !RadialMenuMain.IsInUse();
        if (free)
        {
            float turn = 120f * PlayerSettings.viewSensitivity * dt, aside = behind ? 180f : Aside;
            pan = Mathf.Clamp(pan + keys.GetAxis("Pan View") * turn, -aside, aside);
            tilt = Mathf.Clamp(tilt + keys.GetAxis("Tilt View") * turn * (PlayerSettings.viewInvertPitch ? -1f : 1f), -UpDown, behind ? UpDown - 15f : UpDown);
        }
        bool center = keys.GetButtonDown("Center");
        if (center && PlayerSettings.useTrackIR) HeadTrackerManager.Recenter();
        if (center || !free && PlayerSettings.virtualJoystickEnabled) pan = tilt = 0f;
    }
}
