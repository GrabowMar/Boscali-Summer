namespace BoscaliSummer.Core.Contracts
{
    internal interface IWingOrders
    {
        int Members { get; }

        string Shape { get; }
        void FormUp();
        void Engage();
        void BreakOff();
        void ClearMySix();
        void BogeyDope();
        void EscortMe();
        void ReturnToBase();

        int ShapeCount { get; }

        string ShapeLabel(int index);

        string ShapeFamily(int index);
        bool ShapeActive(int index);

        void SelectShape(int index);
    }
}
