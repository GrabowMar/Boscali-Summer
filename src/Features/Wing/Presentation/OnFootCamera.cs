using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

// First-person eyes on foot. Mouse look goes through the game's own view axes, as the unit control camera's does; the head
// bobs with the steps, dips on landing, leans into strafes and widens a little at a sprint.
internal sealed class OnFootCamera : CameraBaseState
{
    private const float Fov = 72f, SprintFov = 78f, NearClip = .05f;
    private readonly OnFootAvatar avatar;
    private float savedNear = -1f;
    private float bob, dip, dipVelocity, fov = Fov, fovVelocity, lean;

    internal OnFootCamera(OnFootAvatar avatar) => this.avatar = avatar;

    // Degrees of view behind an eyepiece; 0 = the walker's own eyes.
    internal float Lens;

    public override void EnterState(CameraStateManager cam)
    {
        if (cam == null) return;
        if (cam.cameraPivot != null) cam.cameraPivot.SetParent(null);
        cam.transform.SetParent(null);
        if (cam.mainCamera != null && savedNear < 0f)
        {
            savedNear = cam.mainCamera.nearClipPlane;
            cam.mainCamera.nearClipPlane = NearClip;
        }
        FlightHud.EnableCanvas(false);
        CameraStateManager.cameraMode = CameraMode.orbit;
    }

    public override void LeaveState(CameraStateManager cam)
    {
        if (cam != null && cam.mainCamera != null && savedNear > 0f) cam.mainCamera.nearClipPlane = savedNear;
        savedNear = -1f;
    }

    public override void UpdateState(CameraStateManager cam)
    {
        if (cam == null || cam.mainCamera == null || avatar == null || !avatar.gameObject.activeInHierarchy) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
        if (avatar.InputFree && GameManager.playerInput != null)
        {
            float degrees = 95f * Mathf.Max(.15f, PlayerSettings.viewSensitivity) * dt * Mathf.Min(1f, fov / Fov);
            avatar.Yaw = Mathf.Repeat(avatar.Yaw + GameManager.playerInput.GetAxis("Pan View") * degrees, 360f);
            // The game's axis looks down when positive; Pitch looks up.
            avatar.Pitch = Mathf.Clamp(avatar.Pitch + GameManager.playerInput.GetAxis("Tilt View") * degrees * (PlayerSettings.viewInvertPitch ? 1f : -1f), -85f, 85f);
        }

        float pace = avatar.Grounded ? Mathf.Clamp01(avatar.Speed / OnFootMotion.SprintSpeed) : 0f;
        bob = Mathf.MoveTowards(bob, pace * (avatar.Sprinting ? .06f : .045f), dt * .25f);
        OnFootMotion.Bob(avatar.StepPhase, bob, out float side, out float up);
        if (avatar.LandKick > 0f)
        {
            dipVelocity -= Mathf.Min(avatar.LandKick, 14f) * .09f;
            avatar.LandKick = 0f;
        }
        OnFootMotion.Spring(ref dip, ref dipVelocity, 0f, 3.2f, dt);
        if (Lens > 0f) (fov, fovVelocity) = (Lens, 0f);
        else if (fov < Fov * .5f) fov = Fov;                    // back from an eyepiece at once, as it went
        else OnFootMotion.Spring(ref fov, ref fovVelocity, avatar.Sprinting ? SprintFov : Fov, 1.6f, dt);
        lean = Mathf.MoveTowards(lean, -avatar.Strafe * 1.1f, dt * 4f);

        Quaternion view = Quaternion.Euler(-avatar.Pitch, avatar.Yaw, lean);
        Vector3 right = Quaternion.Euler(0f, avatar.Yaw, 0f) * Vector3.right;
        cam.transform.SetPositionAndRotation(avatar.Eye + right * side + Vector3.up * (up + Mathf.Max(dip, -.35f)), view);
        cam.mainCamera.fieldOfView = fov;
        cam.desiredFOV = fov;
    }

    public override void FixedUpdateState(CameraStateManager cam)
    {
        if (cam != null) cam.cameraVelocity = Vector3.zero;
    }

    // Switch View must not throw the pilot's eyes back into a cockpit.
    public override void ChangeState(CameraStateManager cam) { }
}
