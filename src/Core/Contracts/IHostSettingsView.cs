using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal enum HostSettingsPage
    {
        Settings,

        Effects
    }

    internal enum HostSettingKind
    {
        Toggle,
        Stepper
    }

    internal sealed class HostSettingView
    {
        public HostSettingView(int id, HostSettingKind kind, string label, string help)
        {
            Id = id;
            Kind = kind;
            Label = label ?? "";
            Help = help ?? "";
        }

        public int Id { get; }
        public HostSettingKind Kind { get; }
        public string Label { get; }
        public string Help { get; }

        public bool Value { get; set; }

        public string ValueText { get; set; }

        public float Level01 { get; set; } = -1f;

        public bool CanDecrease { get; set; }
        public bool CanIncrease { get; set; }

        public bool Interactive { get; set; } = true;

        public string Reason { get; set; }
    }

    internal interface IHostSettingsView
    {
        string Section { get; }
        HostSettingsPage Page { get; }
        IReadOnlyList<HostSettingView> Rows { get; }

        void Refresh();

        void Toggle(int id);

        void Step(int id, int direction);
    }

    internal static class HostSettingMath
    {
        public static float Step(float value, int direction, float min, float max, float step)
        {
            if (step <= 0f || direction == 0) return Clamp(value, min, max);

            float next = value + (direction > 0 ? step : -step);
            if (float.IsNaN(next) || float.IsInfinity(next)) next = direction > 0 ? max : min;
            return Clamp(next, min, max);
        }

        public static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value)) return min;
            return value < min ? min : value > max ? max : value;
        }
    }
}
