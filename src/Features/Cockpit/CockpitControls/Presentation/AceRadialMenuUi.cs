using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.CockpitControls.Configuration;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;
using BoscaliSummer.Features.CockpitControls.Runtime;
using BoscaliSummer.Ui;

namespace BoscaliSummer.Features.CockpitControls.Presentation
{
    internal sealed class AceRadialMenuUi : MonoBehaviour, ISceneService
    {
        private const float RefreshSec = 1f;
        private const int QuadCapacity = 12000;
        private const CursorFlags ForeignCursorOwners = CursorFlags.GameMenu | CursorFlags.Dialogue | CursorFlags.Chat;

        private readonly AceRadialInputSource input = new AceRadialInputSource();
        private readonly MenuRecall recall = new MenuRecall();

        private CockpitControlsSettings settings;
        private AvHudHost host;
        private AvVector surface;
        private MenuTextPool text;
        private MenuSpritePool sprites;
        private MenuPainter painter;
        private MenuModel model;
        private MenuLayout layout;
        private MenuController controller;
        private int layoutW, layoutH;
        private float openedAt, lastRefresh, closedAt;
        private float pressedAt, radialDownAt;
        private bool wasOpen, releasePending, overflowLogged, narrowLogged, radialArmed;
        private KeyCode openKey = KeyCode.None;
        private int soundMark;

        public static bool IsOpenNow { get; private set; }

        public static bool OwnsRadialButton { get; private set; }

        public bool IsOpen => controller != null && controller.Open;

        public void Configure(CockpitControlsSettings autopilotSettings) => settings = autopilotSettings;

        public void ResetForScene()
        {
            CloseMenu();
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
            OwnsRadialButton = false;
            host?.Destroy();
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            KeyCode key = settings?.AceRadialKey?.Value ?? KeyCode.None;
            bool radial = settings?.OnRadialBinding?.Value ?? false;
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
                    if (!input.OpenHeld(key, radial) || now - pressedAt >= PlayerSettings.clickDelay) AceRadialInputGuard.TakeKeyboard();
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
            if (GameplayUI.GameIsPaused || DynamicMap.mapMaximized) return false;
            if ((CursorManager.GetFlags() & ForeignCursorOwners) != 0) return false;

            if (!AceRadialInputGuard.Held && CursorManager.GetFlag(CursorFlags.SelectionMenu)) return false;
            if (NativeWheelOpen() || Typing()) return false;
            return LiveAircraft();
        }

        private static bool StillValid() =>
            Application.isFocused && !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized && LiveAircraft();

        private static bool LiveAircraft() => GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled && !aircraft.HasEjected();

        private static bool NativeWheelOpen()
        {
            try { return RadialMenuMain.IsInUse(); }
            catch (Exception) { return false; }
        }

        private static bool Typing()
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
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
            controller = new MenuController(model, layout, recall) { OpenKeyName = KeyName(key) };
            input.Prime();
            controller.Step(input.Sample(key, radial, true, now));
            if (!controller.Open) return false;
            try
            {
                AceRadialInputGuard.Acquire();
                AceRadialPauseGate.Hold();
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("Autopilot: interaction menu could not take the input: " + e.Message);
                CloseMenu();
                return false;
            }
            wasOpen = true; IsOpenNow = true; releasePending = false;
            soundMark = -4096 + 2 * 16; BoscaliSummer.Core.Fx.VisorSound.PlayMenu(AvUiCue.Engage);
            openedAt = lastRefresh = now;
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
            if (host != null) host.SetVisible(false);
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

            int mark = controller.Cat * 4096 + (controller.Focus + 3) * 16 + (controller.WheelAim + 1) + (controller.Sub != null ? 1 << 20 : 0);
            if (cue == AvUiCue.Hover && mark != soundMark) cue = AvUiCue.Navigate;
            soundMark = mark;
            BoscaliSummer.Core.Fx.VisorSound.PlayMenu(cue);
            if ((ran || ExternalRadialBridge.ConsumeMenuSwap()) && controller.Open) Refresh(now);
        }

        private void Refresh(float now)
        {
            lastRefresh = now;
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
            if (!narrowLogged && layoutW < layoutH * 1.5f)
            {
                narrowLogged = true;
                Plugin.Logger?.LogWarning("Autopilot: interaction menu at " + layoutW + "x" + layoutH + " (narrower than 3:2): the dock may cover ring plates; 16:9 and wider are laid out.");
            }
            layout = MenuLayout.Compute(layoutW, layoutH, model.Categories, text);
            controller?.SetLayout(layout);
            Vector2 pivot = new Vector2(layout.Cx / layoutW, 1f - layout.Cy / layoutH);
            host.Static.pivot = pivot; host.Data.pivot = pivot;
        }

        private void Present(float now)
        {
            bool show = controller != null && (controller.Open || controller.Showing);
            if (!show)
            {
                float left = 1f - (now - closedAt) / MenuPainter.CloseSec;
                if (left <= 0f || controller == null) { if (host.Canvas.enabled) host.SetVisible(false); }
                else host.Group.alpha = Mathf.Min(host.Group.alpha, left);
                return;
            }
            EnsureLayout();
            host.SetVisible(true);
            float open = controller.Open ? MenuPainter.OpenProgress(openedAt, now) : 1f;
            host.Group.alpha = open;
            if (controller.Open) AceRadialInputGuard.SetCursorVisible(controller.Device != MenuDevice.Pad);
            painter.Paint(controller, layout, now);
            surface.Commit();
            if (surface.Buffer.Overflowed && !overflowLogged)
            {
                overflowLogged = true;
                Plugin.Logger?.LogWarning("Autopilot: interaction menu vector buffer overflowed (" + surface.Buffer.Capacity + " quads); raise QuadCapacity.");
            }
        }

        private void BuildCanvas()
        {
            host = AvHudHost.Create("Boscali / Interaction", transform, 4);
            host.Canvas.scaleFactor = 1f;
            host.SetVisible(false);
            surface = AvVector.Create(host.Static, "Menu", QuadCapacity);
            text = new MenuTextPool(host.Data);
            text.Prewarm(80);
            sprites = new MenuSpritePool(host.Data);
            sprites.Prewarm(12);
            painter = new MenuPainter(surface.Buffer, text, sprites);
        }
    }
}
