using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Runs the big map's interface every frame on the local player's side: page column and rail, relief, mouse tools and news
/// ticker, and puts the stock map back when it closes.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed class MapUiManager : MonoBehaviour, ISceneService
{
    private float nextRefresh;
    private int screenCount = -1;
    private Vector2 canvasSize;
    private int screenWidth;
    private bool mapWasMaximized;

    private void LateUpdate()
    {
        MapCursor.Tick();
        if (!DynamicMap.mapMaximized)
        {
            if (mapWasMaximized)
            {
                MfdMapInteractions.Restore();
                MfdTerrainRelief.Restore();
                MapUiAccess.RestoreNativeFeed();
                mapWasMaximized = false;
            }
            MfdTerrainRelief.Prewarm();
            return;
        }
        mapWasMaximized = true;
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.1f;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Canvas canvas = map == null ? null : map.maximizedMapCanvas;
            VirtualMFD mfd = MfdPanelInstaller.ResolveMfd(canvas);
            if (mfd != null && canvas != null)
            {
                int count = Count(MapUiAccess.GetLeftScreens(mfd)) + Count(MapUiAccess.GetRightScreens(mfd));
                Vector2 size = MfdLayout.CanvasSize(canvas);

                if (count != screenCount || size != canvasSize || screenWidth != Screen.width)
                {
                    MfdRailPatch.OnStructureChanged(map);
                    screenCount = count;
                    canvasSize = size;
                    screenWidth = Screen.width;
                }
                MfdRailPatch.Reconcile();
                VanillaMfdRebuild.Tick();
                MfdMapFooter.Tick();
                MapUiAccess.HideNativeFeed();
            }
        }

        MfdTerrainRelief.Tick();
        MfdMapInteractions.Tick(SceneSingleton<DynamicMap>.i);
        MfdNewsTicker.Tick();
    }

    private static int Count(List<MFDScreen> screens)
    {
        int count = 0;
        if (screens != null) foreach (MFDScreen screen in screens) if (screen != null) count++;
        return count;
    }

    public void ResetForScene()
    {
        MfdReliefUnitIconPatch.Reset();
        MfdRailPatch.Reset();
        MfdTerrainRelief.Reset();
        MapSymbology.Reset();
        MfdMapInteractions.Reset();
        MfdNewsTicker.Reset();
        MapUiAccess.RestoreNativeFeed();
        MapCursor.Reset();
        MapUiPointer.ResetFloating();
        nextRefresh = 0f;
        screenCount = -1;
        canvasSize = Vector2.zero;
        mapWasMaximized = false;
    }

    private void OnEnable() => ConsoleWorldCull.Enable(true);

    private void OnDisable() => ConsoleWorldCull.Enable(false);

    private void OnApplicationFocus(bool focused)
    {
        if (focused || !SelectionArea.Tracking) return;
        SelectionArea.Cancel();
        MapCursorCue.Hide();
    }

    private void OnDestroy() => ResetForScene();
}

/// <summary>
/// Remembers the original size and position of each mod page's content before it moves into the map's page column, pins it
/// to the top left there, and restores it later.
/// </summary>
internal static class MfdPresentation
{
    private sealed class SurfaceState
    {
        public RectTransform Surface;
        public Vector2 Min, Max, Pivot, Position, Size, RenderSize;
        public Vector3 Scale;

        public void Restore()
        {
            if (Surface == null) return;
            Surface.anchorMin = Min; Surface.anchorMax = Max; Surface.pivot = Pivot;
            Surface.sizeDelta = Size; Surface.anchoredPosition = Position; Surface.localScale = Scale;
        }
    }

    private static readonly Dictionary<MFDScreen, SurfaceState> surfaces = new Dictionary<MFDScreen, SurfaceState>();

    public static bool Expanded => CommandSettings.Current != null &&
        CommandSettings.Current.Enabled.Value && MissionProfile.AllowsModule("command");

    public static void Capture(VirtualMFD mfd)
    {
        if (mfd == null) return;
        Capture(MapUiAccess.GetLeftScreens(mfd));
        Capture(MapUiAccess.GetRightScreens(mfd));
    }

    private static void Capture(List<MFDScreen> screens)
    {
        if (screens == null) return;
        foreach (MFDScreen screen in screens)
        {
            if (screen == null || screen.displayPanel == null || surfaces.ContainsKey(screen)) continue;
            var rt = screen.displayPanel.transform as RectTransform;
            if (rt == null || rt.name != "Content") continue;
            surfaces.Add(screen, new SurfaceState
            {
                Surface = rt,
                Min = rt.anchorMin,
                Max = rt.anchorMax,
                Pivot = rt.pivot,
                Position = rt.anchoredPosition,
                Size = rt.sizeDelta,
                RenderSize = rt.rect.size,
                Scale = rt.localScale,
            });
        }
    }

    public static void Apply(MFDScreen screen)
    {
        if (screen == null || !MfdPanelDock.IsDocked(screen) || !surfaces.TryGetValue(screen, out SurfaceState state)) return;
        RectTransform surface = state.Surface;
        if (surface == null) return;
        surface.anchorMin = surface.anchorMax = surface.pivot = new Vector2(0f, 1f);
        surface.sizeDelta = state.RenderSize;
        surface.anchoredPosition = Vector2.zero;
        surface.localScale = Vector3.one;
    }

    public static void Restore()
    {
        foreach (SurfaceState state in surfaces.Values) state.Restore();
        surfaces.Clear();
    }
}
