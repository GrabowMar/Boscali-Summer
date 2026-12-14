using System;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.State;

internal static class CommsState
{
    public static Func<bool> BoxSelectionBlocked;
    public static bool BlocksBoxSelection => BoxSelectionBlocked != null && BoxSelectionBlocked();

    internal static class PlotScreen
    {
        private static Func<bool> on;
        private static Func<AvFlow, AvPart[]> build;
        private static Action refresh;
        private static Func<bool> getShowOnMap;
        private static Action<bool> setShowOnMap;

        public static bool Available => build != null;
        public static bool On => on != null && on();
        public static AvPart[] Build(AvFlow page) => build != null ? build(page) : Array.Empty<AvPart>();
        public static void Refresh() => refresh?.Invoke();

        public static bool ShowOnMap
        {
            get => getShowOnMap != null && getShowOnMap();
            set => setShowOnMap?.Invoke(value);
        }

        public static void Bind(
            Func<bool> isOn,
            Func<AvFlow, AvPart[]> onBuild,
            Action onRefresh,
            Func<bool> onGetShowOnMap,
            Action<bool> onSetShowOnMap)
        {
            on = isOn;
            build = onBuild;
            refresh = onRefresh;
            getShowOnMap = onGetShowOnMap;
            setShowOnMap = onSetShowOnMap;
        }

        public static void Unbind()
        {
            on = null;
            build = null;
            refresh = null;
            getShowOnMap = null;
            setShowOnMap = null;
        }
    }

    internal static class QuickCalls
    {
        private static Func<bool> canCall;
        private static Func<int> callCount;
        private static Func<int, string> callLabel;
        private static Action<int> call;

        public static bool Available => callCount != null;
        public static bool CanCall => canCall != null && canCall();
        public static int CallCount => callCount != null ? callCount() : 0;
        public static string CallLabel(int index) => callLabel != null ? callLabel(index) : string.Empty;
        public static void Call(int index) => call?.Invoke(index);

        public static void Bind(Func<bool> onCanCall, Func<int> onCallCount, Func<int, string> onCallLabel, Action<int> onCall)
        {
            canCall = onCanCall;
            callCount = onCallCount;
            callLabel = onCallLabel;
            call = onCall;
        }

        public static void Unbind()
        {
            canCall = null;
            callCount = null;
            callLabel = null;
            call = null;
        }
    }

    internal static class Pings
    {
        private static Func<bool> canPing;
        private static Action<string, float, float, float> sendWorldPing;

        public static bool Available => sendWorldPing != null;
        public static bool CanPing => canPing != null && canPing();

        public static void SendWorldPing(string code, float gx, float gy, float gz) =>
            sendWorldPing?.Invoke(code, gx, gy, gz);

        public static void Bind(Func<bool> onCanPing, Action<string, float, float, float> onSendWorldPing)
        {
            canPing = onCanPing;
            sendWorldPing = onSendWorldPing;
        }

        public static void Unbind()
        {
            canPing = null;
            sendWorldPing = null;
        }
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        BoxSelectionBlocked = null;
        PlotScreen.Unbind();
        QuickCalls.Unbind();
        Pings.Unbind();
    }
}
