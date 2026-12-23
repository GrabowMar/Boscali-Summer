using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal enum MegaplaneRole : byte
{
    Cargo = 0,
    Carrier = 1,
    Destroyer = 2,
    Awacs = 3
}

internal enum MegaplaneFighterKit : byte
{
    Standard = 0,
    Cap = 1,
    Strike = 2
}

// Selectable KY-44 Groza role presets inside the native LoadoutSelector, as copies of its own station dropdowns.
// Selecting a role applies its curated armament and hides the other gun/pylon rows. All 12 native
// WeaponSelectors stay alive so native cost, mass, and sync work.
internal static class MegaplanePresets
{
    private const string StripObjectName = "BS_GrozaPresetStrip";
    private const string HiddenHolderName = "BS_GrozaHiddenSelectors";

    private static readonly Action<LoadoutSelector, bool> UpdateWeaponsMethod =
        BuildUpdateWeaponsDelegate();

    private static readonly int[] CargoEditable =
    {
        MegaplaneStores.CargoSlot,
        MegaplaneStores.TroopSlot,
        MegaplaneStores.TenderSlot,
        MegaplaneStores.VlsForwardSlot,
    };

    private static readonly int[] CarrierEditable =
    {
        MegaplaneStores.BaySlot,
        MegaplaneStores.CargoSlot,
        MegaplaneStores.DroneBaySlot,
        MegaplaneStores.VlsAftSlot,
        MegaplaneStores.TenderSlot,
    };

    private static readonly int[] DestroyerEditable =
    {
        MegaplaneStores.BaySlot,
        MegaplaneStores.VlsForwardSlot,
        MegaplaneStores.VlsAftSlot,
        MegaplaneStores.Inboard,
        MegaplaneStores.DroneBaySlot,
    };

    private static readonly int[] AwacsEditable =
    {
        MegaplaneStores.RadarSlot,
        MegaplaneStores.Inboard,
        MegaplaneStores.BaySlot,
        MegaplaneStores.TenderSlot,
    };

    private static Action<LoadoutSelector, bool> BuildUpdateWeaponsDelegate()
    {
        MethodInfo method = GameRefs.AircraftRefs.LoadoutSelectorUpdateWeapons;
        if (method == null) return null;
        return AccessTools.MethodDelegate<Action<LoadoutSelector, bool>>(method);
    }

    internal static MegaplaneFighterKit CurrentFighterKit
    {
        get
        {
            int raw = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.FighterKit.Value : 0;
            return (MegaplaneFighterKit)Mathf.Clamp(raw, 0, 2);
        }
        set
        {
            if (MegaplaneSettings.Current != null)
                MegaplaneSettings.Current.FighterKit.Value = (int)value;
        }
    }

    internal static string FighterKitLabel(MegaplaneFighterKit kit) => kit switch
    {
        MegaplaneFighterKit.Cap => "CAP (A2A)",
        MegaplaneFighterKit.Strike => "STRIKE (A2G)",
        _ => "STANDARD",
    };

    internal static MegaplaneRole InferRole(IList<WeaponMount> weapons)
    {
        if (weapons != null && weapons.Count > MegaplaneStores.BaySlot)
        {
            if (weapons.Count > MegaplaneStores.RadarSlot && weapons[MegaplaneStores.RadarSlot] != null) return MegaplaneRole.Awacs;
            WeaponMount bay = weapons[MegaplaneStores.BaySlot];
            if (bay != null && bay.jsonKey != null)
            {
                if (MegaplaneOutfits.IsHeavyBay(bay.jsonKey)) return MegaplaneRole.Destroyer;
                if (bay.jsonKey.StartsWith(MegaplaneOutfits.KeyPrefix + "Bay_", StringComparison.Ordinal))
                    return MegaplaneRole.Carrier;
            }
            WeaponMount hold = weapons[MegaplaneStores.CargoSlot];
            if (MegaplaneOutfits.IsOutfit(hold)) return MegaplaneRole.Carrier;
            bool hasCargo = hold != null;
            bool hasBothVls = weapons.Count > MegaplaneStores.VlsAftSlot &&
                weapons[MegaplaneStores.VlsForwardSlot] != null && weapons[MegaplaneStores.VlsAftSlot] != null;
            if (!hasCargo && hasBothVls) return MegaplaneRole.Destroyer;
        }
        return MegaplaneRole.Cargo;
    }

