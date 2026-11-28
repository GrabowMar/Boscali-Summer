using System;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ITerrainLandMask { bool TryGetIsLand(out Func<float, float, bool> isLand); }
}
