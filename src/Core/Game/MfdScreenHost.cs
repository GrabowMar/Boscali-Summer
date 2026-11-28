using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Game
{
    internal static class MfdScreenHost
    {
        private sealed class Hosted
        {
            public Button Button;
            public List<Button> Buttons;
            public List<MFDScreen> Screens;
        }

        private static readonly Dictionary<string, Hosted> hosted = new Dictionary<string, Hosted>();

        public static bool TryHost(
            string id, bool preferLeft, VirtualMFD mfd,
            out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left)
        {
            buttons = null;
            screens = null;
            slot = -1;
            left = preferLeft;
            if (string.IsNullOrEmpty(id) || mfd == null || !GameAccess.MfdAvailable) return false;
            if (hosted.ContainsKey(id)) return false;

            List<Button> column = preferLeft
                ? GameAccess.GetLeftMfdButtons(mfd)
                : GameAccess.GetRightMfdButtons(mfd);
            List<MFDScreen> columnScreens = preferLeft
                ? GameAccess.GetLeftMfdScreens(mfd)
                : GameAccess.GetRightMfdScreens(mfd);
            if (column == null || columnScreens == null) return false;

            Button button = CreateButton(id, column);
            column.Add(button);
            columnScreens.Add(null);

            buttons = column;
            screens = columnScreens;
            slot = column.Count - 1;
            hosted[id] = new Hosted { Button = button, Buttons = column, Screens = columnScreens };
            return true;
        }

        public static void Release(string id)
        {
            if (string.IsNullOrEmpty(id) || !hosted.TryGetValue(id, out Hosted entry)) return;
            hosted.Remove(id);

            if (entry.Buttons != null)
            {
                int index = entry.Button == null ? -1 : entry.Buttons.IndexOf(entry.Button);
                if (index >= 0)
                {
                    entry.Buttons.RemoveAt(index);
                    if (entry.Screens != null && index < entry.Screens.Count)
                        entry.Screens.RemoveAt(index);
                }
            }

            if (entry.Button != null) Object.Destroy(entry.Button.gameObject);
        }

        private static Button CreateButton(string id, List<Button> column)
        {
            Button sibling = column.Count > 0 ? column[0] : null;
            var go = new GameObject("BoscaliHost_" + id, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(sibling != null ? sibling.transform.parent : null, worldPositionStays: false);

            var rect = go.GetComponent<RectTransform>();
            var siblingRect = sibling != null ? sibling.transform as RectTransform : null;
            if (siblingRect != null)
            {
                rect.anchorMin = siblingRect.anchorMin;
                rect.anchorMax = siblingRect.anchorMax;
                rect.pivot = siblingRect.pivot;
                rect.sizeDelta = siblingRect.sizeDelta;
            }

            Image background = go.GetComponent<Image>();
            Image siblingImage = sibling != null ? sibling.GetComponent<Image>() : null;
            if (siblingImage != null)
            {
                background.sprite = siblingImage.sprite;
                background.type = siblingImage.type;
                background.color = siblingImage.color;
            }
            background.raycastTarget = true;

            var labelGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(go.transform, false);
            AvLay.Fill((RectTransform)labelGo.transform);
            TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
            TMP_Text siblingLabel = sibling != null ? sibling.GetComponentInChildren<TMP_Text>(true) : null;
            if (siblingLabel != null)
            {
                label.font = siblingLabel.font;

                label.fontSizeMin = siblingLabel.enableAutoSizing ? siblingLabel.fontSizeMin : siblingLabel.fontSize;
                label.fontSizeMax = siblingLabel.enableAutoSizing ? siblingLabel.fontSizeMax : siblingLabel.fontSize;
                label.enableAutoSizing = true;
                label.enableWordWrapping = false;
                label.fontStyle = siblingLabel.fontStyle;
                label.color = siblingLabel.color;
            }
            label.text = id;
            label.alignment = TextAlignmentOptions.Center;
            label.richText = true;
            label.raycastTarget = false;

            var highlightGo = new GameObject("Highlight", typeof(RectTransform), typeof(Image));
            highlightGo.transform.SetParent(go.transform, false);
            AvLay.Fill((RectTransform)highlightGo.transform);
            Image highlight = highlightGo.GetComponent<Image>();
            highlight.color = Color.clear;
            highlight.raycastTarget = false;

            Button button = go.GetComponent<Button>();
            button.targetGraphic = background;
            button.enabled = false;
            go.SetActive(false);
            return button;
        }
    }
}
