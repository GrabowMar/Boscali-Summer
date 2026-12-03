using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Pure;


namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        internal void Station(WingMember m, bool formation, out byte err10, out sbyte closure, out byte phase)
        {
            err10 = 0;
            closure = 0;
            phase = (byte)StationPhase.InSlot;
            WingFrame f = formation ? FrameOf(m) : null;
            if (f == null || m.Brain.Slot < 0 || m.Brain.Slot >= f.Count)
            {
                m.StationFrame = null;
                m.StationClosure = default;
                return;
            }
            int slot = m.Brain.Slot;
            if (m.StationFrame != f || m.StationRevision != f.Revision || m.StationSlot != slot)
            {
                m.StationClosure = default;
                m.StationFrame = f;
                m.StationRevision = f.Revision;
                m.StationSlot = slot;
            }
            float err = (f.Slots[slot].Ref.Pos - m.Last.Pos).Length;
            float c = StationMath.Sample(ref m.StationClosure, err, Time.time);
            err10 = StationMath.QuantiseError(err);
            closure = StationMath.QuantiseClosure(c);
            phase = (byte)StationMath.Phase(m.Brain.LastRejoin.Sigma, m.Brain.LastRejoin.FallingBehind, err);
        }

    }
}
