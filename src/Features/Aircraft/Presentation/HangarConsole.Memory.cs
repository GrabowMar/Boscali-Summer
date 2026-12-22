using System;
using BepInEx.Configuration;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What the menu keeps between visits and game restarts: the aircraft picked last and each aircraft's last setup.
internal sealed partial class HangarConsole
{
    internal static ConfigEntry<string> LastAircraft, LastSetups;
    private static HangarPresets lastSetups;
    private static string picked;
    private static bool refreshing, recalled;
    private string setupKey;

    private static bool Active => Enabled != null && Enabled.Value;
    private static HangarPresets LastBook => lastSetups ??= HangarPresets.Parse(LastSetups.Value);

    internal static void ForgetSession()
    {
        lastSetups = null;
        picked = null;
        refreshing = recalled = false;
        HangarIcons.Clear();
    }

    // The native refresh runs on opening and on every step to another airfield, and always restarts at the lowest rank.
    internal static void BeginRefresh(AircraftSelectionMenu menu)
    {
        refreshing = true;
        AircraftDefinition asked = menu.aircraftInventoryMenu != null ? menu.aircraftInventoryMenu.selectedType : null;
        // An aircraft this airfield lacks can only be marked in the grid. Look for it at the next one.
        if (asked != null && asked != menu.selectedType) picked = asked.jsonKey;
    }

    internal static void EndRefresh() => refreshing = false;

    internal static void PickPreview(AircraftSelectionMenu menu)
    {
        if ((uint)menu.selectionIndex >= (uint)menu.aircraftSelection.Count) return;
        if (!refreshing) { picked = menu.aircraftSelection[menu.selectionIndex].jsonKey; return; }
        if (!Active) return;
        string wanted = picked ?? LastAircraft.Value;
        int index = menu.aircraftSelection.FindIndex(type => type.jsonKey == wanted);
        if (index >= 0) menu.selectionIndex = index;
    }

    // The aircraft picked last. An airfield without it shows another one in its place.
    internal AircraftDefinition Wanted
    {
        get
        {
            string wanted = picked ?? LastAircraft.Value;
            foreach (AircraftSelectionButton button in menu.aircraftInventoryMenu.listAircraftButtons)
                if (button != null && button.definition != null && button.definition.jsonKey == wanted) return button.definition;
            return Definition;
        }
    }

    // Arming, buying or flying the one in its place makes that the picked one.
    internal void Adopt() => picked = Key ?? picked;

    private static string SetupKey(AircraftDefinition type, FactionHQ hq) =>
        type.jsonKey + "@" + (hq != null && hq.faction != null ? hq.faction.factionName : "");

    // The game keeps setups only until it closes. Hand it the saved one before it loads its defaults,
    // so the preview arms and paints once.
    internal static void Recall(LoadoutSelector selector)
    {
        recalled = false;
        Aircraft preview = selector.aircraft;
        if (!Active || preview == null || GameManager.aircraftCustomization.ContainsKey(preview.definition)) return;
        HangarPreset last = LastBook.Get(SetupKey(preview.definition, selector.hq), 0);
        if (last == null || last.Stations.Length != selector.weaponSelectors.Count || selector.liveryOptions.Count == 0) return;
        var loadout = new Loadout();
        for (int i = 0; i < last.Stations.Length; i++)
        {
            int option = FindStore(selector.weaponSelectors[i], last.Stations[i]);
            if (option < 0) return;
            loadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(selector.weaponSelectors[i].dropdownOptions[option].Item2));
        }
        int paint = Mathf.Max(0, selector.liveryOptions.FindIndex(option => option.Item1.ToString() == last.Livery));
        GameManager.aircraftCustomization[preview.definition] = new AircraftCustomization(loadout,
            Mathf.Clamp(last.Fuel, selector.fuelLevel.minValue, selector.fuelLevel.maxValue), paint);
        recalled = true;
    }

    private void Remember()
    {
        // The Groza's roles and fighter kits have presets of their own.
        if (setupKey != null && current != null && current.Variant.Length == 0) LastBook.Set(setupKey, 0, current);
    }

    private void SaveMemory()
    {
        if (LastSetups == null) return;
        Remember();
        string setups = LastBook.Format();
        if (LastSetups.Value != setups) LastSetups.Value = setups;
        if (picked != null && LastAircraft.Value != picked) LastAircraft.Value = picked;
    }
}
