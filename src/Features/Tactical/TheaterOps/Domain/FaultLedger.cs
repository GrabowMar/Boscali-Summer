using System;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal sealed class FaultLedger
    {
        internal const int UnhealthyAt = 3;
        internal const float LogGapSeconds = 60f;
        private float lastLogAt;
        private bool logged;

        internal int Faults { get; private set; }
        internal bool Healthy => Faults < UnhealthyAt;

        internal float NextDelay(float reviewSeconds) => reviewSeconds * Math.Clamp(Faults, 1, 4);

        internal void Ok() { Faults = 0; }

        internal void Fail(float now, out bool logIt)
        {
            if (Faults < int.MaxValue) Faults++;
            bool finite = !float.IsNaN(now) && !float.IsInfinity(now);
            logIt = !logged || finite && (now < lastLogAt || now - lastLogAt >= LogGapSeconds);
            if (!logIt) return;
            logged = true;
            if (finite) lastLogAt = now;
        }
    }

    internal static class Guard
    {
        internal static bool Run(FaultLedger ledger, float now, Action body, Action<string> log, string where)
        {
            if (body == null) return true;
            try
            {
                body();
                if (ledger != null) ledger.Ok();
                return true;
            }
            catch (Exception error)
            {
                bool logIt = true;
                if (ledger != null) ledger.Fail(now, out logIt);
                if (logIt && log != null)
                {
                    try { log("[TheaterOps] " + where + " staff fault: " + error.Message + " (" + (ledger != null ? ledger.Faults : 1) + ")"); }
                    catch (Exception) {  }
                }
                return false;
            }
        }
    }
}
