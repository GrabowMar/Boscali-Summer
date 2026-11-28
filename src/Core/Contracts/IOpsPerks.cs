using BoscaliSummer.Core.Contracts.Scope;
namespace BoscaliSummer.Core.Contracts
{
    internal interface IOpsPerks
    {
        const int MaxPerks = 8;

        int PerkCount { get; }
        string PerkLabel(int index);

        string PerkNote(int index);
        bool PerkArmed(int index);

        string PerkFront(int index);

        int PerkCooldown(int index);
        void PerkPress(int index);
    }
}
