using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Moves stock and mod map pages into one column beside the big map and scales them to fit; they stay parked there when the
/// map closes and return to the stock bezel if the console is not used.
/// </summary>
internal static class MfdPanelDock
{
    public const string DockName = "NOAvionics.PanelDock";
    private const string GlassName = "NOAvionics.PanelGlass";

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
    private static AvFrame glass;
    internal static RectTransform Root => dock;

    internal static AvConsole ActiveConsole()
    {
        for (int i = consoleSizes.Count - 1; i >= 0; i--)
        {
            ConsoleSize cs = consoleSizes[i];
            if (cs.Screen != null && cs.Screen.isActive && cs.Console != null && cs.Console.Root != null && cs.Console.Root.gameObject.activeInHierarchy)
                return cs.Console;
        }
        return null;
    }
    private static readonly List<Docked> docked = new List<Docked>();
    private static readonly List<RectTransform> slots = new List<RectTransform>();
    private sealed class ConsoleSize
    {
        public MFDScreen Screen;
        public AvConsole Console;
        public float Height;
    }
    private static readonly List<ConsoleSize> consoleSizes = new List<ConsoleSize>();
    private static float fullHeight, dockWidth;
    private static float maxPageScale = 1f;
    private static int lastGlassGen = -1;

    public static RectTransform Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return null;

        if (columns.Panel.width <= 0f || columns.Panel.height <= 0f)
        {
            if (dock != null) AvBind.Active(dock, false);
            SyncGlass();
            MfdFieldLog.Ensure(canvas, columns);
            return dock;
        }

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
        AvBind.Active(dock, true);

        dock.anchorMin = dock.anchorMax = new Vector2(0.5f, 0.5f);
        dock.pivot = new Vector2(0f, 1f);

        fullHeight = columns.Panel.height;
        dockWidth = columns.Panel.width;
        maxPageScale = Mathf.Max(1f, columns.PanelScale);
        dock.anchoredPosition = MfdLayout.TopLeftOf(columns.Panel);
        dock.localScale = Vector3.one;
        Resize(fullHeight, force: true);

        if (dock.TryGetComponent<Image>(out var bg))
        {
            bg.raycastTarget = false;
            bg.enabled = false;
        }
        ClipPage(dock);

        AvBind.SiblingLast(dock);
        EnsureGlass(canvas);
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
                if (IsStockScreen(screen) && !VanillaMfdRebuild.IsHosted(screen)) RebuildStock(screen);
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

        // A feature can replace its screen without a full scene reset. Release the former
        // screen and its console here, only when adding a new dock entry.
        docked.RemoveAll(item => item.Screen == null);
        consoleSizes.RemoveAll(item => item.Screen == null || item.Console.Root == null);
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

        if (IsStockScreen(screen)) RebuildStock(screen);

