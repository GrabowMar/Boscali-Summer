namespace BoscaliSummer.Core.State;

/// <summary>
/// Contract through which radio chatter offers the best ready OPS mission on the player's selected target: its label,
/// whether it is armed, and a press to arm, then call it.
/// </summary>
internal interface ISupportFrontPort
{
    int PerkCount { get; }
    string PerkLabel(int index);
    bool PerkArmed(int index);
    int PerkCooldown(int index);
    bool PerkPress(int index);
}
