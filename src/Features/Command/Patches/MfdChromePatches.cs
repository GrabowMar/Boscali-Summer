using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Patches;

/// <summary>
/// Merges the game's own-faction and enemy-faction MFD pages into one FAC key: takes the other page off the bezel when
/// VirtualMFD starts or sets up buttons, and keeps it for the merged page.
/// </summary>
[HarmonyPatch]
internal static class FactionMfdMergePatch
{
    private static VirtualMFD owner;
    private static MFDScreen currentScreen;
    private static MFDScreen otherScreen;
    private static InfoPanel_Faction other;
    private static List<MFDScreen> otherSlots;
    private static int otherIndex = -1;
    private static bool started;

    public static MFDScreen Screen => currentScreen;
    public static InfoPanel_Faction Other => other;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.SetupButtons))]
    private static void Before(VirtualMFD __instance)
    {
        if (owner != __instance || currentScreen == null || otherScreen == null)
            Discover(__instance);

        if (otherSlots != null && otherIndex >= 0 && otherIndex < otherSlots.Count &&
            otherSlots[otherIndex] == null)
            otherSlots[otherIndex] = otherScreen;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.SetupButtons))]
    private static void After(VirtualMFD __instance)
    {
        if (owner != __instance || currentScreen == null || otherScreen == null)
            Discover(__instance);
        if (otherSlots == null || otherIndex < 0 || otherIndex >= otherSlots.Count) return;

        if (started) ReleaseOther(__instance);

        SetFactionLabel(GameAccess.GetLeftMfdScreens(__instance),
            GameAccess.GetLeftMfdButtons(__instance));
        SetFactionLabel(GameAccess.GetRightMfdScreens(__instance),
            GameAccess.GetRightMfdButtons(__instance));
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VirtualMFD), "Start")]
    private static void AfterStart(VirtualMFD __instance)
    {
        if (owner != __instance || currentScreen == null || otherScreen == null)
            Discover(__instance);
        started = true;
        ReleaseOther(__instance);
        SetFactionLabel(GameAccess.GetLeftMfdScreens(__instance),
            GameAccess.GetLeftMfdButtons(__instance));
        SetFactionLabel(GameAccess.GetRightMfdScreens(__instance),
            GameAccess.GetRightMfdButtons(__instance));
    }

    private static void ReleaseOther(VirtualMFD mfd)
    {
        if (otherSlots == null || otherIndex < 0 || otherIndex >= otherSlots.Count) return;

        if (otherSlots[otherIndex] == otherScreen)
        {
            otherSlots[otherIndex] = null;
            List<Button> buttons = otherSlots == GameAccess.GetLeftMfdScreens(mfd)
                ? GameAccess.GetLeftMfdButtons(mfd)
                : GameAccess.GetRightMfdButtons(mfd);
            if (buttons != null && otherIndex < buttons.Count && buttons[otherIndex] != null)
                buttons[otherIndex].enabled = false;
        }
    }

    private static void SetFactionLabel(List<MFDScreen> screens, List<Button> buttons)
    {
        if (screens == null || buttons == null) return;
        for (int i = 0; i < screens.Count && i < buttons.Count; i++)
        {
            if (screens[i] != currentScreen || buttons[i] == null) continue;
            TMP_Text text = buttons[i].GetComponentInChildren<TMP_Text>(true);
            if (text != null) text.text = "FAC";
            break;
        }
    }

    private static void Discover(VirtualMFD mfd)
    {
        bool wasStarted = owner == mfd && started;
        owner = mfd;
        started = wasStarted;
        currentScreen = otherScreen = null;
        other = null;
        otherSlots = null;
        otherIndex = -1;
        Find(GameAccess.GetLeftMfdScreens(mfd));
        Find(GameAccess.GetRightMfdScreens(mfd));
        if (currentScreen == null || otherScreen == null)
        {
            otherSlots = null;
            otherIndex = -1;
        }
    }

    private static void Find(List<MFDScreen> screens)
    {
        if (screens == null) return;
        for (int i = 0; i < screens.Count; i++)
        {
            MFDScreen screen = screens[i];
            if (screen == null) continue;
            if (!screen.TryGetComponent(out InfoPanel_Faction faction)) continue;
            if (faction.selectFaction == InfoPanel_Faction.SelectFaction.Current)
            {
                currentScreen = screen;
            }
            else if (faction.selectFaction == InfoPanel_Faction.SelectFaction.Other)
            {
                otherScreen = screen;
                other = faction;
                otherSlots = screens;
                otherIndex = i;
            }
        }
    }

    public static void Reset()
    {
        owner = null;
        currentScreen = otherScreen = null;
        other = null;
        otherSlots = null;
        otherIndex = -1;
        started = false;
    }
}

