namespace BoscaliSummer.Core.State;

internal static class UnitCockpitState
{
    internal static readonly StateSlot<IUnitCockpitPort> CockpitSlot = new StateSlot<IUnitCockpitPort>("Aircraft.UnitCockpit");

    public static bool Has(Unit unit)
    {
        IUnitCockpitPort port = CockpitSlot.Current;
        return port != null && unit != null && port.Has(unit);
    }

    public static UnitCockpit Open(Unit unit)
    {
        IUnitCockpitPort port = CockpitSlot.Current;
        return port != null && unit != null ? port.Open(unit) : null;
    }

    public static void Close(UnitCockpit cockpit)
    {
        IUnitCockpitPort port = CockpitSlot.Current;
        if (port != null && cockpit != null) port.Close(cockpit);
    }

    // An open interior belongs to the view that opened it, which closes it before the scene goes.
    public static void ResetForScene() { }

    public static void ClearBindings() => CockpitSlot.Unbind();
}
