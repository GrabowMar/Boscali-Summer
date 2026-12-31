using System;
using System.Collections.Generic;
using NuclearOption.MissionEditorScripts;
using NuclearOption.UI;
using UnityEngine;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Applies, saves, renames and deletes target filter presets on the game's target list, tells which one is active, and
/// keeps custom ones and the quick slots in the config file.
/// </summary>
internal static class TargetPresetRuntime
{
    public static readonly int BuiltInCount = MfdTargetPresets.Names.Length;

    private static CommandSettings settings;
    private static TargetPresetLibrary library = new TargetPresetLibrary();
    private static int version;

    public static CommandSettings Settings => settings;

    public static TargetPresetLibrary Library => library;

    public static int Version => version;

    public static bool WheelEnabled => settings == null || settings.TargetPresetWheel.Value;

    public static void Configure(CommandSettings config)
    {
        settings = config;
        library = config != null ? TargetPresetLibrary.Decode(config.TargetPresets.Value, config.TargetPresetSlots.Value) : new TargetPresetLibrary();
        version++;
    }

    public static int CatalogCount => BuiltInCount + library.Count;

    public static bool CatalogContains(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        for (int i = 0; i < BuiltInCount; i++)
            if (string.Equals(MfdTargetPresets.Names[i], name, StringComparison.Ordinal)) return true;
        return library.IndexOf(name) >= 0;
    }

    public static TargetPresetSnapshot CatalogAt(TargetListSelector selector, int index)
    {
        if (index < 0) return null;
        if (index < BuiltInCount) return BuildBuiltIn(selector, (MfdTargetPreset)index);
        TargetPresetSnapshot custom = library.At(index - BuiltInCount);
        return custom == null ? null : custom.Copy(custom.Name);
    }

    public static int IndexOfCatalogName(string name)
    {
        for (int i = 0; i < BuiltInCount; i++)
            if (string.Equals(MfdTargetPresets.Names[i], name, StringComparison.Ordinal)) return i;
        int custom = library.IndexOf(name);
        return custom < 0 ? -1 : BuiltInCount + custom;
    }

    public static bool Ready(TargetListSelector selector) =>
        selector != null && selector.toggleFollowHUD != null && selector.toggleLaser != null &&
        selector.toggleFactionItems != null && selector.toggleFactionItems.Count > 0 &&
        selector.toggleUnitTypesItems != null && selector.toggleUnitTypesItems.Count > 0 &&
        selector.toggleVehicleTypesItems != null && selector.toggleVehicleTypesItems.Count > 0;

    public static bool TryApplyByName(TargetListSelector selector, string name)
    {
        if (!Ready(selector) || string.IsNullOrEmpty(name)) return false;
        int custom = library.IndexOf(name);
        if (custom >= 0)
        {
            Apply(selector, library.At(custom));
            return true;
        }
        for (int i = 0; i < BuiltInCount; i++)
        {
            if (!string.Equals(MfdTargetPresets.Names[i], name, StringComparison.Ordinal)) continue;
            Apply(selector, BuildBuiltIn(selector, (MfdTargetPreset)i));
            return true;
        }
        return false;
    }

    public static void Apply(TargetListSelector selector, TargetPresetSnapshot preset)
    {
        if (!Ready(selector) || preset == null) return;

        if (selector.toggleFollowHUD.status) selector.toggleFollowHUD.Set(false);
        ApplyFaction(selector, preset);
        ApplyEntries(selector.toggleUnitTypesItems, preset.Classes);
        ApplyEntries(selector.toggleVehicleTypesItems, preset.Vehicles);
        selector.toggleLaser.Set(preset.Laser);
        selector.NeedUpdateIcons();
    }

    private static void ApplyFaction(TargetListSelector selector, TargetPresetSnapshot preset)
    {
        for (int i = 0; i < selector.toggleFactionItems.Count; i++)
        {
            TargetListSelector_ToggleButton entry = selector.toggleFactionItems[i];
            if (entry != null) entry.Set(TargetPresetRules.FactionExpected(preset, entry.sameFaction));
        }
    }

