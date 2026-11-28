using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class SatelliteCameraAction : ISupportAction
    {
        public SupportResult Execute(in SupportContext context)
        {
            try
            {
                if (context.SpaceTask == null || !context.SpaceTask.CanLaunch) return SupportResult.BirdNotReady;
                float radius = PerkPower.SatCameraRadius(context.Settings.OpticalSceneRadius.Value * context.Power, context.Host.BirdsCovering(context.Owner, context.Target));
                int contacts = context.Host.OpenOpticalWindow(context.Owner, context.Target, radius, out SupportResult refusal);
                if (contacts < 0) return refusal == SupportResult.Accepted ? SupportResult.SpawnFailed : refusal;
                context.Host.ReportContacts(context.RequestId, contacts);
                try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), radius, 6f, Visuals.AreaFx.OpticalTint, context.Owner); }
                catch (Exception e) { context.Logger.LogDebug("[Support] Optical sweep visual skipped: " + e.Message); }
                return SupportResult.Accepted;
            }
            catch (Exception e)
            {
                context.Logger.LogWarning("[Support] Optical camera task failed: " + e.Message);
                return SupportResult.SpawnFailed;
            }
        }
    }
}
