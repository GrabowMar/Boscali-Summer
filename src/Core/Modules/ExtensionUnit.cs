using System;
using UnityEngine;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Declarative vertical slice inside a <see cref="BoscaliExtension"/> with its own idempotent settings setup,
/// enablement gate, Harmony patch declarations, and install hook.
/// </summary>
internal abstract class ExtensionUnit
{
    private bool settingsConfigured;

    public abstract string UnitId { get; }
    public virtual bool ClientOnly => false;
    public virtual string[] DependsOnUnits => Array.Empty<string>();
    public virtual Type[] PatchTypes => Array.Empty<Type>();

    protected virtual void ConfigureSettings(SettingsRegistry settings) { }

    protected virtual bool IsEnabled(SettingsRegistry settings) => true;

    internal void EnsureSettings(SettingsRegistry settings)
    {
        if (settingsConfigured || settings == null || (ClientOnly && Application.isBatchMode)) return;
        settingsConfigured = true;
        ConfigureSettings(settings);
    }

    public bool IsActive(SettingsRegistry settings)
    {
        if (ClientOnly && Application.isBatchMode) return false;
        EnsureSettings(settings);
        return IsEnabled(settings);
    }

    public abstract void Install(ModuleContext ctx);
}
