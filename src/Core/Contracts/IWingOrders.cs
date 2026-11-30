namespace BoscaliSummer.Core.Contracts
{
    internal interface IWingOrders
    {
        int Members { get; }

        // True when the aircraft flies in the player's wing.
        bool IsMember(Aircraft aircraft);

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
