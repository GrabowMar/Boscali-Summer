using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class UnlaseAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            if (context.Owner == null) return SupportResult.CapabilityUnavailable;
            try
            {
                Vector3 centre = context.Target.ToLocalPosition();
                var units = new List<Unit>(JtacResolve.MaxCandidates);
                var candidates = new List<MarkCandidate>(JtacResolve.MaxCandidates);
                MarkAction.Collect(context.Owner, centre, JtacResolve.MarkRadius, units, candidates);
                int found = JtacResolve.SelectNearest(candidates, centre.x, centre.z, JtacResolve.MarkRadius);
                if (found < 0) return SupportResult.NoMarkTarget;
                Unit unit = units[found];
                if (context.Owner.IsTargetLased(unit))
                {
                    context.Owner.UpdateLasedState(unit, false);
                    context.Host.ReportContacts(context.RequestId, 1);
                    context.Logger.LogInfo("[Support] JTAC unlase: " + unit.UniqueName + " dark.");
                }
                else
                {
                    context.Host.ReportContacts(context.RequestId, 0);
                }
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] JTAC unlase failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
