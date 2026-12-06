using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal static class LandingZones
{
    private static readonly Dictionary<Unit, GlobalPosition> ByLauncher = new Dictionary<Unit, GlobalPosition>();
    private static readonly List<Unit> Stale = new List<Unit>();

    public static bool TryGet(Unit launcher, out GlobalPosition point)
    {
        point = default;
        if (launcher == null || !ByLauncher.TryGetValue(launcher, out point)) return false;
        if (!launcher.disabled) return true;
        ByLauncher.Remove(launcher);
        return false;
    }

    public static void Order(Unit launcher, GlobalPosition? point)
    {
        if (launcher == null) return;
        Stale.Clear();
        foreach (KeyValuePair<Unit, GlobalPosition> pair in ByLauncher)
            if (pair.Key == null || pair.Key.disabled) Stale.Add(pair.Key);
        for (int i = 0; i < Stale.Count; i++) ByLauncher.Remove(Stale[i]);
        if (point.HasValue) ByLauncher[launcher] = point.Value;
        else ByLauncher.Remove(launcher);
    }

    public static void Clear() => ByLauncher.Clear();
}

internal static class LandingZoneState
{
    public delegate bool LocalReader(out GlobalPosition point);

    private static Func<bool> hasLocal;
    private static LocalReader tryGetLocal;
    private static Action<GlobalPosition> setLocal;
    private static Action clearLocal;
    private static Func<bool, float, float> reachM;

    public static bool Available => tryGetLocal != null;
    public static bool HasLocal => hasLocal != null && hasLocal();

    public static bool TryGetLocal(out GlobalPosition point)
    {
        if (tryGetLocal != null) return tryGetLocal(out point);
        point = default;
        return false;
    }

    public static void SetLocal(GlobalPosition point) => setLocal?.Invoke(point);
    public static void ClearLocal() => clearLocal?.Invoke();
    public static float ReachM(bool halo, float heightAboveZone) => reachM != null ? reachM(halo, heightAboveZone) : 0f;

    public static void Bind(
        Func<bool> onHasLocal,
        LocalReader onTryGetLocal,
        Action<GlobalPosition> onSetLocal,
        Action onClearLocal,
        Func<bool, float, float> onReachM)
    {
        hasLocal = onHasLocal;
        tryGetLocal = onTryGetLocal;
        setLocal = onSetLocal;
        clearLocal = onClearLocal;
        reachM = onReachM;
    }

    public static void Unbind()
    {
        hasLocal = null;
        tryGetLocal = null;
        setLocal = null;
        clearLocal = null;
        reachM = null;
    }

    public static void ResetForScene()
    {
        LandingZones.Clear();
    }

    public static void ClearBindings() => Unbind();
}
