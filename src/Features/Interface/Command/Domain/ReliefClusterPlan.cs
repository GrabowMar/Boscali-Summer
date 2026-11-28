namespace BoscaliSummer.Features.Command.Domain
{
    internal static class ReliefClusterPlan
    {
        internal const float BeatInterval = .25f;
        internal const float SettleDelay = .35f;
        internal const float MaxStale = 2f;

        internal enum Action { Recluster, Refresh }

        internal static Action Decide(bool rosterChanged, bool viewChanged,
            float now, float nextBeat, float lastRecluster, out float beat)
        {
            beat = nextBeat;
            if (rosterChanged) return Action.Recluster;
            if (viewChanged)
            {
                if (now - lastRecluster >= MaxStale) return Action.Recluster;
                beat = now + SettleDelay;
                return Action.Refresh;
            }
            if (now >= nextBeat) return Action.Recluster;
            return Action.Refresh;
        }
    }
}
