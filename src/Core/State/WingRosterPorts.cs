namespace BoscaliSummer.Core.State;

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
