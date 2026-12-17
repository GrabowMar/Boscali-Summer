using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed partial class HangarConsole
{
    private MegaplanePresets.MegaplanePresetStrip groza;
    private static string StoreKey(WeaponMount item) =>
        item == null ? "" : !string.IsNullOrEmpty(item.jsonKey) ? item.jsonKey : "@" + item.name;

    private int PaintCount => Mathf.Min(selector.liveryOptions.Count, selector.liveryDropdown.options.Count);
    private string PaintKey(int i) => selector.liveryOptions[i].Item1.ToString();
    private string PaintName(int i) => selector.liveryOptions[i].Item2 ?? "";

    private int FindPaint(string saved)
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
        if (paint < 0 && setup.Livery.Length != 0) return "Saved livery unavailable here";
        if (setup.Fuel < menu.fuelLevel.minValue || setup.Fuel > menu.fuelLevel.maxValue)
            return "Saved fuel level outside this aircraft's limits";
        if (groza != null && (setup.Variant.Length != 2 || setup.Variant[0] < '0' || setup.Variant[0] > '2' ||
            setup.Variant[1] < '0' || setup.Variant[1] > '2')) return "Saved aircraft role unavailable";
        if (allowed)
        {
            if (TuningRules.Sanitize(setup.Parts).Count != setup.Parts.Length) return "Saved tuning no longer available";
            foreach (string id in setup.Parts)
                if (!readout.Affects(TuningCatalog.Find(id))) return "Saved part incompatible with this aircraft";
        }

        List<WeaponSelector> controls = selector.weaponSelectors;
        if (controls.Count != setup.Stations.Length) return "Aircraft station layout changed";
        for (int i = 0; i < controls.Count; i++)
        {
            var options = controls[i].dropdownOptions;
            int match = -1;
            for (int n = 0; n < options.Count; n++)
            {
                if (StoreKey(options[n].Item2) != setup.Stations[i]) continue;
                if (match >= 0) return "Ambiguous selection at station " + (i + 1);
                match = n;
            }
            if (match < 0) return "Station " + (i + 1) + " selection unavailable here";
            target.mounts.Add(Loadout.Mount.FromWeaponMountSafe(options[match].Item2));
        }
        for (int i = 0; i < controls.Count; i++)
            if (target.mounts[i].WeaponMount != null && controls[i].hardpointSet.BlockedByOtherHardpoint(target))
                return "Station " + (i + 1) + " conflicts with another selection";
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
            Message("Setup unavailable here", true);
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
            ClearStaleFocusedPart(setup.Parts);
            Refit(aircraft);
        }
        if (paint >= 0 && paint < PaintCount) Paint(paint);
        Fuel(setup.Fuel);
    }

    private void Restore(HangarPreset setup)
    {
        if (setup == null || setup.Matches(current, allowed)) return;
        HangarPreset before = current;
        if (!Apply(setup)) return;
        if (!current.Matches(before))
        {
            Push(undo, before);
            redo.Clear();
        }
        Message(allowed ? "Setup applied" : "Setup applied  /  Tuning locked by session", !allowed);
    }

    private void Paint(int index)
    {
        TMP_Dropdown dropdown = selector.liveryDropdown;
        if (dropdown.value == index) return;
        dropdown.SetValueWithoutNotify(index);
        selector.SelectLivery();
    }

    private void SetLivery(int index)
    {
        if (index < 0 || index >= PaintCount) return;
        Paint(index);
        selector.SaveDefaults();
        RecordChange();
    }

    private void StepLivery(int delta)
    {
        if (PaintCount > 1) SetLivery((selector.liveryDropdown.value + PaintCount + delta) % PaintCount);
    }

    private void Fuel(float fraction)
    {
        menu.fuelLevel.value = Mathf.Clamp(fraction, menu.fuelLevel.minValue, menu.fuelLevel.maxValue);
        if (selector.fuelLevel != menu.fuelLevel) selector.fuelLevel.value = menu.fuelLevel.value;
    }

    private void SetFuel(float fraction)
    {
        Fuel(fraction);
        selector.SaveDefaults();
        RecordChange();
    }

    private void TogglePart(int index)
    {
        if (!AircraftTuning.Allowed || index < 0 || index >= TuningCatalog.Parts.Length) return;
        TuningPart part = TuningCatalog.Parts[index];
        if (!readout.Affects(part) && !TuningRules.Contains(AircraftTuning.Equipped(Definition), part.Id)) return;
        if (!AircraftTuning.Toggle(Definition, part.Id)) return;
        lastFocusedPart = index;
        Refit(aircraft);
        RecordChange();
    }

    private void StripParts()
    {
        if (!AircraftTuning.Allowed) return;
        AircraftTuning.Clear(Definition);
        lastFocusedPart = -1;
        Refit(aircraft);
        RecordChange();
    }
}
