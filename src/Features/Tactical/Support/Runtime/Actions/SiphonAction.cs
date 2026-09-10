using System;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class SiphonAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                SupportResult result = context.Host.StartSiphon(context.Owner, context.Power, out int taken);
                if (result != SupportResult.Accepted) return result;
                context.Host.ReportContacts(context.RequestId, taken);
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] SIPHON failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
