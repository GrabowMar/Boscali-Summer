using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Thin Theater wrapper over <see cref="FactionSideMap"/> preserving internal War Spine &amp; SimHooks call sites.
/// </summary>
internal sealed class WarSideMap
{
    internal void Clear() => FactionSideMap.Reset();

    internal void Refresh() => FactionSideMap.Refresh();

    internal byte SideOf(FactionHQ hq) => FactionSideMap.SideOf(hq);
}
