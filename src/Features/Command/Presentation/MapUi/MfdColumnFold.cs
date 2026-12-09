using UnityEngine;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Console fold state: unfolded at start so the active/default console opens cleanly beside the left rail.
internal static class MfdColumnFold
{
    private const string LegacyName = "NOAvionics.CardToggles";

    private static MFDScreen stowed;

    internal static bool Folded { get; private set; }
    internal static bool CardsHidden { get; private set; }

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        Transform stale = canvas.transform.Find(LegacyName);
        if (stale != null) Object.Destroy(stale.gameObject);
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
        MfdRail.Refresh();
    }

    internal static void Unfold(bool reopen)
    {
        CardsHidden = false;
        if (!Folded)
        {
            MfdRailPatch.ReLayoutNow();
            return;
        }
        Folded = false;
        MFDScreen back = reopen ? stowed : null;
        stowed = null;
        if (back != null && !back.isActive && MfdPanelDock.IsDocked(back))
        {
            back.ShowScreen(Vector3.zero);
            MfdSinglePanelPatch.Adopt(back);
        }
        else if (reopen && MfdSinglePanelPatch.ActiveScreen == null)
        {
            if (!MfdRail.Open("STR") && !MfdRail.Open("WMC")) MfdRail.OpenFirst();
        }
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void Hide()
    {
    }

    internal static void Reset()
    {
        stowed = null;
        Folded = false;
        CardsHidden = false;
    }
}