        AvConsoleLook.SetDockedInRail(true);
        MfdScreenChromePatch.SyncDockedState(screen);
        MfdPresentation.Apply(screen);
        FitConsoles(screen);
        AlignToBottom(screen, slot);
    }

    // All pages rebuilt in the frame the map opens cost it 140 ms. A closed page waits its turn, one per pass; showing it rebuilds it at once.
    private static void RebuildStock(MFDScreen screen)
    {
        if (!screen.isActive && rebuiltAt == Time.frameCount) return;
        if (VanillaMfdRebuild.TryApply(screen) && !screen.isActive) rebuiltAt = Time.frameCount;
    }

    private static int rebuiltAt = -1;

    public const float MaxColumnWidth = 520f;

    private static RectTransform MakeSlot(string screenName)
    {
        string slotName = "Slot_" + screenName;
        RectTransform slot = null;
        for (int i = 0; i < slots.Count; i++)
        {
            RectTransform existing = slots[i];
            if (existing == null) continue;
            if (existing.name == slotName && existing.childCount == 0)
            {
                slot = existing;
                break;
            }
        }
        if (slot == null)
        {
            Transform found = dock != null ? dock.Find(slotName) : null;
            if (found is RectTransform foundRt && foundRt.childCount == 0)
            {
                slot = foundRt;
                if (!slots.Contains(slot)) slots.Add(slot);
            }
        }
        if (slot == null)
        {
            var go = new GameObject(slotName, typeof(RectTransform));
            slot = go.GetComponent<RectTransform>();
            slot.SetParent(dock, worldPositionStays: false);
            slots.Add(slot);
        }

        slot.anchorMin = Vector2.zero;
        slot.anchorMax = Vector2.zero;
        slot.pivot = Vector2.zero;
        slot.anchoredPosition = Vector2.zero;
        slot.sizeDelta = dock != null ? dock.sizeDelta : new Vector2(AvTokens.PanelWidth, 1000f);
        slot.localScale = Vector3.one;
        AvBind.Active(slot, true);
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
        return dock == null ? height : Mathf.Min(height, dock.rect.height / PageScale(screen));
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

    // Pages author custom plots at a fixed width. Fit the complete surface in a narrow dock,
    // keeping the scroll viewport in the same logical coordinates as its controls.
    private static float PageScale(MFDScreen screen) =>
        Mathf.Clamp(dockWidth / VisibleWidth(screen), .01f, maxPageScale);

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
            console.SetHeight(dock.rect.height / PageScale(screen));
        }
    }

    // Keep docked console at full columns.Panel.height (888f at 1080p) instead of shrinking short pages.
    internal static void FitToPage()
    {
        if (dock != null && fullHeight > 0f) Resize(fullHeight, force: false);
    }

    // Only the open page's console relayouts; a hidden one takes the dock height when it is shown (FitConsoles).
    private static void Resize(float height, bool force)
    {
        if (!force && Mathf.Abs(dock.sizeDelta.y - height) < .5f) return;
        dock.sizeDelta = new Vector2(dockWidth, height);
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] != null) slots[i].sizeDelta = dock.sizeDelta;
        for (int i = 0; i < consoleSizes.Count; i++)
        {
            ConsoleSize size = consoleSizes[i];
            if (size.Console.Root != null && size.Screen != null && size.Screen.isActive) size.Console.SetHeight(height / PageScale(size.Screen));
        }
        for (int i = 0; i < docked.Count; i++)
            if (docked[i].Screen != null && docked[i].Screen.isActive)
                AlignToBottom(docked[i].Screen, docked[i].Screen.transform.parent as RectTransform);
        if (glass != null) glass.rectTransform.sizeDelta = dock.sizeDelta;
    }

    public static bool ContainsScreenPoint(Vector2 screenPoint) =>
        PageOpen() && MapUiPointer.Contains(dock, screenPoint);

    public static bool IsStrOpen()
    {
        if (MfdColumnFold.Folded) return false;
        MfdPage str = MfdPages.Find(MfdSlots.Str);
        if (str != null && str.Visible) return true;
        MFDScreen active = MfdSinglePanelPatch.ActiveScreen;
        return active != null && active.isActive && MfdColumnFold.IsStrScreen(active);
    }

    // The dock is rectangular, so clipping can use the canvas scissor without a stencil draw.
    private static void ClipPage(RectTransform target)
    {
        if (target.GetComponent<RectMask2D>() == null) target.gameObject.AddComponent<RectMask2D>();
    }

    // The hairline sits above the page so it stays visible over native screens.
    private static void EnsureGlass(Canvas canvas)
    {
        if (glass == null || glass.transform.parent != canvas.transform)
        {
            if (glass != null) Object.Destroy(glass.gameObject);
            glass = AvFrame.Add((RectTransform)canvas.transform, GlassName, default);
            glass.Radius = 0f;
            glass.Stroke = 1f;
            glass.Bracket = 0f;
            glass.Shadow = 0f;
            glass.Fill = false;
            glass.raycastTarget = false;
            lastGlassGen = -1;
        }
        RectTransform rt = glass.rectTransform;
        rt.anchorMin = rt.anchorMax = dock.anchorMin;
        rt.pivot = dock.pivot;
        rt.anchoredPosition = dock.anchoredPosition;
        rt.sizeDelta = dock.sizeDelta;
        rt.localScale = Vector3.one;
        rt.SetAsLastSibling();
        SyncGlass();
    }

    internal static void SyncGlass()
    {
        if (glass == null) return;
        bool on = dock != null && dock.gameObject.activeInHierarchy && dock.rect.width > 1f && PageOpen();
        if (glass.gameObject.activeSelf != on) glass.gameObject.SetActive(on);
        if (on && lastGlassGen != AvStyleHost.FuiGeneration)
        {
            lastGlassGen = AvStyleHost.FuiGeneration;
            glass.Paint(Color.clear, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        }
    }

    private static bool PageOpen()
    {
        for (int i = 0; i < docked.Count; i++)
            if (docked[i].Screen != null && docked[i].Screen.isActive && IsDocked(docked[i].Screen)) return true;
        return false;
    }

    private static void AlignToBottom(MFDScreen screen, RectTransform slot)
    {
        if (screen == null || slot == null) return;

        var rt = screen.transform as RectTransform;
        if (rt == null) return;

        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = Vector2.zero;
        float scale = PageScale(screen);
        slot.localScale = new Vector3(scale, scale, 1f);
        slot.anchoredPosition = new Vector2(0f, VisibleHeight(screen) * scale);
    }

    public static void OnScreenShown(MFDScreen screen)
    {
        if (screen == null || dock == null) return;
        if (!IsDocked(screen)) return;

        var rt = screen.transform as RectTransform;
        if (rt == null) return;

        var slot = rt.parent as RectTransform;
        if (slot == null) return;

        AlignToBottom(screen, slot);

        bool attached = IsStockScreen(screen) && !VanillaMfdRebuild.IsHosted(screen) &&
            VanillaMfdRebuild.TryApply(screen);
        if (!attached) VanillaMfdRebuild.OnShown(screen);

        FitConsoles(screen);
        FitToPage();
        AlignToBottom(screen, slot);
        SyncGlass();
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
        VirtualMFD mfd = MfdPanelInstaller.ResolveMfd();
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

    public static void Restore(bool park = false)
    {
        AvConsoleLook.SetDockedInRail(false);
        MfdFieldLog.Hide();

        if (park)
        {
            // Pages stay docked while the map is closed: sending every page home on close and docking it again on
            // open reparented whole page trees (~30 ms per close, 80-130 ms frames after each open).
            VanillaMfdRebuild.Restore();
            AvBind.Active(dock, false);
            if (glass != null) glass.gameObject.SetActive(false);
            return;
        }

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

        if (glass != null) Object.Destroy(glass.gameObject);
        glass = null;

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

    // An open map that does not show the console hands parked pages back to the stock bezel.
    public static void ReleaseParked()
    {
        if (docked.Count > 0) Restore(park: false);
    }

    public static void Reset()
    {
        VanillaMfdRebuild.Reset();
        MfdScreenChromePatch.Reset();
        MfdPresentation.Restore();
        Restore(park: false);
    }
}
