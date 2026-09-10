using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class CyberPerkAction : ISupportAction
    {
        private readonly SupportActionId package;

        public CyberPerkAction(SupportActionId package) => this.package = package;

        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                float bonus = package == SupportActionId.CyberSamNetDown ? PerkPower.SamNetDuration(1f, context.Host.Facts(context.Owner).HeldEnemyNodes) : 1f;
                if (!context.Host.StartCyberPerk(context.Owner, package, context.Target, context.Power, bonus)) return SupportResult.CapabilityUnavailable;
                try
                {
                    if (Domain.Cyber.CyberPackages.TryOfAction(package, out Domain.Cyber.PackageDef def))
                        Visuals.AreaFx.Jam(Visuals.AreaFx.At(context.Target), def.Radius * context.Power, def.Seconds * context.Power * bonus,
                            package == SupportActionId.CyberSamNetDown ? Visuals.AreaFx.SamTint : Visuals.AreaFx.BlindTint, context.Owner);
                }
                catch (Exception e) { context.Logger.LogDebug("[Support] Jam dome visual skipped: " + e.Message); }
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] CYBER perk failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
