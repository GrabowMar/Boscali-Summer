using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class FortifyAction : ISupportAction
    {
        private const float MinimumZoneRadius = 650f;

        internal static bool Available() => ModuleServices.TryGet(out IZoneFortificationService _);

        public SupportResult Execute(in SupportContext context)
        {
            if (!ModuleServices.TryGet(out IZoneFortificationService fortifications)) return SupportResult.CapabilityUnavailable;

            Vector3 target = context.Target.ToLocalPosition();
            int shells = 1;
            Airbase zone = SupportTargeting.NearestOwnedAirbase(context.Player, target, out float distance);
            if (zone != null && distance <= Mathf.Max(zone.GetRadius() * 1.5f, MinimumZoneRadius))
                return fortifications.TryFortify(zone, context.Owner, context.Player, shells)
                    ? SupportResult.Accepted
                    : SupportResult.SpawnFailed;

            return SupportResult.InvalidTarget;
        }
    }
}
