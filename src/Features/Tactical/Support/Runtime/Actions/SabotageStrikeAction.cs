using System;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class SabotageStrikeAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                var before = new System.Collections.Generic.List<Unit>(4);
                Visuals.StagedBlastFx.DownAnchors(context.Owner, context.Target, before);
                SupportResult result = context.Host.StartSofSabotage(context.Owner, context.Target, context.Power, out bool succeeded);
                if (result == SupportResult.Accepted) context.Host.ReportContacts(context.RequestId, succeeded ? 1 : 0);
                if (result == SupportResult.Accepted && succeeded)
                    try { Visuals.StagedBlastFx.PlayOnNewlyDown(context.Owner, context.Target, before); }
                    catch (Exception e) { context.Logger.LogDebug("[Support] Sabotage visual skipped: " + e.Message); }
                return result;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] SABOTAGE STRIKE failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
