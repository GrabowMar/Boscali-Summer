using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Presentation;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// A player at the controls of the kaiju: takes keys, mouse and camera away from the aircraft, turns them into orders for the host
/// and gives everything back afterwards.
/// </summary>
internal sealed class KaijuDrive : ITickRunner, ISceneService, System.IDisposable
{
    private const string Owner = "mission.kaiju";
    private const float SendEvery = 0.05f, AnswerWithin = 2f;

    private static KaijuDrive active;

    private readonly KaijuCamera view = new KaijuCamera();
    private readonly KaijuHud hud = new KaijuHud();
    private ConfigEntry<KeyboardShortcut> key;
    private bool open, ownsKeyboard, confirmed;
    private byte gen;
    private float openedAt, nextSend, yaw;
    private KaijuMove pressed;

    internal static float ViewPitch => active != null ? active.view.Pitch : 0f;
    /// <summary>This player drives the beast now.</summary>
    internal static bool Driving => active != null && active.open;

    public void Configure(ConfigEntry<KeyboardShortcut> controlKey)
    {
        active = this;
        key = controlKey;
    }

    public void ResetForScene()
    {
        Shut(returnCamera: false);
    }

    public void Dispose()
    {
        ResetForScene();
        if (ownsKeyboard) AvInput.KeyboardGuard.Release();
        ownsKeyboard = false;
        if (ReferenceEquals(active, this)) active = null;
    }

    private static KaijuBody Beast => KaijuDirector.Instance != null && !KaijuDirector.Instance.Dead ? KaijuDirector.Instance.Body : null;

    /// <returns>Why not, or null when the player now has it.</returns>
    internal static string TakeControl() => active == null ? "Kaiju control is not available here." : active.Open();

