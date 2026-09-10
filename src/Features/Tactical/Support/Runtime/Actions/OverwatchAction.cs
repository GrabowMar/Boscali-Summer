using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class OverwatchAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                float radius = PerkPower.OverwatchRadius(context.Power);
                SupportResult result = context.Host.StartOverwatch(context.Owner, context.Target, radius, PerkPower.OverwatchUnits(context.Power),
                    PerkPower.OverwatchSeconds(context.Power), out int followed);
                if (result != SupportResult.Accepted) return result;
                context.Host.ReportContacts(context.RequestId, followed);
                try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), radius, 6f, Visuals.AreaFx.ReconTint, context.Owner); }
                catch (Exception e) { context.Logger.LogDebug("[Support] Overwatch sweep visual skipped: " + e.Message); }
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] OVERWATCH failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
