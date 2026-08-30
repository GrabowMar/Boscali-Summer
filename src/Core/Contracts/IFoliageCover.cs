namespace BoscaliSummer.Core.Contracts
{
    internal interface IFoliageCover
    {
        bool Ready { get; }
        bool Contains(float x, float z);
    }
}
