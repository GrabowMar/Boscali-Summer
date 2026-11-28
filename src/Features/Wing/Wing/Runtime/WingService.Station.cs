using System.Collections.Generic;

using UnityEngine;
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
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;


namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        private readonly Dictionary<WingMember, ClosureSample> stationPrev = new Dictionary<WingMember, ClosureSample>();

        internal void Station(WingMember m, bool formation, out byte err10, out sbyte closure, out byte phase)
        {
            err10 = 0;
            closure = 0;
            phase = (byte)StationPhase.InSlot;
            WingFrame f = formation ? FrameOf(m) : null;
            if (f == null || m.Brain.Slot < 0 || m.Brain.Slot >= f.Count)
            {
                stationPrev.Remove(m);
                return;
            }
            float err = (f.Slots[m.Brain.Slot].Ref.Pos - m.Last.Pos).Length;
            stationPrev.TryGetValue(m, out ClosureSample sample);
            float c = StationMath.Sample(ref sample, err, Time.unscaledTime);
            stationPrev[m] = sample;
            err10 = StationMath.QuantiseError(err);
            closure = StationMath.QuantiseClosure(c);
            phase = (byte)StationMath.Phase(m.Brain.LastRejoin.Sigma, m.Brain.LastRejoin.FallingBehind, err);
        }

        internal void PruneStation()
        {
            if (stationPrev.Count <= Members.Count) return;
            var gone = new List<WingMember>();
            foreach (WingMember k in stationPrev.Keys) if (!Members.Contains(k)) gone.Add(k);
            foreach (WingMember k in gone) stationPrev.Remove(k);
        }

        private void ResetStation()
        {
            stationPrev.Clear();
            Presentation.WingAcks.Feed.Clear();
        }
    }
}
