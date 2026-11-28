namespace BoscaliSummer.Core.Contracts
{
    internal interface ICommsPlot
    {
        bool On { get; }

        NOAvionics.AvPart[] Build(NOAvionics.AvFlow page);

        void Refresh();

        bool ShowOnMap { get; set; }
    }
}
