using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The part of the hangar screen's controller that fits weapons to stations, sets fuel, livery and tuning parts, and
/// applies a saved setup, or rolls it back when the game refuses it.
/// </summary>
internal sealed partial class HangarConsole
{
    private MegaplanePresets.MegaplanePresetStrip groza;
    private bool repaint;
    private int stationIndex;

    internal AircraftSelectionMenu Menu => menu;
    internal LoadoutSelector Selector => selector;
    internal Aircraft Preview => aircraft;
    internal HangarPreset Current => current;
    internal TuningReadout Readout => readout;
    internal bool TuningAllowed => allowed;
    internal MegaplanePresets.MegaplanePresetStrip Groza => groza;

    private static string StoreKey(WeaponMount item) =>
        item == null ? "" : !string.IsNullOrEmpty(item.jsonKey) ? item.jsonKey : "@" + item.name;

    // -1 when the station does not offer the store here, -2 when two options share its key.
    private static int FindStore(WeaponSelector control, string key)
    {
        int match = -1;
        for (int n = 0; n < control.dropdownOptions.Count; n++)
        {
            if (StoreKey(control.dropdownOptions[n].Item2) != key) continue;
            if (match >= 0) return -2;
            match = n;
        }
        return match;
    }

    // ---- stations ----

    // The stations the native row shows, in its order. It hides a linked partner, and mods hide or replace others.
    internal IEnumerable<WeaponSelector> Stations()
    {
        foreach (WeaponSelector station in selector.weaponSelectors)
            if (Usable(station)) yield return station;
    }

    private static bool Usable(WeaponSelector station) =>
        station != null && station.hardpointSet != null && station.dropdownOptions.Count > 0 && station.gameObject.activeInHierarchy;

    // The station the weapons page works on. The selectors are rebuilt with every preview, their order is not.
    internal WeaponSelector Station
    {
        get
        {
            List<WeaponSelector> all = selector.weaponSelectors;
            if (stationIndex < all.Count && Usable(all[stationIndex])) return all[stationIndex];
            foreach (WeaponSelector station in Stations()) return station;
            return null;
        }
        set => stationIndex = Mathf.Max(0, selector.weaponSelectors.IndexOf(value));
    }

    // Through the native dropdown, so linked stations, prices, cargo and other mods' hooks all follow.
    internal void Fit(WeaponSelector station, int option)
    {
        if (station == null || !station.dropdown.interactable || (uint)option >= (uint)station.dropdownOptions.Count) return;
        station.dropdown.value = option;
    }

    // Gives one side of a pair the store of the other. The native row joins them again when both carry the same.
    internal void Match(WeaponSelector station, WeaponSelector other)
    {
        int option = FindStore(station, StoreKey(other.GetValue()));
        if (option < 0) { Message(MfdStrings.Hangar.OppositeSideIncompatible, true); return; }
        if (option != station.dropdown.value) Fit(station, option);
        else other.UpdateSymmetry();
    }

    internal bool CarriesStores
    {
        get
        {
            foreach (WeaponSelector station in selector.weaponSelectors)
                if (station != null && station.GetValue() != null) return true;
            return false;
        }
    }

    internal void StepStation(int delta) => screen?.Stations.StepStation(delta);

    internal bool TryGetStationPosition(WeaponSelector target, out int index, out int total)
    {
        index = 0;
        total = 0;
        if (target == null) return false;
        foreach (WeaponSelector station in Stations())
        {
            total++;
            if (station == target) index = total;
        }
        return index > 0 && total > 0;
    }

    internal int CountMatchingStations(WeaponSelector source, WeaponMount mount)
    {
        if (source == null || mount == null) return 0;
        string key = StoreKey(mount);
        int count = 0;
        foreach (WeaponSelector other in Stations())
        {
            if (other == source || !other.dropdown.interactable || other.GetValue() == mount) continue;
            if (FindStore(other, key) >= 0) count++;
        }
        return count;
    }

    internal void FitMatching(WeaponSelector source)
    {
        if (source == null) return;
        WeaponMount mount = source.GetValue();
        if (mount == null) return;
        string key = StoreKey(mount);
        HangarPreset next = Capture();
        int changed = 0;
        for (int i = 0; i < selector.weaponSelectors.Count && i < next.Stations.Length; i++)
        {
            WeaponSelector other = selector.weaponSelectors[i];
            if (other == source || !Usable(other) || !other.dropdown.interactable || other.GetValue() == mount) continue;
            if (FindStore(other, key) < 0) continue;
            next.Stations[i] = key;
            changed++;
        }
        if (changed == 0) return;
        HangarPreset before = current;
        if (!Apply(next)) return;
        if (!current.Matches(before))
        {
            Push(undo, before);
            redo.Clear();
        }
        Message(MfdStrings.Hangar.FittedAcrossStations(ShortName(mount), changed));
    }

