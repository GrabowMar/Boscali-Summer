using System;
using UnityEngine;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class RadarJammerPulser
    {
        private const float PulseSeconds = 0.075f;

        private const float ResolveSeconds = 5f;

        private int index = -1;
        private bool resolved;
        private bool errorReported;
        private float nextPulse;
        private float nextResolve;

        public bool HasJammer(Aircraft aircraft)
        {
            Resolve(aircraft);
            return index >= 0;
        }

        public bool Pulse(Aircraft aircraft)
        {
            CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
            if (manager == null) return false;

            Resolve(aircraft);
            if (index < 0 || index > byte.MaxValue) return false;
            if (Time.timeSinceLevelLoad < nextPulse) return false;
            nextPulse = Time.timeSinceLevelLoad + PulseSeconds;

            byte previous = manager.activeIndex;
            try
            {
                manager.activeIndex = (byte)index;
                manager.DeployCountermeasure(aircraft);
                return true;
            }
            catch (Exception e)
            {
                Report(aircraft, "Could not activate ECM on ",
                       e.GetType().Name + " - " + e.Message);
                return false;
            }
            finally
            {
                manager.activeIndex = previous;
            }
        }

        private void Resolve(Aircraft aircraft)
        {
            CountermeasureManager manager = aircraft != null ? aircraft.countermeasureManager : null;
            if (manager == null) return;

            if (resolved && Time.timeSinceLevelLoad < nextResolve) return;

            resolved = true;
            nextResolve = Time.timeSinceLevelLoad + ResolveSeconds;
            index = -1;

            if (!CountermeasureAccess.TryFindRadarJammer(manager, out index, out string reason) &&
                !string.IsNullOrEmpty(reason))
            {
                Report(aircraft, "Could not inspect ECM on ", reason);
            }
        }

        private void Report(Aircraft aircraft, string prefix, string detail)
        {
            if (errorReported) return;
            errorReported = true;
            string name = aircraft != null ? aircraft.unitName : "(unknown)";
            WingLog.Logger.LogWarning("[ECM] " + prefix + name + ": " + detail);
        }
    }
}
