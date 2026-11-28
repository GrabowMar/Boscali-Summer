using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Modules.Command.Domain;
using BoscaliSummer.Modules.Command.Presentation.MapUi;

namespace BoscaliSummer.Modules.Command.Runtime
{
    internal sealed class TerrainLandMask : ITerrainLandMask
    {
        public bool TryGetIsLand(out Func<float, float, bool> isLand)
        {
            isLand = MfdTerrainRelief.TryGetHeightField(out TerrainHeightField terrain) ? terrain.IsLand : null;
            return isLand != null;
        }
    }
}