    private string Open()
    {
        if (open) return null;
        KaijuBody body = Beast;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (body == null || cam == null) return "No kaiju. Summon it first.";
        if (OnFootState.Active) return "You are on foot. Get back into an aircraft first.";
        if (HellDimension.Inside) return HellGate.SealedMessage;
        if (NuclearOption.UI.LeaderboardMenu.IsOpen() || cam.currentState == cam.selectionState) return "Close the menu first.";
        if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player me) || me.HQ == null) return "Join a side first.";
        if (body.Driver != 0 && body.Driver != KaijuDirector.IdOf(me)) return "Another player already drives it.";
        if (!UnitControlState.Available && AresHost.LocalAircraft(out Aircraft flown) && !flown.disabled && !flown.IsLanded())
            return "Land first: unit control is off, so nothing would fly your aircraft.";
        yaw = body.Yaw;
        gen = body.Gen;
        pressed = KaijuMove.None;
        string refused = KaijuDirector.Instance.Command(me, Command(body, drive: true));
        if (refused != null) return refused;

        if (AresEditor.Active != null) AresEditor.Active.Shut(returnCamera: false);
        if (MiscWindow.Active != null) MiscWindow.Active.Close();
        if (DynamicMap.mapMaximized) SceneSingleton<DynamicMap>.i.Minimize();
        UnitControlState.ReleaseControl("kaiju");
        // Drones are flown by hand too: this is the signal that makes their pilot let go.
        UnitControlState.NotifyLocalPossessionEntered(UnitControlKind.None);
        UnitControlState.HoldHomeAircraft(true);
        open = true;
        confirmed = GameAccess.IsServer();
        openedAt = Time.unscaledTime;
        cam.SetFollowingUnit(null);
        view.Follow(body);
        cam.SwitchState(view);
        return null;
    }

    internal static void Leave(bool returnCamera)
    {
        if (active != null) active.Shut(returnCamera);
    }

    private void Shut(bool returnCamera)
    {
        if (!open) return;
        open = false;
        hud.Hide();
        PauseKey.Hold(Owner, false);
        InputFieldChecker.InsideInputField = false; // outside the mission editor nothing in the game clears it
        GameManager.flightControlsEnabled = true;
        UnitControlState.HoldHomeAircraft(false);
        if (KaijuDirector.Instance != null && GameManager.GetLocalPlayer(out NuclearOption.Networking.Player me))
            KaijuDirector.Instance.Command(me, new KaijuCommand { Gen = gen });
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.currentState != view) return;
        if (returnCamera) AresEditor.ReturnCamera(cam);
        else cam.SwitchState(cam.freeState);
    }

    public void Tick(float dt)
    {
        if (!open)
        {
            Keyboard(false);
            if (key != null && Beast != null && !InputFieldChecker.InsideInputField && !MapTool.Typing() && key.Value.IsDown())
            {
                string refused = Open();
                if (refused != null) HudBus.Notice("spook", HudTone.Caution, "KAIJU", refused);
            }
            return;
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        KaijuBody body = Beast;
        GameManager.GetLocalPlayer(out NuclearOption.Networking.Player me);
        bool mine = body != null && me != null && body.Gen == gen && body.Driver == KaijuDirector.IdOf(me);
        confirmed |= mine;
        // A joined player's screen opens at once; the host's answer takes a moment.
        bool waiting = me != null && !confirmed && Time.unscaledTime - openedAt < AnswerWithin;
        if (cam == null || body == null || me == null || !mine && !waiting || NuclearOption.UI.LeaderboardMenu.IsOpen() ||
            KaijuDirector.Instance == null || !KaijuDirector.Instance.IsActive ||
            Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace) || (key != null && key.Value.IsDown()))
        {
            Shut(returnCamera: true);
            return;
        }
        // The game takes the camera back for its own reasons ("jump to map position", a lost aircraft).
        if (cam.currentState != view)
        {
            if (cam.followingUnit != null) cam.SetFollowingUnit(null);
            view.Follow(body);
            cam.SwitchState(view);
        }
        GameManager.flightControlsEnabled = false;
        PauseKey.Hold(Owner, true);
        Keyboard(true);
        InputFieldChecker.InsideInputField = true;
        MapTool.TypingUntilFrame = Time.frameCount + 1;

        Read(body);
        if (Time.unscaledTime >= nextSend || pressed != KaijuMove.None)
        {
            nextSend = Time.unscaledTime + SendEvery;
            KaijuDirector.Instance.Command(me, Command(body, drive: true));
            pressed = KaijuMove.None;
        }
        hud.Update(body, view, me.HQ);
    }

    /// <summary>Behind it there is no paw to swing, only the tail.</summary>
    internal static bool TailBehind(KaijuBody body, KaijuCamera view) =>
        Mathf.Abs(Mathf.DeltaAngle(body.Yaw, view.Yaw)) > 110f && body.Held == 0;

    private static bool Down(KeyCode k) => Input.GetKeyDown(k);

    private void Read(KaijuBody body)
    {
        // Taking the mouse from the game can count as one big jerk of it.
        if (Application.isFocused && Time.unscaledTime - openedAt > 0.25f) view.Look += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 1.6f;
        if (Application.isFocused) view.Zoom(Input.mouseScrollDelta.y);
        KaijuMove now = KaijuMove.None;
        if (Input.GetMouseButtonDown(0))
            now = TailBehind(body, view) ? KaijuMove.Tail : KaijuMove.Claw;
        else if (Down(KeyCode.F)) now = KaijuMove.Jaws;
        else if (Input.GetMouseButtonDown(1)) now = KaijuMove.Lance;
        else if (Down(KeyCode.Q)) now = KaijuMove.Barrage;
        else if (Down(KeyCode.Space)) now = KaijuMove.Pounce;
        else if (Down(KeyCode.R)) now = KaijuMove.Roar;
        else if (Down(KeyCode.X)) now = KaijuMove.Burrow;
        if (now != KaijuMove.None) pressed = now;
        yaw = Steer(body, out _);
    }

    // It goes where the keys point as seen from the camera; it faces the crosshair while it strikes.
    private float Steer(KaijuBody body, out float throttle)
    {
        float x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        float z = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        bool walks = x != 0f || z != 0f;
        throttle = walks ? 1f : 0f;
        if (walks) return view.Yaw + Mathf.Atan2(x, z) * Mathf.Rad2Deg;
        return body.Move == KaijuMove.None || body.Move == KaijuMove.Tail ? body.Yaw : view.Yaw;
    }

    private KaijuCommand Command(KaijuBody body, bool drive)
    {
        Steer(body, out float throttle);
        Vector3 aim = open ? view.AimPoint.AsVector3() : body.Position.AsVector3() + Quaternion.Euler(0f, body.Yaw, 0f) * Vector3.forward * 500f;
        return new KaijuCommand
        {
            Gen = gen, Drive = drive, Move = (byte)pressed, Yaw = yaw, Throttle = throttle,
            Gallop = Input.GetKey(KeyCode.LeftShift),
            Hold = Input.GetMouseButton(1) || Input.GetKey(KeyCode.Space),
            AimX = aim.x, AimY = aim.y, AimZ = aim.z,
        };
    }

    private void Keyboard(bool want)
    {
        if (want)
        {
            if (AvInput.KeyboardGuard.Active) return;
            AvInput.KeyboardGuard.Acquire();
            ownsKeyboard = true;
        }
        // A key still down when the game gets its keyboard back counts as pressed.
        else if (ownsKeyboard && !Input.GetKey(KeyCode.Escape) && !Input.GetKey(KeyCode.Backspace) && (key == null || !Input.GetKey(key.Value.MainKey)))
        {
            ownsKeyboard = false;
            AvInput.KeyboardGuard.Release();
        }
    }
}

