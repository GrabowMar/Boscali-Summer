using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The player's saved setups for the aircraft on the apron, and the ones the game itself uses for it.
internal sealed partial class HangarConsole
{
    private readonly List<HangarPreset> readyMade = new();

    internal HangarPreset Saved(int slot) => presets.Get(Key, slot);
    internal bool IsCurrent(HangarPreset setup) => current.Matches(setup, allowed);

    // Null when the setup can be used here and now, otherwise the reason why not.
    internal string Problem(HangarPreset setup) => Resolve(setup, out _, out _);

    internal int FreeSlot()
    {
        for (int i = 0; i < HangarPresets.Slots; i++) if (Saved(i) == null) return i;
        return -1;
    }

    // Named after what it carries, with a number when that name is taken.
    internal string FreeName()
    {
        HangarStores stores = StoresOf(current);
        string purpose = MfdStrings.Hangar.FormatPurpose(
            stores.Nuclear, stores.Troops, stores.Cargo, stores.Jammer,
            stores.Air, stores.Ground, stores.Bombs, stores.Guns);
        string name = purpose;
        for (int n = 2; ; n++)
        {
            bool taken = false;
            for (int i = 0; i < HangarPresets.Slots; i++) taken |= Saved(i)?.Name == name;
            if (!taken) return name;
            name = MfdStrings.Hangar.NumberedSetupName(purpose, n);
        }
    }

    internal void Save(int slot, string name)
    {
        HangarPreset item = Capture();
        item.Name = string.IsNullOrWhiteSpace(name) ? Saved(slot)?.Name ?? FreeName() : name.Trim();
        HangarPreset before = Saved(slot);
        presets.Set(Key, slot, item);
        if (Saved(slot) == before) { Message(MfdStrings.Hangar.SetupSaveFailed, true); return; }
        SavedPresets.Value = presets.Format();
        Message(MfdStrings.Hangar.SetupSavedAs(Saved(slot).Name));
    }

    internal void Forget(int slot)
    {
        string name = Saved(slot)?.Name;
        if (name == null) return;
        presets.Set(Key, slot, null);
        SavedPresets.Value = presets.Format();
        Message(MfdStrings.Hangar.SetupDeleted(name));
    }

    internal string FormatStores(HangarPreset setup)
    {
        HangarStores stores = StoresOf(setup);
        return MfdStrings.Hangar.FormatStoresText(
            stores.Nuclear, stores.Air, stores.Ground, stores.Bombs, stores.Guns,
            stores.Jammer, stores.Cargo, stores.Troops);
    }

    internal string Describe(HangarPreset setup)
    {
        int points = TuningRules.Cost(setup.Parts);
        return MfdStrings.Hangar.SetupSummary(FormatStores(setup), Percent(setup.Fuel), points);
    }

    // ---- ready-made ----

    internal int ReadyMadeCount => readyMade.Count;

    // The game arms its AI aircraft from named setups and never shows them to players.
    private void CollectReadyMade()
    {
        readyMade.Clear();
        // The Groza sorts its own by role.
        if (groza != null) return;
        AircraftParameters type = Definition.aircraftParameters;
        AddReadyMade(MfdStrings.Hangar.FactoryDefault, type.DefaultPlayerLoadout, type.DefaultFuelLevel);
        if (type.StandardLoadouts == null) return;
        foreach (StandardLoadout item in type.StandardLoadouts)
            if (item != null && !item.disabled && !string.IsNullOrWhiteSpace(item.Name)) AddReadyMade(item.Name.Trim(), item.loadout, item.FuelRatio);
    }

    private void AddReadyMade(string name, Loadout loadout, float fuel)
    {
        if (loadout == null || loadout.mounts == null) return;
        var stations = new string[selector.weaponSelectors.Count];
        for (int i = 0; i < stations.Length; i++) stations[i] = i < loadout.mounts.Count ? StoreKey(loadout.mounts[i].WeaponMount) : "";
        readyMade.Add(new HangarPreset
        {
            Name = name, Stations = stations, Fuel = Mathf.Clamp(fuel, menu.fuelLevel.minValue, menu.fuelLevel.maxValue)
        });
    }

    // Stores and fuel only. The player's livery and tuning stay on.
    internal HangarPreset ReadyMade(int index)
    {
        HangarPreset item = readyMade[index];
        return new HangarPreset
        {
            Name = item.Name, Stations = item.Stations, Fuel = item.Fuel,
            Livery = current.Livery, Variant = current.Variant, Parts = current.Parts
        };
    }
}