    internal void ClearStation(WeaponSelector station)
    {
        if (station == null || !station.dropdown.interactable || station.GetValue() == null) return;
        int empty = FindStore(station, "");
        if (empty >= 0) Fit(station, empty);
    }

    internal void StripAll()
    {
        HangarPreset bare = Capture();
        for (int i = 0; i < bare.Stations.Length; i++) bare.Stations[i] = "";
        Restore(bare);
    }

    internal static string LongName(WeaponMount mount) =>
        mount.info != null && !string.IsNullOrEmpty(mount.info.weaponName) ? mount.info.weaponName : mount.mountName;

    internal static string ShortName(WeaponMount mount) =>
        mount.info != null && !string.IsNullOrEmpty(mount.info.shortName) ? mount.info.shortName : mount.mountName;

    // Over the whole station: missiles and bombs, or the rounds of its guns.
    internal static string CountText(WeaponMount mount, WeaponSelector station)
    {
        if (mount == null || mount.info == null || mount.ammo <= 0) return "";
        int all = mount.ammo * station.hardpointSet.hardpoints.Count;
        return mount.info.gun ? all.ToString() : all > 1 ? MfdStrings.Hangar.CountMultiplier(all) : "";
    }

    // The game weighs only what is loaded into it. The mass its store names is the most it can take.
    internal static bool IsHold(WeaponMount mount) => mount.prefab != null && mount.prefab.TryGetComponent(out UnitCargo _);

    internal static string LoadText(WeaponSelector station) =>
        station.TryGetUnitCargo(out UnitCargo hold) && hold.currentMass > 0f ? UnitConverter.WeightReading(hold.currentMass) : "";

    internal static HangarStore KindOf(WeaponMount mount)
    {
        WeaponInfo info = mount.info;
        bool cargo = mount.Cargo || mount.Troops || info != null && (info.cargo || info.troops);
        if (info == null) return HangarStoreRules.Of(cargo, false, false, false, false, false, 0f, 0f);
        // The game rates every weapon against something. Decoys are rated too, but only to make the AI carry them.
        RoleIdentity rated = info.effectiveness;
        bool weapon = rated.antiAir + rated.antiSurface + rated.antiMissile + rated.antiRadar > 0f && !IsDecoy(info);
        return HangarStoreRules.Of(cargo, weapon, info.nuclear, info.jammer, info.gun || info.energy,
            info.bomb || info.glideBomb, rated.antiAir, rated.antiSurface);
    }

    internal static bool IsDecoy(WeaponInfo info) => info.weaponPrefab != null && info.weaponPrefab.TryGetComponent(out Missile missile) &&
        missile.definition != null && VanguardKeys.RoleOf(missile.definition.jsonKey) is VanguardRole.Decoy or VanguardRole.Screen;

    internal HangarStores StoresOf(HangarPreset setup)
    {
        var stores = new HangarStores();
        for (int i = 0; i < setup.Stations.Length && i < selector.weaponSelectors.Count; i++)
        {
            WeaponSelector control = selector.weaponSelectors[i];
            int option = FindStore(control, setup.Stations[i]);
            WeaponMount mount = option < 0 ? null : control.dropdownOptions[option].Item2;
            if (mount == null) continue;
            int rounds = Mathf.Max(1, mount.ammo) * control.hardpointSet.hardpoints.Count;
            switch (KindOf(mount))
            {
                case HangarStore.Air: stores.Air += rounds; break;
                case HangarStore.Ground: stores.Ground += rounds; break;
                case HangarStore.Bomb: stores.Bombs += rounds; break;
                case HangarStore.Nuclear: stores.Nuclear = true; break;
                case HangarStore.Gun: stores.Guns++; break;
                case HangarStore.Pod: stores.Jammer |= mount.info != null && mount.info.jammer; break;
                default:
                    stores.Troops |= mount.Troops || mount.info != null && mount.info.troops;
                    stores.Cargo |= mount.Cargo || mount.info != null && mount.info.cargo;
                    break;
            }
        }
        return stores;
    }

