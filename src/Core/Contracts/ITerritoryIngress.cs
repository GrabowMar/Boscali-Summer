using BoscaliSummer.Core.Territory;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ITerritoryIngress
    {
        TacticalSectorGrid Read(FactionHQ hq);

        bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z);

        bool TryGetHoldStrength(int factionId, float x, float z, out float hold);

        int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure);
    }

    internal readonly struct FrontlineTracePoint
    {
        public readonly float X, Z;
        public FrontlineTracePoint(float x, float z) { X = x; Z = z; }
    }

    internal static class FrontlineTraceLimits
    {
        public const int MaximumTraces = 64;
        public const int MaximumPoints = 4096 + MaximumTraces;
    }
}
