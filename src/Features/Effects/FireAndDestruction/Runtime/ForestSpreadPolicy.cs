using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.FireAndDestruction.Runtime
{
    internal static class ForestSpreadPolicy
    {
        internal const float EdgeSampleRadius = 12f;

        internal const float CrossingSampleRadius = 14f;

        internal static bool HasCrossingFuel(ForestIndex index, FireFrontCell cell, int edge)
        {
            FireFrontCell.Point a = cell.Vertices[edge];
            FireFrontCell.Point b = cell.Vertices[(edge + 1) % cell.Count];
            FireFrontCell.Point other = FireFrontCell.Seed(
                (int)(cell.Neighbours[edge] >> 32), (int)cell.Neighbours[edge]);
            float midX = cell.Center.X + (a.X + b.X) * 0.5f;
            float midZ = cell.Center.Z + (a.Z + b.Z) * 0.5f;

            bool edgeFuel = false;
            for (int sample = 1; sample <= 3 && !edgeFuel; sample++)
            {
                float t = sample * 0.25f;
                edgeFuel = index.ContainsWithin(
                    cell.Center.X + a.X + (b.X - a.X) * t,
                    cell.Center.Z + a.Z + (b.Z - a.Z) * t,
                    EdgeSampleRadius);
            }
            if (!edgeFuel) return false;

            if (!index.ContainsWithin((midX + other.X) * 0.5f, (midZ + other.Z) * 0.5f,
                    CrossingSampleRadius))
                return false;
            return index.Contains(other.X, other.Z);
        }
    }
}
