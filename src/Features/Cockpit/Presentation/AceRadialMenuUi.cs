using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Opens the interaction menu (radial action wheel, key C or the game's radial button), feeds it input every frame, runs
/// the chosen action and redraws it only when something changed.
/// </summary>
internal sealed class AceRadialMenuUi : MonoBehaviour, ISceneService
{
    private const float RefreshSec = 1f;
    private const int MotionQuadCapacity = 12000;
    private const CursorFlags ForeignCursorOwners = CursorFlags.GameMenu | CursorFlags.Dialogue | CursorFlags.Chat;

    private readonly AceRadialInputSource input = new AceRadialInputSource();
    private readonly MenuRecall recall = new MenuRecall();

    private CockpitControlsSettings settings;
    private KeyCode configuredKey = KeyCode.None;
    private bool configuredRadial;
    private AvHudHost host;
    private AvVector motionSurface;
    private MenuTextPool text;
    private MenuSpritePool sprites;
    private MenuPainter painter;
    private MenuModel model;
    private MenuLayout layout;
    private MenuController controller;
    private int layoutW, layoutH, drawnMotionSig;
    private float openedAt, lastRefresh, closedAt;
    private float pressedAt, radialDownAt;
    private bool wasOpen, releasePending, overflowLogged, radialArmed, motionDrawn, menuDirty = true;
    private KeyCode openKey = KeyCode.None;
    private int soundMark;

    public static bool IsOpenNow { get; private set; }
    public static bool OwnsRadialButton { get; private set; }
    public bool IsOpen => controller != null && controller.Open;

    public void Configure(CockpitControlsSettings config)
    {
        UnsubscribeSettings();
        settings = config;
        if (settings?.AceRadialKey != null) settings.AceRadialKey.SettingChanged += OnSettingsChanged;
        if (settings?.OnRadialBinding != null) settings.OnRadialBinding.SettingChanged += OnSettingsChanged;
        RefreshSettings();
    }

    private void OnSettingsChanged(object sender, EventArgs e) => RefreshSettings();

    private void RefreshSettings()
    {
        configuredKey = settings?.AceRadialKey?.Value ?? KeyCode.None;
        configuredRadial = settings?.OnRadialBinding?.Value ?? false;
    }

    private void UnsubscribeSettings()
    {
        if (settings?.AceRadialKey != null) settings.AceRadialKey.SettingChanged -= OnSettingsChanged;
        if (settings?.OnRadialBinding != null) settings.OnRadialBinding.SettingChanged -= OnSettingsChanged;
    }

    public void ResetForScene()
    {
        CloseMenu();
        text?.Reset();
        CockpitStateProbe.Reset();
        MenuGame.Reset();
    }

    private void Awake() => BuildCanvas();
    private void OnDisable() => CloseMenu();

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) CloseMenu();
    }

    private void OnDestroy()
    {
        CloseMenu();
        UnsubscribeSettings();
        settings = null;
        text?.Reset();
        OwnsRadialButton = false;
        host?.Destroy();
        CockpitStateProbe.Reset();
        MenuGame.Reset();
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        KeyCode key = configuredKey;
        bool radial = configuredRadial;
        OwnsRadialButton = radial;
        if (key != openKey) { openKey = key; if (controller != null) controller.OpenKeyName = KeyName(key); }
        AceRadialPauseGate.Tick(now);
        if (releasePending && !input.AnyMenuInputHeld(key, radial)) FinishClose();
        if (key == KeyCode.None && !radial)
        {
            if (IsOpen) CloseMenu();
            return;
        }

        if (!IsOpen)
        {
            bool opened = WantsOpen(key, radial, now) && CanOpen() && TryOpen(key, radial, now);
            if (!opened)
            {
                if (controller != null && controller.Showing) controller.Step(input.Sample(key, radial, false, now));
                Present(now);
                return;
            }
        }
        else
        {
            if (!StillValid()) controller.Cancel();
            else
            {
                if (!input.OpenHeld(key, radial) || now - pressedAt >= PlayerSettings.pressDelay) AceRadialInputGuard.TakeKeyboard();
                controller.Step(input.Sample(key, radial, true, now));
                RunCommands(now);
            }
            if (!controller.Open) { OnClosed(now); Present(now); return; }
            if (now - lastRefresh >= RefreshSec) Refresh(now);
        }
        Present(now);
    }

    private static string KeyName(KeyCode key) => key == KeyCode.None ? "" : key.ToString().ToUpperInvariant();

    private bool WantsOpen(KeyCode key, bool radial, float now)
    {
        if (key != KeyCode.None && Input.GetKeyDown(key)) { pressedAt = now; return true; }
        Rewired.Player pad = radial ? GameManager.playerInput : null;
        if (pad == null) return false;
        if (pad.GetButtonDown(AceRadialInputSource.PadPress)) { radialDownAt = now; radialArmed = true; input.ResolveRadialBinding(); }
        if (!radialArmed) return false;
        if (!input.RadialHeld()) { radialArmed = false; return false; }
        if (now - radialDownAt < PlayerSettings.pressDelay) return false;
        radialArmed = false; pressedAt = radialDownAt;
        return true;
    }

    private bool CanOpen()
    {
        if (GameplayUI.GameIsPaused || DynamicMap.mapMaximized || UnitControlState.ShouldSuppressWingviewAndRadial) return false;
        if ((CursorManager.GetFlags() & ForeignCursorOwners) != 0) return false;

        if (!AceRadialInputGuard.Held && CursorManager.GetFlag(CursorFlags.SelectionMenu)) return false;
        if (NativeWheelOpen() || Typing()) return false;
        return LiveAircraft();
    }

    private static bool StillValid() =>
        Application.isFocused && !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized &&
        !UnitControlState.ShouldSuppressWingviewAndRadial && LiveAircraft();

    private static bool LiveAircraft() => GameAccess.TryGetLiveLocalAircraft(out _);

    private static bool NativeWheelOpen()
    {
        try { return RadialMenuMain.IsInUse(); }
        catch (Exception ex) { ModLog.WarnOnce("Cockpit.AceRadialMenuUi.NativeWheelOpen", ex); return false; }
    }

    private static GameObject cachedSelected;
    private static bool cachedSelectedTyping;

    private static bool Typing()
    {
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null)
        {
            cachedSelected = null;
            cachedSelectedTyping = false;
            return false;
        }
        if (selected != cachedSelected)
        {
            cachedSelected = selected;
            cachedSelectedTyping = selected.GetComponent<TMP_InputField>() != null;
        }
        return cachedSelectedTyping;
    }

    private bool TryOpen(KeyCode key, bool radial, float now)
    {
        MenuModel built;
        try { built = MenuGame.Build(); }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("Autopilot: interaction menu could not build its catalog: " + e.Message);
            return false;
        }
        model = built;
        EnsureLayout();
        controller = new MenuController(model, layout, recall)
        {
            OpenKeyName = KeyName(key),
            PadRunName = AceRadialInputSource.PadName(AceRadialInputSource.PadPress, "BUTTON"),
            PadBackName = AceRadialInputSource.PadName(AceRadialInputSource.PadCancel, "CANCEL"),
        };
        input.Prime();
        controller.Step(input.Sample(key, radial, true, now));
        if (!controller.Open) return false;
        try
        {
            AceRadialInputGuard.Acquire();
            if (radial) AceRadialInputGuard.LockPadButton();
            AceRadialPauseGate.Hold();
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("Autopilot: interaction menu could not take the input: " + e.Message);
            CloseMenu();
            return false;
        }
        wasOpen = true; IsOpenNow = true; releasePending = false;
        soundMark = -4096 + 2 * 16; VisorSound.PlayMenu(AvUiCue.Engage);
        openedAt = lastRefresh = now;
        menuDirty = true;
        motionDrawn = false;
        return true;
    }

    private void OnClosed(float now)
    {
        if (!wasOpen) return;
        wasOpen = false; IsOpenNow = false;
        releasePending = true; closedAt = now;
        AceRadialPauseGate.Release(now);
    }

    private void FinishClose()
    {
        releasePending = false;
        AceRadialInputGuard.Release();
    }

    private void CloseMenu()
    {
        controller?.Cancel();
        wasOpen = false; IsOpenNow = false;
        releasePending = false;
        AceRadialInputGuard.Release();
        AceRadialPauseGate.ForceRelease();
        motionDrawn = false;
        menuDirty = true;
        if (host != null) host.SetVisible(false);
        MenuBackdrop.Set(this, 0f);
    }

    private void RunCommands(float now)
    {
        bool ran = false;
        AvUiCue cue = AvUiCue.Hover;
        foreach (MenuCommand cmd in controller.Commands)
        {
            if (cmd.Kind == MenuCommandKind.Pulse) cue = AvUiCue.Caution;
            else if (cmd.Kind == MenuCommandKind.Back || cmd.Kind == MenuCommandKind.Close) { if (cue == AvUiCue.Hover) cue = AvUiCue.Release; }
            if (cmd.Kind != MenuCommandKind.Execute) continue;
            cue = AvUiCue.Confirm;
            try { cmd.Row.Run?.Invoke(); }
            catch (Exception e) { Plugin.Logger?.LogWarning("Autopilot: menu action '" + cmd.Row.Id + "' failed: " + e.Message); }
            ran = true;
        }

        int mark = controller.Cat * 4096 + (controller.Focus + 3) * 16 + (controller.Aim + 1) + (controller.Sub != null ? 1 << 20 : 0) + (controller.Entered ? 1 << 21 : 0);
        if (cue == AvUiCue.Hover && mark != soundMark) cue = AvUiCue.Navigate;
        soundMark = mark;
        // Armed is not refused: the next press does it.
        if (cue == AvUiCue.Caution && controller.ArmedDangerId != null) VisorSound.Play(VisorClip.MenuArm);
        else VisorSound.PlayMenu(cue);
        if ((ran || ExternalRadialBridge.ConsumeMenuSwap()) && controller.Open) Refresh(now);
    }

    private void Refresh(float now)
    {
        lastRefresh = now;
        menuDirty = true;
        try
        {
            model.Reconcile(MenuGame.Build());
            EnsureLayout();
            controller.Resync();
        }
        catch (Exception e) { Plugin.Logger?.LogWarning("Autopilot: interaction menu refresh failed: " + e.Message); }
    }

    private void EnsureLayout()
    {
        if (layout != null && layoutW == Screen.width && layoutH == Screen.height && layout.Count == model.Categories.Count) return;
        layoutW = Screen.width; layoutH = Screen.height;
        layout = MenuLayout.Compute(layoutW, layoutH, model.Categories);
        controller?.SetLayout(layout);
        Vector2 pivot = new Vector2(layout.Cx / layoutW, 1f - layout.Cy / layoutH);
        host.Static.pivot = pivot; host.Data.pivot = pivot; host.Motion.pivot = pivot; host.Alerts.pivot = pivot;
        menuDirty = true;
    }

    private void Present(float now)
    {
        bool show = controller != null && (controller.Open || controller.Showing);
        if (!show)
        {
            float left = 1f - (now - closedAt) / MenuPainter.CloseSec;
            if (left <= 0f || controller == null) { if (host.Canvas.enabled) host.SetVisible(false); left = 0f; }
            else AvBind.Alpha(host.Group, Mathf.Min(host.Group.alpha, left));
            MenuBackdrop.Set(this, Mathf.Min(MenuBackdrop.Amount, left));
            return;
        }
        EnsureLayout();
        host.SetVisible(true);
        float open = controller.Open ? MenuPainter.OpenProgress(openedAt, now) : 1f;
        AvBind.Alpha(host.Group, open);
        // A line that only reports what was done needs no quiet behind it.
        MenuBackdrop.Set(this, controller.Open ? open : Mathf.Min(MenuBackdrop.Amount, 1f - (now - closedAt) / MenuPainter.CloseSec));
        if (controller.Open) AceRadialInputGuard.SetCursorVisible(controller.Device != MenuDevice.Pad);

        int motionSig = ComputeMotionSig();
        bool animating = painter.IsAnimating(controller, now);
        if (menuDirty || !motionDrawn || motionSig != drawnMotionSig || animating)
        {
            menuDirty = false;
            motionDrawn = true;
            drawnMotionSig = motionSig;
            painter.Paint(controller, layout, now);
            motionSurface.Commit();
            if (motionSurface.Buffer.Overflowed && !overflowLogged)
            {
                overflowLogged = true;
                Plugin.Logger?.LogWarning("Autopilot: interaction menu vector buffer overflowed (" + motionSurface.Buffer.Capacity + " quads); raise MotionQuadCapacity.");
            }
        }
    }

    private int ComputeMotionSig()
    {
        unchecked
        {
            MenuPalette pal = MenuPalette.Get();
            int h = controller.Open ? 1 : 0;
            h = h * 31 + (controller.Showing ? 1 : 0);
            h = h * 31 + (controller.Entered ? 1 : 0);
            h = h * 31 + controller.Cat;
            h = h * 31 + (controller.Sub != null ? controller.Sub.GetHashCode() : 0);
            h = h * 31 + controller.Aim;
            h = h * 31 + controller.Page;
            h = h * 31 + (int)controller.Device;
            h = h * 31 + (controller.Steps ? 1 : 0);
            h = h * 31 + (controller.Refusal?.GetHashCode() ?? 0);
            h = h * 31 + (controller.ArmedDangerId?.GetHashCode() ?? 0);
            h = h * 31 + (controller.FlashId?.GetHashCode() ?? 0);
            if (controller.Showing)
            {
                h = h * 31 + (controller.Toast.Text?.GetHashCode() ?? 0);
                h = h * 31 + (controller.Toast.Icon?.GetHashCode() ?? 0);
                h = h * 31 + Mathf.RoundToInt(controller.Toast.Until * 100f);
            }
            h = h * 31 + pal.InkHi.GetHashCode();
            h = h * 31 + pal.Panel.GetHashCode();
            return h;
        }
    }

    private void BuildCanvas()
    {
        MenuIcons.EnsureLoaded(AssetStore.Text("BoscaliSummer.CockpitControls.menu-icons.txt"));
        host = AvHudHost.Create("Boscali / Interaction", transform, 4);
        host.Canvas.scaleFactor = 1f;
        host.SetVisible(false);
        motionSurface = AvVector.Create(host.Motion, "MenuMotion", MotionQuadCapacity);
        text = new MenuTextPool(host.Alerts);
        text.Prewarm(80);
        sprites = new MenuSpritePool(host.Alerts);
        sprites.Prewarm(12);
        painter = new MenuPainter(motionSurface.Buffer, text, sprites);
    }
}
