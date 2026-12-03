using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The camera DOWNLINK as a bottom-right docked PIP (480x330) expandable to full sensor station (760x588).
    internal sealed class SpaceDownlink : MonoBehaviour, ISceneService
    {
        private const float PipWidth = 480f, PipHeight = 330f, FullWidth = 760f, FullHeight = 588f, TitleH = 30f, PaintEvery = 0.2f;
        private const int SortOrder = 30004;

        private SupportManager manager;
        private SpaceFeedController feed;
        private SpaceDesk desk;
        private Func<FrontRoomView> spaceView;
        private Action<BirdKind> capturePass;

        private readonly FrontSkin skin = new FrontSkin();
        private AvWindow window;
        private RectTransform bodyRect;
        private Image ground;
        private AvControl expandBtn;
        private DownlinkPane pane;
        private bool built, cursorHeld, expanded;
        private float nextPaint;

        public bool IsOpen => window != null && window.Visible;
        public bool IsExpanded => expanded;

        public void Configure(SupportManager manager, SpaceFeedController feed, SpaceDesk desk, Func<FrontRoomView> spaceView, Action<BirdKind> capturePass = null)
        {
            this.manager = manager;
            this.feed = feed;
            this.desk = desk;
            this.spaceView = spaceView;
            this.capturePass = capturePass;
        }

        /// <summary>Opens on own satellite <paramref name="slot"/> (0..8) as compact PIP by default.</summary>
        public void Open(int slot)
        {
            if (slot < 0 || slot >= SpaceDesk.Slots || manager == null || !manager.OpsMirror.Known || feed == null || !Build()) return;
            if (desk != null) desk.Slot = slot;
            Show(manager.OpsMirror.State.Slots[slot].Kind);
            if (IsOpen) return;
            ApplySize(expanded, dock: true);
            window.Show();
            skin.Apply();
            MapControlRects.Register(window.Root);
            feed.SetVisible(true);
            nextPaint = 0f;
        }

        public void SetExpanded(bool on)
        {
            if (expanded == on && IsOpen) return;
            expanded = on;
            if (built && window != null) ApplySize(expanded, dock: true);
            nextPaint = 0f;
        }

        public void Close() { if (IsOpen) window.Hide(); }

        public void ResetForScene()
        {
            Close();
            if (pane != null) pane.Release();
        }

        // The pane's kind buttons: select the first linked satellite of that kind on the desk.
        private void Select(int kind)
        {
            if (desk != null && manager != null && manager.OpsMirror.Known)
            {
                int slot = manager.OpsMirror.State.KindSlot((BirdKind)kind, SupportManager.MissionNow());
                if (slot >= 0) desk.Slot = slot;
            }
            Show((BirdKind)kind);
        }

        private void Show(BirdKind kind)
        {
            feed.Touch();
            feed.SetSource(kind);
            nextPaint = 0f;
        }

        private bool Build()
        {
            if (built) return window != null;
            built = true;
            if (Application.isBatchMode) return false;
            window = AvWindow.Build(transform, "SpaceDownlink", "DOWNLINK · PIP", PipWidth, PipHeight, SortOrder);
            window.Closed += OnClosed;
            window.CloseControl.Help = "Close the DOWNLINK (Esc while the pointer is over it).";
            window.Footer.Set(DownlinkPane.Hint, AvState.Inert);
            RectTransform r = window.Root;
            expandBtn = AvControl.Make(r, new AvControl.Spec("EXPAND", () => SetExpanded(!expanded), AvButtonStyle.Quiet));
            expandBtn.Accent = SpacePage.SelectionInk;
            expandBtn.SingleLine();
            expandBtn.Help = "Switch between compact bottom-right PIP and full Sensor Station workstation.";
            float bodyH = PipHeight - TitleH - AvGridTokens.Footer;
            ground = FrontKit.Solid(r, "Ground", 0f, TitleH, PipWidth, bodyH, AvInk.Ground.WithAlpha(0.98f));
            ground.transform.SetAsFirstSibling();
            bodyRect = AvLay.Child(r, "Downlink");
            AvLay.Place(bodyRect, 0f, TitleH, PipWidth, bodyH);
            pane = new DownlinkPane(bodyRect, skin, feed, Select, FullWidth, FullHeight - TitleH - AvGridTokens.Footer, capturePass);
            ApplySize(false, dock: true);
            return true;
        }

        private void ApplySize(bool full, bool dock)
        {
            float w = full ? FullWidth : PipWidth;
            float h = full ? FullHeight : PipHeight;
            float bodyH = h - TitleH - AvGridTokens.Footer;
            window.Resize(w, h, 108f);
            window.SetTitle(full ? "DOWNLINK · SENSOR STATION" : "DOWNLINK · PIP");
            AvLay.Place(expandBtn.Rect, w - 104f, 3f, 66f, 24f);
            OpsKit.Label(expandBtn, full ? "PIP" : "EXPAND");
            expandBtn.Latched = full;
            AvLay.Place(ground.rectTransform, 0f, TitleH, w, bodyH);
            AvLay.Place(bodyRect, 0f, TitleH, w, bodyH);
            pane.SetLayout(!full, w, bodyH);
            if (dock)
            {
                Canvas parentCanvas = window.Root.GetComponentInParent<Canvas>();
                RectTransform canvas = parentCanvas != null && parentCanvas.rootCanvas != null ? parentCanvas.rootCanvas.transform as RectTransform : null;
                Vector2 sz = canvas != null && canvas.rect.width > 100f ? canvas.rect.size : new Vector2(1920f, 1080f);
                window.Root.anchoredPosition = new Vector2(sz.x * 0.5f - w * 0.5f - 252f, -sz.y * 0.5f + h * 0.5f + 98f);
                AvLay.ClampIntoCanvas(window.Root);
            }
        }

        private void OnClosed()
        {
            if (window != null) MapControlRects.Unregister(window.Root);
            if (feed != null) feed.SetVisible(false);
            ReleaseCursor();
            if (pane != null) pane.Release();
        }

        private void Update()
        {
            if (feed == null) return;
            feed.SetVisible(IsOpen);
            if (!IsOpen) return;
            try
            {
                if (manager == null || !DynamicMap.mapMaximized) { Close(); return; }
                Vector2 mouse = FrontPointer.Position;
                bool over = RectTransformUtility.RectangleContainsScreenPoint(window.Root, mouse, null);
                if (over && FrontPointer.Escape) { Close(); return; }
                if (over) feed.Touch();
                FrontRoomView view = spaceView?.Invoke();
                float wall = Time.unscaledTime;
                if (view != null && view.Feed != null && wall >= nextPaint)
                {
                    nextPaint = wall + PaintEvery;
                    pane.Paint(view);
                }
                pane.Tick(view, mouse, wall);
                Cursor(over ? pane.Cursor(mouse) : CursorShape.None);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Close();
            }
        }

        private void Cursor(CursorShape shape)
        {
            if (ModCursor.Base == CursorShape.None) shape = CursorShape.None;
            if (shape == CursorShape.None) { ReleaseCursor(); return; }
            cursorHeld = true;
            ModCursor.Window = shape;
            ModCursor.Set(shape);
        }

        private void ReleaseCursor()
        {
            if (!cursorHeld) return;
            cursorHeld = false;
            ModCursor.Window = CursorShape.None;
            ModCursor.Restore();
        }

        private void OnDestroy()
        {
            if (window != null && window.Visible) { try { window.Hide(); } catch (Exception) { } }
            ReleaseCursor();
            if (pane != null) pane.Release();
        }
    }
}
