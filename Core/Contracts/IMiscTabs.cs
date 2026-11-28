namespace BoscaliSummer.Core.Contracts
{
    internal interface IMiscTabs
    {
        int Count { get; }
        NOAvionics.AvIcon Icon(int tab);
        string Label(int tab);
        string Title(int tab);
        string Help(int tab);

        void Build(int tab, int page, NOAvionics.AvFlow flow, NOAvionics.AvConsole console);
    }
}
