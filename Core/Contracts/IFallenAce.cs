namespace BoscaliSummer.Core.Contracts
{
    internal interface IFallenAce
    {
        bool Alive { get; }
        string Summon();
        string Dismiss();
    }
}
