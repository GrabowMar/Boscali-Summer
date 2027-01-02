using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Presentation;

namespace BoscaliSummer.Features.Mission.Runtime;

internal enum AresDrag { None, Place, Box, Move, Turn, Lift }

// The live editor: the host flies a free camera through the running battle and works on the units in it with mouse and keyboard.
// AresScreen draws it. Runs after the camera, so the marks match the picture.
internal sealed class AresEditor : ITickRunner, ILateTickRunner, ISceneService, IDisposable
{
    private const string Owner = "boscali.ares.editor";
    private const float IconReach = 20f, BuildingRange = 7000f, UnitRange = 60000f, Reach = 60000f, LookDegrees = 2.4f, DoubleClick = 0.35f;

    internal readonly struct Mark
    {
        public readonly Unit Unit;
        public readonly Vector2 Screen;
        public readonly float Distance;

        public Mark(Unit unit, Vector2 screen, float distance)
        {
            Unit = unit;
            Screen = screen;
            Distance = distance;
        }
    }

    private struct SavedView
    {
        public bool Set;
        public GlobalPosition At;
        public float Yaw, Pitch;
    }

    private readonly AresCamera view = new AresCamera();
    private readonly WindowInput input = new WindowInput();
    private readonly SavedView[] views = new SavedView[12];
    private AresHost host;
    private AresTabs tabs;
    private AresScreen screen;
    private ConfigEntry<KeyboardShortcut> toggleKey;
    private bool ownsPointer, ownsKeyboard, looking, rightDown, moved, toolWasArmed, wasTyping;
    private int lastRenderedFrame = -1;
    private MessageUI suppressedFeed;
    private CanvasGroup suppressedFeedGroup;
    private Vector2 pressedAt, rightAt, middleAt;
    private GlobalPosition dragFrom;
    private Unit grabbed, lastClicked;
    private float lastClickAt;

    internal static AresEditor Active { get; private set; }
    // While true every hotkey of the game and the mod must believe somebody is typing.
    internal static bool OwnsKeys => Active != null && Active.Open && !Active.Away && !DynamicMap.mapMaximized;

    internal AresCamera View => view;
    internal AresIconMode IconMode { get; set; } = AresIconMode.All;
    internal bool ShowRoutes { get; set; } = true;
    internal bool ContextMenuOpen => screen != null && screen.ContextMenuOpen;
    internal bool Open { get; private set; }
    internal bool Away { get; private set; }           // the host sits in a unit taken over from here
    internal bool Hidden { get; private set; }
    internal bool Details { get; set; }
    internal bool OverUi { get; private set; }
    internal bool HasCursor { get; private set; }
    internal GlobalPosition Cursor { get; private set; }
    internal Unit Hover { get; private set; }
    internal AresDrag Dragging { get; private set; }
    internal Vector3 ShiftBy { get; private set; }
    internal float TurnBy { get; private set; }
    internal float LiftBy { get; private set; }
    internal Vector2 PressedAt => pressedAt;
    internal bool Moved => moved;
    internal List<Unit> Selection { get; } = new List<Unit>();
    internal List<Mark> Marks { get; } = new List<Mark>(256);

    // What a click places now: where, and facing which way.
    internal GlobalPosition PlaceAt => Dragging == AresDrag.Place ? dragFrom : Cursor;
    internal float PlaceHeading => Dragging == AresDrag.Place && moved && HasCursor
        ? AresMath.HeadingFromDrag(Cursor.x - dragFrom.x, Cursor.z - dragFrom.z, host.Heading) : host.Heading;

    private Transform hostParent;

    public AresEditor() => Active = this;

    internal void Configure(AresHost service, AresTabs provider, ConfigEntry<KeyboardShortcut> key, Transform parent = null)
    {
        Active = this;
        host = service;
        tabs = provider;
        toggleKey = key;
        hostParent = parent;
    }

