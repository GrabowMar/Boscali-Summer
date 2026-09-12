using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
    public sealed class AvButtons : AvPart
    {
        public AvControl[] Controls { get; }

        public float MinHeight;

        public AvButtons(RectTransform parent, AvControl.Spec[] specs)
        {
            Rect = AvLay.Child(parent, "Buttons");
            Controls = new AvControl[specs.Length];
            for (int i = 0; i < specs.Length; i++) Controls[i] = AvControl.Make(Rect, specs[i]);
        }

        public override float Measure(float width)
        {
            float w = AvFlowMath.ColumnWidth(width, Controls.Length, AvGridTokens.Gap), h = Mathf.Max(AvGridTokens.Row, MinHeight);
            foreach (AvControl c in Controls) h = Mathf.Max(h, c.PreferredHeight(w));
            return Mathf.Ceil(h);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float w = AvFlowMath.ColumnWidth(slot.W, Controls.Length, AvGridTokens.Gap);
            for (int i = 0; i < Controls.Length; i++) AvLay.Place(Controls[i].Rect, i * (w + AvGridTokens.Gap), 0f, w, slot.H);
        }

        public override void Restyle() { foreach (AvControl c in Controls) c.Restyle(); }
    }
}
