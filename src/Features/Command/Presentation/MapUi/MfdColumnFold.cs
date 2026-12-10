using UnityEngine;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Console fold state: unfolded at start so the active/default console opens cleanly beside the left rail.
internal static class MfdColumnFold
{
    private const string LegacyName = "NOAvionics.CardToggles";

    internal static bool Folded { get; private set; }
    internal static bool CardsHidden { get; private set; }
    internal static MFDScreen Selected { get; private set; }

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        Transform stale = canvas.transform.Find(LegacyName);
        if (stale != null) Object.Destroy(stale.gameObject);
    }

    internal static void Toggle()
    {
        if (Folded) Unfold();
        else Fold();
    }

    internal static void Fold(MFDScreen screen = null)
    {
        Selected = screen != null ? screen : MfdSinglePanelPatch.ActiveScreen;
        Folded = true;
        if (Selected != null && Selected.isActive) Selected.CloseScreen(Screen.width * Vector3.left);

        MfdSinglePanelPatch.Reset();
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void Select(MFDScreen screen)
    {
        if (Selected == screen) return;
        Selected = screen;
        MfdRail.Refresh();
    }

    private static void Unfold()
    {
        CardsHidden = false;
        MFDScreen page = Selected;
        Folded = false;
        Selected = null;
        if (!MfdRail.Open(page) && !MfdRail.Open("STR") && !MfdRail.Open("WMC")) MfdRail.OpenFirst();
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void Hide()
    {
    }

    internal static void Reset()
    {
        Selected = null;
        Folded = false;
        CardsHidden = false;
    }
}
