namespace BoscaliSummer.Core.Contracts
{
    internal interface ISetExtras
    {
        string ExtraTabLabel { get; }
        string ExtraTabTitle { get; }

        void BuildExtraPage(int page, NOAvionics.AvFlow flow, NOAvionics.AvConsole console);
    }
}