    internal int PaintCount => Mathf.Min(selector.liveryOptions.Count, selector.liveryDropdown.options.Count);
    private string PaintKey(int i) => selector.liveryOptions[i].Item1.ToString();
    internal string PaintName(int i) => selector.liveryOptions[i].Item2 ?? "";

    internal int FindPaint(string saved)
    {
        for (int i = 0; i < PaintCount; i++)
            if (PaintKey(i) == saved) return i;
        return -1;
    }

    private HangarPreset Capture()
    {
        List<WeaponSelector> controls = selector.weaponSelectors;
        var setup = new HangarPreset
        {
            Stations = new string[controls.Count],
            Fuel = menu.fuelLevel.value,
            Parts = new List<string>(AircraftTuning.Equipped(Definition)).ToArray(),
            Livery = (uint)selector.liveryDropdown.value < (uint)PaintCount ? PaintKey(selector.liveryDropdown.value) : "",
            Variant = Variant()
        };
        for (int i = 0; i < controls.Count; i++) setup.Stations[i] = StoreKey(controls[i].GetValue());
        return setup;
    }

    private string Variant() => groza != null ? ((int)groza.Role).ToString() + (int)MegaplanePresets.CurrentFighterKit : "";

    // The separate role and kit dropdowns can change without raising onLoadoutChange.
    private bool VariantChanged() => groza != null && (current.Variant.Length != 2 ||
        (int)groza.Role != current.Variant[0] - '0' || (int)MegaplanePresets.CurrentFighterKit != current.Variant[1] - '0');

    // Resolve against the live options for this exact aircraft and airbase. Never persist
    // dropdown indices, guess a replacement, or partially apply a stale setup.
    private string Resolve(HangarPreset setup, out Loadout target, out int paint)
    {
        target = new Loadout();
        paint = FindPaint(setup.Livery);
        if (paint < 0 && setup.Livery.Length != 0) return MfdStrings.Hangar.ProblemLiveryUnavailable;
        if (setup.Fuel < menu.fuelLevel.minValue || setup.Fuel > menu.fuelLevel.maxValue)
            return MfdStrings.Hangar.ProblemFuelOutOfLimits;
        if (groza != null && (setup.Variant.Length != 2 || setup.Variant[0] < '0' || setup.Variant[0] > '2' ||
            setup.Variant[1] < '0' || setup.Variant[1] > '2')) return MfdStrings.Hangar.ProblemRoleUnavailable;
        if (allowed)
        {
            if (TuningRules.Sanitize(setup.Parts).Count != setup.Parts.Length) return MfdStrings.Hangar.ProblemTuningUnavailable;
            foreach (string id in setup.Parts)
                if (!readout.Affects(TuningCatalog.Find(id))) return MfdStrings.Hangar.ProblemPartIncompatible;
        }

        List<WeaponSelector> controls = selector.weaponSelectors;
        if (controls.Count != setup.Stations.Length) return MfdStrings.Hangar.ProblemLayoutChanged;
        for (int i = 0; i < controls.Count; i++)
        {
            int match = FindStore(controls[i], setup.Stations[i]);
            if (match == -2) return MfdStrings.Hangar.ProblemAmbiguousStation(i + 1);
            if (match < 0) return MfdStrings.Hangar.ProblemStationUnavailable(i + 1);
            target.mounts.Add(Loadout.Mount.FromWeaponMountSafe(controls[i].dropdownOptions[match].Item2));
        }
        for (int i = 0; i < controls.Count; i++)
            if (target.mounts[i].WeaponMount != null && controls[i].hardpointSet.BlockedByOtherHardpoint(target))
                return MfdStrings.Hangar.ProblemStationConflict(i + 1);
        return null;
    }

    private bool Apply(HangarPreset setup)
    {
        string error = Resolve(setup, out Loadout target, out int paint);
        if (error != null) { Message(error, true); return false; }
        HangarPreset before = Capture();
        Loadout previous = selector.GenerateLoadoutFromDropdowns();
        int previousPaint = selector.liveryDropdown.value;
        updating = true;
        try
        {
            try
            {
                WriteSelection(setup, target, paint);
                HangarPreset applied = Capture();
                if (setup.Matches(applied, allowed))
                {
                    selector.SaveDefaults();
                    current = applied;
                    return true;
                }
            }
            catch (Exception errorApplying) { ModLog.WarnOnce("Hangar.Apply", errorApplying); }
            // A native callback rejected or altered the setup. Keep both history stacks intact.
            WriteSelection(before, previous, previousPaint);
            selector.SaveDefaults();
            current = Capture();
            Message(MfdStrings.Hangar.SetupUnavailableHere, true);
            return false;
        }
        finally { updating = false; }
    }

