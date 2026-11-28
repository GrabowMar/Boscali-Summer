using System.Collections.Generic;
using HarmonyLib;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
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

        public static void Adopt(MFDScreen screen)
        {
            lastOpened = screen;
            hasSelection = true;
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
            if (lastOpened != null && !MfdPanelDock.IsDocked(lastOpened)) Reset();
            if (!hasSelection)
            {
                FindActive(MapUiAccess.GetLeftScreens(mfd));
                FindActive(MapUiAccess.GetRightScreens(mfd));
            }
            if (lastOpened != null)
                MfdPanelDock.CloseOthers(mfd, lastOpened);
            if (lastOpened != null && !lastOpened.isActive)
                lastOpened.ShowScreen(UnityEngine.Vector3.zero);
            MfdRailPatch.ReLayoutForActiveScreen(lastOpened);
        }

        private static void FindActive(List<MFDScreen> screens)
        {
            if (screens == null) return;
            foreach (var screen in screens)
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

        private static void AfterPress(VirtualMFD mfd, Button button, bool left)
        {
            if (mfd == null || button == null) return;
            if (!MfdPresentation.Expanded) return;

            MFDScreen pressed = ScreenFor(mfd, button, left);

            if (pressed == null || !MfdPanelDock.IsDocked(pressed)) return;
            if (!pressed.isActive)
            {
                MfdColumnFold.Fold(pressed);
                return;
            }
            lastOpened = pressed.isActive ? pressed : null;
            hasSelection = true;
            MfdPanelDock.CloseOthers(mfd, lastOpened);

            if (lastOpened != null && MfdColumnFold.Folded) MfdColumnFold.Unfold(false);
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
}
