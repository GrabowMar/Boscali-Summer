namespace BoscaliSummer.Core.State;

internal interface ISupportFrontPort
{
    int PerkCount { get; }
    string PerkLabel(int index);
    bool PerkArmed(int index);
    int PerkCooldown(int index);
    bool PerkPress(int index);
}

internal interface ILandingZonePort
{
    bool HasLocal { get; }
    bool TryGetLocal(out GlobalPosition point);
    void SetLocal(GlobalPosition point);
    void ClearLocal();
    float ReachM(bool halo, float heightAboveZone);
}

internal interface ISa74ControlPort
{
    string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide);
    int ActiveLaunchCount { get; }
    int SiteCount { get; }
    string StatusSummary { get; }
    int AbortActive();
    void ClearAftermath();
}
