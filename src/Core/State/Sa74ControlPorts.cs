namespace BoscaliSummer.Core.State;

/// <summary>
/// Contract for firing the SA-74N ICBM at a point with chosen trajectory, burst height and yield, aborting missiles in
/// flight and clearing the aftermath.
/// </summary>
internal interface ISa74ControlPort
{
    string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide);
    int ActiveLaunchCount { get; }
    int SiteCount { get; }
    string StatusSummary { get; }
    int AbortActive();
    void ClearAftermath();
}
