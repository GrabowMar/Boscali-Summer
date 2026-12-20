using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Console fold state: unfolded at start so the active/default console opens cleanly beside the left rail.
internal static class MfdColumnFold
{
    private const string LegacyName = "NOAvionics.CardToggles";

    internal static bool Folded { get; private set; }
    internal static bool KeepsCommander => Folded && DynamicMap.mapMaximized &&
        (CommandOverlayState.CommanderMode || IsStrScreen(Selected));
    internal static bool CardsHidden { get; private set; }
    internal static MFDScreen Selected { get; private set; }

    internal static bool IsStrScreen(MFDScreen screen)
    {
        if (screen == null) return false;
        MfdPage str = MfdPages.Find(MfdSlots.Str);
        if (str != null && str.Screen == screen) return true;
        return string.Equals(screen.shortName, MfdSlots.Str, StringComparison.OrdinalIgnoreCase);
    }

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        Transform stale = canvas.transform.Find(LegacyName);
        if (stale != null) UnityEngine.Object.Destroy(stale.gameObject);
    }

    internal static void Toggle()
    {
        if (Folded) Unfold();
        else Fold();
    }

    internal static void Fold(MFDScreen screen = null)
    {
        MFDScreen target = screen != null ? screen : MfdSinglePanelPatch.ActiveScreen;
        bool keepCommander = CommandOverlayState.CommanderMode || IsStrScreen(target) || IsStrScreen(Selected);
        Selected = target;
        Folded = true;
        if (Selected != null && Selected.isActive) Selected.CloseScreen(Screen.width * Vector3.left);
        VirtualMFD mfd = MfdPanelInstaller.ResolveMfd();
        if (mfd != null) MfdPanelDock.CloseOthers(mfd, null);

        if (keepCommander)
        {
            CommandOverlayState.SetCommanderMode(true);
        }

        MfdSinglePanelPatch.Reset();
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void ExitCommander()
    {
        MfdPage str = MfdPages.Find(MfdSlots.Str);
        MFDScreen strScreen = str != null ? str.Screen : null;
        bool closingStr = strScreen != null && strScreen.isActive;
        if (closingStr) strScreen.CloseScreen(Screen.width * Vector3.left);
        if (IsStrScreen(Selected)) Selected = null;
        Folded = true;
        CardsHidden = false;
        CommandOverlayState.SetCommanderMode(false);
        MfdReliefUnitIconPatch.FlushClustered();
        if (closingStr) MfdSinglePanelPatch.Reset();
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void ToggleStrDrawer()
    {
        if (MfdPanelDock.IsStrOpen())
        {
            MfdPage str = MfdPages.Find(MfdSlots.Str);
            Fold(str != null ? str.Screen : null);
            return;
        }
        OpenStrTab(-1);
    }

    internal static void OpenStrTab(int tabIndex)
    {
        CommandOverlayState.SetCommanderMode(true);
        CardsHidden = false;
        Folded = false;
        MfdPage str = MfdPages.Find(MfdSlots.Str);
        if (str != null && str.Screen != null) Selected = str.Screen;
        if (!MfdRail.Open(MfdSlots.Str) && str != null) str.Open();
        if (tabIndex >= 0 && str != null && str.Console != null)
            str.Console.SetPage(tabIndex);
        MfdRailPatch.ReLayoutNow();
        MfdRail.Refresh();
    }

    internal static void Unfold(MFDScreen page)
    {
        if (page == null)
        {
            Unfold();
            return;
        }
        CardsHidden = false;
        Folded = false;
        Selected = page;
        MfdRailPatch.ReLayoutNow();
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
