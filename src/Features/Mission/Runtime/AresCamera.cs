using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// The game master's free camera. AresEditor writes the inputs each frame: the game's own free camera reads the flight controls,
// which are off while the editor is open.
internal sealed class AresCamera : CameraBaseState
{
    private const float Clearance = 1.8f, Ceiling = 20000f;

    internal static readonly float[] SpeedMultipliers = { 0.35f, 1f, 2.5f };

    internal Vector3 Move;      // right, up and forward, -1 to 1
    internal Vector2 Look;      // degrees this frame
    internal bool Fast;
    internal int SpeedPreset { get; set; } = 1;
    internal bool Orbiting { get; set; }

    private Unit follow;
    private GlobalPosition followedAt;
    private Vector3 velocity, glide;
    private float yaw, pitch;

    internal Unit Following => follow;
    internal float Yaw => yaw;
    internal float Pitch => pitch;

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
        Orbiting = false;
        velocity = glide = Vector3.zero;
    }

    public override void LeaveState(CameraStateManager cam)
    {
        Orbiting = false;
    }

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

        Vector2 look = Look;
        Look = Vector2.zero;
        Turn(yaw + look.x, pitch - look.y);
        Vector3 at = cam.transform.position;
        if (follow != null && !follow.disabled)
        {
            GlobalPosition now = follow.GlobalPosition();
            at += now - followedAt;
            followedAt = now;
            if (Orbiting && look != Vector2.zero)
            {
                Vector3 pivot = follow.transform.position;
                float distance = Mathf.Max(Vector3.Distance(at, pivot), 5f);
                at = pivot + Quaternion.Euler(pitch, yaw, 0f) * (Vector3.back * distance);
                glide = Vector3.zero;
            }
        }

        float mult = SpeedMultipliers[Mathf.Clamp(SpeedPreset, 0, SpeedMultipliers.Length - 1)];
        float speed = AresMath.CameraSpeed(at.y - AresHost.GroundY(at), Fast, mult);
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
