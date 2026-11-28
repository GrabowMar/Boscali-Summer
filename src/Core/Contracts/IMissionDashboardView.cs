namespace BoscaliSummer.Core.Contracts
{
    internal interface IMissionDashboardView
    {
        bool TryRead(out MissionDashboardStatus status);
    }

    internal struct MissionDashboardStatus
    {
        public string Name, Phase, Objective, Route, Detail;
        public bool Ready, HasScores, HasTimer;
        public float RemainingSeconds;
        public int Score0, Score1;
    }
}
