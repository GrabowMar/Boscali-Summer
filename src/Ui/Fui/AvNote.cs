using TMPro;
using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
    public sealed class AvNote : AvPart
    {
        private readonly TMP_Text text;
        private readonly bool emphasize;
        private AvState state = AvState.Inert;

        public float MinHeight;

        public bool CollapseEmpty;

        public bool StretchText;

        public AvNote(RectTransform parent, AvTextRole role = AvTextRole.ProseSmall, bool emphasize = false)
        {
            this.emphasize = emphasize;
            Rect = AvLay.Child(parent, "Note");
            text = AvText.Make(Rect, "Text", role, "", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public AvNote(RectTransform parent, string initial) : this(parent) => text.text = initial ?? "";

        public string Text
        {
            get => text.text;
            set => Set(value);
        }

        public Color Color { set => text.color = value; }

        public void Set(string body) => Set(body, AvState.Inert);

        public void Set(string body, AvState tint)
        {
            string next = body ?? "";
            if (text.text != next) { text.text = next; Changed(); }
            if (tint != state) { state = tint; Restyle(); }
        }

        public override float Measure(float width) =>
            CollapseEmpty && text.text.Length == 0 ? 0f : Mathf.Max(MinHeight, AvText.Height(text, width));

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (StretchText) AvLay.Fill(text.rectTransform);
            else AvLay.Place(text.rectTransform, 0f, 0f, s.W, s.H);
        }

        public override void Restyle()
        {
            text.color = state != AvState.Inert
                ? AvStyleHost.FuiInk("row-value " + AvStates.Class(state), AvTheme.TextPrimary)
                : emphasize
                    ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
                    : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        }
    }
}