    internal static MegaplaneRole InferRole(IList<WeaponSelector> selectors)
    {
        if (selectors == null || selectors.Count == 0) return SavedRole();
        var mounts = new List<WeaponMount>(selectors.Count);
        for (int i = 0; i < selectors.Count; i++)
            mounts.Add(selectors[i] != null ? selectors[i].GetValue() : null);
        return InferRole(mounts);
    }

    private static MegaplaneRole SavedRole()
    {
        int raw = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.DefaultPreset.Value : 0;
        return (MegaplaneRole)Mathf.Clamp(raw, 0, 3);
    }

    private static void SaveRole(MegaplaneRole role)
    {
        if (MegaplaneSettings.Current != null)
            MegaplaneSettings.Current.DefaultPreset.Value = (int)role;
    }

    internal static int[] EditableSlots(MegaplaneRole role) => role switch
    {
        MegaplaneRole.Carrier => CarrierEditable,
        MegaplaneRole.Destroyer => DestroyerEditable,
        MegaplaneRole.Awacs => AwacsEditable,
        _ => CargoEditable,
    };

    internal static void AttachToLoadoutSelector(
        LoadoutSelector selector,
        Aircraft preview,
        Transform strip,
        List<WeaponSelector> weaponSelectors)
    {
        if (strip == null) return;

        Transform previous = strip.Find(StripObjectName);
        if (previous != null)
        {
            previous.GetComponent<MegaplanePresetStrip>().Close();
            previous.gameObject.SetActive(false);
            previous.name = StripObjectName + "_Closing";
            Object.Destroy(previous.gameObject);
        }

        if (!MegaplaneTemplate.Is(preview) || weaponSelectors == null || weaponSelectors.Count < MegaplaneStores.SlotCount)
            return;

        // An inactive holder keeps the copies' Awake from running before their WeaponSelector is stripped.
        var holder = new GameObject(HiddenHolderName);
        holder.SetActive(false);
        holder.transform.SetParent(strip, false);

        (GameObject cell, TMP_Dropdown role) = CloneCell(weaponSelectors[0], holder.transform, strip, StripObjectName,
            "PRESET", "Cargo", "Carrier", "Destroyer", "AWACS");
        (GameObject kitCell, TMP_Dropdown kit) = CloneCell(weaponSelectors[0], holder.transform, strip, StripObjectName + "_Kit",
            "FIGHTER FIT", FighterKitLabel(MegaplaneFighterKit.Standard), FighterKitLabel(MegaplaneFighterKit.Cap),
            FighterKitLabel(MegaplaneFighterKit.Strike));
        holder.transform.SetParent(cell.transform, false);

        MegaplanePresetStrip view = cell.AddComponent<MegaplanePresetStrip>();
        view.Bind(selector, preview, strip, holder.transform, weaponSelectors, role, kitCell, kit);
        view.InitializeRole();
    }

    // A station dropdown of the game's own, without the station behind it.
    private static (GameObject, TMP_Dropdown) CloneCell(
        WeaponSelector template, Transform holder, Transform strip, string name, string caption, params string[] options)
    {
        WeaponSelector copy = Object.Instantiate(template, holder);
        GameObject cell = copy.gameObject;
        TMP_Dropdown dropdown = copy.dropdown;
        copy.hardpointName.text = caption;
        copy.symmetryButton.gameObject.SetActive(false);
        Color textColor = copy.dropdownTextNormalColor;
        TMP_Text dropdownText = copy.dropdownText;
        Object.DestroyImmediate(copy);
        // Strip WeaponOptionHover from the cloned dropdown template so hovering preset rows cannot NRE on the destroyed WeaponSelector.
        foreach (WeaponOptionHover hover in cell.GetComponentsInChildren<WeaponOptionHover>(true))
            Object.DestroyImmediate(hover);

        dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(options));
        dropdown.interactable = true;
        dropdownText.color = textColor;
        LayoutElement sizing = cell.GetComponent<LayoutElement>();
        if (sizing != null) sizing.flexibleWidth = 3f;

