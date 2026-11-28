using System.Collections.Generic;
using HarmonyLib;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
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

                VirtualMFD mfd = MapMfdLookup.Resolve(SceneSingleton<DynamicMap>.i?.maximizedMapCanvas);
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
}