    private void WriteSelection(HangarPreset setup, Loadout target, int paint)
    {
        bool changed = false;
        for (int i = 0; i < target.mounts.Count; i++)
        {
            WeaponSelector control = selector.weaponSelectors[i];
            WeaponMount mount = target.mounts[i].WeaponMount;
            if (control.GetValue() == mount) continue;
            control.SetValue(mount);
            changed = true;
        }
        if (groza != null && Variant() != setup.Variant)
        {
            MegaplanePresets.CurrentFighterKit = (MegaplaneFighterKit)(setup.Variant[1] - '0');
            groza.SelectRole((MegaplaneRole)(setup.Variant[0] - '0'), false);
        }
        if (changed) selector.UpdateWeapons(true);
        if (AircraftTuning.Allowed)
        {
            AircraftTuning.Restore(Definition, setup.Parts);
            Refit(aircraft);
        }
        if (paint >= 0 && paint < PaintCount) Paint(paint);
        Fuel(setup.Fuel);
    }

    internal void Restore(HangarPreset setup)
    {
        if (setup == null || setup.Matches(current, allowed)) return;
        HangarPreset before = current;
        if (!Apply(setup)) return;
        if (!current.Matches(before))
        {
            Push(undo, before);
            redo.Clear();
        }
        Message(allowed ? MfdStrings.Hangar.SetupApplied : MfdStrings.Hangar.SetupAppliedTuningLocked, !allowed);
    }

    private void Paint(int index)
    {
        TMP_Dropdown dropdown = selector.liveryDropdown;
        if (dropdown.value == index) return;
        dropdown.SetValueWithoutNotify(index);
        Repaint();
    }

    // The game drops a livery that is asked for while another one loads. Ask again when it is done.
    private void Repaint()
    {
        repaint = aircraft.TryGetLiveryBehaviour(out LiveryBehaviour livery) && livery.IsLoading;
        if (!repaint) selector.SelectLivery();
    }

    internal void SetLivery(int index)
    {
        if (index < 0 || index >= PaintCount) return;
        Paint(index);
        selector.SaveDefaults();
        RecordChange();
    }

    private void Fuel(float fraction)
    {
        menu.fuelLevel.value = Mathf.Clamp(fraction, menu.fuelLevel.minValue, menu.fuelLevel.maxValue);
        if (selector.fuelLevel != menu.fuelLevel) selector.fuelLevel.value = menu.fuelLevel.value;
    }

    // Follows the pointer in steps of five percent. The change is recorded once, when the button is let go.
    internal void DragFuel(float level01)
    {
        Slider level = menu.fuelLevel;
        float t = Mathf.Round(Mathf.Clamp01(level01) * 1000f) / 1000f;
        float next = Mathf.Clamp(Mathf.Round(Mathf.Lerp(level.minValue, level.maxValue, t) * 20f) / 20f, level.minValue, level.maxValue);
        if (Mathf.Approximately(next, level.value)) return;
        Fuel(next);
        selector.SaveDefaults();
        pending = true;
        screen.Refresh();
    }

    internal void StepFuel(int step) =>
        DragFuel(Mathf.InverseLerp(menu.fuelLevel.minValue, menu.fuelLevel.maxValue, menu.fuelLevel.value + step * .05f));

    internal void TogglePart(int index)
    {
        if (!AircraftTuning.Allowed || index < 0 || index >= TuningCatalog.Parts.Length) return;
        TuningPart part = TuningCatalog.Parts[index];
        if (!readout.Affects(part) && !TuningRules.Contains(AircraftTuning.Equipped(Definition), part.Id)) return;
        if (!AircraftTuning.Toggle(Definition, part.Id)) return;
        Refit(aircraft);
        RecordChange();
    }

    // The last kit is stock: nothing fitted.
    internal void FitKit(int kit)
    {
        if (!AircraftTuning.Allowed) return;
        if (kit < TuningKits.All.Length) AircraftTuning.Restore(Definition, TuningKits.For(kit, readout.Affects));
        else AircraftTuning.Clear(Definition);
        Refit(aircraft);
        RecordChange();
    }
}
