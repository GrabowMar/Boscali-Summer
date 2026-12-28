using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;

namespace BoscaliSummer.Core.Settings;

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

    public static float FromNormalized(float norm, float min, float max, float step)
    {
        if (max <= min) return min;
        float t = Clamp(norm, 0f, 1f);
        float raw = min + (max - min) * t;
        if (step > 0f)
            raw = min + (float)System.Math.Round((raw - min) / step, MidpointRounding.AwayFromZero) * step;
        return Clamp((float)System.Math.Round(raw, 4, MidpointRounding.AwayFromZero), min, max);
    }
}

/// <summary>
/// One titled block of host-controlled options: turns config entries into toggle, number and choice rows with limits, and
/// greys a row out with a reason.
/// </summary>
internal sealed class HostSettingsTable
{
    private readonly List<HostSettingView> rows = new List<HostSettingView>();
    private readonly List<Action> refreshers = new List<Action>();
    private readonly Dictionary<int, Action> toggles = new Dictionary<int, Action>();
    private readonly Dictionary<int, Action<int>> steps = new Dictionary<int, Action<int>>();
    private readonly Dictionary<int, Action<float>> setNorms = new Dictionary<int, Action<float>>();

    public HostSettingsTable(string section, HostSettingsPage page = HostSettingsPage.Settings)
    {
        Section = section ?? "";
        Page = page;
    }

    public string Section { get; }
    public HostSettingsPage Page { get; }
    public IReadOnlyList<HostSettingView> Rows => rows;

    public HostSettingsTable Toggle(
        int id, ConfigEntry<bool> entry, string label, string help, Func<string> unavailable = null)
    {
        HostSettingView row = Add(new HostSettingView(id, HostSettingKind.Toggle, label, help));
        toggles.Add(id, () =>
        {
            if (row.Interactive) entry.Value = !entry.Value;
        });
        refreshers.Add(() =>
        {
            Availability(row, unavailable);
            row.Value = entry.Value;
            row.ValueText = entry.Value ? "ON" : "OFF";
            row.CanDecrease = row.CanIncrease = row.Interactive;
        });
        return this;
    }

    public HostSettingsTable Number(
        int id, ConfigEntry<float> entry, string label, string help, float step,
        Func<float, string> format = null, Func<string> unavailable = null)
    {
        HostSettingView row = Add(new HostSettingView(id, HostSettingKind.Stepper, label, help));
        Range(entry, out float min, out float max);
        steps.Add(id, direction =>
        {
            if (row.Interactive) entry.Value = HostSettingMath.Step(entry.Value, direction, min, max, step);
        });
        setNorms.Add(id, norm =>
        {
            if (row.Interactive && max > min)
                entry.Value = HostSettingMath.FromNormalized(norm, min, max, step);
        });
        refreshers.Add(() =>
        {
            Availability(row, unavailable);
            row.ValueText = format != null ? format(entry.Value) : Default(entry.Value);
            row.Level01 = max > min ? (entry.Value - min) / (max - min) : 0f;
            row.CanDecrease = row.Interactive && entry.Value > min;
            row.CanIncrease = row.Interactive && entry.Value < max;
        });
        return this;
    }

    public HostSettingsTable Number(
        int id, ConfigEntry<int> entry, string label, string help, int step,
        Func<int, string> format = null, Func<string> unavailable = null)
    {
        HostSettingView row = Add(new HostSettingView(id, HostSettingKind.Stepper, label, help));
        Range(entry, out int min, out int max);
        steps.Add(id, direction =>
        {
            if (!row.Interactive) return;
            float next = HostSettingMath.Step(entry.Value, direction, min, max, step);
            entry.Value = (int)System.Math.Round(next, MidpointRounding.AwayFromZero);
        });
        setNorms.Add(id, norm =>
        {
            if (!row.Interactive || max <= min) return;
            float next = HostSettingMath.FromNormalized(norm, min, max, step);
            entry.Value = (int)System.Math.Round(next, MidpointRounding.AwayFromZero);
        });
        refreshers.Add(() =>
        {
            Availability(row, unavailable);
            row.ValueText = format != null ? format(entry.Value) : entry.Value.ToString(CultureInfo.InvariantCulture);
            row.Level01 = max > min ? (entry.Value - min) / (float)(max - min) : 0f;
            row.CanDecrease = row.Interactive && entry.Value > min;
            row.CanIncrease = row.Interactive && entry.Value < max;
        });
        return this;
    }

    public HostSettingsTable Choice<T>(
        int id, ConfigEntry<T> entry, string label, string help, Func<string> unavailable = null)
        where T : struct, Enum
    {
        HostSettingView row = Add(new HostSettingView(id, HostSettingKind.Stepper, label, help));
        T[] values = (T[])Enum.GetValues(typeof(T));
        string[] names = Enum.GetNames(typeof(T));
        steps.Add(id, direction =>
        {
            if (!row.Interactive || values.Length == 0) return;
            int index = Array.IndexOf(values, entry.Value);
            entry.Value = values[(index + direction + values.Length) % values.Length];
        });
        refreshers.Add(() =>
        {
            Availability(row, unavailable);
            int index = Array.IndexOf(values, entry.Value);
            if (index < 0) index = 0;
            row.ValueText = names.Length > index ? names[index].ToUpperInvariant() : "";
            row.CanDecrease = row.CanIncrease = row.Interactive && values.Length > 1;
        });
        return this;
    }

    public void Refresh()
    {
        for (int i = 0; i < refreshers.Count; i++) refreshers[i]();
    }

    public void Toggle(int id)
    {
        if (toggles.TryGetValue(id, out Action toggle)) toggle();
    }

    public void Step(int id, int direction)
    {
        if (steps.TryGetValue(id, out Action<int> step)) step(direction > 0 ? 1 : -1);
    }

    public void SetNormalized(int id, float norm)
    {
        if (setNorms.TryGetValue(id, out Action<float> setter)) setter(norm);
    }

    private HostSettingView Add(HostSettingView row)
    {
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Id == row.Id)
                throw new InvalidOperationException("Duplicate host setting id " + row.Id + " in " + Section + ".");
        rows.Add(row);
        return row;
    }

    private static void Availability(HostSettingView row, Func<string> unavailable)
    {
        string reason = unavailable != null ? unavailable() : null;
        row.Interactive = string.IsNullOrEmpty(reason);
        row.Reason = row.Interactive ? null : reason;
    }

    private static string Default(float value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void Range(ConfigEntry<float> entry, out float min, out float max)
    {
        if (entry.Description?.AcceptableValues is AcceptableValueRange<float> range)
        {
            min = range.MinValue;
            max = range.MaxValue;
            return;
        }
        min = entry.Value;
        max = entry.Value;
    }

    private static void Range(ConfigEntry<int> entry, out int min, out int max)
    {
        if (entry.Description?.AcceptableValues is AcceptableValueRange<int> range)
        {
            min = range.MinValue;
            max = range.MaxValue;
            return;
        }
        min = entry.Value;
        max = entry.Value;
    }
}

internal sealed class HostSettingsBoard
{
    private readonly List<HostSettingsTable> tables = new List<HostSettingsTable>();

    internal static HostSettingsBoard Live { get; private set; }
    internal HostSettingsBoard() => Live = this;

    public IReadOnlyList<HostSettingsTable> Tables => tables;

    public void Add(HostSettingsTable table)
    {
        if (table == null || tables.Contains(table)) return;
        tables.Add(table);
    }

    public void Remove(HostSettingsTable table)
    {
        if (table != null) tables.Remove(table);
    }
}
