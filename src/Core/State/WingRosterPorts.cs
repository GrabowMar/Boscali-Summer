namespace BoscaliSummer.Core.State;

/// <summary>
/// Contract for the less common wingman orders: call or launch a wingman, buddy attack, scout ahead, orbit, spacing, rescue
/// and recall to the bay.
/// </summary>
internal interface IWingExtendedOrdersPort
{
    bool CanCallWingman { get; }
    void CallWingman();
    string LaunchFieldName { get; }
    void NextLaunchField();
    bool HasParkedWing { get; }
    void LaunchParked();
    void EngageMyTarget();
    bool HasSecondElement { get; }
    void BuddyAttack();
    void ScoutAhead();
    void OrbitHere();
    string SpacingLabel { get; }
    void CycleSpacing();
    void RefitWing();
    bool RescueAvailable { get; }
    void OrderRescue();
    bool CanRecallToBay { get; }
    string RecallToBayBlock { get; }
    void RecallToBay();
}
