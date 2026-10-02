using System;
using System.Collections;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class CountermeasureAccess
    {
        private static bool warned;

        public static bool TryFindRadarJammer(CountermeasureManager manager, out int index,
                                              out string reason)
        {
            index = -1;
            reason = null;
            try
            {
                IList stations = AircraftReadout.Stations(manager);
                if (stations == null)
                {
                    reason = "native countermeasure station list is unavailable";
                    if (manager != null && !warned)
                    {
                        warned = true;
                        WingLog.Logger.LogWarning(
                            "Countermeasure station access unavailable; panic ECM support is disabled.");
                    }
                    return false;
                }

                for (int i = 0; i < stations.Count; i++)
                {
                    if (!(AircraftReadout.FirstCountermeasure(stations[i]) is RadarJammer)) continue;
                    index = i;
                    return true;
                }

                return false;
            }
            catch (Exception e)
            {
                reason = e.GetType().Name + " - " + e.Message;
                return false;
            }
        }
    }
}
