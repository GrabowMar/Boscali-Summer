namespace BoscaliSummer.Core.Contracts
{
    internal interface ICameraTargetService
    {
        bool Available { get; }
        bool HasMark { get; }
        bool CanCapture { get; }
        bool CanCallAtMark { get; }
        string ArmedActionName { get; }
        ObservationPoint Mark { get; }
        float AgeSeconds { get; }
        bool Capture();
        bool CallAtMark();
        void Clear();
    }
}
