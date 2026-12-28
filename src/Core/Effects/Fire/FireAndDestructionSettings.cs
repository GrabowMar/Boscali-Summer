using BoscaliSummer.Core.Ui;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fire;

/// <summary>
/// The host's Fires settings (ignition, intensity, maximum fire sites, burnt-out buildings collapse) and the ignition
/// chances, burn time and spread interval derived from them.
/// </summary>
internal sealed class FireAndDestructionSettings
{
    public const int MaximumFireSites = 32;

    public ConfigEntry<bool> FiresEnabled { get; }
    public ConfigEntry<float> FireIntensity { get; }
    public ConfigEntry<int> ActiveFireLimit { get; }
    public ConfigEntry<bool> DemolishUnoccupiedBuildings { get; }

    public FireAndDestructionSettings(ModuleContext ctx)
    {
        SettingsSection fires = ctx.Settings("Fires");

        FiresEnabled = fires.HostToggle(1, "Enabled", true,
            "Allow impacts on forests and buildings to ignite fires. " +
            "On a server, only the host's value applies.",
            MfdStrings.Settings.FireIgnition,
            "Impacts on forests and buildings can start fires that then spread on their own.",
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        FireIntensity = fires.HostNumber(2, "Intensity", 0.85f, 0.5f, 1.5f, 0.05f,
            "Overall ignition, spread and visual intensity. Performance budgets stay " +
            "bounded at any value, so a high setting does not slow down a long mission. " +
            "On a server, only the host's value applies.",
            MfdStrings.Settings.FireIntensity,
            "Ignition chance, spread and visual intensity. Performance budgets stay bounded at any value.",
            v => Mathf.RoundToInt(v * 100f) + "%",
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        ActiveFireLimit = fires.HostNumber(4, "ActiveFireLimit", 24, 8, MaximumFireSites, 4,
            "Maximum concurrent fire sites. Lower values limit new ignitions and spread " +
            "after the current fires expire; existing fires are not removed. Host-owned " +
            "and shared with clients during the session.",
            MfdStrings.Settings.MaxFireSites,
            "Load limit for new fire sites; current fires expire normally. Lower values reduce fire simulation and effects.",
            null,
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");

        DemolishUnoccupiedBuildings = fires.HostToggle(3, "DemolishUnoccupiedBuildings", true,
            "Demolish a civilian building after its fire burns out, unless it has a faction " +
            "owner. On a server, only the host's value applies.",
            MfdStrings.Settings.BurnDownShells,
            "Demolish a civilian building after its fire burns out, unless a faction owns it.",
            HostSettingsPage.Effects, tableSection: "FIRE AND DESTRUCTION");
    }

    public float BulletIgnitionChance => 0.0025f * (0.65f + 0.35f * FireIntensity.Value);
    public float ExplosiveIgnitionChance => 0.06f * (0.65f + 0.35f * FireIntensity.Value);
    public float VehicleExplosionIgnitionChance => ExplosiveIgnitionChance * 0.72f;
    public int MaxActiveFires => ActiveFireLimit.Value;
    public float FireLifetime => 90f * (0.82f + 0.18f * FireIntensity.Value);
    public float FireMergeRadius => 72f * (0.88f + 0.12f * FireIntensity.Value);
    public float FireCellCooldown => 8f;
    public float ForestCellSize => 32f;
    public bool FireSpreadEnabled => FiresEnabled.Value;
    public float FireSpreadInterval => 11f / (0.88f + 0.12f * FireIntensity.Value);
    public int FireSpreadGenerations => 4;
}
