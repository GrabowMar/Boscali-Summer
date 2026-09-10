using System;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class RaidAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                SupportResult result = context.Host.StartDirectAction(context.Player, context.Target, context.Power);
                if (result == SupportResult.Accepted)
                    try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), Domain.Sof.DirectAction.Reach, 6f, Visuals.AreaFx.TeamTint, context.Owner); }
                    catch (Exception e) { context.Logger.LogDebug("[Support] Direct action visual skipped: " + e.Message); }
                return result;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] DIRECT ACTION failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