[HarmonyPatch]
internal static class MfdScreenChromePatch
{
    private static readonly List<Graphic> scratch = new List<Graphic>();
    private static readonly HashSet<MFDScreen> managed = new HashSet<MFDScreen>();

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MFDScreen), nameof(MFDScreen.CloseScreen))]
    public static void CloseScreenPostfix(MFDScreen __instance) => SetRootChrome(__instance, false);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MFDScreen), nameof(MFDScreen.ShowScreen))]
    public static void ShowScreenPostfix(MFDScreen __instance)
    {
        MfdPresentation.Apply(__instance);
        SetRootChrome(__instance, true);

        if (MfdPresentation.Expanded && DynamicMap.mapMaximized) MfdPanelDock.DockOnShow(__instance);
        if (MfdPresentation.Expanded && MfdPanelDock.IsDocked(__instance))
        {
            MfdPanelDock.OnScreenShown(__instance);

            VirtualMFD mfd = MfdPanelInstaller.ResolveMfd();
            if (mfd != null) MfdPanelDock.CloseOthers(mfd, __instance);
            MfdRailPatch.ReLayoutForActiveScreen(__instance);
        }
    }

    public static void SyncDockedState(MFDScreen screen)
    {
        if (screen == null) return;
        managed.Add(screen);
        SetRootChrome(screen, screen.isActive);
    }

    public static void Reset() => managed.Clear();

    private static void SetRootChrome(MFDScreen screen, bool visible)
    {
        if (screen == null) return;

        if (!managed.Contains(screen) && !MfdPanelDock.IsDocked(screen)) return;

        scratch.Clear();
        screen.GetComponents(scratch);

        for (int i = 0; i < scratch.Count; i++)
        {
            Graphic graphic = scratch[i];
            if (graphic != null) graphic.enabled = visible;
        }

        scratch.Clear();
    }
}

/// <summary>
/// Keeps one docked MFD page open at a time beside the big map: patches the bezel button presses, closes the other pages,
/// and folds the column when the open page's key is pressed again.
/// </summary>
[HarmonyPatch]
internal static class MfdSinglePanelPatch
{
    private static MFDScreen lastOpened;
    private static bool hasSelection;

    public static MFDScreen ActiveScreen => lastOpened;

    public static void Reset()
    {
        lastOpened = null;
        hasSelection = false;
    }

    public static void Reconcile(VirtualMFD mfd)
    {
        if (mfd == null || !MfdPresentation.Expanded) return;
        MfdPanelDock.DockModScreens(mfd);

        if (MfdColumnFold.Folded)
        {
            MfdPanelDock.CloseOthers(mfd, null);
            Reset();
            return;
        }
        // Unity may destroy the selected screen while rebuilding the dock.
        if (hasSelection && (lastOpened == null || !MfdPanelDock.IsDocked(lastOpened))) Reset();
        if (!hasSelection)
        {
            FindActive(MapUiAccess.GetLeftScreens(mfd));
            FindActive(MapUiAccess.GetRightScreens(mfd));
        }
        if (lastOpened != null)
            MfdPanelDock.CloseOthers(mfd, lastOpened);
        if (lastOpened != null && !lastOpened.isActive)
            lastOpened.ShowScreen(Vector3.zero);
        MfdRailPatch.ReLayoutForActiveScreen(lastOpened);
    }

    private static void FindActive(List<MFDScreen> screens)
    {
        if (screens == null) return;
        foreach (MFDScreen screen in screens)
            if (screen != null && screen.isActive && MfdPanelDock.IsDocked(screen))
            {
                lastOpened = screen;
                hasSelection = true;
            }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.PressLeftButton))]
    public static void PressLeftPostfix(VirtualMFD __instance, Button button) =>
        AfterPress(__instance, button, left: true);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.PressRightButton))]
    public static void PressRightPostfix(VirtualMFD __instance, Button button) =>
        AfterPress(__instance, button, left: false);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.PressLeftButton))]
    private static bool PressLeftPrefix(VirtualMFD __instance, Button button) =>
        BeforePress(__instance, button, left: true);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(VirtualMFD), nameof(VirtualMFD.PressRightButton))]
    private static bool PressRightPrefix(VirtualMFD __instance, Button button) =>
        BeforePress(__instance, button, left: false);

    private static bool BeforePress(VirtualMFD mfd, Button button, bool left)
    {
        if (!MfdColumnFold.Folded || !MfdPresentation.Expanded || button == null) return true;
        MFDScreen page = ScreenFor(mfd, button, left);
        if (page == null) return true;
        if (!MfdRailKey.CanSelect(button, page)) return false;
        if (page.isActive) page.CloseScreen(Screen.width * (left ? Vector3.left : Vector3.right));
        MfdColumnFold.Unfold(page);
        return true;
    }

    private static void AfterPress(VirtualMFD mfd, Button button, bool left)
    {
        if (mfd == null || button == null) return;
        if (!MfdPresentation.Expanded || MfdColumnFold.Folded) return;

        MFDScreen pressed = ScreenFor(mfd, button, left);

        if (pressed == null || !MfdPanelDock.IsDocked(pressed)) return;
        if (!pressed.isActive)
        {
            MfdColumnFold.Fold(pressed);
            return;
        }
        lastOpened = pressed;
        hasSelection = true;
        MfdPanelDock.CloseOthers(mfd, lastOpened);

        MfdRailPatch.ReLayoutForActiveScreen(lastOpened);
    }

    private static MFDScreen ScreenFor(VirtualMFD mfd, Button button, bool left)
    {
        List<Button> buttons = left ? MapUiAccess.GetLeftButtons(mfd) : MapUiAccess.GetRightButtons(mfd);
        List<MFDScreen> screens = left ? MapUiAccess.GetLeftScreens(mfd) : MapUiAccess.GetRightScreens(mfd);
        if (buttons == null || screens == null) return null;

        int index = buttons.IndexOf(button);
        if (index < 0 || index >= screens.Count) return null;

        return screens[index];
    }
}
