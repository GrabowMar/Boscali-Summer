using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal static class ModularBaseState
{
    internal static readonly StateSlot<IModularBasePort> PortSlot =
        new StateSlot<IModularBasePort>("World.ModularBases");

    public static bool Available => PortSlot.Available;

    public static int Count
    {
        get
        {
            IModularBasePort port = PortSlot.Current;
            return port != null ? port.Count : 0;
        }
    }

    public static IReadOnlyList<ModularBaseView> Snapshot()
    {
        IModularBasePort port = PortSlot.Current;
        return port != null ? port.Snapshot() : Array.Empty<ModularBaseView>();
    }

    /// <summary>
    /// Returns the combined strategic advance slowdown (0..1) imposed on <paramref name="side"/>
    /// by standing hostile modular bases covering global position (<paramref name="x"/>, <paramref name="z"/>).
    /// </summary>
    public static float SectorSlowdownFactor(byte side, float x, float z)
    {
        IModularBasePort port = PortSlot.Current;
        return port != null ? port.SectorSlowdownFactor(side, x, z) : 0f;
    }

    public static void Bind(IModularBasePort port) => PortSlot.Bind(port);

    public static void Unbind() => PortSlot.Unbind();

    public static void ResetForScene()
    {
    }

    public static void ClearBindings() => PortSlot.Unbind();
}
