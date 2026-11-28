namespace BoscaliSummer.Core.Contracts
{
    internal interface ICommsPlot
    {
        bool On { get; }

        BoscaliSummer.Ui.Fui.AvPart[] Build(BoscaliSummer.Ui.Fui.AvFlow page);

        void Refresh();

        bool ShowOnMap { get; set; }
    }
}
