namespace BoscaliSummer.Core.Contracts
{
    internal interface IMiscTabs
    {
        int Count { get; }
        BoscaliSummer.Ui.Pure.AvIcon Icon(int tab);
        string Label(int tab);
        string Title(int tab);
        string Help(int tab);

        void Build(int tab, int page, BoscaliSummer.Ui.Fui.AvFlow flow, BoscaliSummer.Ui.Fui.AvConsole console);
    }
}
