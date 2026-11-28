using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Game
{
    internal static class MfdBezel
    {
        public static bool TryClaim(
            string id, bool preferLeft, VirtualMFD mfd,
            out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left)
        {
            buttons = null;
            screens = null;
            slot = -1;
            left = preferLeft;
            if (mfd == null || !GameAccess.MfdAvailable) return false;

            List<Button> leftButtons = GameAccess.GetLeftMfdButtons(mfd);
            List<Button> rightButtons = GameAccess.GetRightMfdButtons(mfd);
            List<MFDScreen> leftScreens = GameAccess.GetLeftMfdScreens(mfd);
            List<MFDScreen> rightScreens = GameAccess.GetRightMfdScreens(mfd);

            if (!BezelRegistry.TryClaim(
                id, preferLeft,
                leftButtons == null ? 0 : leftButtons.Count,
                rightButtons == null ? 0 : rightButtons.Count,
                (isLeft, index) => IsFree(
                    isLeft ? leftButtons : rightButtons,
                    isLeft ? leftScreens : rightScreens,
                    index),
                out left, out slot))
                return false;

            buttons = left ? leftButtons : rightButtons;
            screens = left ? leftScreens : rightScreens;
            if (buttons != null && screens != null && IsFree(buttons, screens, slot)) return true;

            BezelRegistry.Release(id);
            buttons = null;
            screens = null;
            slot = -1;
            left = preferLeft;
            return false;
        }

        public static void Release(string id) => BezelRegistry.Release(id);

        public static bool Bind(VirtualMFD mfd, List<Button> buttons, List<MFDScreen> screens,
            int slot, bool left, MFDScreen screen)
        {
            if (mfd == null || screens == null || screen == null || !IsFree(buttons, screens, slot))
                return false;

            while (screens.Count <= slot) screens.Add(null);
            screens[slot] = screen;
            mfd.SetupButtons();

            Button bezel = buttons[slot];
            MatchLabel(bezel, buttons);
            AvInput.StripNavigation(bezel);
            bezel.gameObject.SetActive(DynamicMap.mapMaximized);
            bezel.enabled = true;
            bezel.interactable = true;
            if (bezel.onClick.GetPersistentEventCount() == 0)
            {
                VirtualMFD owner = mfd;
                bool onLeft = left;
                bezel.onClick.AddListener(() =>
                {
                    if (onLeft) owner.PressLeftButton(bezel);
                    else owner.PressRightButton(bezel);
                });
            }

            screen.CloseScreen(Screen.width * (left ? Vector3.left : Vector3.right));
            return true;
        }

        private static void MatchLabel(Button bezel, List<Button> buttons)
        {
            TMP_Text label = bezel.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            TMP_Text model = buttons.Count > 0 && buttons[0] != null && buttons[0] != bezel ? buttons[0].GetComponentInChildren<TMP_Text>(true) : null;
            if (model != null)
            {
                label.font = model.font;
                label.fontStyle = model.fontStyle;
                label.fontSizeMin = model.enableAutoSizing ? model.fontSizeMin : model.fontSize;
                label.fontSizeMax = model.enableAutoSizing ? model.fontSizeMax : model.fontSize;
                label.fontSize = model.fontSize;
            }
            label.enableAutoSizing = true;
            label.enableWordWrapping = false;
            label.alignment = TextAlignmentOptions.Center;
        }

        public static MFDScreen FindTemplate(VirtualMFD mfd, bool preferNative = false)
        {
            MFDScreen left = FindTemplate(GameAccess.GetLeftMfdScreens(mfd), preferNative);
            return left != null ? left : FindTemplate(GameAccess.GetRightMfdScreens(mfd), preferNative);
        }

        public static MFDScreen FindTemplate(List<MFDScreen> screens, bool preferNative = false)
        {
            if (screens == null) return null;
            if (preferNative)
            {
                foreach (MFDScreen s in screens)
                    if (IsNative(s) && (s.shortName == "MAP" || s.shortName == "HUD")) return s;
                foreach (MFDScreen s in screens)
                    if (IsNative(s)) return s;
                return null;
            }
            for (int i = 0; i < screens.Count; i++)
                if (screens[i] != null && screens[i].transform.parent != null) return screens[i];
            return null;
        }

        private static bool IsNative(MFDScreen s) =>
            s != null && s.transform.parent != null && s.displayPanel != null && s.transform is RectTransform;

        internal static bool IsFree(List<Button> buttons, List<MFDScreen> screens, int index)
        {
            if (buttons == null || index < 0 || index >= buttons.Count || buttons[index] == null)
                return false;
            return screens == null || index >= screens.Count || screens[index] == null;
        }
    }
}