    public void Dispose()
    {
        ResetForScene();
        input.Force();
        if (ownsKeyboard) AvInput.KeyboardGuard.Release();
        ownsKeyboard = false;
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        Shut(returnCamera: false);
        RestoreKillfeed();
        lastRenderedFrame = -1;
        Array.Clear(views, 0, views.Length);
        Marks.Clear();
        screen?.Destroy();
        screen = null;
    }

    internal string OpenEditor()
    {
        if (Open) return host.Result;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (!host.CanUse || cam == null || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer))
            return host.Say("The live editor needs a running mission on the host.");
        if (OnFootState.Active) return host.Say("You are on foot. Get back into an aircraft first.");
        if (NuclearOption.UI.LeaderboardMenu.IsOpen() || cam.currentState == cam.selectionState) return host.Say("Close the menu first.");
        if (!UnitControlState.Available && AresHost.LocalAircraft(out Aircraft flown) && !flown.disabled && !flown.IsLanded())
            return host.Say("Land first: unit control is off, so nothing would fly your aircraft.");
        screen ??= new AresScreen(this, host, tabs, hostParent);
        if (host.Armed) host.CancelPick();
        if (MiscWindow.Active != null) MiscWindow.Active.Close();
        if (DynamicMap.mapMaximized) SceneSingleton<DynamicMap>.i.Minimize();
        UnitControlState.ReleaseControl("game-master");
        // Drones are flown by hand too: this is the signal that makes their pilot let go.
        UnitControlState.NotifyLocalPossessionEntered(UnitControlKind.None);
        Open = host.EditorOpen = UnitControlState.GameMaster = true;
        Away = Hidden = Details = false;
        UnitControlState.HoldHomeAircraft(true);
        cam.SetFollowingUnit(null);
        cam.SwitchState(view);
        if (AresHost.LocalAircraft(out Aircraft mine) && !mine.disabled)
        {
            Vector3 ahead = MissionUnitOps.Flat(mine.transform.forward);
            view.Put(cam.transform, mine.transform.position - ahead * 160f + Vector3.up * 70f, Quaternion.LookRotation(ahead).eulerAngles.y, 18f);
        }
        return host.Say("LIVE EDITOR. " + (mine != null && UnitControlState.Available ? "Your aircraft holds an orbit meanwhile." : ""));
    }

    internal void CycleIconMode() => IconMode = (AresIconMode)(((int)IconMode + 1) % 3);

    internal void CycleCameraSpeed() => view.SpeedPreset = (view.SpeedPreset + 1) % AresCamera.SpeedMultipliers.Length;

    internal void SetHidden(bool on)
    {
        Hidden = on;
        if (on)
        {
            screen?.CloseContextMenu();
            SuppressKillfeed(false);
        }
        else if (OwnsKeys) SuppressKillfeed(true);
    }

    internal void OpenMap()
    {
        screen?.CloseContextMenu();
        LetPointerGo();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null) map.Maximize();
    }

    internal void Shut(bool returnCamera)
    {
        if (!Open) return;
        Open = host.EditorOpen = UnitControlState.GameMaster = Details = false;
        screen?.CloseContextMenu();
        RestoreKillfeed();
        Drop();
        LetGo();
        if (host.Armed) host.CancelPick();
        Selection.Clear();
        Hover = null;
        UnitControlState.HoldHomeAircraft(false);
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.currentState != view) return;
        if (returnCamera) ReturnCamera(cam);
        else cam.SwitchState(cam.freeState);   // nobody steers the editor camera any more
    }

    internal static void ReturnCamera(CameraStateManager cam)
    {
        if (AresHost.LocalAircraft(out Aircraft mine) && !mine.disabled)
        {
            cam.SetFollowingUnit(mine);
            cam.SwitchState(cam.cockpitState);
            FlightHud.EnableCanvas(true);
            DynamicMap.EnableCanvas(true);
            return;
        }
        cam.SwitchState(cam.freeState);
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && !DynamicMap.mapMaximized) map.Maximize();
    }

    public void Tick(float dt)
    {
        input.Tick();
        if (!Open)
        {
            Keyboard(false);
            if (host != null && host.CanUse && toggleKey != null && !InputFieldChecker.InsideInputField && !MapTool.Typing() &&
                MissionPrompt.Active == null && toggleKey.Value.IsDown()) OpenEditor();
            return;
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (!host.CanUse || cam == null || MissionPrompt.Active != null)
        {
            Shut(returnCamera: true);
            return;
        }
        bool away = UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning;
        if (away != Away)
        {
            Away = away;
            if (away) LetGo();
        }
        if (away)
        {
            Keyboard(false);
            return;
        }
        // The game takes the camera back for its own reasons ("jump to map position", a lost aircraft).
        if (cam.currentState != view)
        {
            if (cam.followingUnit != null) cam.SetFollowingUnit(null);
            cam.SwitchState(view);
        }
        // The mission ended while a unit was driven: the result screen must not get the editor back.
        if (NuclearOption.UI.LeaderboardMenu.IsOpen())
        {
            Shut(returnCamera: true);
            return;
        }
        GameManager.flightControlsEnabled = false;
        PauseKey.Hold(Owner, true);
        Selection.RemoveAll(static unit => unit == null || unit.disabled);
        if (Selection.Count == 0) Details = false;

        if (DynamicMap.mapMaximized) TickMap();
        else TickWorld(cam);
        toolWasArmed = host.Armed || host.ConfirmingClear;
    }

    private void TickMap()
    {
        Drop();
        Keyboard(false);
        if (ownsPointer)
        {
            ownsPointer = false;
            input.GiveBack();
            InputFieldChecker.InsideInputField = false;
        }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Vector2 mouse = Input.mousePosition;
        if (Input.GetKeyDown(KeyCode.Escape) && !toolWasArmed && !MapTool.Typing()) map.Minimize();
        else if (Input.GetMouseButtonDown(2)) middleAt = mouse;
        else if (Input.GetMouseButtonUp(2) && MapTool.IsClick(middleAt, mouse) && !MapControlRects.OverRects(mouse) &&
                 map.TryGetCursorCoordinates(out GlobalPosition at))
        {
            map.Minimize();
            Jump(at);
        }
    }

    private void TickWorld(CameraStateManager cam)
    {
        Keyboard(true);
        InputFieldChecker.InsideInputField = true;
        MapTool.TypingUntilFrame = Time.frameCount + 1;
        if (!ownsPointer)
        {
            ownsPointer = true;
            input.Take();
        }
        input.Keep();
        Vector2 mouse = Input.mousePosition;
        input.Pointer(screen.Root, mouse, Input.GetMouseButtonDown(0));

        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        bool typing = Typing();
        // The Escape or Enter that ended the typing must not act a second time here.
        if (!typing && !wasTyping) Shortcuts(ctrl);
        wasTyping = typing;
        if (!OwnsKeys) return;   // a shortcut closed the editor or opened the map

        OverUi = screen.Covers(mouse);
        HasCursor = !OverUi && GroundAt(cam.mainCamera.ScreenPointToRay(mouse), out Vector3 ground) && Remember(ground);
        Hover = OverUi || Hidden || looking || Dragging != AresDrag.None || host.Armed ? null : UnitAt(mouse);

        if (Input.GetMouseButtonDown(0) && !OverUi && !Hidden) Press(mouse, ctrl, shift, alt);
        else if (Dragging != AresDrag.None) Pull(mouse);
        if (Input.GetMouseButtonUp(0)) LetFall(ctrl);

        if (Input.GetMouseButtonDown(1) && !OverUi)
        {
            rightDown = true;
            rightAt = mouse;
        }
        if (rightDown && !looking)
        {
            looking = !MapTool.IsClick(rightAt, mouse);
            if (looking) screen?.CloseContextMenu();
        }
        if (Input.GetMouseButtonUp(1) && rightDown)
        {
            if (!looking && !Hidden) RightClick(mouse, ctrl, alt);
            rightDown = looking = false;
        }

        view.Orbiting = looking && alt && view.Following != null;
        Fly(cam, typing || ctrl, shift);
        ModCursor.Set(OverUi ? CursorShape.Arrow : looking ? CursorShape.Orbit : host.Armed ? CursorShape.Place
            : Dragging == AresDrag.Move || Dragging == AresDrag.Lift ? CursorShape.Move : Dragging == AresDrag.Turn ? CursorShape.Orbit
            : Hover != null ? CursorShape.Select : CursorShape.Arrow);
    }

    private bool Remember(Vector3 ground)
    {
        Cursor = ground.ToGlobalPosition();
        return true;
    }

    private static bool Typing()
    {
        GameObject focus = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return focus != null && focus.TryGetComponent(out TMP_InputField field) && field.isFocused;
    }

    private void Fly(CameraStateManager cam, bool busy, bool fast)
    {
        static float Axis(KeyCode plus, KeyCode minus) => (Input.GetKey(plus) ? 1f : 0f) - (Input.GetKey(minus) ? 1f : 0f);
        float up = Mathf.Clamp(Axis(KeyCode.Q, KeyCode.Z) + Axis(KeyCode.E, KeyCode.C), -1f, 1f);
        Vector3 move = busy ? Vector3.zero : new Vector3(Axis(KeyCode.D, KeyCode.A), up, Axis(KeyCode.W, KeyCode.S));
        if (move != Vector3.zero) view.Follow(null);
        view.Move = Vector3.ClampMagnitude(move, 1f);
        view.Fast = fast;
        if (looking) view.Look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * LookDegrees;
        float wheel = Input.mouseScrollDelta.y;
        if (wheel == 0f || OverUi) return;
        Vector3 to = HasCursor ? Cursor.ToLocalPosition() - cam.transform.position : cam.transform.forward * 1000f;
        view.Glide(to * Mathf.Clamp(wheel * 0.15f, -0.45f, 0.45f));
    }

    private void Shortcuts(bool ctrl)
    {
        for (int i = 0; i < views.Length; i++)
            if (Input.GetKeyDown(KeyCode.F1 + i))
            {
                if (ctrl) SaveView(i);
                else LoadView(i);
            }
        if (toggleKey.Value.IsDown()) Shut(returnCamera: true);
        else if (ctrl)
        {
            if (Input.GetKeyDown(KeyCode.C)) host.Copy(Selection);
            else if (Input.GetKeyDown(KeyCode.V)) Paste();
            else if (Input.GetKeyDown(KeyCode.X))
            {
                host.Copy(Selection);
                host.Delete(Selection);
            }
            else if (Input.GetKeyDown(KeyCode.Z)) host.Undo();
        }
        else if (Input.GetKeyDown(KeyCode.Escape)) Back();
        else if (Input.GetKeyDown(KeyCode.Delete)) host.Delete(Selection);
        else if (Input.GetKeyDown(KeyCode.End)) host.Destroy(Selection);
        else if (Input.GetKeyDown(KeyCode.F) && Selection.Count > 0) Focus(Selection[0]);
        else if (Input.GetKeyDown(KeyCode.Backspace)) SetHidden(!Hidden);
        else if (Input.GetKeyDown(KeyCode.N)) NightVision.Toggle();
        else if (Input.GetKeyDown(KeyCode.M)) OpenMap();
    }

    // Escape undoes one thing at a time and leaves last.
    private void Back()
    {
        if (ContextMenuOpen) screen?.CloseContextMenu();
        else if (Dragging != AresDrag.None) Drop();
        else if (toolWasArmed) host.CancelPick();
        else if (Hidden) SetHidden(false);
        else if (Details) Details = false;
        else if (Selection.Count > 0) Selection.Clear();
        else Shut(returnCamera: true);
    }

    internal void Press(Vector2 mouse, bool ctrl, bool shift, bool alt)
    {
        screen?.CloseContextMenu();
        pressedAt = mouse;
        moved = false;
        ShiftBy = Vector3.zero;
        TurnBy = LiftBy = 0f;
        grabbed = host.Armed ? null : UnitAt(mouse);
        if (grabbed == null)
        {
            if (host.Armed && !HitGround(mouse, out dragFrom)) return;
            Dragging = host.Armed ? AresDrag.Place : AresDrag.Box;
            return;
        }
        bool twice = Twice(grabbed);
        if (ctrl)
        {
            Pick(grabbed, add: true);
            return;
        }
        if (!Selection.Contains(grabbed)) Pick(grabbed, add: false);
        if (twice) Details = true;
        if (DragPoint(mouse, grabbed.transform.position.y, out Vector3 from)) dragFrom = from.ToGlobalPosition();
        else return;
        Dragging = shift ? AresDrag.Turn : alt ? AresDrag.Lift : AresDrag.Move;
    }

    internal void Pull(Vector2 mouse)
    {
        if (!moved) moved = !MapTool.IsClick(pressedAt, mouse);
        if (!moved || Dragging == AresDrag.Box || Dragging == AresDrag.Place) return;
        if (grabbed == null)
        {
            Drop();
            return;
        }
        Vector3 at = grabbed.transform.position;
        if (Dragging == AresDrag.Lift)
        {
            Camera camera = SceneSingleton<CameraStateManager>.i.mainCamera;
            float metresPerPixel = 2f * Vector3.Distance(camera.transform.position, at) * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
            LiftBy = (mouse.y - pressedAt.y) * metresPerPixel;
            return;
        }
        if (!DragPoint(mouse, dragFrom.ToLocalPosition().y, out Vector3 now)) return;
        if (Dragging == AresDrag.Move)
        {
            Vector3 by = now - dragFrom.ToLocalPosition();
            ShiftBy = new Vector3(by.x, 0f, by.z);
        }
        else
        {
            float facing = grabbed.transform.eulerAngles.y;
            TurnBy = Mathf.DeltaAngle(facing, AresMath.HeadingFromDrag(now.x - at.x, now.z - at.z, facing));
        }
    }

    internal void LetFall(bool ctrl)
    {
        AresDrag drag = Dragging;
        bool click = !moved;
        Dragging = AresDrag.None;
        switch (drag)
        {
            case AresDrag.Place:
                List<Unit> before = host.LastPlaced;
                host.Resolve(dragFrom, click || !HasCursor ? host.Heading
                    : AresMath.HeadingFromDrag(Cursor.x - dragFrom.x, Cursor.z - dragFrom.z, host.Heading), keep: ctrl);
                SelectPlaced(before);
                break;
            case AresDrag.Box:
                if (!ctrl) Selection.Clear();
                if (!click) SelectIn(pressedAt, Input.mousePosition);
                break;
            case AresDrag.Move:
            case AresDrag.Turn:
            case AresDrag.Lift:
                if (!click) host.Shift(Selection, ShiftBy, TurnBy, LiftBy);
                else if (!ctrl) Pick(grabbed, add: false);
                break;
        }
        ShiftBy = Vector3.zero;
        TurnBy = LiftBy = 0f;
    }

    internal void RightClick(Vector2 mouse, bool ctrl, bool alt)
    {
        if (host.Armed || host.ConfirmingClear)
        {
            host.CancelPick();
            return;
        }
        Unit target = UnitAt(mouse);
        if (target != null)
        {
            if ((ctrl || alt) && Selection.Count > 0 && !Selection.Contains(target))
                host.Order(Selection, default, target, queue: true, cycle: alt);
            else
                screen?.OpenUnitMenu(target, mouse);
            return;
        }
        if (Selection.Count > 0)
        {
            if (HitGround(mouse, out GlobalPosition at)) host.Order(Selection, at, null, queue: ctrl || alt, cycle: alt);
            return;
        }
        if (HitGround(mouse, out GlobalPosition ground)) screen?.OpenGroundMenu(ground, mouse);
    }

    // Whether this click on a unit, on its icon or in the list, is the second of a double-click.
    internal bool Twice(Unit unit)
    {
        bool twice = unit == lastClicked && Time.unscaledTime - lastClickAt < DoubleClick;
        lastClicked = unit;
        lastClickAt = Time.unscaledTime;
        return twice;
    }

    internal void Pick(Unit unit, bool add)
    {
        if (!add) Selection.Clear();
        if (unit != null && !Selection.Remove(unit)) Selection.Add(unit);
    }

    // Buildings only count when the box holds nothing else: a box over a base is meant for the units in it.
    internal void SelectIn(Vector2 a, Vector2 b)
    {
        Rect box = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        bool units = false;
        foreach (Mark mark in Marks) units |= box.Contains(mark.Screen) && !(mark.Unit is Building);
        foreach (Mark mark in Marks)
            if (box.Contains(mark.Screen) && units != mark.Unit is Building && !Selection.Contains(mark.Unit)) Selection.Add(mark.Unit);
    }

    internal void Paste()
    {
        if (!HasCursor) return;
        List<Unit> before = host.LastPlaced;
        host.Paste(Cursor);
        SelectPlaced(before);
    }

    private void SelectPlaced(List<Unit> before)
    {
        List<Unit> placed = host.LastPlaced;
        if (placed == null || ReferenceEquals(placed, before)) return;
        Selection.Clear();
        Selection.AddRange(placed);
    }

    internal void SelectSameType(Unit unit)
    {
        if (unit == null || unit.definition == null) return;
        Selection.Clear();
        foreach (Unit other in UnitRegistry.allUnits)
            if (Shows(other) && other.definition == unit.definition && other.NetworkHQ == unit.NetworkHQ)
                Selection.Add(other);
    }

    internal void SelectNearby(Unit unit, float radiusM = 300f)
    {
        if (unit == null) return;
        Vector3 origin = unit.transform.position;
        float r2 = radiusM * radiusM;
        Selection.Clear();
        foreach (Unit other in UnitRegistry.allUnits)
            if (Shows(other) && !(other is Building) && other.NetworkHQ == unit.NetworkHQ &&
                (other.transform.position - origin).sqrMagnitude <= r2)
                Selection.Add(other);
    }

    // Surface units hand the view back afterwards; an aircraft of your own side is swapped for yours, so that leaves the editor.
    internal void TakeControl(Unit unit) => TakeControl(unit, false);

    internal void TakeControl(Unit unit, bool captureIfEnemyAircraft)
    {
        if (unit == null) return;
        if (captureIfEnemyAircraft && AresHost.CanCaptureAndFly(unit)) host.CaptureForLocal(unit);
        if (!UnitControlState.TryGetMapAction(unit, out UnitControlAction action))
        {
            host.Say("CANNOT TAKE CONTROL" + (action.Reason.Length > 0 ? ": " + action.Reason + "." : "."));
            return;
        }
        if (!(unit is Aircraft))
        {
            UnitControlState.RequestPossess(unit);
            return;
        }
        Shut(returnCamera: false);
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (!UnitControlState.RequestPossess(unit) && cam != null) ReturnCamera(cam);
    }

    // Glides to a unit and stays with it until a movement key is pressed.
    internal void Focus(Unit unit)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (unit == null || cam == null) return;
        float yaw = cam.transform.eulerAngles.y;
        Vector3 back = Quaternion.Euler(20f, yaw, 0f) * Vector3.back * Mathf.Clamp(unit.maxRadius * 5f, 45f, 600f);
        view.Follow(unit);
        view.Turn(yaw, 20f);
        view.Travel(unit.transform.position + back - cam.transform.position);
    }

    internal void Jump(GlobalPosition at)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return;
        float yaw = cam.transform.eulerAngles.y;
        view.Put(cam.transform, AresHost.Ground(at, out _) + Quaternion.Euler(32f, yaw, 0f) * Vector3.back * 450f, yaw, 32f);
    }

    private void SaveView(int slot)
    {
        Transform cam = SceneSingleton<CameraStateManager>.i.transform;
        views[slot] = new SavedView { Set = true, At = cam.GlobalPosition(), Yaw = cam.eulerAngles.y, Pitch = Mathf.DeltaAngle(0f, cam.eulerAngles.x) };
        host.Say("View saved on F" + (slot + 1) + ".");
    }

    private void LoadView(int slot)
    {
        SavedView saved = views[slot];
        if (saved.Set) view.Put(SceneSingleton<CameraStateManager>.i.transform, saved.At.ToLocalPosition(), saved.Yaw, saved.Pitch);
        else host.Say("Ctrl+F" + (slot + 1) + " saves a view here.");
    }

    private void Drop()
    {
        Dragging = AresDrag.None;
        looking = rightDown = false;
        view.Orbiting = false;
        ShiftBy = Vector3.zero;
        TurnBy = LiftBy = 0f;
    }

    private void LetGo()
    {
        screen?.CloseContextMenu();
        LetPointerGo();
        PauseKey.Hold(Owner, false);
        InputFieldChecker.InsideInputField = false; // outside the mission editor nothing in the game clears it
        GameManager.flightControlsEnabled = true;
    }

    private void LetPointerGo()
    {
        ModCursor.Restore();
        if (!ownsPointer) return;
        ownsPointer = false;
        input.GiveBack();
    }

    private void Keyboard(bool want)
    {
        if (want)
        {
            // A window that hides drops every hold on the keyboard, this one too.
            if (AvInput.KeyboardGuard.Active) return;
            AvInput.KeyboardGuard.Acquire();
            ownsKeyboard = true;
        }
        // A key still down when the game gets its keyboard back counts as pressed: M would shut the map at once.
        else if (ownsKeyboard && !Input.GetKey(KeyCode.Escape) && !Input.GetKey(KeyCode.M) && (toggleKey == null || !Input.GetKey(toggleKey.Value.MainKey)))
        {
            ownsKeyboard = false;
            AvInput.KeyboardGuard.Release();
        }
    }

    internal static void OnAfterCameraLateUpdate(CameraStateManager cam) => Active?.RenderAfterCamera(cam);

    private void RenderAfterCamera(CameraStateManager cam)
    {
        if (lastRenderedFrame == Time.frameCount) return;
        lastRenderedFrame = Time.frameCount;
        Marks.Clear();
        Camera camera = OwnsKeys && cam != null ? cam.mainCamera : null;
        if (camera != null) FindMarks(camera);
        SuppressKillfeed(OwnsKeys && !Hidden);
        screen?.Draw(camera);
    }

    private void SuppressKillfeed(bool suppress)
    {
        if (!suppress)
        {
            RestoreKillfeed();
            return;
        }
        MessageUI ui = SceneSingleton<MessageUI>.i;
        if (ui == null)
        {
            suppressedFeed = null;
            suppressedFeedGroup = null;
            return;
        }
        if (suppressedFeed != ui || suppressedFeedGroup == null)
        {
            RestoreKillfeed();
            suppressedFeed = ui;
            suppressedFeedGroup = ui.GetComponent<CanvasGroup>();
            if (suppressedFeedGroup == null) suppressedFeedGroup = ui.gameObject.AddComponent<CanvasGroup>();
        }
        suppressedFeedGroup.alpha = 0f;
        suppressedFeedGroup.blocksRaycasts = false;
    }

    private void RestoreKillfeed()
    {
        if (suppressedFeedGroup != null)
        {
            suppressedFeedGroup.alpha = 1f;
            suppressedFeedGroup.blocksRaycasts = true;
        }
        suppressedFeed = null;
        suppressedFeedGroup = null;
    }

    public void LateTick(float dt)
    {
        if (lastRenderedFrame != Time.frameCount)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (!OwnsKeys || cam == null || cam.mainCamera == null || lastRenderedFrame < Time.frameCount - 1)
            {
                Marks.Clear();
                SuppressKillfeed(false);
                screen?.Draw(null);
            }
        }
        if (ownsKeyboard) Keyboard(true);   // a window that just hid dropped it
    }

    private void FindMarks(Camera camera)
    {
        Vector3 eye = camera.transform.position;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!Shows(unit)) continue;
            Vector3 at = unit.transform.position;
            float distance = Vector3.Distance(at, eye);
            if (distance > (unit is Building ? BuildingRange : UnitRange) && !Selection.Contains(unit)) continue;
            Vector3 p = camera.WorldToScreenPoint(at + Vector3.up * Mathf.Min(unit.maxRadius, 20f));
            if (p.z > 1f && p.x > 0f && p.y > 0f && p.x < Screen.width && p.y < Screen.height) Marks.Add(new Mark(unit, p, distance));
        }
    }

    internal static bool Shows(Unit unit) => unit != null && !unit.disabled &&
        (unit is Aircraft || unit is GroundVehicle || unit is Ship || unit is PilotDismounted || (unit is Building && unit.NetworkHQ != null));

    // The icon nearest to the mouse, else the unit whose body is under it.
    internal Unit UnitAt(Vector2 mouse)
    {
        Unit best = null;
        float nearest = IconReach * Screen.height / 1080f;
        foreach (Mark mark in Marks)
        {
            float off = Vector2.Distance(mark.Screen, mouse) * (mark.Unit is Building ? 1.5f : 1f);
            if (off >= nearest || mark.Unit == null) continue;
            nearest = off;
            best = mark.Unit;
        }
        if (best != null) return best;
        if (!Physics.Raycast(SceneSingleton<CameraStateManager>.i.mainCamera.ScreenPointToRay(mouse), out RaycastHit hit, Reach, ~0, QueryTriggerInteraction.Ignore)) return null;
        UnitPart part = hit.collider.GetComponentInParent<UnitPart>();
        Unit unit = part != null ? part.parentUnit : hit.collider.GetComponentInParent<Unit>();
        return Shows(unit) ? unit : null;
    }

    private static bool HitGround(Vector2 mouse, out GlobalPosition at)
    {
        bool hit = GroundAt(SceneSingleton<CameraStateManager>.i.mainCamera.ScreenPointToRay(mouse), out Vector3 point);
        at = hit ? point.ToGlobalPosition() : default;
        return hit;
    }

    // Land or sea, whichever the ray meets first.
    private static bool GroundAt(Ray ray, out Vector3 point)
    {
        bool land = Physics.Raycast(ray, out RaycastHit hit, Reach, PhysicsLayers.StaticsMask);
        if (Level(ray, Datum.LocalSeaY, out point) && (!land || Vector3.Distance(ray.origin, point) < hit.distance)) return true;
        point = hit.point;
        return land;
    }

    // An aircraft slides along its own height, anything else over the ground.
    private bool DragPoint(Vector2 mouse, float height, out Vector3 point)
    {
        Ray ray = SceneSingleton<CameraStateManager>.i.mainCamera.ScreenPointToRay(mouse);
        return AresHost.Airborne(grabbed) ? Level(ray, height, out point) : GroundAt(ray, out point);
    }

    private static bool Level(Ray ray, float height, out Vector3 point)
    {
        float along = Mathf.Abs(ray.direction.y) < 1e-4f ? -1f : (height - ray.origin.y) / ray.direction.y;
        point = ray.GetPoint(along);
        return along > 0f && along < Reach;
    }
}
