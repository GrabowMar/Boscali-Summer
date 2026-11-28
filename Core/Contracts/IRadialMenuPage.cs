namespace BoscaliSummer.Core.Contracts
{
    internal interface IRadialMenuPage
    {
        int EntryCount { get; }

        string EntryLabel(int index);

        bool EntryAllowed(int index);

        void InvokeEntry(int index);
    }
}
