using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdPanelDock
    {
        public const string DockName = "NOAvionics.PanelDock";

        private sealed class Docked
        {
            public MFDScreen Screen;
            public bool Left;
            public Transform Parent;
            public Vector2 AnchorMin;
            public Vector2 AnchorMax;
            public Vector2 Pivot;
            public Vector2 AnchoredPosition;
            public Vector3 LocalPosition;
            public Vector3 LocalScale;

            public void Restore()
            {
                if (Screen == null) return;

                var rt = Screen.transform as RectTransform;
                if (rt == null) return;

                rt.SetParent(Parent, worldPositionStays: false);
                rt.anchorMin = AnchorMin;
                rt.anchorMax = AnchorMax;
                rt.pivot = Pivot;
                if (Screen.isActive)
                {
                    rt.anchoredPosition = AnchoredPosition;
                    rt.localPosition = LocalPosition;
                }
                else
                {
                    rt.localPosition = UnityEngine.Screen.width *
                        (Left ? Vector3.left : Vector3.right);
                }
                rt.localScale = LocalScale;
            }
        }

        private static RectTransform dock;
        private static readonly List<Docked> docked = new List<Docked>();
        private static readonly List<RectTransform> slots = new List<RectTransform>();
        private sealed class ConsoleSize
        {
            public MFDScreen Screen;
            public AvConsole Console;
            public float Height;
        }
        private static readonly List<ConsoleSize> consoleSizes = new List<ConsoleSize>();

        public static RectTransform Ensure(Canvas canvas, MfdLayout.Columns columns)
        {
            if (canvas == null) return null;

            if (dock == null)
            {
                Transform existing = canvas.transform.Find(DockName);
                dock = existing as RectTransform;
            }

            if (dock == null)
            {
                var go = new GameObject(DockName, typeof(RectTransform));
                dock = go.GetComponent<RectTransform>();
                dock.SetParent(canvas.transform, worldPositionStays: false);
            }

            dock.anchorMin = dock.anchorMax = new Vector2(0.5f, 0.5f);
            dock.pivot = new Vector2(0f, 1f);

            float footerBottom = -columns.Canvas.y * 0.5f + MfdLayout.Margin;
            float dockHeight = Mathf.Max(columns.Panel.height, columns.Panel.y - footerBottom);
            dock.sizeDelta = new Vector2(columns.Panel.width, dockHeight);
            dock.anchoredPosition = MfdLayout.TopLeftOf(columns.Panel);
            dock.localScale = Vector3.one;

            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] != null) slots[i].sizeDelta = dock.sizeDelta;
            }
            for (int i = 0; i < consoleSizes.Count; i++)
                if (consoleSizes[i].Console.Root != null) consoleSizes[i].Console.SetHeight(dockHeight);
            for (int i = 0; i < docked.Count; i++)
                if (docked[i].Screen != null && docked[i].Screen.isActive)
                    AlignToBottom(docked[i].Screen, docked[i].Screen.transform.parent as RectTransform);

            var bg = dock.GetComponent<Image>();
            if (bg != null)
            {
                bg.raycastTarget = false;
                bg.enabled = false;
            }

            dock.SetAsLastSibling();
            MfdFieldLog.Ensure(canvas, columns);

            return dock;
        }

        public static void Dock(MFDScreen screen, bool left)
        {
            if (screen == null || dock == null) return;

            var rt = screen.transform as RectTransform;
            if (rt == null) return;
            if (IsDocked(screen))
            {
                bool captured = false;
                for (int i = 0; i < docked.Count; i++)
                    if (docked[i].Screen == screen) { captured = true; break; }
                if (captured)
                {
                    if (IsStockScreen(screen) && !VanillaMfdRebuild.IsHosted(screen))
                        VanillaMfdRebuild.TryApply(screen);
                    return;
                }

                for (int i = 0; i < docked.Count; i++)
                {
                    Docked home = docked[i];
                    if (home.Screen == null || home.Screen.transform.parent != rt.parent) continue;
                    rt.SetParent(home.Parent, false);
                    rt.anchorMin = home.AnchorMin;
                    rt.anchorMax = home.AnchorMax;
                    rt.pivot = home.Pivot;
                    rt.localScale = home.LocalScale;
                    rt.localPosition = screen.isActive ? Vector3.zero : UnityEngine.Screen.width *
                        (left ? Vector3.left : Vector3.right);
                    break;
                }
            }

            docked.Add(new Docked
            {
                Screen = screen,
                Left = left,
                Parent = rt.parent,
                AnchorMin = rt.anchorMin,
                AnchorMax = rt.anchorMax,
                Pivot = rt.pivot,
                AnchoredPosition = rt.anchoredPosition,
                LocalPosition = rt.localPosition,
                LocalScale = rt.localScale,
            });

            RectTransform slot = MakeSlot(screen.name);
            rt.SetParent(slot, worldPositionStays: false);

            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;

            if (IsStockScreen(screen)) VanillaMfdRebuild.TryApply(screen);

            MfdScreenChromePatch.SyncDockedState(screen);
            MfdPresentation.Apply(screen);
            FitConsoles(screen);
            AlignToBottom(screen, slot);
        }

        public const float MaxColumnWidth = 520f;

        private static RectTransform MakeSlot(string screenName)
        {
            var go = new GameObject("Slot_" + screenName, typeof(RectTransform));
            var slot = go.GetComponent<RectTransform>();
            slot.SetParent(dock, worldPositionStays: false);

            slot.anchorMin = Vector2.zero;
            slot.anchorMax = Vector2.zero;
            slot.pivot = Vector2.zero;
            slot.anchoredPosition = Vector2.zero;
            slot.sizeDelta = dock != null ? dock.sizeDelta : new Vector2(AvTokens.PanelWidth, 1000f);
            slot.localScale = Vector3.one;

            slots.Add(slot);
            return slot;
        }

        private static bool IsStockScreen(MFDScreen screen) =>
            screen != null && screen.displayPanel != null && screen.displayPanel.name != "Content";

        public static bool IsDocked(MFDScreen screen)
        {
            if (screen == null || dock == null) return false;
            RectTransform slot = screen.transform.parent as RectTransform;
            return slot != null && slot.parent == dock;
        }

        public static void SyncSurfaceVisibility(VirtualMFD mfd)
        {
            if (mfd == null) return;
            SyncSurfaces(MapUiAccess.GetLeftScreens(mfd), left: true);
            SyncSurfaces(MapUiAccess.GetRightScreens(mfd), left: false);
        }

        private static void SyncSurfaces(List<MFDScreen> screens, bool left)
        {
            if (screens == null) return;

            for (int i = 0; i < screens.Count; i++)
            {
                MFDScreen screen = screens[i];
                if (screen == null || screen.displayPanel == null) continue;
                if (!screen.isActive) continue;

                if (DynamicMap.mapMaximized)
                {
                    if (!screen.displayPanel.activeSelf)
                        screen.displayPanel.SetActive(true);
                    continue;
                }

                screen.CloseScreen(UnityEngine.Screen.width *
                    (left ? Vector3.left : Vector3.right));
            }
        }

        public static float VisibleHeight(MFDScreen screen)
        {
            if (screen == null) return 0f;
            for (int i = 0; i < consoleSizes.Count; i++)
                if (consoleSizes[i].Screen == screen && consoleSizes[i].Console.Root != null)
                    return consoleSizes[i].Console.Root.rect.height;

            var display = screen.displayPanel == null
                ? null
                : screen.displayPanel.transform as RectTransform;
            float height = display == null ? 0f : display.rect.height;

            if (height <= 1f)
            {
                var root = screen.transform as RectTransform;
                height = root == null ? 0f : root.rect.height;
            }

            if (height <= 1f) height = AvTokens.PanelHeight;
            return dock == null ? height : Mathf.Min(height, dock.rect.height);
        }

        public static float VisibleWidth(MFDScreen screen)
        {
            if (screen == null) return AvTokens.PanelWidth;

            var display = screen.displayPanel == null
                ? null
                : screen.displayPanel.transform as RectTransform;
            float width = display == null ? 0f : display.rect.width;

            if (width <= 1f && display != null)
                width = display.sizeDelta.x;

            if (width <= 1f)
            {
                var root = screen.transform as RectTransform;
                if (root != null)
                {
                    width = root.rect.width;
                    if (width <= 1f) width = root.sizeDelta.x;
                }
            }

            if (width <= 1f) width = AvTokens.PanelWidth;
            return Mathf.Clamp(width, 360f, MaxColumnWidth);
        }

        public static float AvailableHeight(float fallback) =>
            dock == null || dock.rect.height <= 1f ? fallback : dock.rect.height;

        private static void FitConsoles(MFDScreen screen)
        {
            if (screen == null || dock == null) return;
            foreach (AvTicker ticker in screen.GetComponentsInChildren<AvTicker>(true))
            {
                AvConsole console = ticker.Console;
                if (console == null) continue;
                bool known = false;
                for (int i = 0; i < consoleSizes.Count; i++)
                    if (consoleSizes[i].Console == console) { known = true; break; }
                if (!known) consoleSizes.Add(new ConsoleSize { Screen = screen, Console = console, Height = console.Root.rect.height });
                console.SetHeight(dock.rect.height);
            }
        }

        public static bool ContainsScreenPoint(Vector2 screenPoint) =>
            MapUiPointer.Contains(dock, screenPoint);

        private static void AlignToBottom(MFDScreen screen, RectTransform slot)
        {
            if (screen == null || slot == null) return;

            var rt = screen.transform as RectTransform;
            if (rt == null) return;

            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;
            slot.anchoredPosition = new Vector2(0f, VisibleHeight(screen));
        }

        public static void OnScreenShown(MFDScreen screen)
        {
            if (screen == null || dock == null) return;
            if (!IsDocked(screen)) return;

            if (MfdColumnFold.Folded) MfdColumnFold.Unfold(false);

            var rt = screen.transform as RectTransform;
            if (rt == null) return;

            var slot = rt.parent as RectTransform;
            if (slot == null) return;

            AlignToBottom(screen, slot);

            bool attached = IsStockScreen(screen) && !VanillaMfdRebuild.IsHosted(screen) &&
                VanillaMfdRebuild.TryApply(screen);
            if (!attached) VanillaMfdRebuild.OnShown(screen);

            FitConsoles(screen);
            AlignToBottom(screen, slot);
        }

        public static void DockModScreens(VirtualMFD mfd)
        {
            if (mfd == null || dock == null) return;

            dockBudget = DockPerPass;
            DockOwned(MapUiAccess.GetLeftScreens(mfd), left: true);
            DockOwned(MapUiAccess.GetRightScreens(mfd), left: false);
        }

        private const int DockPerPass = 2;
        private static int dockBudget;

        public static void DockOnShow(MFDScreen screen)
        {
            if (screen == null || dock == null || IsDocked(screen)) return;
            VirtualMFD mfd = MapMfdLookup.Resolve(SceneSingleton<DynamicMap>.i?.maximizedMapCanvas);
            if (mfd == null) return;
            if (MapUiAccess.GetLeftScreens(mfd)?.Contains(screen) == true) Dock(screen, left: true);
            else if (MapUiAccess.GetRightScreens(mfd)?.Contains(screen) == true) Dock(screen, left: false);
        }

        private static void DockOwned(List<MFDScreen> screens, bool left)
        {
            if (screens == null) return;

            for (int i = 0; i < screens.Count; i++)
            {
                MFDScreen screen = screens[i];
                if (screen == null) continue;
                if (!screen.isActive && !IsDocked(screen) && dockBudget-- <= 0) continue;

                Dock(screen, left);
            }
        }

        public static void CloseOthers(VirtualMFD mfd, MFDScreen opening)
        {
            if (mfd == null) return;

            CloseOthersIn(MapUiAccess.GetLeftScreens(mfd), opening, left: true);
            CloseOthersIn(MapUiAccess.GetRightScreens(mfd), opening, left: false);
        }

        private static void CloseOthersIn(List<MFDScreen> screens, MFDScreen opening, bool left)
        {
            if (screens == null) return;

            for (int i = 0; i < screens.Count; i++)
            {
                MFDScreen screen = screens[i];
                if (screen == null || screen == opening) continue;
                if (!screen.isActive) continue;

                screen.CloseScreen(Screen.width * (left ? Vector3.left : Vector3.right));
            }
        }

        public static void Restore()
        {
            MfdFieldLog.Hide();

            int slotCount = slots.Count;
            for (int i = 0; i < slotCount; i++)
            {
                if (slots[i] == null) continue;
                bool left = true;
                foreach (Docked home in docked)
                    if (home.Screen != null && home.Screen.transform.parent == slots[i]) { left = home.Left; break; }
                foreach (MFDScreen screen in slots[i].GetComponentsInChildren<MFDScreen>(true)) Dock(screen, left);
            }

            for (int i = 0; i < consoleSizes.Count; i++)
                if (consoleSizes[i].Console.Root != null) consoleSizes[i].Console.SetHeight(consoleSizes[i].Height);
            consoleSizes.Clear();
            VanillaMfdRebuild.Restore();

            for (int i = 0; i < docked.Count; i++) docked[i].Restore();
            docked.Clear();
            MfdPresentation.Restore();

            for (int i = 0; i < slots.Count; i++)
                if (slots[i] != null) Object.Destroy(slots[i].gameObject);
            slots.Clear();

            if (dock != null)
            {
                dock.gameObject.SetActive(false);
                dock.name = DockName + ".Retired";
                Object.Destroy(dock.gameObject);
            }
            dock = null;
        }

        public static void Reset()
        {
            VanillaMfdRebuild.Reset();
            MfdScreenChromePatch.Reset();
            MfdPresentation.Restore();
            Restore();
        }
    }
}
