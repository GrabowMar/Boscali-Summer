using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal readonly struct Ch56PodStripSnapshot
{
    public readonly Ch56PodKind ActivePod;
    public readonly string ActiveSubtitle;
    public readonly int ButtonCount;
    public readonly int VisibleCardCount;
    public readonly string[] ButtonLabels;
    public readonly Rect ScreenRect;

    public Ch56PodStripSnapshot(
        Ch56PodKind activePod,
        string activeSubtitle,
        int buttonCount,
        int visibleCardCount,
        string[] buttonLabels,
        Rect screenRect)
    {
        ActivePod = activePod;
        ActiveSubtitle = activeSubtitle;
        ButtonCount = buttonCount;
        VisibleCardCount = visibleCardCount;
        ButtonLabels = buttonLabels;
        ScreenRect = screenRect;
    }
}

/// <summary>
/// 1-click Dark-Avionics Modular Pod Selector Strip injected into Nuclear Option's native LoadoutSelector
/// for the CH-56 «Condor». Uses pure explicit RectTransform anchor placement (zero LayoutGroup/ContentSizeFitter,
/// zero LINQ, zero hot-loop Find*) while keeping all 5 native WeaponSelectors alive underneath so mass, drag, RCS,
/// UnitCargo CargoManagerUI, cost, saved presets, live 3-D hangar preview, and Mirage Networkloadout work natively.
/// </summary>
internal static class Ch56HangarPodStrip
{
    private const string StripObjectName = "BS_Ch56PodStrip";
    private const string HiddenHolderName = "BS_Ch56HiddenSelectors";

    private static readonly Color PanelBg = new Color(0.055f, 0.075f, 0.102f, 0.94f);
    private static readonly Color PanelBorder = new Color(0.220f, 0.455f, 0.575f, 0.80f);
    private static readonly Color HeaderAccent = new Color(0.320f, 0.820f, 0.930f, 0.88f);
    private static readonly Color SubtitleWellBg = new Color(0.032f, 0.046f, 0.066f, 0.96f);
    private static readonly Color SubtitleRuleColor = new Color(0.165f, 0.325f, 0.415f, 0.65f);

    private static readonly Color BtnIdleBorder = new Color(0.185f, 0.275f, 0.345f, 0.78f);
    private static readonly Color BtnIdleFill = new Color(0.078f, 0.108f, 0.145f, 0.96f);
    private static readonly Color BtnHoverBorder = new Color(0.340f, 0.620f, 0.760f, 0.92f);
    private static readonly Color BtnHoverFill = new Color(0.105f, 0.165f, 0.225f, 0.98f);
    private static readonly Color BtnIdleIndicator = new Color(0.155f, 0.235f, 0.295f, 0.55f);

    private static readonly Color CyanBorder = new Color(0.275f, 0.865f, 0.950f, 0.98f);
    private static readonly Color CyanFill = new Color(0.082f, 0.220f, 0.285f, 0.98f);
    private static readonly Color CyanIndicator = new Color(0.245f, 0.905f, 0.965f, 1.00f);

    private static readonly Color AmberBorder = new Color(0.955f, 0.695f, 0.220f, 0.98f);
    private static readonly Color AmberFill = new Color(0.245f, 0.170f, 0.068f, 0.98f);
    private static readonly Color AmberIndicator = new Color(0.975f, 0.715f, 0.210f, 1.00f);

    private static readonly Color InkBright = new Color(0.925f, 0.960f, 0.985f, 1.00f);
    private static readonly Color InkDim = new Color(0.680f, 0.765f, 0.830f, 0.94f);
    private static readonly Color InkCyan = new Color(0.455f, 0.875f, 0.960f, 1.00f);
    private static readonly Color InkAmber = new Color(0.975f, 0.765f, 0.335f, 1.00f);

    private static readonly Action<LoadoutSelector, bool> UpdateWeaponsMethod = BuildUpdateWeaponsDelegate();

    internal static Ch56PodStripView ActiveView { get; private set; }
    internal static bool HasLiveStrip => ActiveView != null && ActiveView.IsBound;

