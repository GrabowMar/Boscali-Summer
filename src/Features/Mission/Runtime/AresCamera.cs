using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// The game master's free camera. AresEditor writes the inputs each frame: the game's own free camera reads the flight controls,
// which are off while the editor is open.
internal sealed class AresCamera : CameraBaseState
{
    private const float Clearance = 1.8f, Ceiling = 20000f;

    internal Vector3 Move;      // right, up and forward, -1 to 1
    internal Vector2 Look;      // degrees this frame
    internal bool Fast;

    private Unit follow;
    private GlobalPosition followedAt;
    private Vector3 velocity, glide;
    private float yaw, pitch;

    internal Unit Following => follow;

    public override void EnterState(CameraStateManager cam)
    {
        cam.cameraPivot.SetParent(null);
        cam.transform.SetParent(null, worldPositionStays: true);
        CameraStateManager.cameraMode = CameraMode.free;
        cam.cockpitCamRender.enabled = false;
        FlightHud.EnableCanvas(false);
        Vector3 view = cam.transform.eulerAngles;
        yaw = view.y;
        pitch = Mathf.DeltaAngle(0f, view.x);
        follow = null;
        velocity = glide = Vector3.zero;
    }

    public override void LeaveState(CameraStateManager cam) { }

    // Distance the view still has to cover: the wheel adds to it, "go there" replaces it.
    internal void Glide(Vector3 by) => glide += by;
    internal void Travel(Vector3 by) => glide = by;

    internal void Put(Transform rig, Vector3 at, float toYaw, float toPitch)
    {
        rig.position = at;
        Follow(null);
        velocity = glide = Vector3.zero;
        Turn(toYaw, toPitch);
    }

    internal void Follow(Unit unit)
    {
        follow = unit;
        if (unit != null) followedAt = unit.GlobalPosition();
    }

    internal void Turn(float toYaw, float toPitch)
    {
        yaw = toYaw;
        pitch = Mathf.Clamp(toPitch, -89f, 89f);
    }

    public override void UpdateState(CameraStateManager cam)
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        cam.windNoiseExternal.volume = 0f;
        cam.cameraVelocity = Vector3.zero;
        cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, PlayerSettings.defaultExternalFoV, 1f - Mathf.Exp(-8f * dt));

        Turn(yaw + Look.x, pitch - Look.y);
        Look = Vector2.zero;
        Vector3 at = cam.transform.position;
        if (follow != null && !follow.disabled)
        {
            GlobalPosition now = follow.GlobalPosition();
            at += now - followedAt;
            followedAt = now;
        }

        float speed = AresMath.CameraSpeed(at.y - AresHost.GroundY(at), Fast);
        velocity = Vector3.Lerp(velocity, Quaternion.Euler(0f, yaw, 0f) * Move * speed, 1f - Mathf.Exp(-10f * dt));
        Vector3 step = glide * (1f - Mathf.Exp(-9f * dt));
        glide -= step;
        at += velocity * dt + step;
        at.y = Mathf.Clamp(at.y, AresHost.GroundY(at) + Clearance, Datum.LocalSeaY + Ceiling);
        cam.transform.SetPositionAndRotation(at, Quaternion.Euler(pitch, yaw, 0f));
    }

    public override void FixedUpdateState(CameraStateManager cam) { }

    // Switch View must not throw the game master back into a cockpit.
    public override void ChangeState(CameraStateManager cam) { }
}
