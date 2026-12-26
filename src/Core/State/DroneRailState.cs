namespace BoscaliSummer.Core.State;

/// <summary>The DLV-2 drone launcher, for whoever drives one: Aircraft owns it, the unit radial calls it.</summary>
internal static class DroneRailState
{
    internal interface IHandler
    {
        bool IsLauncher(Unit unit);
        /// <summary>READY, or why it will not launch right now.</summary>
        string LaunchWord(Unit unit);
        /// <summary>What lies in the box and how many are left.</summary>
        string LoadWord(Unit unit);
        void Launch(Unit unit);
        void NextLoad(Unit unit);
    }

    private static IHandler handler;

    /// <summary>The local player looks out of a drone on its rails; the spectator bars stay away.</summary>
    public static bool Riding { get; set; }

    public static void Bind(IHandler service) => handler = service;

    public static void Unbind()
    {
        handler = null;
        Riding = false;
    }

    public static void ResetForScene() => Riding = false;

    public static void ClearBindings() => Unbind();

    public static bool IsLauncher(Unit unit) => handler != null && unit != null && handler.IsLauncher(unit);

    public static string LaunchWord(Unit unit) => handler != null && unit != null ? handler.LaunchWord(unit) : string.Empty;

    public static string LoadWord(Unit unit) => handler != null && unit != null ? handler.LoadWord(unit) : string.Empty;

    public static void Launch(Unit unit)
    {
        if (handler != null && unit != null) handler.Launch(unit);
    }

    public static void NextLoad(Unit unit)
    {
        if (handler != null && unit != null) handler.NextLoad(unit);
    }
}
