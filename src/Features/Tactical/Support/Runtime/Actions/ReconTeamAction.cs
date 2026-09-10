using System;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class ReconTeamAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                SupportResult result = context.Host.StartSofRecon(context.Owner, context.Target, context.Power);
                if (result == SupportResult.Accepted)
                    try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), SofService.PerkReconRadius * context.Power, 6f, Visuals.AreaFx.TeamTint, context.Owner); }
                    catch (Exception e) { context.Logger.LogDebug("[Support] Recon team visual skipped: " + e.Message); }
                return result;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] RECON TEAM failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
