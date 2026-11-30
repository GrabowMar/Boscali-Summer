using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal static class FrontEffectVisuals
    {
        private const float LaunchSeconds = 16f;
        private static readonly PadPhase[] last = new PadPhase[SpaceProgression.MaxPads];
        private static uint faction;
        private static ushort epoch;
        private static bool known;

        public static void Reset() => known = false;

        // The rocket rises when a pad enters ascent, from that pad; a held countdown flies nothing.
        public static void Tick(OpsMirror ops, float now)
        {
            if (GameManager.IsHeadless) return;
            if (ops == null || !ops.Known || !ops.State.Active) { known = false; return; }
            bool history = !known || faction != ops.State.Faction || epoch != ops.State.Epoch;
            if (history) for (int i = 0; i < last.Length; i++) last[i] = PadPhase.Idle;
            known = true; faction = ops.State.Faction; epoch = ops.State.Epoch;
            foreach (OpsSiteRow site in ops.State.Sites)
            {
                if (site.Slot >= last.Length) continue;
                bool fresh = !history && site.Phase == PadPhase.Ascent && last[site.Slot] != PadPhase.Ascent;
                last[site.Slot] = site.Phase;
                if (fresh && SupportTargeting.TryMapPoint(new GlobalPosition(site.X, 0f, site.Z), out Vector3 at))
                    SatelliteLaunchVisuals.Play(at, Mathf.Clamp(site.PhaseEnd - now, 1f, LaunchSeconds));
            }
        }
    }
}
