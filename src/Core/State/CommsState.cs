using System;

namespace BoscaliSummer.Core.State;

/// <summary>
/// Access to team communication for other features: the plot screen, quick calls and world pings, and whether comms input
/// blocks box selection on the map.
/// </summary>
internal static class CommsState
{
    internal static readonly StateSlot<ICommsPlotScreenPort> PlotScreenSlot = new StateSlot<ICommsPlotScreenPort>("Comms.PlotScreen");
    internal static readonly StateSlot<ICommsQuickCallsPort> QuickCallsSlot = new StateSlot<ICommsQuickCallsPort>("Comms.QuickCalls");
    internal static readonly StateSlot<ICommsPingsPort> PingsSlot = new StateSlot<ICommsPingsPort>("Comms.Pings");

    public static Func<bool> BoxSelectionBlocked;
    public static bool BlocksBoxSelection => BoxSelectionBlocked != null && BoxSelectionBlocked();

    internal static class PlotScreen
    {
        public static bool Available => PlotScreenSlot.Available;
        public static bool On { get { ICommsPlotScreenPort p = PlotScreenSlot.Current; return p != null && p.On; } }

        public static bool ShowOnMap
        {
            get { ICommsPlotScreenPort p = PlotScreenSlot.Current; return p != null && p.ShowOnMap; }
            set { ICommsPlotScreenPort p = PlotScreenSlot.Current; if (p != null) p.ShowOnMap = value; }
        }

        public static void Bind(ICommsPlotScreenPort port) => PlotScreenSlot.Bind(port);
        public static void Unbind() => PlotScreenSlot.Unbind();
    }

    internal static class QuickCalls
    {
        public static bool Available => QuickCallsSlot.Available;
        public static bool CanCall { get { ICommsQuickCallsPort p = QuickCallsSlot.Current; return p != null && p.CanCall; } }
        public static int CallCount { get { ICommsQuickCallsPort p = QuickCallsSlot.Current; return p != null ? p.CallCount : 0; } }
        public static string CallLabel(int index) { ICommsQuickCallsPort p = QuickCallsSlot.Current; return p != null ? p.CallLabel(index) : string.Empty; }
        public static void Call(int index) { ICommsQuickCallsPort p = QuickCallsSlot.Current; if (p != null) p.Call(index); }

        public static void Bind(ICommsQuickCallsPort port) => QuickCallsSlot.Bind(port);
        public static void Unbind() => QuickCallsSlot.Unbind();
    }

    internal static class Pings
    {
        public static bool Available => PingsSlot.Available;
        public static bool CanPing { get { ICommsPingsPort p = PingsSlot.Current; return p != null && p.CanPing; } }

        public static void SendWorldPing(string code, float gx, float gy, float gz)
        {
            ICommsPingsPort p = PingsSlot.Current;
            if (p != null) p.SendWorldPing(code, gx, gy, gz);
        }

        public static void Bind(ICommsPingsPort port) => PingsSlot.Bind(port);
        public static void Unbind() => PingsSlot.Unbind();
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        BoxSelectionBlocked = null;
        PlotScreenSlot.Unbind();
        QuickCallsSlot.Unbind();
        PingsSlot.Unbind();
    }
}