    internal static bool TrySelectPod(Ch56PodKind pod, bool applyPreset = true)
    {
        if (ActiveView == null || !ActiveView.IsBound) return false;
        ActiveView.SelectPod(pod, applyPreset);
        return true;
    }

    internal static bool TryClickPodButton(int podIndex)
    {
        if (ActiveView == null || !ActiveView.IsBound) return false;
        return ActiveView.ClickButton(podIndex);
    }

    internal static bool TryGetSnapshot(out Ch56PodStripSnapshot snapshot)
    {
        if (ActiveView == null || !ActiveView.IsBound)
        {
            snapshot = default;
            return false;
        }
        snapshot = ActiveView.BuildSnapshot();
        return true;
    }

    private static Action<LoadoutSelector, bool> BuildUpdateWeaponsDelegate()
    {
        MethodInfo method = GameRefs.AircraftRefs.LoadoutSelectorUpdateWeapons;
        if (method == null) return null;
        return AccessTools.MethodDelegate<Action<LoadoutSelector, bool>>(method);
    }

    private static Ch56PodKind SavedPod()
    {
        int raw = Ch56Settings.Current != null ? Ch56Settings.Current.DefaultPod.Value : 0;
        return (Ch56PodKind)Mathf.Clamp(raw, 0, (int)Ch56PodKind.EwDrone);
    }

    private static void SavePod(Ch56PodKind pod)
    {
        if (Ch56Settings.Current != null)
            Ch56Settings.Current.DefaultPod.Value = (int)pod;
    }

