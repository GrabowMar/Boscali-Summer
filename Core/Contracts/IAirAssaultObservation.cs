using System;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IAirAssaultObservation
    {
        bool Available { get; }
        event Action<int, float, float, int> Landed;
        bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ);
        bool IsRooftopAvailable(int shellId);
    }

    internal interface IAirAssaultOrders
    {
        bool CanRequestExfil { get; }

        void RequestExfil();
    }

    internal interface IOperationOutcomeSource
    {
        event Action<int, float> MoraleAwarded;
    }
}
