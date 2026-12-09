using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdColumnFold
{
    private const string Name = "NOAvionics.ColumnFold";
    private const float HandleW = 18f, HandleH = 64f;

    private static RectTransform handle;
    private static AvFrame bezel;
    private static Image rail;
    private static AvControl button;
    private static MFDScreen stowed;
    private static int lastStyleGen = -1;

    internal static bool Folded { get; private set; } = true;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        if (handle == null || handle.parent != canvas.transform) Build(canvas);
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        handle.anchorMin = handle.anchorMax = new Vector2(0.5f, 0.5f);
        handle.pivot = new Vector2(0f, 0.5f);
        handle.anchoredPosition = new Vector2(columns.Map.x, columns.Map.y - columns.Map.height * 0.5f);
        if (!handle.gameObject.activeSelf) handle.gameObject.SetActive(true);
        handle.SetAsLastSibling();
        button.SetIcon(Folded ? AvIcon.ChevronRight : AvIcon.ChevronLeft);
        button.Help = Folded ? "Open the panel column again (a rail key opens it with that panel)."
            : "Fold the panel column away and give its room to the map.";
    }

    private static void Build(Canvas canvas)
    {
        Reset();
        var go = new GameObject(Name, typeof(RectTransform));
        handle = (RectTransform)go.transform;
        handle.SetParent(canvas.transform, false);
        handle.sizeDelta = new Vector2(HandleW, HandleH);
        bezel = AvFrame.Add(handle, "Bezel", AvChamfer.Diagonal(4f));
        AvLay.Fill(bezel.rectTransform);
        bezel.Stroke = 1f;
        bezel.Bracket = 4f;
        rail = AvLay.Solid(handle, "Rail", Color.clear);
        MfdChromeLay.Place(rail.rectTransform, new Rect(0f, -6f, 2f, HandleH - 12f));
        button = AvControl.Make(handle, new AvControl.Spec("", Toggle, AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        AvLay.Fill(button.Rect);
        button.Bracket = 3f;
        MapUiPointer.Register(handle);
        Restyle();
    }

    private static void Restyle()
    {
        lastStyleGen = AvStyleHost.FuiGeneration;
        if (bezel != null)
        {
            bezel.Paint(
                AvStyleHost.FuiColor("surface-raised", AvTheme.Surface).WithAlpha(0.92f),
                AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.85f));
            bezel.BracketColor = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.75f);
            bezel.SetVerticesDirty();
        }
        if (rail != null) rail.color = AvStyleHost.FuiColor("key", AvTheme.RailInfo);
        if (button != null) button.Restyle();
    }

    internal static void Toggle()
    {
        if (Folded) Unfold(true);
        else Fold();
    }

    internal static void Fold(MFDScreen screen = null)
    {
        stowed = screen != null ? screen : MfdSinglePanelPatch.ActiveScreen;
        Folded = true;
        if (stowed != null && stowed.isActive) stowed.CloseScreen(Screen.width * Vector3.left);

        MfdSinglePanelPatch.Reset();
        MfdRailPatch.ReLayoutNow();
    }

    internal static void Unfold(bool reopen)
    {
        if (!Folded) return;
        Folded = false;
        MFDScreen back = reopen ? stowed : null;
        stowed = null;
        if (back != null && !back.isActive && MfdPanelDock.IsDocked(back))
        {
            back.ShowScreen(Vector3.zero);
            MfdSinglePanelPatch.Adopt(back);
        }
        MfdRailPatch.ReLayoutNow();
    }

    internal static void Hide()
    {
        if (handle != null && handle.gameObject.activeSelf) handle.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (handle != null)
        {
            MapUiPointer.Unregister(handle);
            Object.Destroy(handle.gameObject);
        }
        handle = null;
        bezel = null;
        rail = null;
        button = null;
        stowed = null;
        lastStyleGen = -1;
    }
}
