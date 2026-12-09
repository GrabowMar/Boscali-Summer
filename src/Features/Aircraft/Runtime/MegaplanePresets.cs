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
    Destroyer = 2
}

internal enum MegaplaneFighterKit : byte
{
    Standard = 0,
    Cap = 1,
    Strike = 2
}

// Selectable KY-44 Groza role presets (Cargo Groza, Carrier Groza, Destroyer Groza) inside the native
// LoadoutSelector, inspired by JFD-28 Courier's loadout strip organization. Selecting a role applies its
// curated fixed armament and hides the tedious individual gun/pylon rows, leaving only focused minor
// customisation for that role. All 11 native WeaponSelectors stay alive so native cost, mass, and sync work.
internal static class MegaplanePresets
{
    private const string StripObjectName = "BS_GrozaPresetStrip";
    private const string HiddenHolderName = "BS_GrozaHiddenSelectors";
    private const float CardWidth = 248f;

    private static readonly Color PanelColor = new Color(.035f, .062f, .052f, .95f);
    private static readonly Color ControlColor = new Color(.11f, .20f, .15f, 1f);
    private static readonly Color ActiveColor = new Color(.22f, .48f, .29f, 1f);
    private static readonly Color SecondaryColor = new Color(.12f, .22f, .24f, 1f);
    private static readonly Color TextColor = new Color(.78f, .96f, .82f, 1f);
    private static readonly Color MutedTextColor = new Color(.56f, .76f, .64f, 1f);
    private static readonly Color BorderColor = new Color(.42f, .68f, .49f, .65f);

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
        MegaplaneStores.DroneBaySlot,
        MegaplaneStores.VlsAftSlot,
        MegaplaneStores.TenderSlot,
    };

    private static readonly int[] DestroyerEditable =
    {
        MegaplaneStores.VlsForwardSlot,
        MegaplaneStores.VlsAftSlot,
        MegaplaneStores.Inboard,
    };

    private static bool forceExpandSaved;
    private static bool forceExpandOriginal;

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

    internal static string RoleTitle(MegaplaneRole role) => role switch
    {
        MegaplaneRole.Carrier => "CARRIER GROZA",
        MegaplaneRole.Destroyer => "DESTROYER GROZA",
        _ => "CARGO GROZA",
    };

    internal static string RoleSummary(MegaplaneRole role) => role switch
    {
        MegaplaneRole.Carrier => "Fixed: Escort & Remora racks, coils, flank rails",
        MegaplaneRole.Destroyer => "Fixed: Escort/gunpod racks, wing bay, coils, rails",
        _ => "Fixed: Self-defence racks, wing bay, coils, rails",
    };

    internal static MegaplaneRole InferRole(IList<WeaponMount> weapons)
    {
        if (weapons != null && weapons.Count > MegaplaneStores.BaySlot)
        {
            WeaponMount bay = weapons[MegaplaneStores.BaySlot];
            if (bay != null && bay.jsonKey != null)
            {
                if (bay.jsonKey == MegaplaneStores.BayKey(MegaplaneOutfit.Trident) ||
                    bay.jsonKey == MegaplaneCruiseBank.Key)
                    return MegaplaneRole.Destroyer;
                if (bay.jsonKey.StartsWith(MegaplaneOutfits.KeyPrefix + "Bay_", StringComparison.Ordinal))
                    return MegaplaneRole.Carrier;
            }
            bool hasCargo = weapons.Count > MegaplaneStores.CargoSlot && weapons[MegaplaneStores.CargoSlot] != null;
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
        return (MegaplaneRole)Mathf.Clamp(raw, 0, 2);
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
        _ => CargoEditable,
    };

    internal static void AttachToLoadoutSelector(
        LoadoutSelector selector,
        Aircraft preview,
        Transform strip,
        List<WeaponSelector> weaponSelectors,
        TMP_Dropdown dropdownStyle)
    {
        if (strip == null) return;

        Transform previous = strip.Find(StripObjectName);
        if (previous != null)
        {
            // Detach any hidden selectors back onto the strip before destroying our old container.
            Transform oldHidden = previous.Find(HiddenHolderName);
            if (oldHidden != null)
            {
                for (int i = oldHidden.childCount - 1; i >= 0; i--)
                    oldHidden.GetChild(i).SetParent(strip, false);
            }
            previous.gameObject.SetActive(false);
            previous.name = StripObjectName + "_Closing";
            Object.Destroy(previous.gameObject);
        }

        HorizontalLayoutGroup layout = strip.GetComponent<HorizontalLayoutGroup>();
        bool isGroza = MegaplaneTemplate.Is(preview);
        if (layout != null)
        {
            if (!forceExpandSaved)
            {
                forceExpandOriginal = layout.childForceExpandWidth;
                forceExpandSaved = true;
            }
            layout.childForceExpandWidth = isGroza ? false : forceExpandOriginal;
        }

        if (!isGroza || weaponSelectors == null || weaponSelectors.Count < MegaplaneStores.SlotCount)
            return;

        MegaplanePresetStrip view = BuildStrip(selector, preview, strip, weaponSelectors, dropdownStyle);
        if (view != null)
            view.InitializeRole();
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

    private static MegaplanePresetStrip BuildStrip(
        LoadoutSelector selector,
        Aircraft preview,
        Transform strip,
        List<WeaponSelector> weaponSelectors,
        TMP_Dropdown dropdownStyle)
    {
        RectTransform card = CreateRect(StripObjectName, strip);
        card.SetAsFirstSibling();

        LayoutElement sizing = card.gameObject.AddComponent<LayoutElement>();
        sizing.minWidth = CardWidth;
        sizing.preferredWidth = CardWidth;
        sizing.flexibleWidth = 0f;

        Image bg = card.gameObject.AddComponent<Image>();
        bg.color = PanelColor;
        bg.raycastTarget = true;

        Outline outline = card.gameObject.AddComponent<Outline>();
        outline.effectColor = BorderColor;
        outline.effectDistance = new Vector2(1f, -1f);
        outline.useGraphicAlpha = true;

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(6, 6, 5, 5);
        vlg.spacing = 4f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        TMP_Text fontSource = dropdownStyle != null ? dropdownStyle.captionText : null;
        Image spriteSource = dropdownStyle != null ? dropdownStyle.targetGraphic as Image : null;

        GameObject hiddenGo = new GameObject(HiddenHolderName);
        hiddenGo.transform.SetParent(card, false);
        hiddenGo.SetActive(false);

        MegaplanePresetStrip controller = card.gameObject.AddComponent<MegaplanePresetStrip>();
        controller.Bind(selector, preview, strip, hiddenGo.transform, weaponSelectors, dropdownStyle, fontSource, spriteSource);
        return controller;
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

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    internal sealed class MegaplanePresetStrip : MonoBehaviour
    {
        private LoadoutSelector selector;
        private Aircraft preview;
        private Transform strip;
        private Transform hiddenHolder;
        private List<WeaponSelector> weaponSelectors;
        private TMP_Dropdown styleDropdown;
        private TMP_Text fontSource;
        private Image spriteSource;

        private readonly Image[] roleBackgrounds = new Image[3];
        private TMP_Text summaryText;
        private Button bayOptionButton;
        private TMP_Text bayOptionText;
        private Button fighterKitButton;
        private TMP_Text fighterKitText;

        private MegaplaneRole currentRole;
        private bool applying;

        internal MegaplaneRole Role => currentRole;

        internal void Bind(
            LoadoutSelector owner,
            Aircraft aircraft,
            Transform stripTransform,
            Transform hidden,
            List<WeaponSelector> selectors,
            TMP_Dropdown dropdown,
            TMP_Text font,
            Image art)
        {
            selector = owner;
            preview = aircraft;
            strip = stripTransform;
            hiddenHolder = hidden;
            weaponSelectors = selectors;
            styleDropdown = dropdown;
            fontSource = font;
            spriteSource = art;
            BuildUi();
        }

        private void BuildUi()
        {
            TMP_Text header = AddLabel(transform, "Title", "GROZA PRESET", 13f, FontStyles.Bold, TextColor, 16f);
            header.alignment = TextAlignmentOptions.Center;

            // Three preset role buttons: CARGO | CARRIER | DESTROYER
            RectTransform roleRow = CreateRow("RoleButtons", 24f, 3f);
            string[] names = { "CARGO", "CARRIER", "DESTROYER" };
            for (int i = 0; i < 3; i++)
            {
                MegaplaneRole captured = (MegaplaneRole)i;
                (Button btn, Image img, _) = CreateButton(roleRow, "Role_" + names[i], names[i], 11f, ControlColor);
                btn.onClick.AddListener(() => SelectRole(captured, applyLoadout: true));
                roleBackgrounds[i] = img;
            }

            // Role-specific belly-bay option toggle (Carrier: Vortex/Revoker; Destroyer: Trident/Cruise)
            RectTransform bayRow = CreateRow("BayOptionRow", 22f, 3f);
            (bayOptionButton, _, bayOptionText) = CreateButton(bayRow, "BayOptionButton", "BAY", 11f, SecondaryColor);
            bayOptionButton.onClick.AddListener(CycleRoleBayOption);

            // Carrier-specific parasite fighter sortie kit button
            RectTransform kitRow = CreateRow("FighterKitRow", 22f, 3f);
            (fighterKitButton, _, fighterKitText) = CreateButton(kitRow, "FighterKitButton", "FIGHTER FIT: STANDARD", 10.5f, SecondaryColor);
            fighterKitButton.onClick.AddListener(CycleFighterKit);

            summaryText = AddLabel(transform, "Summary", "", 10f, FontStyles.Normal, MutedTextColor, 26f);
            summaryText.enableWordWrapping = true;
            summaryText.alignment = TextAlignmentOptions.Center;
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

            List<WeaponMount> targetWeapons = presets[index].loadout.weapons;
            if (targetWeapons == null) return;

            applying = true;
            try
            {
                int count = Mathf.Min(weaponSelectors.Count, targetWeapons.Count);
                for (int i = 0; i < count; i++)
                {
                    WeaponSelector control = weaponSelectors[i];
                    if (control == null) continue;
                    WeaponMount desired = targetWeapons[i];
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
                bool isTrident = m.jsonKey == MegaplaneStores.BayKey(MegaplaneOutfit.Trident);
                bool isCruise = m.jsonKey == MegaplaneCruiseBank.Key;
                bool isHeavy = isTrident || isCruise;
                if (role == MegaplaneRole.Carrier && !isHeavy) result.Add(m);
                else if (role == MegaplaneRole.Destroyer && isHeavy) result.Add(m);
            }
            return result;
        }

        internal void CycleRoleBayOption()
        {
            if (weaponSelectors == null || weaponSelectors.Count <= MegaplaneStores.BaySlot) return;
            List<WeaponMount> options = RoleBayOptions(currentRole);
            if (options.Count == 0) return;

            WeaponSelector bayControl = weaponSelectors[MegaplaneStores.BaySlot];
            if (bayControl == null) return;
            WeaponMount current = bayControl.GetValue();
            int idx = options.IndexOf(current);
            WeaponMount next = options[(idx + 1) % options.Count];

            applying = true;
            try
            {
                bayControl.SetValue(next);
                InvokeUpdateWeapons(selector);
            }
            finally
            {
                applying = false;
            }
            UpdateVisualState();
        }

        internal void CycleFighterKit()
        {
            MegaplaneFighterKit next = (MegaplaneFighterKit)(((int)CurrentFighterKit + 1) % 3);
            CurrentFighterKit = next;
            UpdateVisualState();
        }

        private void UpdateCardVisibility(MegaplaneRole role)
        {
            if (weaponSelectors == null || strip == null || hiddenHolder == null) return;
            int[] editable = EditableSlots(role);

            for (int i = 0; i < weaponSelectors.Count; i++)
            {
                WeaponSelector ws = weaponSelectors[i];
                if (ws == null) continue;
                bool show = Array.IndexOf(editable, i) >= 0;
                if (show)
                {
                    if (ws.transform.parent != strip) ws.transform.SetParent(strip, false);
                    ws.gameObject.SetActive(true);
                }
                else
                {
                    if (ws.transform.parent != hiddenHolder) ws.transform.SetParent(hiddenHolder, false);
                }
            }
            transform.SetAsFirstSibling();
        }

        private void UpdateVisualState()
        {
            for (int i = 0; i < 3; i++)
            {
                bool active = (int)currentRole == i;
                if (roleBackgrounds[i] != null) roleBackgrounds[i].color = active ? ActiveColor : ControlColor;
            }

            if (summaryText != null)
                summaryText.text = RoleSummary(currentRole);

            bool showBayToggle = currentRole == MegaplaneRole.Carrier || currentRole == MegaplaneRole.Destroyer;
            if (bayOptionButton != null)
            {
                bayOptionButton.transform.parent.gameObject.SetActive(showBayToggle);
                if (showBayToggle && bayOptionText != null)
                    bayOptionText.text = FormatBayCaption();
            }

            if (fighterKitButton != null)
            {
                bool showKit = currentRole == MegaplaneRole.Carrier;
                fighterKitButton.transform.parent.gameObject.SetActive(showKit);
                if (showKit && fighterKitText != null)
                    fighterKitText.text = "FIGHTER FIT: " + FighterKitLabel(CurrentFighterKit);
            }
        }

        internal string FormatBayCaption()
        {
            WeaponMount bay = weaponSelectors != null && weaponSelectors.Count > MegaplaneStores.BaySlot && weaponSelectors[MegaplaneStores.BaySlot] != null
                ? weaponSelectors[MegaplaneStores.BaySlot].GetValue()
                : null;
            if (currentRole == MegaplaneRole.Carrier)
            {
                if (bay == null) return "FIGHTERS: NONE";
                if (bay.jsonKey == MegaplaneStores.BayKey("Fighter1")) return "FIGHTERS: FS-12 REVOKER x2";
                if (bay.jsonKey == MegaplaneStores.BayKey("SmallFighter1")) return "FIGHTERS: FS-20 VORTEX x2";
                return "FIGHTERS: " + (bay.mountName ?? "PARASITE");
            }
            if (bay == null) return "BELLY BAY: EMPTY";
            if (bay.jsonKey == MegaplaneStores.BayKey(MegaplaneOutfit.Trident)) return "BELLY BAY: RG-240 TRIDENT";
            if (bay.jsonKey == MegaplaneCruiseBank.Key) return "BELLY BAY: ALM-C450 x24";
            return "BELLY BAY: " + (bay.mountName ?? "HEAVY");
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
            UpdateVisualState();
        }

        private RectTransform CreateRow(string name, float height, float spacing)
        {
            RectTransform row = CreateRect(name, transform);
            LayoutElement le = row.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            le.flexibleHeight = 0f;
            HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            return row;
        }

        private (Button Button, Image Bg, TMP_Text Label) CreateButton(Transform parent, string name, string caption, float fontSize, Color color)
        {
            RectTransform rect = CreateRect(name, parent);
            Image bg = rect.gameObject.AddComponent<Image>();
            bg.color = color;
            bg.raycastTarget = true;
            if (spriteSource != null && spriteSource.sprite != null)
            {
                bg.sprite = spriteSource.sprite;
                bg.type = Image.Type.Sliced;
            }
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            if (styleDropdown != null)
            {
                button.colors = styleDropdown.colors;
                button.transition = styleDropdown.transition;
            }

            RectTransform textRect = CreateRect("Label", rect);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(3f, 1f);
            textRect.offsetMax = new Vector2(-3f, -1f);
            TMP_Text label = textRect.gameObject.AddComponent<TextMeshProUGUI>();
            if (fontSource != null)
            {
                label.font = fontSource.font;
                label.fontSharedMaterial = fontSource.fontSharedMaterial;
            }
            label.text = caption;
            label.fontSize = fontSize;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = TextColor;
            label.enableWordWrapping = false;
            label.raycastTarget = false;
            return (button, bg, label);
        }

        private TMP_Text AddLabel(Transform parent, string name, string caption, float fontSize, FontStyles style, Color color, float height)
        {
            RectTransform rect = CreateRect(name, parent);
            LayoutElement le = rect.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            le.flexibleHeight = 0f;
            TMP_Text label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (fontSource != null)
            {
                label.font = fontSource.font;
                label.fontSharedMaterial = fontSource.fontSharedMaterial;
            }
            label.text = caption;
            label.fontSize = fontSize;
            label.fontStyle = style;
            label.color = color;
            label.raycastTarget = false;
            return label;
        }
    }
}
