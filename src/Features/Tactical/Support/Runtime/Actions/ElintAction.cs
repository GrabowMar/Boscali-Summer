using System;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class ElintAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                int contacts = ReconAction.Reveal(context.Owner, context.Target,
                    context.Settings.ElintRadius.Value * context.Power, context.Logger, RevealFilter.Emitters);
                context.Host.ReportContacts(context.RequestId, contacts);
                try { Visuals.AreaFx.Pulse(Visuals.AreaFx.At(context.Target), context.Settings.ElintRadius.Value * context.Power, context.Owner); }
                catch (Exception e) { context.Logger.LogDebug("[Support] ELINT pulse visual skipped: " + e.Message); }
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] ELINT sweep failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
