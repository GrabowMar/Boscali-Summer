using Rewired;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class ReliefNavigator
    {
        private const float MinimumSlop = MapTool.ClickSlop;
        private const float ZoomPerUnit = .2f;
        private const float ZoomTau = .06f;
        private const float AngleTau = .08f;
        private const float FocusTau = .12f;
        private const float CoastTau = .16f;
        private const float DoubleClickSeconds = .3f;
        private const float KeyPanViewsPerSecond = .6f;
        private const float KeyTurnDegreesPerSecond = 75f;
        private const float KeyTiltDegreesPerSecond = 45f;
        private const float OrbitYawPerPixel = .25f;
        private const float OrbitPitchPerPixel = .2f;
        private const float WheelTurnDegrees = 15f;
        private const float WheelTiltDegrees = 5f;
        private const float FallbackWheelScale = .65f;

        private enum Drag { None, PendingGrab, Grab, PendingOrbit, Orbit }

        private static Drag drag;
        private static bool middleClaimed;
        private static int dragButton;
        private static Vector2 pressScreen;
        private static Vector2 lastMouse;
        private static Vector3 anchor;
        private static int releaseFrame = -1;
        private static Vector2 velocity;
        private static Vector2 coast;
        private static bool zoomEasing;
        private static float targetZoom = ReliefRig.MinZoom;
        private static float zoomVx = .5f, zoomVy = .5f, zoomHeight;
        private static bool angleEasing;
        private static float targetYaw, targetPitch = ReliefRig.DefaultPitch;
        private static bool focusEasing;
        private static float targetFocusX, targetFocusZ;
        private static bool follow;
        private static bool fly;
        private static float lastClickTime = -1f;
        private static int doubleClickFrame = -1;
        private static bool doubleClickPending;
        private static Vector2 lastClickScreen;
        private static Player player;

        internal static bool Following => follow;
        internal static bool Flying => fly;
        internal static bool IsTopDown => MfdTerrainRelief.Pitch >= 80f;

        internal static bool Turning => drag == Drag.Orbit;

        internal static bool Grabbing => drag == Drag.Grab;

        internal static Vector3 OrbitAnchor => anchor;

        internal static bool BlockIconClick() => drag == Drag.Grab || drag == Drag.Orbit ||
            releaseFrame == Time.frameCount;
        internal static bool BlockContextClick() => drag == Drag.Grab || drag == Drag.Orbit ||
            releaseFrame == Time.frameCount ||
            doubleClickFrame == Time.frameCount;

        internal static void Tick(ReliefRig rig)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            Vector2 mouse = Input.mousePosition;
            bool inside = MfdTerrainRelief.ViewportPoint(mouse, out float vx, out float vy);
            bool free = inside && !MapUiPointer.OverControls() && !MfdMapInteractions.Typing();

            bool middle = MiddleHeld();
            if (!middle) middleClaimed = false;

            if (drag == Drag.None && free)
            {
                if (Input.GetMouseButtonDown(0) && AltHeld() && !LeftDragClaimed())
                    Press(rig, 0, true, mouse, vx, vy);
                else if (Input.GetMouseButtonDown(0) && !BoxHeld() && !LeftDragClaimed())
                    Press(rig, 0, false, mouse, vx, vy);
                else if (middle && !middleClaimed)
                {
                    middleClaimed = true;
                    Press(rig, 2, true, mouse, vx, vy);
                }

                else if (Input.GetMouseButtonDown(1) &&
                    MfdMapInteractions.RightRule(SceneSingleton<DynamicMap>.i) == MapRightClick.Card &&
                    CommandSettingsScope.Current?.MapRightDragTurns?.Value != false)
                    Press(rig, 1, true, mouse, vx, vy);
            }
            if (drag != Drag.None) Hold(rig, mouse, vx, vy, dt);
            else if (coast.sqrMagnitude > 1e-4f)
            {
                rig.FocusX += coast.x * dt;
                rig.FocusZ += coast.y * dt;
                rig.ClampFocus();
                coast *= Mathf.Exp(-dt / CoastTau);
            }
            else coast = Vector2.zero;

            ReadAxes(rig, free, vx, vy, dt);
            Ease(rig, dt);
            lastMouse = mouse;
        }

        private static void Press(ReliefRig rig, int button, bool orbit, Vector2 mouse, float vx, float vy)
        {
            drag = orbit ? Drag.PendingOrbit : Drag.PendingGrab;
            dragButton = button;
            pressScreen = lastMouse = mouse;
            anchor = Ground(rig, vx, vy);
            velocity = coast = Vector2.zero;
            if (orbit) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            bool overContactOrBase = map != null &&
                (MfdMapInteractions.HoverContact(map, mouse) != null ||
                 MfdMapInteractions.HoverAirbase(map, mouse) != null);
            if (!overContactOrBase &&
                CommandSettingsScope.Current?.MapDoubleClickZoom?.Value != false &&
                Time.unscaledTime - lastClickTime < DoubleClickSeconds &&
                (mouse - lastClickScreen).sqrMagnitude < Slop * Slop)
            {
                lastClickTime = -1f;
                doubleClickFrame = Time.frameCount;
                doubleClickPending = true;
                follow = false;
                FocusOn(anchor.x, anchor.z);
                ZoomTo(rig, (zoomEasing ? targetZoom : rig.Zoom) * 2f, .5f, .5f, 0f);
                return;
            }
            if (overContactOrBase) lastClickTime = -1f;
            else
            {
                lastClickTime = Time.unscaledTime;
                lastClickScreen = mouse;
            }
        }

        private static void Hold(ReliefRig rig, Vector2 mouse, float vx, float vy, float dt)
        {
            bool held = dragButton == 2 ? MiddleHeld() : Input.GetMouseButton(dragButton);
            if (!held || (drag == Drag.PendingGrab && BoxHeld()))
            {
                if (drag == Drag.Orbit && dragButton != 2) releaseFrame = Time.frameCount;
                if (dragButton == 0 && doubleClickPending)
                {
                    doubleClickFrame = Time.frameCount;
                    doubleClickPending = false;
                }
                if (drag == Drag.Grab)
                {
                    releaseFrame = Time.frameCount;
                    coast = velocity;
                }
                drag = Drag.None;
                return;
            }
            if (drag == Drag.PendingGrab || drag == Drag.PendingOrbit)
            {
                if ((mouse - pressScreen).sqrMagnitude < Slop * Slop) return;
                drag = drag == Drag.PendingGrab ? Drag.Grab : Drag.Orbit;
                follow = focusEasing = false;
                if (drag == Drag.Orbit) angleEasing = false;
            }
            if (drag == Drag.Grab)
            {
                float fromX = rig.FocusX, fromZ = rig.FocusZ;
                rig.Grab(anchor.x, anchor.y, anchor.z, vx, vy);
                if (dt > 0f)
                {
                    Vector2 step = new Vector2(rig.FocusX - fromX, rig.FocusZ - fromZ) / dt;
                    velocity = Vector2.Lerp(velocity, step, 1f - Mathf.Exp(-dt / .03f));
                }
                return;
            }
            Vector2 delta = mouse - lastMouse;
            if (delta.sqrMagnitude > 0f)
            {
                float speed = Mathf.Clamp(CommandSettingsScope.Current?.MapTurnSensitivity?.Value ?? 1f, .25f, 4f);
                rig.OrbitAbout(delta.x * OrbitYawPerPixel * speed, -delta.y * OrbitPitchPerPixel * speed,
                    anchor.x, anchor.y, anchor.z);
            }
        }

        private static void ReadAxes(ReliefRig rig, bool free, float vx, float vy, float dt)
        {
            if (MfdMapInteractions.Typing() || MapUiPointer.WindowHoldsMouse()) return;
            if (player == null && ReInput.isReady) player = ReInput.players.GetPlayer(0);

            if (Input.GetKeyDown(KeyCode.Home)) Fit();

            float zoom = player != null ? player.GetAxis("Zoom View") : 0f;

            float wheel = Input.mouseScrollDelta.y;
            if (wheel != 0f && free && (MfdMapInteractions.ControlHeld() || MfdMapInteractions.ShiftHeld()))
            {
                if (MfdMapInteractions.ControlHeld()) Turn(Mathf.Sign(wheel) * WheelTurnDegrees);
                else Tilt(Mathf.Sign(wheel) * WheelTiltDegrees);
                zoom = 0f;
            }
            else if (zoom == 0f && wheel != 0f && free)
            {
                zoom = wheel * FallbackWheelScale;
            }

            if (zoom != 0f && !MapUiPointer.OverControls())
            {
                Vector3 at = free ? Ground(rig, vx, vy) : Vector3.zero;
                float from = zoomEasing ? targetZoom : rig.Zoom;
                ZoomTo(rig, from * Mathf.Exp(zoom * ZoomPerUnit *
                        Mathf.Clamp(CommandSettingsScope.Current?.MapZoomStep?.Value ?? 1f, .25f, 3f)),
                    free ? vx : .5f, free ? vy : .5f, at.y);
            }

            float right = player != null ? player.GetAxis("Move Map Horizontal") : 0f;
            float up = player != null ? player.GetAxis("Move Map Vertical") : 0f;
            if (fly)
            {
                float keysRight = (Input.GetKey(KeyCode.D) ? 1f : 0f) -
                    (Input.GetKey(KeyCode.A) ? 1f : 0f);
                float keysUp = (Input.GetKey(KeyCode.W) ? 1f : 0f) -
                    (Input.GetKey(KeyCode.S) ? 1f : 0f);
                if (keysRight != 0f || keysUp != 0f)
                {
                    right = keysRight;
                    up = keysUp;
                }
                float keyTurn = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
                float keyTilt = (Input.GetKey(KeyCode.R) ? 1f : 0f) - (Input.GetKey(KeyCode.F) ? 1f : 0f);
                if (keyTurn != 0f || keyTilt != 0f)
                {
                    Vector3 pivot = Ground(rig, .5f, .5f);
                    rig.OrbitAbout(keyTurn * KeyTurnDegreesPerSecond * dt, keyTilt * KeyTiltDegreesPerSecond * dt,
                        pivot.x, pivot.y, pivot.z);
                    angleEasing = false;
                }
            }
            if (right == 0f && up == 0f) return;
            follow = focusEasing = false;
            float yaw = rig.Yaw * Mathf.Deg2Rad;
            float step = KeyPanViewsPerSecond * 2f * rig.Size * dt;
            rig.FocusX += (Mathf.Cos(yaw) * right + Mathf.Sin(yaw) * up) * step;
            rig.FocusZ += (-Mathf.Sin(yaw) * right + Mathf.Cos(yaw) * up) * step;
            rig.ClampFocus();
        }

        private static void Ease(ReliefRig rig, float dt)
        {
            if (follow)
            {
                if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null &&
                    MfdTerrainRelief.WorldToModel(aircraft.GlobalPosition(), out float x, out float z))
                    FocusOn(x, z);
                else follow = false;
            }
            if (angleEasing)
            {
                float yaw = ReliefRig.DampAngle(rig.Yaw, targetYaw, dt, AngleTau);
                float pitch = ReliefRig.Damp(rig.Pitch, targetPitch, dt, AngleTau);
                bool done = Mathf.Abs(Mathf.DeltaAngle(yaw, targetYaw)) < .05f &&
                    Mathf.Abs(pitch - targetPitch) < .05f;
                if (done) { yaw = targetYaw; pitch = targetPitch; angleEasing = false; }
                Vector3 pivot = Ground(rig, .5f, .5f);
                rig.OrbitAbout(Mathf.DeltaAngle(rig.Yaw, yaw), pitch - rig.Pitch, pivot.x, pivot.y, pivot.z);
            }
            if (zoomEasing)
            {
                float zoom = ReliefRig.Damp(rig.Zoom, targetZoom, dt, ZoomTau);
                if (Mathf.Abs(zoom - targetZoom) < targetZoom * .002f)
                {
                    zoom = targetZoom;
                    zoomEasing = false;
                }
                rig.ZoomAt(zoom, zoomVx, zoomVy, zoomHeight);
            }
            if (focusEasing)
            {
                rig.FocusX = ReliefRig.Damp(rig.FocusX, targetFocusX, dt, FocusTau);
                rig.FocusZ = ReliefRig.Damp(rig.FocusZ, targetFocusZ, dt, FocusTau);
                rig.ClampFocus();
                if (!follow && Mathf.Abs(rig.FocusX - targetFocusX) < .01f &&
                    Mathf.Abs(rig.FocusZ - targetFocusZ) < .01f) focusEasing = false;
            }
        }

        private static void ZoomTo(ReliefRig rig, float zoom, float vx, float vy, float height)
        {
            targetZoom = Mathf.Clamp(zoom, ReliefRig.MinZoom, rig.ZoomLimit);
            zoomVx = vx;
            zoomVy = vy;
            zoomHeight = height;
            zoomEasing = true;
        }

        private static void FocusOn(float x, float z)
        {
            targetFocusX = x;
            targetFocusZ = z;
            focusEasing = true;
        }

        private static void AngleTo(float yaw, float pitch)
        {
            targetYaw = ReliefRig.WrapAngle(yaw);
            targetPitch = Mathf.Clamp(pitch, ReliefRig.MinPitch, ReliefRig.MaxPitch);
            angleEasing = true;
        }

        internal static void Turn(float degrees)
        {
            ReliefRig rig = MfdTerrainRelief.Rig;
            AngleTo((angleEasing ? targetYaw : rig.Yaw) + degrees, angleEasing ? targetPitch : rig.Pitch);
        }

        internal static void Tilt(float degrees)
        {
            ReliefRig rig = MfdTerrainRelief.Rig;
            AngleTo(angleEasing ? targetYaw : rig.Yaw, (angleEasing ? targetPitch : rig.Pitch) + degrees);
        }

        internal static void North()
        {
            ReliefRig rig = MfdTerrainRelief.Rig;
            float pitch = Mathf.Abs(Mathf.DeltaAngle(rig.Yaw, 0f)) < 1f ? ReliefRig.DefaultPitch : rig.Pitch;
            AngleTo(0f, pitch);
        }

        internal static void TogglePerspective()
        {
            ReliefRig rig = MfdTerrainRelief.Rig;
            AngleTo(angleEasing ? targetYaw : rig.Yaw, IsTopDown ? ReliefRig.ObliquePitch : ReliefRig.DefaultPitch);
        }

        internal static void Fit()
        {
            follow = false;
            MfdTerrainRelief.Rig.AllowFocus(0f, 0f);
            FocusOn(0f, 0f);
            ZoomTo(MfdTerrainRelief.Rig, ReliefRig.MinZoom, .5f, .5f, 0f);
        }

        internal static void Focus(GlobalPosition point, bool zoom)
        {
            if (!MfdTerrainRelief.WorldToModel(point, out float x, out float z)) return;
            follow = false;
            FocusOn(x, z);
            if (zoom) ZoomTo(MfdTerrainRelief.Rig,
                Mathf.Max(3f, MfdTerrainRelief.Rig.Zoom), .5f, .5f, 0f);
        }

        internal static bool FocusAirTrack(GlobalPosition point, bool zoom)
        {
            if (!MfdTerrainRelief.WorldToModel(point, out float x, out float z)) return false;
            ReliefRig rig = MfdTerrainRelief.Rig;
            rig.FocusFor(x, MfdTerrainRelief.AirTrackHeight(point), z, out float focusX, out float focusZ);
            rig.AllowFocus(focusX, focusZ);
            follow = angleEasing = false;
            coast = Vector2.zero;
            FocusOn(focusX, focusZ);
            if (zoom) ZoomTo(rig, Mathf.Max(3f, rig.Zoom), .5f, .5f, 0f);
            return true;
        }

        internal static void ToggleFollow()
        {
            follow = !follow && GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null;
            if (follow) fly = false;
            focusEasing = follow;
        }

        internal static void ToggleFly()
        {
            fly = !fly;
            if (fly) follow = focusEasing = false;
            coast = Vector2.zero;
        }

        private static Vector3 Ground(ReliefRig rig, float vx, float vy)
        {
            if (MfdTerrainRelief.TryGround(vx, vy, out Vector3 ground)) return ground;
            rig.Unproject(vx, vy, 0f, out float x, out float z);
            return new Vector3(x, 0f, z);
        }

        private static float Slop => Mathf.Max(MinimumSlop, EventSystem.current != null
            ? EventSystem.current.pixelDragThreshold : 0f);

        private static bool MiddleHeld() => Input.GetMouseButton(2) ||
            (ReInput.isReady && ReInput.controllers.Mouse != null && ReInput.controllers.Mouse.GetButton(2));
        private static bool AltHeld() => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

        private static bool BoxHeld() => MfdMapInteractions.BoxDrag();

        private static bool LeftDragClaimed() => ModuleServices.TryGet(out IMapBoxInput input) && input.BlocksBoxSelection;

        internal static void Release()
        {
            fly = false;
            drag = Drag.None;
            middleClaimed = false;
            releaseFrame = -1;
            doubleClickFrame = -1;
            doubleClickPending = false;
            velocity = coast = Vector2.zero;
            zoomEasing = angleEasing = focusEasing = false;
            lastClickTime = -1f;
        }

        internal static void Reset()
        {
            Release();
            follow = false;
            targetZoom = ReliefRig.MinZoom;
            targetYaw = 0f;
            targetPitch = ReliefRig.DefaultPitch;
            player = null;
        }
    }
}