/// <summary>Looks over the kaiju's shoulder from about 260 m; the mouse turns it and the middle of the screen is the aim.</summary>
internal sealed class KaijuCamera : CameraBaseState
{
    private const float AimRange = 6000f;
    private static readonly RaycastHit[] Hits = new RaycastHit[32];

    internal Vector2 Look;
    internal float Yaw { get; private set; }
    internal float Pitch => pitch;
    internal GlobalPosition AimPoint { get; private set; }
    /// <summary>The crosshair is on something, not on open sky.</summary>
    internal bool AimHit { get; private set; }

    private KaijuBody body;
    private float pitch, distance = 260f, floor;
    private bool fresh;

    internal void Follow(KaijuBody beast)
    {
        if (body != beast)
        {
            Yaw = beast.Yaw;
            pitch = 6f;
        }
        body = beast;
        fresh = true;
    }

    internal void Zoom(float wheel) => distance = Mathf.Clamp(distance * (1f - 0.12f * wheel), 170f, 700f);

    public override void EnterState(CameraStateManager cam)
    {
        cam.cameraPivot.SetParent(null);
        cam.transform.SetParent(null, worldPositionStays: true);
        CameraStateManager.cameraMode = CameraMode.free;
        cam.cockpitCamRender.enabled = false;
        FlightHud.EnableCanvas(false);
    }

    public override void LeaveState(CameraStateManager cam) { }

    public override void UpdateState(CameraStateManager cam)
    {
        if (body == null) return;
        cam.windNoiseExternal.volume = 0f;
        cam.cameraVelocity = Vector3.zero;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        cam.mainCamera.fieldOfView = Mathf.Lerp(cam.mainCamera.fieldOfView, PlayerSettings.defaultExternalFoV, 1f - Mathf.Exp(-8f * dt));
        Yaw = Mathf.Repeat(Yaw + Look.x, 360f);
        pitch = Mathf.Clamp(pitch - Look.y, -55f, 70f);
        Look = Vector2.zero;

        Quaternion turn = Quaternion.Euler(pitch, Yaw, 0f);
        Vector3 pivot = body.transform.position;
        // It rides up with a leap, but stays above the ground while the beast digs.
        float want = Mathf.Max(KaijuMotion.Floor(new Vector3(pivot.x, pivot.y + Mathf.Max(0f, -body.Lift), pivot.z), body.Owns), pivot.y);
        floor = fresh ? want : Mathf.Lerp(floor, want, 1f - Mathf.Exp(-5f * dt));
        fresh = false;
        pivot.y = floor + 128f;
        pivot += Quaternion.Euler(0f, Yaw, 0f) * new Vector3(32f, 0f, 30f);
        Vector3 at = pivot - turn * Vector3.forward * distance;
        at.y = Mathf.Max(at.y, AresHost.GroundY(at) + 6f, Datum.LocalSeaY + 6f);
        cam.transform.SetPositionAndRotation(at, turn);
        AimPoint = Aim(at, turn * Vector3.forward).ToGlobalPosition();
    }

    // What the crosshair is on, past the beast itself.
    private Vector3 Aim(Vector3 from, Vector3 dir)
    {
        float best = AimRange;
        int n = Physics.RaycastNonAlloc(from, dir, Hits, AimRange, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (Hits[i].distance > distance * 0.8f && Hits[i].distance < best && !body.Owns(Hits[i].collider)) best = Hits[i].distance;
        AimHit = best < AimRange;
        return from + dir * best;
    }

    public override void FixedUpdateState(CameraStateManager cam) { }

    // Switch View must not throw the player back into a cockpit.
    public override void ChangeState(CameraStateManager cam) { }
}
