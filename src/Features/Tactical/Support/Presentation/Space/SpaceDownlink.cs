using System;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The camera DOWNLINK as a small floating window over the map. Non-modal: it never takes the game's mouse;
    // while the pointer is over it the map ignores wheel and drags (MapControlRects). Closes with the map.
    internal sealed class SpaceDownlink : MonoBehaviour, ISceneService
    {
        private const float Width = 760f, Height = 600f, TitleH = 30f, PaintEvery = 0.2f;
        private const int SortOrder = 30004;

        private SupportManager manager;
        private SpaceFeedController feed;
        private SpaceDesk desk;
        private Func<FrontRoomView> spaceView;

        private readonly FrontSkin skin = new FrontSkin();
        private AvWindow window;
        private DownlinkPane pane;
        private bool built, cursorHeld;
        private float nextPaint;

        public bool IsOpen => window != null && window.Visible;

        public void Configure(SupportManager manager, SpaceFeedController feed, SpaceDesk desk, Func<FrontRoomView> spaceView)
        {
            this.manager = manager;
            this.feed = feed;
            this.desk = desk;
            this.spaceView = spaceView;
        }

        /// <summary>Opens on own satellite <paramref name="slot"/> (0..8); the feed itself follows that slot's payload kind.</summary>
        public void Open(int slot)
        {
            if (slot < 0 || slot >= SpaceDesk.Slots || manager == null || !manager.OpsMirror.Known || feed == null || !Build()) return;
            if (desk != null) desk.Slot = slot;
            Show(manager.OpsMirror.State.Slots[slot].Kind);
            if (IsOpen) return;
            window.Show();
            skin.Apply();
            MapControlRects.Register(window.Root);
            feed.SetVisible(true);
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
            window = AvWindow.Build(transform, "SpaceDownlink", "DOWNLINK", Width, Height, SortOrder);
            window.Closed += OnClosed;
            window.CloseControl.Help = "Close the DOWNLINK (Esc while the pointer is over it).";
            window.Footer.Set(DownlinkPane.Hint, AvState.Inert);
            RectTransform r = window.Root;
            float bodyH = Height - TitleH - AvGridTokens.Footer;
            FrontKit.Solid(r, "Ground", 0f, TitleH, Width, bodyH, AvInk.Ground.WithAlpha(0.98f)).transform.SetAsFirstSibling();
            RectTransform body = AvLay.Child(r, "Downlink");
            AvLay.Place(body, 0f, TitleH, Width, bodyH);
            pane = new DownlinkPane(body, skin, feed, Select, Width, bodyH);
            return true;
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