        cell.name = name;
        cell.SetActive(true);
        cell.transform.SetParent(strip, false);
        return (cell, dropdown);
    }

    internal static void OnWeaponDropdownChanged(WeaponSelector changed, Aircraft preview)
    {
        if (changed == null || !MegaplaneTemplate.Is(preview)) return;
        Transform parent = changed.transform.parent;
        if (parent == null) return;
        Transform stripObj = parent.Find(StripObjectName);
        if (stripObj == null && parent.parent != null) stripObj = parent.parent.Find(StripObjectName);
        if (stripObj == null) return;
        MegaplanePresetStrip view = stripObj.GetComponent<MegaplanePresetStrip>();
        if (view != null) view.HandleSelectorChanged(changed);
    }

    // The avionics hangar console drives the strip instead of its own buttons.
    internal static MegaplanePresetStrip StripOf(LoadoutSelector selector)
    {
        Transform host = selector != null ? selector.backgroundTransform : null;
        Transform strip = host != null ? host.Find(StripObjectName) : null;
        return strip != null ? strip.GetComponent<MegaplanePresetStrip>() : null;
    }

    internal static void InvokeUpdateWeapons(LoadoutSelector selector)
    {
        if (selector == null) return;
        if (UpdateWeaponsMethod != null) UpdateWeaponsMethod(selector, true);
        selector.SaveDefaults();
    }

    internal sealed class MegaplanePresetStrip : MonoBehaviour
    {
        private LoadoutSelector selector;
        private Aircraft preview;
        private Transform strip;
        private Transform hiddenHolder;
        private List<WeaponSelector> weaponSelectors;
        private TMP_Dropdown roleDropdown;
        private TMP_Dropdown kitDropdown;
        private GameObject kitCell;

        private MegaplaneRole currentRole;
        private bool applying;

        internal MegaplaneRole Role => currentRole;

        internal void Bind(
            LoadoutSelector owner,
            Aircraft aircraft,
            Transform stripTransform,
            Transform hidden,
            List<WeaponSelector> selectors,
            TMP_Dropdown role,
            GameObject fighterKitCell,
            TMP_Dropdown fighterKit)
        {
            selector = owner;
            preview = aircraft;
            strip = stripTransform;
            hiddenHolder = hidden;
            weaponSelectors = selectors;
            roleDropdown = role;
            kitCell = fighterKitCell;
            kitDropdown = fighterKit;
            roleDropdown.onValueChanged.AddListener(i => SelectRole((MegaplaneRole)i, applyLoadout: true));
            kitDropdown.onValueChanged.AddListener(i => CurrentFighterKit = (MegaplaneFighterKit)i);
        }

        internal void Close()
        {
            if (kitCell == null) return;
            kitCell.SetActive(false);
            Object.Destroy(kitCell);
        }

        internal void InitializeRole()
        {
            MegaplaneRole inferred = InferRole(weaponSelectors);
            bool allEmpty = true;
            for (int i = 0; i < weaponSelectors.Count; i++)
            {
                if (weaponSelectors[i] != null && weaponSelectors[i].GetValue() != null)
                {
                    allEmpty = false;
                    break;
                }
            }
            if (allEmpty)
                SelectRole(SavedRole(), applyLoadout: true);
            else
                SelectRole(inferred, applyLoadout: false);
        }

        internal void SelectRole(MegaplaneRole role, bool applyLoadout)
        {
            currentRole = role;
            SaveRole(role);

            if (applyLoadout)
                ApplyPresetLoadout(role);

            UpdateCardVisibility(role);
            UpdateVisualState();
        }

        private void ApplyPresetLoadout(MegaplaneRole role)
        {
            if (preview == null || preview.definition == null || preview.definition.aircraftParameters == null)
                return;
            StandardLoadout[] presets = preview.definition.aircraftParameters.StandardLoadouts;
            int index = (int)role;
            if (presets == null || index < 0 || index >= presets.Length || presets[index] == null || presets[index].loadout == null)
                return;

            var targetWeapons = presets[index].loadout.mounts;
            if (targetWeapons == null) return;

            applying = true;
            try
            {
                int count = Mathf.Min(weaponSelectors.Count, targetWeapons.Count);
                for (int i = 0; i < count; i++)
                {
                    WeaponSelector control = weaponSelectors[i];
                    if (control == null) continue;
                    WeaponMount desired = targetWeapons[i].WeaponMount;
                    control.SetValue(desired);
                    // If an airbase restricts a preset's primary store, leave whatever the control accepted or clear it.
                    if (desired != null && control.GetValue() != desired)
                    {
                        WeaponMount fallback = FindRoleFallback(role, i);
                        if (fallback != null) control.SetValue(fallback);
                    }
                }
                InvokeUpdateWeapons(selector);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Megaplane] Preset apply failed: " + e.Message);
            }
            finally
            {
                applying = false;
            }
        }

        private WeaponMount FindRoleFallback(MegaplaneRole role, int slot)
        {
            if (slot != MegaplaneStores.BaySlot) return null;
            List<WeaponMount> options = RoleBayOptions(role);
            return options.Count > 0 ? options[0] : null;
        }

        private List<WeaponMount> RoleBayOptions(MegaplaneRole role)
        {
            var result = new List<WeaponMount>(2);
            List<WeaponMount> all = MegaplaneStores.Outfits(MegaplaneOutfit.Bay);
            for (int i = 0; i < all.Count; i++)
            {
                WeaponMount m = all[i];
                if (m == null || m.jsonKey == null) continue;
                if (role == (MegaplaneOutfits.IsHeavyBay(m.jsonKey) ? MegaplaneRole.Destroyer : MegaplaneRole.Carrier)) result.Add(m);
            }
            return result;
        }

        private void UpdateCardVisibility(MegaplaneRole role)
        {
            if (weaponSelectors == null || strip == null || hiddenHolder == null) return;
            int[] editable = EditableSlots(role);

            for (int i = 0; i < weaponSelectors.Count; i++)
            {
                WeaponSelector ws = weaponSelectors[i];
                if (ws != null && Array.IndexOf(editable, i) < 0) ws.transform.SetParent(hiddenHolder, false);
            }
            // Re-appended in table order, so a preset always lays its rows out the same way.
            foreach (int i in editable)
            {
                WeaponSelector ws = weaponSelectors[i];
                if (ws == null) continue;
                ws.transform.SetParent(strip, false);
                ws.transform.SetAsLastSibling();
                ws.gameObject.SetActive(true);
            }
            kitCell.transform.SetAsFirstSibling();
            transform.SetAsFirstSibling();
        }

        private void UpdateVisualState()
        {
            roleDropdown.SetValueWithoutNotify((int)currentRole);
            kitDropdown.SetValueWithoutNotify((int)CurrentFighterKit);
            kitCell.SetActive(currentRole == MegaplaneRole.Carrier);
        }

        internal void HandleSelectorChanged(WeaponSelector changed)
        {
            if (applying || weaponSelectors == null) return;
            int idx = weaponSelectors.IndexOf(changed);
            if (idx < 0) return;

            // In Destroyer mode, the single visible INBOARD STRIKE selector mirrors onto INBOARD STRIKE AFT
            // so the pilot equips all four inboard strike pylons in one click instead of two tedious rows.
            if (currentRole == MegaplaneRole.Destroyer && idx == MegaplaneStores.Inboard &&
                weaponSelectors.Count > MegaplaneStores.InboardAft)
            {
                WeaponSelector aft = weaponSelectors[MegaplaneStores.InboardAft];
                if (aft != null)
                {
                    applying = true;
                    try
                    {
                        aft.SetValue(changed.GetValue());
                        InvokeUpdateWeapons(selector);
                    }
                    finally
                    {
                        applying = false;
                    }
                }
            }
            // A belly bay of the other class changes the role, and with it the rows on show.
            if (idx == MegaplaneStores.BaySlot && changed.GetValue() != null)
                SelectRole(InferRole(weaponSelectors), applyLoadout: false);
        }
    }
}
