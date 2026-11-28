using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal sealed class FrontMirror : FactionMirror<FrontStateData>
    {
        public float HostNow { get; private set; }

        protected override bool Bounds(FrontStateData d)
        {
            for (int i = 0; i < d.Fronts.Length; i++)
                if (d.Fronts[i].Queue.Count > FrontWire.MaxQueue || d.Fronts[i].Log.Count > FrontWire.MaxLog) return false;
            return true;
        }

        protected override FrontStateData Shift(FrontStateData d, float offset, float clientNow)
        {
            HostNow = d.Now;
            FrontStateData copy = d.Clone();
            copy.Now = clientNow;
            if (copy.PriorityLockUntil > 0f) copy.PriorityLockUntil += offset;
            for (int i = 0; i < copy.Fronts.Length; i++)
            {
                FrontRow f = copy.Fronts[i];
                if (f.DirectiveLockUntil > 0f) f.DirectiveLockUntil += offset;
                for (int l = 0; l < f.Log.Count; l++) { FrontLogRow r = f.Log[l]; r.Time += offset; f.Log[l] = r; }
            }
            return copy;
        }

        public float Power(Front front) => Known ? FrontSuperiority.Power(State.Fronts[(int)front].Superiority) : 1f;
    }
}
