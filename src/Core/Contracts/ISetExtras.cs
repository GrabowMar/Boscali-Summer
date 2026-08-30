namespace BoscaliSummer.Core.Contracts
{
    internal interface ISetExtras
    {
        string ExtraTabLabel { get; }
        string ExtraTabTitle { get; }

        void BuildExtraPage(int page, BoscaliSummer.Ui.Fui.AvFlow flow, BoscaliSummer.Ui.Fui.AvConsole console);
    }
}
