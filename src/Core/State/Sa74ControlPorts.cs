namespace BoscaliSummer.Core.State;

internal interface ISa74ControlPort
{
    string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide);
    int ActiveLaunchCount { get; }
    int SiteCount { get; }
    string StatusSummary { get; }
    int AbortActive();
    void ClearAftermath();
}
