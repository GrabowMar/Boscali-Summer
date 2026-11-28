using NOAvionics;

namespace BoscaliSummer.Modules.Wing.Presentation
{
    internal sealed class WmcCollapsible : AvPart
    {
        private readonly AvPart inner;

        public WmcCollapsible(AvPart part)
        {
            inner = part;
            Rect = part.Rect;
        }

        public bool Set(bool on)
        {
            if (on == Shown) return false;
            Rect.gameObject.SetActive(on);
            return true;
        }

        public override float Measure(float width) => Shown ? inner.Measure(width) : 0f;

        public override void Place(AvSlot slot)
        {
            if (Shown) inner.Place(slot);
        }

        public override void Restyle() => inner.Restyle();
    }
}
