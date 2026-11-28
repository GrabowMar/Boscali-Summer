using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
    public abstract class AvPart
    {
        public RectTransform Rect { get; protected set; }

        public float Grow;
        public virtual float Measure(float width) => Rect != null ? Rect.rect.height : 0f;
        public virtual void Place(AvSlot slot) { if (Rect != null) AvLay.Place(Rect, slot); }
        public virtual void Restyle() { }

        internal AvFlow Owner;

        internal AvPart Parent;

        internal float PlacedWidth = -1f, PlacedHeight = -1f;
        internal bool PlacedShown = true;

        public bool Shown => Rect == null || Rect.gameObject.activeSelf;

        public void Changed() { if (Owner != null) Owner.MarkChanged(this); else Parent?.Changed(); }

        public void SetShown(bool shown)
        {
            if (Rect == null || Rect.gameObject.activeSelf == shown) return;
            Rect.gameObject.SetActive(shown);
            Changed();
        }
    }

    internal sealed class AvRestyleHook : AvPart
    {
        private readonly System.Action restyle;
        public AvRestyleHook(System.Action restyle) { this.restyle = restyle; }
        public override void Restyle() => restyle();
        public override void Place(AvSlot slot) { }
    }
}
