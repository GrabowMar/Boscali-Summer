using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Wing.Configuration;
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

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class DevService : IWingService
    {
        public string Name => "Dev";
        private float nextBridge;

        public void Activate() { }

        public void Deactivate() => DebugOverlay.Hide();

        public void FixedTick(float dt)
        {
        }

        public void Tick(float dt)
        {
            WingConfig s = WingSettings.Instance;
            if (!s.DevTools.Value)
            {
                DebugOverlay.Hide();
                return;
            }
            WingService wing = WingService.Instance;
            if (s.Overlay.Value) DebugOverlay.Draw(wing);
            else DebugOverlay.Hide();
            if (Time.unscaledTime >= nextBridge)
            {
                nextBridge = Time.unscaledTime + 0.5f;
                UpdateBridge(wing);
            }
        }

        private static void UpdateBridge(WingService wing)
        {
            BridgeState b = BridgeState.Instance;
            if (b == null) return;
            int n = wing != null ? wing.Members.Count : 0;
            b.Summary = wing?.Selection == null ? "wing disabled"
                : $"{n} member(s), {wing.Selection.Current.Id} {wing.Selection.Spacing} {wing.Selection.SpacingMetres:0} m, " +
                  $"leader {(wing.Leader != null ? wing.Leader.definition.unitName : "none")}";
            b.Autopilot = ModuleServices.TryGet(out IPlayerAutopilot ap) ? ap.Status : "";
            b.AiMsPerFrame = wing != null ? wing.LastFrameAiMs : 0.0;
            for (int i = 0; i < b.Members.Length; i++)
            {
                if (i >= n)
                {
                    b.Members[i] = "";
                    continue;
                }
                WingMember m = wing.Members[i];
                WingFrame f = wing.FrameOf(m);
                float error = f != null && m.Brain.Slot < f.Count ? (f.Slots[m.Brain.Slot].Ref.Pos - m.Last.Pos).Length : 0f;
                b.Members[i] = WingHudText.Member(m.Seat, WingHudText.Phase(m.Brain.Mind.Current, m.Brain.LastRejoin.FallingBehind),
                    error, m.Brain.Pipeline.Report.Describe()) +
                    " σ" + m.Brain.LastRejoin.Sigma.ToString("0.00", CultureInfo.InvariantCulture);
            }
        }
    }
}