    private static void ApplyEntries(List<TargetListSelector_ToggleButton> entries,
                                      IReadOnlyList<string> presetTokens)
    {
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            TargetListSelector_ToggleButton entry = entries[i];
            if (entry == null) continue;
            entry.Set(TargetPresetRules.Includes(EntryTokens(entry), presetTokens));
        }
    }

    public static string ActiveName(TargetListSelector selector)
    {
        if (!Ready(selector)) return TargetPresetLibrary.CustomProfile;
        TargetPresetState state = CaptureState(selector);
        for (int i = 0; i < BuiltInCount; i++)
        {
            if (TargetPresetRules.Matches(BuildBuiltIn(selector, (MfdTargetPreset)i), state))
                return MfdTargetPresets.Names[i];
        }
        for (int i = 0; i < library.Count; i++)
        {
            if (TargetPresetRules.Matches(library.At(i), state)) return library.At(i).Name;
        }
        return TargetPresetLibrary.CustomProfile;
    }

    public static TargetPresetState CaptureState(TargetListSelector selector)
    {
        var state = new TargetPresetState
        {
            FollowHud = selector.toggleFollowHUD.status,
            Laser = selector.toggleLaser.status,
            Friendly = FactionStatus(selector, true),
            Hostile = FactionStatus(selector, false),
        };

        state.ClassTokens = new string[selector.toggleUnitTypesItems.Count][];
        state.ClassEnabled = new bool[selector.toggleUnitTypesItems.Count];
        for (int i = 0; i < selector.toggleUnitTypesItems.Count; i++)
        {
            state.ClassTokens[i] = EntryTokens(selector.toggleUnitTypesItems[i]);
            state.ClassEnabled[i] = selector.toggleUnitTypesItems[i] != null &&
                                    selector.toggleUnitTypesItems[i].status;
        }

        state.VehicleTokens = new string[selector.toggleVehicleTypesItems.Count][];
        state.VehicleEnabled = new bool[selector.toggleVehicleTypesItems.Count];
        for (int i = 0; i < selector.toggleVehicleTypesItems.Count; i++)
        {
            state.VehicleTokens[i] = EntryTokens(selector.toggleVehicleTypesItems[i]);
            state.VehicleEnabled[i] = selector.toggleVehicleTypesItems[i] != null &&
                                      selector.toggleVehicleTypesItems[i].status;
        }
        return state;
    }

    private static bool FactionStatus(TargetListSelector selector, bool sameFaction)
    {
        for (int i = 0; i < selector.toggleFactionItems.Count; i++)
        {
            TargetListSelector_ToggleButton entry = selector.toggleFactionItems[i];
            if (entry != null && entry.sameFaction == sameFaction) return entry.status;
        }
        return false;
    }

    public static TargetPresetSaveResult SaveCurrent(TargetListSelector selector, string name, bool overwrite)
    {
        if (!Ready(selector)) return TargetPresetSaveResult.NotReady;
        TargetPresetSaveResult result = library.Save(Capture(selector, name), overwrite);
        if (result == TargetPresetSaveResult.Ok) Persist();
        return result;
    }

    private static TargetPresetSnapshot Capture(TargetListSelector selector, string name)
    {
        var preset = new TargetPresetSnapshot
        {
            Name = name,
            Laser = selector.toggleLaser.status,
            Friendly = FactionStatus(selector, true),
            Hostile = FactionStatus(selector, false),
        };
        AddEnabledTokens(preset.Classes, selector.toggleUnitTypesItems);
        AddEnabledTokens(preset.Vehicles, selector.toggleVehicleTypesItems);
        TargetPresetRules.Normalise(preset);
        return preset;
    }

    private static void AddEnabledTokens(List<string> target,
                                         List<TargetListSelector_ToggleButton> entries)
    {
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] == null || !entries[i].status) continue;
            string[] tokens = EntryTokens(entries[i]);
            for (int t = 0; t < tokens.Length; t++) target.Add(tokens[t]);
        }
    }

    public static string SuggestName()
    {
        for (int i = 1; i <= 99; i++)
        {
            string candidate = "PRESET " + i;
            if (!TargetPresetRules.IsReservedName(candidate) && library.IndexOf(candidate) < 0)
                return candidate;
        }
        return "PRESET";
    }

    public static bool Rename(string from, string to)
    {
        if (!library.Rename(from, to)) return false;
        Persist();
        return true;
    }

    public static bool Delete(string name)
    {
        if (!library.Delete(name)) return false;
        Persist();
        return true;
    }

    public static string QuickSlotName(int slot) => library.SlotName(slot);

    public static KeyCode Key(int slot)
    {
        if (settings == null) return KeyCode.None;
        switch (slot)
        {
            case 0: return settings.TargetPresetKey1.Value;
            case 1: return settings.TargetPresetKey2.Value;
            case 2: return settings.TargetPresetKey3.Value;
            default: return KeyCode.None;
        }
    }

    public static bool AssignQuickSlot(string name, int slot)
    {
        if (!CatalogContains(name) || !library.Assign(name, slot)) return false;
        Persist();
        return true;
    }

    public static bool ClearQuickSlot(int slot)
    {
        if (library.SlotName(slot).Length == 0) return false;
        library.ClearSlot(slot);
        Persist();
        return true;
    }

    private static TargetPresetSnapshot BuildBuiltIn(TargetListSelector selector, MfdTargetPreset kind)
    {
        var preset = new TargetPresetSnapshot
        {
            Name = MfdTargetPresets.Names[(int)kind],
            Laser = kind == MfdTargetPreset.Laser,
            Friendly = MfdTargetPresets.Faction(kind, true),
            Hostile = MfdTargetPresets.Faction(kind, false),
        };

        if (Ready(selector))
        {
            for (int i = 0; i < selector.toggleUnitTypesItems.Count; i++)
            {
                TargetListSelector_ToggleButton entry = selector.toggleUnitTypesItems[i];
                if (entry == null) continue;
                string[] tokens = EntryTokens(entry);
                for (int t = 0; t < tokens.Length; t++)
                    if (MfdTargetPresets.UnitClass(kind, tokens[t])) preset.Classes.Add(tokens[t]);
            }
            for (int i = 0; i < selector.toggleVehicleTypesItems.Count; i++)
            {
                TargetListSelector_ToggleButton entry = selector.toggleVehicleTypesItems[i];
                if (entry == null) continue;
                string[] tokens = EntryTokens(entry);
                for (int t = 0; t < tokens.Length; t++)
                    if (MfdTargetPresets.Vehicle(kind, tokens[t])) preset.Vehicles.Add(tokens[t]);
            }
        }

        TargetPresetRules.Normalise(preset);
        return preset;
    }

    private static string[] EntryTokens(TargetListSelector_ToggleButton entry)
    {
        if (entry == null) return Array.Empty<string>();
        var tokens = new List<string>(4);
        if (entry.listUnitTypes != null)
        {
            for (int i = 0; i < entry.listUnitTypes.Count; i++)
                if (entry.listUnitTypes[i] != null) tokens.Add(entry.listUnitTypes[i].GetType().Name);
        }
        if (entry.listDefinitions != null)
        {
            for (int i = 0; i < entry.listDefinitions.Count; i++)
            {
                UnitDefinition definition = entry.listDefinitions[i];
                if (definition is VehicleDefinition vehicle) tokens.Add(vehicle.vehicleType.ToString());
                else if (definition != null) tokens.Add(definition.GetType().Name);
            }
        }
        return tokens.ToArray();
    }

    private static void Persist()
    {
        version++;
        if (settings == null) return;
        settings.TargetPresets.Value = library.Encode();
        settings.TargetPresetSlots.Value = library.EncodeSlots();
    }
}

