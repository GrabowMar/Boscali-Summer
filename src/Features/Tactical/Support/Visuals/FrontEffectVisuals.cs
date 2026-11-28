using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal static class FrontEffectVisuals
    {
        private const float LaunchSeconds = 16f;
        private static readonly SatelliteLaunchTracker launches = new SatelliteLaunchTracker();

        public static void Reset() => launches.Reset();

        public static void Tick(FrontMirror mirror, OpsMirror ops, float now)
        {
            if (GameManager.IsHeadless) return;

            OpsSiteRow? pad = null;
            if (mirror != null && mirror.Known && ops != null && ops.Known && ops.State.Active &&
                ops.State.Faction == mirror.State.Faction && ops.State.Epoch == mirror.State.Epoch)
                foreach (OpsSiteRow candidate in ops.State.Sites)
                    if (candidate.State == SiteState.Up && (!pad.HasValue || candidate.Slot < pad.Value.Slot)) pad = candidate;
            byte fresh = launches.Observe(mirror, now, pad.HasValue);
            if (fresh == 0 || !pad.HasValue ||
                !SupportTargeting.TryMapPoint(new GlobalPosition(pad.Value.X, 0f, pad.Value.Z), out Vector3 site)) return;
            for (int kind = 0; kind < 3; kind++)
                if ((fresh & (1 << kind)) != 0) SatelliteLaunchVisuals.Play(site, LaunchSeconds);
        }
    }
}
