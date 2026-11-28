using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime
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