internal sealed class TargetPresetHotkeys : ITickRunner
{
    private readonly CommandSettings settings;
    private KeyCode key1, key2, key3;
    private float nextKeyPoll;

    public TargetPresetHotkeys(CommandSettings config) => settings = config;

    public void Tick(float dt)
    {
        if (settings == null) return;
        float now = Time.unscaledTime;
        if (now >= nextKeyPoll)
        {
            nextKeyPoll = now + 0.25f;
            key1 = settings.TargetPresetKey1 != null ? settings.TargetPresetKey1.Value : KeyCode.None;
            key2 = settings.TargetPresetKey2 != null ? settings.TargetPresetKey2.Value : KeyCode.None;
            key3 = settings.TargetPresetKey3 != null ? settings.TargetPresetKey3.Value : KeyCode.None;
        }
        if (key1 == KeyCode.None && key2 == KeyCode.None && key3 == KeyCode.None) return;
        if (SceneSingleton<RadialMenuMain>.i == null ||
            SceneSingleton<TargetListSelector>.i == null ||
            !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
        if (InputFieldChecker.InsideInputField || GameplayUI.GameIsPaused ||
            RadialMenuMain.IsInUse() || LeaderboardMenu.IsOpen()) return;

        ApplyKey(key1, 0);
        ApplyKey(key2, 1);
        ApplyKey(key3, 2);
    }

    private static void ApplyKey(KeyCode key, int slot)
    {
        if (!ForeignMods.KeyDown(key)) return;
        string name = TargetPresetRuntime.QuickSlotName(slot);
        if (name.Length == 0) return;
        TargetPresetRuntime.TryApplyByName(SceneSingleton<TargetListSelector>.i, name);
    }
}

internal sealed class TargetPresetRadialPage : IRadialMenuPage
{

    public int EntryCount
    {
        get
        {
            if (!TargetPresetRuntime.WheelEnabled) return 0;
            TargetListSelector selector = SceneSingleton<TargetListSelector>.i;
            return TargetPresetRuntime.Ready(selector) ? TargetPresetRuntime.Library.Count : 0;
        }
    }

    public string EntryLabel(int index)
    {
        TargetListSelector selector = SceneSingleton<TargetListSelector>.i;
        TargetPresetSnapshot preset = TargetPresetRuntime.Library.At(index);
        if (preset == null || string.IsNullOrEmpty(preset.Name)) return "";
        return TargetPresetRuntime.ActiveName(selector) == preset.Name ? preset.Name + " [ON]" : preset.Name;
    }

    public bool EntryAllowed(int index) =>
        index >= 0 && index < TargetPresetRuntime.Library.Count &&
        TargetPresetRuntime.Ready(SceneSingleton<TargetListSelector>.i);

    public void InvokeEntry(int index)
    {
        TargetListSelector selector = SceneSingleton<TargetListSelector>.i;
        TargetPresetSnapshot preset = TargetPresetRuntime.Library.At(index);
        if (preset == null || string.IsNullOrEmpty(preset.Name)) return;
        TargetPresetRuntime.TryApplyByName(selector, preset.Name);
    }
}
