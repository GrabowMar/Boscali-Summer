using System;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Declarative extension base over <see cref="FeatureModule"/>, dropping manual <see cref="ModuleMetadata"/> ceremony
/// and adding an idempotent <see cref="ConfigureSettings"/> hook before availability checks and installation.
/// </summary>
internal abstract class BoscaliExtension : FeatureModule
{
    private bool settingsConfigured;

    protected virtual void ConfigureSettings(SettingsRegistry settings) { }

    protected virtual bool IsEnabled(SettingsRegistry settings) => true;

    internal void EnsureSettings(SettingsRegistry settings)
    {
        if (settingsConfigured || settings == null) return;
        settingsConfigured = true;
        ConfigureSettings(settings);
    }

    public override bool IsAvailable(SettingsRegistry settings)
    {
        EnsureSettings(settings);
        return IsEnabled(settings);
    }

    protected static ModuleMetadata Subsystem(string id, string displayName, params string[] dependencies) =>
        new ModuleMetadata(id, displayName, dependencies);
}
