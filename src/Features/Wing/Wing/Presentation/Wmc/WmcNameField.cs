using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcNameField : AvPart
    {
        private const float ButtonW = 92f;
        private static WmcNameField focusedField;

        private readonly TMP_Text key;
        private readonly AvField inner;
        private readonly TMP_InputField input;
        private readonly Action<string, string> commit;
        private readonly float height, keyWidth;
        private string idAtFocus, shown;
        private bool focused, blurPending, committing;

        public static bool Typing => focusedField != null || Time.frameCount <= MapTool.TypingUntilFrame;

        public WmcNameField(RectTransform parent, string keyText, int limit, Action<string, string> onCommit, string tip,
            string placeholder = "NAME", bool multiline = false, float height = AvGridTokens.Row, float keyWidth = 56f,
            AvControl.Spec? button = null)
        {
            commit = onCommit;
            this.height = height;
            this.keyWidth = keyWidth;
            Rect = AvLay.Child(parent, "NameField " + (keyText ?? placeholder));
            if (keyText != null)
            {
                key = WmcSheet.Text(Rect, "Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, keyText);
            }
            inner = new AvField(Rect, placeholder, limit, null);
            input = inner.Rect.GetComponent<TMP_InputField>();
            input.richText = false;
            input.restoreOriginalTextOnEscape = true;
            if (multiline)
            {
                input.lineType = TMP_InputField.LineType.MultiLineNewline;
                foreach (TMP_Text t in inner.Rect.GetComponentsInChildren<TMP_Text>(true))
                {
                    t.enableWordWrapping = true;
                    t.alignment = TextAlignmentOptions.TopLeft;
                }
            }
            input.onEndEdit.AddListener(OnEndEdit);
            input.onSelect.AddListener(_ => OnFocus());
            input.onDeselect.AddListener(_ => OnBlur());
            AvHelpTip.Attach(inner.Rect.gameObject, tip);
            inner.Rect.gameObject.AddComponent<BlurOnDisable>().Owner = this;
            if (button.HasValue) Button = AvControl.Make(Rect, button.Value);
            Restyle();
        }

        public AvControl Button { get; }

        public string EditingId { get; set; }

        public bool Dirty => focused && input != null && input.text != shown;

        public string Text => input != null ? input.text : "";

        public override float Measure(float width) => height;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float x = key != null ? keyWidth : 0f, right = Button != null ? ButtonW + AvGridTokens.Gap : 0f;
            if (key != null) AvLay.Place(key.rectTransform, 0f, 0f, keyWidth - 6f, slot.H);
            inner.Place(new AvSlot(x, 0f, slot.W - x - right, slot.H));
            if (Button != null) AvLay.Place(Button.Rect, slot.W - ButtonW, 0f, ButtonW, AvGridTokens.Row);
        }

        public override void Restyle()
        {
            if (key != null) key.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            inner.Restyle();
            Button?.Restyle();
        }

        public void SetText(string text)
        {
            if ((focused && !committing) || input == null) return;
            shown = text ?? "";
            if (input.text != shown) input.SetTextWithoutNotify(shown);
        }

        public void SetInteractable(bool on)
        {
            if (input == null || input.interactable == on) return;
            if (!on) Blur();
            input.interactable = on;
        }

        private void OnFocus()
        {
            blurPending = false;
            focused = true;
            idAtFocus = EditingId;
            focusedField = this;
            PauseKeyHold.Set(KeyHold.Field, true);
        }

        private void OnEndEdit(string text)
        {
            if (idAtFocus != null)
            {
                committing = true;
                try { commit?.Invoke(idAtFocus, text); }
                finally { committing = false; }
            }
            blurPending = true;
        }

        private void OnBlur()
        {
            blurPending = false;
            focused = false;
            if (ReferenceEquals(focusedField, this)) focusedField = null;
            MapTool.TypingUntilFrame = Time.frameCount + 1;

            PauseKeyHold.Set(KeyHold.Field, false);
        }

        public void Blur()
        {
            blurPending = false;
            EventSystem es = EventSystem.current;
            if (input != null && es != null && es.currentSelectedGameObject == input.gameObject) es.SetSelectedGameObject(null);
            if (!focused) return;
            focused = false;
            if (ReferenceEquals(focusedField, this)) focusedField = null;
            PauseKeyHold.Set(KeyHold.Field, false, now: true);
        }

        public static void BlurAny()
        {
            focusedField?.Blur();
            if (focusedField == null) PauseKeyHold.Set(KeyHold.Field, false, now: true);
        }

        public static void TickAll()
        {
            if (focusedField != null && focusedField.blurPending) focusedField.Blur();
            PauseKeyHold.Tick();
        }

        private sealed class BlurOnDisable : MonoBehaviour
        {
            public WmcNameField Owner;

            internal void OnDisable() => Owner?.Blur();
        }
    }
}
