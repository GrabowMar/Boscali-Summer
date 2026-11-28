using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using CoreGameAccess = BoscaliSummer.Core.Game.GameAccess;
using CoreMfdBezel = BoscaliSummer.Core.Game.MfdBezel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class MfdBezel
    {
        public static bool TryClaim(
            bool preferLeft, VirtualMFD mfd,
            out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left) =>
            CoreMfdBezel.TryClaim(BezelRegistry.Wmc, preferLeft, mfd, out buttons, out screens, out slot, out left);

        public static bool Bind(VirtualMFD mfd, List<Button> buttons, List<MFDScreen> screens,
            int slot, bool left, MFDScreen screen) =>
            CoreMfdBezel.Bind(mfd, buttons, screens, slot, left, screen);

        public static MFDScreen FindTemplate(VirtualMFD mfd)
        {
            return FindTemplate(CoreGameAccess.GetLeftMfdScreens(mfd)) ??
                   FindTemplate(CoreGameAccess.GetRightMfdScreens(mfd));
        }

        public static MFDScreen FindTemplate(List<MFDScreen> screens)
        {
            if (screens == null) return null;

            foreach (MFDScreen s in screens)
            {
                if (s != null && (s.shortName == "MAP" || s.shortName == "HUD") &&
                    s.transform.parent != null && HasNativeLayout(s)) return s;
            }
            foreach (MFDScreen s in screens)
            {
                if (s != null && s.transform.parent != null && HasNativeLayout(s)) return s;
            }
            return null;
        }

        private static bool HasNativeLayout(MFDScreen template) =>
            template != null && template.displayPanel != null && template.transform is RectTransform;
    }
}