    private static bool UsesAmberAccent(Ch56PodKind pod) =>
        pod == Ch56PodKind.Gunship || pod == Ch56PodKind.Farp;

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
            Ch56PodStripView prevView = previous.GetComponent<Ch56PodStripView>();
            if (prevView != null && ActiveView == prevView) ActiveView = null;
            previous.gameObject.SetActive(false);
            previous.name = StripObjectName + "_Closing";
            Object.Destroy(previous.gameObject);
        }

        if (!Ch56Template.Is(preview) || weaponSelectors == null || weaponSelectors.Count < Ch56Domain.HardpointSetCount)
        {
            if (previous != null && strip is RectTransform nonCh56StripRt)
                LayoutRebuilder.MarkLayoutForRebuild(nonCh56StripRt);
            return;
        }

        WeaponSelector template = weaponSelectors[0];
        if (template == null) return;

        TMP_FontAsset font = null;
        Material fontMat = null;
        if (template.hardpointName != null)
        {
            font = template.hardpointName.font;
            fontMat = template.hardpointName.fontSharedMaterial;
        }
        else if (template.dropdownText != null)
        {
            font = template.dropdownText.font;
            fontMat = template.dropdownText.fontSharedMaterial;
        }

        float templateHeight = 96f;
        if (template.transform is RectTransform templateRt && templateRt.rect.height > 40f)
            templateHeight = templateRt.rect.height;

        GameObject rootGo = new GameObject(StripObjectName, typeof(RectTransform), typeof(CanvasRenderer));
        rootGo.layer = strip.gameObject.layer;
        RectTransform rootRt = (RectTransform)rootGo.transform;
        rootRt.SetParent(strip, false);
        rootRt.localScale = Vector3.one;
        rootRt.sizeDelta = new Vector2(560f, templateHeight);

        LayoutElement le = rootGo.AddComponent<LayoutElement>();
        le.minWidth = 340f;
        le.preferredWidth = 560f;
        le.flexibleWidth = 4.2f;
        le.minHeight = Mathf.Max(84f, templateHeight);
        le.preferredHeight = Mathf.Max(92f, templateHeight);

        var holder = new GameObject(HiddenHolderName);
        holder.SetActive(false);
        holder.transform.SetParent(rootRt, false);

        Ch56PodStripView view = rootGo.AddComponent<Ch56PodStripView>();
        view.BuildVisuals(rootRt, font, fontMat);
        view.Bind(selector, preview, strip, holder.transform, weaponSelectors);
        view.InitializeFromCurrentLoadout();
        ActiveView = view;
    }

    internal static void OnWeaponDropdownChanged(WeaponSelector changed, Aircraft preview)
    {
        if (changed == null || !Ch56Template.Is(preview)) return;
        Ch56PodStripView view = ActiveView;
        if (view != null && view.MatchesPreview(preview))
        {
            view.HandleSelectorChanged(changed);
            return;
        }
        Transform parent = changed.transform.parent;
        if (parent == null) return;
        Transform stripObj = parent.Find(StripObjectName);
        if (stripObj == null && parent.parent != null) stripObj = parent.parent.Find(StripObjectName);
        if (stripObj == null) return;
        Ch56PodStripView fallback = stripObj.GetComponent<Ch56PodStripView>();
        if (fallback != null) fallback.HandleSelectorChanged(changed);
    }

    private static void InvokeUpdateWeapons(LoadoutSelector selector)
    {
        if (selector == null) return;
        if (UpdateWeaponsMethod != null) UpdateWeaponsMethod(selector, true);
        selector.SaveDefaults();
    }

    private static Image MakeSolid(RectTransform parent, string name, Color color, bool raycast = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = raycast;
        return img;
    }

    private static TextMeshProUGUI MakeLabel(
        RectTransform parent,
        string name,
        string text,
        TMP_FontAsset font,
        Material fontMat,
        Color color,
        TextAlignmentOptions align,
        float minSize,
        float maxSize,
        FontStyles style)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        if (fontMat != null) tmp.fontSharedMaterial = fontMat;
        tmp.text = text ?? string.Empty;
        tmp.color = color;
        tmp.alignment = align;
        tmp.fontStyle = style;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = minSize;
        tmp.fontSizeMax = maxSize;
        tmp.fontSize = maxSize;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.richText = false;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void AnchorRect(
        RectTransform rt,
        float minX,
        float minY,
        float maxX,
        float maxY,
        float padL = 0f,
        float padB = 0f,
        float padR = 0f,
        float padT = 0f)
    {
        rt.anchorMin = new Vector2(minX, minY);
        rt.anchorMax = new Vector2(maxX, maxY);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(padL, padB);
        rt.offsetMax = new Vector2(-padR, -padT);
        rt.localScale = Vector3.one;
    }

    private sealed class PodButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal Ch56PodStripView Owner;
        internal int Index;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (Owner != null) Owner.SetHoveredIndex(Index);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (Owner != null) Owner.ClearHoveredIndex(Index);
        }
    }

    internal sealed class Ch56PodStripView : MonoBehaviour
    {
        private LoadoutSelector selector;
        private Aircraft preview;
        private Transform strip;
        private Transform hiddenHolder;
        private List<WeaponSelector> weaponSelectors;

        private Button[] podButtons;
        private Image[] podBorders;
        private Image[] podFills;
        private Image[] podIndicators;
        private TextMeshProUGUI[] podLabels;
        private TextMeshProUGUI activeBadgeText;
        private TextMeshProUGUI subtitleText;

        private Ch56PodKind currentPod;
        private int hoveredIndex = -1;
        private bool applying;

        private static readonly Vector3[] WorldCornersScratch = new Vector3[4];

        internal bool IsBound => selector != null && preview != null && weaponSelectors != null;
        internal Ch56PodKind CurrentPod => currentPod;
        internal string ActiveSubtitle => Ch56Domain.GetPodSpec(currentPod).StripSubtitle;
        internal int ButtonCount => podButtons != null ? podButtons.Length : 0;

        internal bool MatchesPreview(Aircraft candidate) => preview != null && preview == candidate;

        private void OnDestroy()
        {
            if (ActiveView == this) ActiveView = null;
        }

        internal void BuildVisuals(RectTransform rootRt, TMP_FontAsset font, Material fontMat)
        {
            // Outer border frame + inset dark-avionics plate (crisp 1.5 px border, zero LayoutGroup).
            Image outerBorder = MakeSolid(rootRt, "Border", PanelBorder, raycast: false);
            AnchorRect(outerBorder.rectTransform, 0f, 0f, 1f, 1f);

            Image innerPlate = MakeSolid(rootRt, "PanelBg", PanelBg, raycast: true);
            AnchorRect(innerPlate.rectTransform, 0f, 0f, 1f, 1f, 1.5f, 1.5f, 1.5f, 1.5f);

            Image topAccent = MakeSolid(innerPlate.rectTransform, "TopAccent", HeaderAccent, raycast: false);
            AnchorRect(topAccent.rectTransform, 0f, 1f, 1f, 1f, 0f, -2f, 0f, 0f);

            // Header row: left system title + right active-pod status badge.
            TextMeshProUGUI headerTitle = MakeLabel(
                innerPlate.rectTransform, "HeaderTitle", "SPINE BAY · MODULAR POD",
                font, fontMat, InkCyan, TextAlignmentOptions.MidlineLeft, 6.5f, 12f, FontStyles.Bold);
            AnchorRect(headerTitle.rectTransform, 0f, 0.74f, 0.62f, 0.97f, 8f, 0f, 4f, 2f);

            activeBadgeText = MakeLabel(
                innerPlate.rectTransform, "ActiveBadge", "ACTIVE · 0 · BARE",
                font, fontMat, InkCyan, TextAlignmentOptions.MidlineRight, 6.5f, 11.5f, FontStyles.Bold);
            AnchorRect(activeBadgeText.rectTransform, 0.62f, 0.74f, 1f, 0.97f, 4f, 0f, 8f, 2f);

            // 6 equal-width 1-click pod buttons arranged via normalized horizontal anchors.
            int count = Ch56Domain.Pods.Length;
            podButtons = new Button[count];
            podBorders = new Image[count];
            podFills = new Image[count];
            podIndicators = new Image[count];
            podLabels = new TextMeshProUGUI[count];

            const float marginX = 0.014f;
            const float gapX = 0.007f;
            float usableW = 1f - 2f * marginX - gapX * (count - 1);
            float btnW = usableW / count;

            for (int i = 0; i < count; i++)
            {
                Ch56PodSpec spec = Ch56Domain.Pods[i];
                float x0 = marginX + i * (btnW + gapX);
                float x1 = x0 + btnW;

                Image borderImg = MakeSolid(innerPlate.rectTransform, "BS_Ch56PodBtn_" + i, BtnIdleBorder, raycast: true);
                AnchorRect(borderImg.rectTransform, x0, 0.30f, x1, 0.72f);

                Button btn = borderImg.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.targetGraphic = borderImg;
                int capturedIdx = i;
                btn.onClick.AddListener(() => SelectPod((Ch56PodKind)capturedIdx, applyPreset: true));

                PodButtonHover hover = borderImg.gameObject.AddComponent<PodButtonHover>();
                hover.Owner = this;
                hover.Index = i;

                Image fillImg = MakeSolid(borderImg.rectTransform, "Fill", BtnIdleFill, raycast: false);
                AnchorRect(fillImg.rectTransform, 0f, 0f, 1f, 1f, 1f, 1f, 1f, 1f);

                Image indicatorImg = MakeSolid(fillImg.rectTransform, "Indicator", BtnIdleIndicator, raycast: false);
                AnchorRect(indicatorImg.rectTransform, 0f, 0f, 1f, 0f, 0f, 0f, 0f, -3f);

                TextMeshProUGUI lbl = MakeLabel(
                    fillImg.rectTransform, "Label", spec.StripButtonLabel,
                    font, fontMat, InkDim, TextAlignmentOptions.Center, 6.5f, 11.5f, FontStyles.Bold);
                AnchorRect(lbl.rectTransform, 0f, 0f, 1f, 1f, 3f, 3f, 3f, 1f);

                podButtons[i] = btn;
                podBorders[i] = borderImg;
                podFills[i] = fillImg;
                podIndicators[i] = indicatorImg;
                podLabels[i] = lbl;
            }

            // Bottom recessed subtitle bar explaining exact role unlocks for the active (or hovered) pod.
            Image subWell = MakeSolid(innerPlate.rectTransform, "SubtitleWell", SubtitleWellBg, raycast: false);
            AnchorRect(subWell.rectTransform, 0.014f, 0.05f, 0.986f, 0.26f);

            Image subRule = MakeSolid(subWell.rectTransform, "SubtitleRule", SubtitleRuleColor, raycast: false);
            AnchorRect(subRule.rectTransform, 0f, 1f, 1f, 1f, 0f, -1f, 0f, 0f);

            subtitleText = MakeLabel(
                subWell.rectTransform, "SubtitleText", Ch56Domain.GetPodSpec(Ch56PodKind.Bare).StripSubtitle,
                font, fontMat, InkBright, TextAlignmentOptions.MidlineLeft, 6.5f, 11f, FontStyles.Normal);
            AnchorRect(subtitleText.rectTransform, 0f, 0f, 1f, 1f, 7f, 0f, 7f, 1f);
        }

        internal void Bind(
            LoadoutSelector owner,
            Aircraft aircraft,
            Transform stripTransform,
            Transform hidden,
            List<WeaponSelector> selectors)
        {
            selector = owner;
            preview = aircraft;
            strip = stripTransform;
            hiddenHolder = hidden;
            weaponSelectors = selectors;
        }

        internal void InitializeFromCurrentLoadout()
        {
            Ch56PodKind inferred = DetectCurrentPod();
            bool allEmpty = true;
            if (weaponSelectors != null)
            {
                for (int i = 0; i < weaponSelectors.Count; i++)
                {
                    if (weaponSelectors[i] != null && weaponSelectors[i].GetValue() != null)
                    {
                        allEmpty = false;
                        break;
                    }
                }
            }
            if (allEmpty)
                SelectPod(SavedPod(), applyPreset: true);
            else
                SelectPod(inferred, applyPreset: false);
        }

        internal bool ClickButton(int podIndex)
        {
            if (podButtons == null || podIndex < 0 || podIndex >= podButtons.Length || podButtons[podIndex] == null)
                return false;
            podButtons[podIndex].onClick.Invoke();
            return true;
        }

        internal void SetHoveredIndex(int index)
        {
            if (hoveredIndex == index) return;
            hoveredIndex = index;
            RefreshVisualState();
        }

        internal void ClearHoveredIndex(int index)
        {
            if (hoveredIndex != index) return;
            hoveredIndex = -1;
            RefreshVisualState();
        }

        private Ch56PodKind DetectCurrentPod()
        {
            if (weaponSelectors == null || weaponSelectors.Count < 2) return Ch56PodKind.Bare;
            WeaponMount m0 = weaponSelectors[Ch56Domain.CargoBaySlot] != null ? weaponSelectors[Ch56Domain.CargoBaySlot].GetValue() : null;
            WeaponMount m1 = weaponSelectors[Ch56Domain.MissionPodSlot] != null ? weaponSelectors[Ch56Domain.MissionPodSlot].GetValue() : null;
            return Ch56PodRules.DetectActivePod(m0 != null ? m0.jsonKey : null, m1 != null ? m1.jsonKey : null);
        }

        internal void SelectPod(Ch56PodKind pod, bool applyPreset)
        {
            if (pod != Ch56PodKind.Cargo)
                CloseCargoManagerIfOpen();

            currentPod = pod;
            SavePod(pod);

            if (applyPreset)
                ApplyPodPreset(pod);
            else
                SanitizeIncompatibleStubs(pod);

            UpdateCardVisibility(pod);
            RefreshVisualState();
        }

        private void CloseCargoManagerIfOpen()
        {
            if (weaponSelectors == null || weaponSelectors.Count <= Ch56Domain.CargoBaySlot) return;
            WeaponSelector cargoWs = weaponSelectors[Ch56Domain.CargoBaySlot];
            if (cargoWs == null || cargoWs.cargoManagerUI == null) return;
            if (cargoWs.cargoManagerUI.gameObject.activeSelf)
                cargoWs.ManageCargo();
        }

        private void ApplyPodPreset(Ch56PodKind pod)
        {
            if (preview == null || preview.definition == null || preview.definition.aircraftParameters == null || weaponSelectors == null)
                return;

            StandardLoadout[] presets = preview.definition.aircraftParameters.StandardLoadouts;
            int idx = (int)pod;
            if (presets == null || idx < 0 || idx >= presets.Length || presets[idx] == null || presets[idx].loadout == null)
                return;

            List<Loadout.Mount> targetMounts = presets[idx].loadout.mounts;
            if (targetMounts == null) return;

            applying = true;
            try
            {
                // Clear every selector slot first so no stale stub store or opposite spine pod survives the swap.
                for (int i = 0; i < weaponSelectors.Count; i++)
                {
                    WeaponSelector ws = weaponSelectors[i];
                    if (ws == null) continue;
                    WeaponMount target = i < targetMounts.Count ? targetMounts[i].WeaponMount : null;
                    ws.SetValue(target);
                }

                // Invoke LoadoutSelector.UpdateWeapons(true) -> spawns live 3-D preview pod/stubs,
                // updates WeaponSelector.SetInteractable for all 5 hardpoints, and recalculates mass/RCS/cost!
                InvokeUpdateWeapons(selector);
                RefreshAllDropdownCaptions();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("Ch56.PodPresetApply", ex);
            }
            finally
            {
                applying = false;
            }
        }

        private void SanitizeIncompatibleStubs(Ch56PodKind pod)
        {
            if (weaponSelectors == null || weaponSelectors.Count < Ch56Domain.HardpointSetCount) return;
            var keys = new string[Ch56Domain.HardpointSetCount];
            for (int i = 0; i < Ch56Domain.HardpointSetCount; i++)
            {
                WeaponMount m = weaponSelectors[i] != null ? weaponSelectors[i].GetValue() : null;
                keys[i] = m != null ? m.jsonKey : null;
            }
            List<int> invalid = Ch56PodRules.FindInvalidSlots(keys);
            if (invalid.Count == 0) return;

            applying = true;
            try
            {
                for (int i = 0; i < invalid.Count; i++)
                {
                    int slot = invalid[i];
                    if (slot >= 0 && slot < weaponSelectors.Count && weaponSelectors[slot] != null)
                        weaponSelectors[slot].SetValue(null);
                }
                InvokeUpdateWeapons(selector);
                RefreshAllDropdownCaptions();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("Ch56.PodSanitize", ex);
            }
            finally
            {
                applying = false;
            }
        }

        private void RefreshAllDropdownCaptions()
        {
            if (weaponSelectors == null) return;
            for (int i = 0; i < weaponSelectors.Count; i++)
            {
                WeaponSelector ws = weaponSelectors[i];
                if (ws != null && ws.dropdown != null)
                    ws.dropdown.RefreshShownValue();
            }
        }

        private void UpdateCardVisibility(Ch56PodKind pod)
        {
            if (weaponSelectors == null || strip == null || hiddenHolder == null) return;
            int[] visible = Ch56PodRules.VisibleSlotsForPod(pod);

            for (int i = 0; i < weaponSelectors.Count; i++)
            {
                WeaponSelector ws = weaponSelectors[i];
                if (ws != null && Array.IndexOf(visible, i) < 0)
                    ws.transform.SetParent(hiddenHolder, false);
            }
            for (int k = 0; k < visible.Length; k++)
            {
                int slot = visible[k];
                if (slot < 0 || slot >= weaponSelectors.Count) continue;
                WeaponSelector ws = weaponSelectors[slot];
                if (ws == null) continue;
                ws.transform.SetParent(strip, false);
                ws.transform.SetAsLastSibling();
                ws.gameObject.SetActive(true);
            }
            transform.SetAsFirstSibling();
            if (strip is RectTransform stripRt)
                LayoutRebuilder.MarkLayoutForRebuild(stripRt);
        }

        private void RefreshVisualState()
        {
            if (podButtons == null) return;
            int activeIdx = (int)currentPod;
            bool activeAmber = UsesAmberAccent(currentPod);

            for (int i = 0; i < podButtons.Length; i++)
            {
                bool isActive = i == activeIdx;
                bool isHovered = i == hoveredIndex && !isActive;
                bool useAmber = UsesAmberAccent((Ch56PodKind)i);

                if (podBorders[i] != null)
                {
                    podBorders[i].color = isActive
                        ? (useAmber ? AmberBorder : CyanBorder)
                        : (isHovered ? BtnHoverBorder : BtnIdleBorder);
                }
                if (podFills[i] != null)
                {
                    podFills[i].color = isActive
                        ? (useAmber ? AmberFill : CyanFill)
                        : (isHovered ? BtnHoverFill : BtnIdleFill);
                }
                if (podIndicators[i] != null)
                {
                    podIndicators[i].color = isActive
                        ? (useAmber ? AmberIndicator : CyanIndicator)
                        : (isHovered ? BtnHoverBorder : BtnIdleIndicator);
                }
                if (podLabels[i] != null)
                {
                    podLabels[i].color = isActive
                        ? (useAmber ? InkAmber : InkBright)
                        : (isHovered ? InkBright : InkDim);
                }
            }

            Ch56PodSpec activeSpec = Ch56Domain.GetPodSpec(currentPod);
            if (activeBadgeText != null)
            {
                activeBadgeText.text = "ACTIVE · " + activeSpec.StripButtonLabel;
                activeBadgeText.color = activeAmber ? InkAmber : InkCyan;
            }

            if (subtitleText != null)
            {
                int displayIdx = hoveredIndex >= 0 && hoveredIndex < Ch56Domain.Pods.Length ? hoveredIndex : activeIdx;
                Ch56PodSpec shown = Ch56Domain.GetPodSpec((Ch56PodKind)displayIdx);
                subtitleText.text = shown.StripSubtitle;
                subtitleText.color = displayIdx == activeIdx
                    ? (activeAmber ? InkAmber : InkBright)
                    : InkCyan;
            }
        }

        internal void HandleSelectorChanged(WeaponSelector changed)
        {
            if (applying || weaponSelectors == null) return;
            int idx = weaponSelectors.IndexOf(changed);
            if (idx < 0) return;

            if (idx == Ch56Domain.CargoBaySlot || idx == Ch56Domain.MissionPodSlot)
            {
                SelectPod(DetectCurrentPod(), applyPreset: false);
                return;
            }

            if (idx >= Ch56Domain.StubInboardSlot && idx <= Ch56Domain.StubEwSlot)
            {
                WeaponMount chosen = changed.GetValue();
                if (chosen != null && !Ch56PodRules.IsStoreAllowedOnStub(currentPod, idx, chosen.jsonKey))
                {
                    applying = true;
                    try
                    {
                        changed.SetValue(null);
                        InvokeUpdateWeapons(selector);
                        RefreshAllDropdownCaptions();
                    }
                    catch (Exception ex)
                    {
                        ModLog.WarnOnce("Ch56.StubReject", ex);
                    }
                    finally
                    {
                        applying = false;
                    }
                }
            }
        }

        internal Ch56PodStripSnapshot BuildSnapshot()
        {
            int count = podButtons != null ? podButtons.Length : 0;
            var labels = new string[count];
            for (int i = 0; i < count; i++)
                labels[i] = podLabels != null && i < podLabels.Length && podLabels[i] != null ? podLabels[i].text : string.Empty;

            int visibleCards = 0;
            if (weaponSelectors != null && strip != null)
            {
                for (int i = 0; i < weaponSelectors.Count; i++)
                {
                    WeaponSelector ws = weaponSelectors[i];
                    if (ws != null && ws.transform.parent == strip && ws.gameObject.activeInHierarchy)
                        visibleCards++;
                }
            }

            Rect screenRect = default;
            if (transform is RectTransform rt)
            {
                rt.GetWorldCorners(WorldCornersScratch);
                float minX = WorldCornersScratch[0].x;
                float minY = WorldCornersScratch[0].y;
                float maxX = WorldCornersScratch[2].x;
                float maxY = WorldCornersScratch[2].y;
                screenRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
            }

            return new Ch56PodStripSnapshot(
                currentPod,
                ActiveSubtitle,
                count,
                visibleCards,
                labels,
                screenRect);
        }
    }
}
