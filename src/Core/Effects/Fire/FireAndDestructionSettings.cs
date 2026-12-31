using System;
using BoscaliSummer.Core.Ui;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fire;

/// <summary>
/// The host's Fires settings (ignition, intensity, maximum fire sites, burnt-out buildings collapse) and the ignition
/// chances, burn time and spread interval derived from them. Cached via SettingChanged so bullet/explosion hot paths
/// avoid per-impact ConfigEntry.Value lookups.
/// </summary>
internal sealed class FireAndDestructionSettings
{
    public const int MaximumFireSites = 32;

    private bool cachedFiresEnabled;
    private float cachedFireIntensity;
    private int cachedActiveFireLimit;
    private bool cachedDemolishUnoccupied;

    public ConfigEntry<bool> FiresEnabled { get; }
    public ConfigEntry<float> FireIntensity { get; }
    public ConfigEntry<int> ActiveFireLimit { get; }
    public ConfigEntry<bool> DemolishUnoccupiedBuildings { get; }

    private bool firesEnabledCached;
    private int activeFireLimitCached;
    private bool demolishUnoccupiedCached;
    private float bulletIgnitionChanceCached;
    private float explosiveIgnitionChanceCached;
    private float vehicleExplosionIgnitionChanceCached;
    private float fireLifetimeCached;
    private float fireMergeRadiusCached;
    private float fireSpreadIntervalCached;

    public FireAndDestructionSettings(ModuleContext ctx)
    {
        SettingsSection fires = ctx.Settings("Fires");

        FiresEnabled = fires.HostToggle(1, "Enabled", true,
            "Allow impacts on forests and buildings to ignite fires. " +
            "On a server, only the host's value applies.",
            MfdStrings.Settings.FireIgnition,
            MfdStrings.Options.FireAndDestructionEnabledTip,
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        FireIntensity = fires.HostNumber(2, "Intensity", 0.85f, 0.5f, 1.5f, 0.05f,
            "Overall ignition, spread and visual intensity. Performance budgets stay " +
            "bounded at any value, so a high setting does not slow down a long mission. " +
            "On a server, only the host's value applies.",
            MfdStrings.Settings.FireIntensity,
            MfdStrings.Options.FireAndDestructionIntensityTip,
            v => Mathf.RoundToInt(v * 100f) + "%",
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        ActiveFireLimit = fires.HostNumber(4, "ActiveFireLimit", 24, 8, MaximumFireSites, 4,
            "Maximum concurrent fire sites. Lower values limit new ignitions and spread " +
            "after the current fires expire; existing fires are not removed. Host-owned " +
            "and shared with clients during the session.",
            MfdStrings.Settings.MaxFireSites,
            MfdStrings.Options.FireAndDestructionActiveFireLimitTip,
            null,
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        DemolishUnoccupiedBuildings = fires.HostToggle(3, "DemolishUnoccupiedBuildings", true,
            "Demolish a civilian building after its fire burns out, unless it has a faction " +
            "owner. On a server, only the host's value applies.",
            MfdStrings.Settings.BurnDownShells,
            MfdStrings.Options.FireAndDestructionDemolishUnoccupiedBuildingsTip,
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        FiresEnabled.SettingChanged += OnSettingChanged;
        FireIntensity.SettingChanged += OnSettingChanged;
        ActiveFireLimit.SettingChanged += OnSettingChanged;
        DemolishUnoccupiedBuildings.SettingChanged += OnSettingChanged;
        SyncCache();
    }

    internal void Unsubscribe()
    {
        FiresEnabled.SettingChanged -= OnSettingChanged;
        FireIntensity.SettingChanged -= OnSettingChanged;
        ActiveFireLimit.SettingChanged -= OnSettingChanged;
        DemolishUnoccupiedBuildings.SettingChanged -= OnSettingChanged;
    }

    private void OnSettingChanged(object sender, System.EventArgs e) => SyncCache();

    private void SyncCache()
    {
        firesEnabledCached = FiresEnabled.Value;
        float intensity = FireIntensity.Value;
        activeFireLimitCached = ActiveFireLimit.Value;
        demolishUnoccupiedCached = DemolishUnoccupiedBuildings.Value;
        bulletIgnitionChanceCached = 0.0025f * (0.65f + 0.35f * intensity);
        explosiveIgnitionChanceCached = 0.06f * (0.65f + 0.35f * intensity);
        vehicleExplosionIgnitionChanceCached = explosiveIgnitionChanceCached * 0.72f;
        fireLifetimeCached = 90f * (0.82f + 0.18f * intensity);
        fireMergeRadiusCached = 72f * (0.88f + 0.12f * intensity);
        fireSpreadIntervalCached = 11f / (0.88f + 0.12f * intensity);
    }

    public float BulletIgnitionChance => bulletIgnitionChanceCached;
    public float ExplosiveIgnitionChance => explosiveIgnitionChanceCached;
    public float VehicleExplosionIgnitionChance => vehicleExplosionIgnitionChanceCached;
    public int MaxActiveFires => activeFireLimitCached;
    public float FireLifetime => fireLifetimeCached;
    public float FireMergeRadius => fireMergeRadiusCached;
    public float FireCellCooldown => 8f;
    public float ForestCellSize => 32f;
    public bool FireSpreadEnabled => firesEnabledCached;
    public bool DemolishUnoccupied => demolishUnoccupiedCached;
    public float FireSpreadInterval => fireSpreadIntervalCached;
    public int FireSpreadGenerations => 4;
}
