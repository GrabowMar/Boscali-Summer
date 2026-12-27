using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal interface IMapProjectionPort
{
    bool IsActive { get; }
    int Revision { get; }
    bool TryProject(float worldX, float worldZ, out float mapX, out float mapY);
    bool Focus(float worldX, float worldZ);
    bool TryGetIsLand(out Func<float, float, bool> isLand);
}

internal interface ITacticalLogPort
{
    void Radio(string text);
    IReadOnlyList<TacticalLogEntry> Entries { get; }
}
