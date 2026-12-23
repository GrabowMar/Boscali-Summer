using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The pilot's eyes from the sealed box to the moment the real drone's cockpit takes over.
internal sealed class DroneRailView : CameraBaseState
{
    private const float NearClip = .05f, Aside = 100f, UpDown = 60f, FadeFrom = .35f, FadeTo = 1.3f, KickFov = 18f;
    private readonly GroundDlv2Launcher launcher;
    private readonly Vector3 seat;
    private GameObject cover;
    private Image black;
    private AudioSource wind;
    private float pan, tilt, savedNear = -1f;

    internal DroneRailView(GroundDlv2Launcher launcher)
    {
        this.launcher = launcher;
        seat = RailDroneArt.Seat(launcher.Aboard, launcher.Drone);
    }

    public override void EnterState(CameraStateManager cam)
    {
        cam.cameraPivot.SetParent(null);
        cam.transform.SetParent(null);
        if (savedNear < 0f) savedNear = cam.mainCamera.nearClipPlane;
        cam.mainCamera.nearClipPlane = NearClip;
        FlightHud.EnableCanvas(false);
        DroneRailState.Riding = true;
        CameraStateManager.cameraMode = CameraMode.orbit;
        cam.SetDesiredFoV(PlayerSettings.defaultFoV, PlayerSettings.defaultFoV);
        if (cover != null) return;
        cover = new GameObject("DroneRailBlack");
        Canvas canvas = cover.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        black = cover.AddComponent<Image>();
        black.color = Color.black;
        black.raycastTarget = false;
        AudioClip gust = SfxClips.Get("cockpit-wind");
        if (gust == null) return;
        wind = cover.AddComponent<AudioSource>();
        wind.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        wind.clip = gust;
        wind.loop = true;
        wind.volume = 0f;
        wind.Play();
    }

    // The game calls this twice when it changes who is followed.
    public override void LeaveState(CameraStateManager cam)
    {
        if (savedNear > 0f) cam.mainCamera.nearClipPlane = savedNear;
        savedNear = -1f;
        cam.cameraVelocity = Vector3.zero;
        DroneRailState.Riding = false;
        Close();
    }

    internal void Close()
    {
        if (cover != null) Object.Destroy(cover);
        cover = null;
    }

    public override void ChangeState(CameraStateManager cam) { }

    public override void FixedUpdateState(CameraStateManager cam)
    {
        if (launcher != null && launcher.Pose(out _, out Quaternion turn, out float speed)) cam.cameraVelocity = turn * Vector3.forward * speed;
    }

    public override void UpdateState(CameraStateManager cam)
    {
        if (launcher == null || !launcher.Pose(out Vector3 at, out Quaternion turn, out float speed)) return;
        float age = launcher.Age, dt = Time.unscaledDeltaTime, over = DroneRail.HandOver(launcher.Run);
        if (black != null) black.color = new Color(0f, 0f, 0f, 1f - DroneRail.Ease(age, FadeFrom, FadeTo));
        if (wind != null) wind.volume = Mathf.Clamp01(speed / DroneRail.EndSpeed) * .8f;

        Look(dt);
        // Over the drone's back in the box, sliding into the real cockpit's place in the last second.
        (float up, float ahead) = DroneRail.Eye(launcher.Aboard);
        float settle = DroneRail.Ease(age, over - 1f, over);
        Vector3 eye = Vector3.Lerp(new Vector3(0f, up, ahead), seat, settle);
        float push = age < DroneRail.Fire ? 0f : 1f - DroneRail.Ease(age, over - .8f, over);
        eye.z -= .12f * push * (1f - settle);   // pressed back in the seat

        float shake = Shake(age, push);
        float time = Time.time * 22f;
        var rattle = new Vector3(Mathf.PerlinNoise(time, 0f) - .5f, Mathf.PerlinNoise(0f, time) - .5f, Mathf.PerlinNoise(time, time) - .5f);
        Quaternion head = turn * Quaternion.Euler(rattle.x * shake * 90f, rattle.y * shake * 60f, rattle.z * shake * 90f) * Quaternion.Euler(tilt, pan, 0f);
        cam.transform.SetPositionAndRotation(at + turn * (eye + rattle * shake), head);
        cam.mainCamera.fieldOfView = PlayerSettings.defaultFoV + KickFov * push * DroneRail.Ease(age, DroneRail.Fire, DroneRail.Fire + .5f);
    }

    // Metres of rattle: the rams, the end stop, the locks, then the rails and the booster.
    private static float Shake(float age, float push)
    {
        float shake = age > DroneRail.Raise && age < DroneRail.Raised ? .003f : 0f;
        shake += Knock(age, DroneRail.Raised, .012f) + Knock(age, DroneRail.Locks, .022f) + Knock(age, DroneRail.Sealed, .010f) + Knock(age, DroneRail.Fire, .035f);
        return shake + .014f * push;
    }

    private static float Knock(float age, float at, float size) => age < at ? 0f : size * Mathf.Exp((at - age) * 5f);

    private void Look(float dt)
    {
        if (!GameManager.flightControlsEnabled) return;
        Rewired.Player keys = GameManager.playerInput;
        float turn = 120f * PlayerSettings.viewSensitivity * dt;
        pan = Mathf.Clamp(pan + keys.GetAxis("Pan View") * turn, -Aside, Aside);
        tilt = Mathf.Clamp(tilt + keys.GetAxis("Tilt View") * turn * (PlayerSettings.viewInvertPitch ? -1f : 1f), -UpDown, UpDown);
        if (keys.GetButtonDown("Center")) pan = tilt = 0f;
        // Eyes front for the launch itself.
        if (launcher.Age >= DroneRail.Fire) (pan, tilt) = (pan * Mathf.Exp(-3f * dt), tilt * Mathf.Exp(-3f * dt));
    }
}
