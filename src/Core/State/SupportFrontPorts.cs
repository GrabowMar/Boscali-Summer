namespace BoscaliSummer.Core.State;

internal interface ISupportFrontPort
{
    int PerkCount { get; }
    string PerkLabel(int index);
    bool PerkArmed(int index);
    int PerkCooldown(int index);
    bool PerkPress(int index);
}
