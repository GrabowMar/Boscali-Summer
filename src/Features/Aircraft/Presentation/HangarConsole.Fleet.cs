using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed partial class HangarConsole
{
    private readonly HangarSearch fleetSearch = new();
    private readonly HashSet<AircraftSelectionButton> hidden = new();
    private TMP_InputField fleetQuery;
    private AvControl atBase, owned, withPresets, clearFleet;
    private float nextFleetRefresh, gridSpan;
    private HangarGridLayout gridLayout;

    private void BuildFleet(RectTransform root)
    {
        var field = new AvField(root, "Find aircraft by code or name", 48, null);
        field.MatchMenu(skin);
        AvLay.Place(field.Rect, 0, 0, 340, 32);
        fleetQuery = field.Rect.GetComponent<TMP_InputField>();
        fleetQuery.richText = false;
        fleetQuery.restoreOriginalTextOnEscape = true;
        fleetQuery.onValueChanged.AddListener(query =>
        {
            fleetSearch.Set(query);
            nextFleetRefresh = 0f;
        });
        fleetQuery.onEndEdit.AddListener(_ => MapTool.TypingUntilFrame = Time.frameCount + 1);
        clearFleet = Button(root, 345, 0, 85, 32, "Clear", ClearFleet);
        atBase = Button(root, 0, 38, 143, 30, "At this base", () => ToggleFleet(atBase));
        owned = Button(root, 145, 38, 126, 30, "Owned", () => ToggleFleet(owned));
        withPresets = Button(root, 273, 38, 157, 30, "With presets", () => ToggleFleet(withPresets));
    }

    private void RevealInventory()
    {
        AircraftInventoryMenu inventory = menu.aircraftInventoryMenu;
        if (inventory == null) return;
        if (!inventory.gameObject.activeSelf) menu.AircraftManagementToggle();
        if (inventory.buttonsContainer != null && !inventory.buttonsContainer.gameObject.activeSelf)
            inventory.ToggleAircraftButtons();
    }

    private void ToggleFleet(AvControl filter)
    {
        filter.Latched = !filter.Latched;
        RefreshFleet();
    }

    private void ClearFleet()
    {
        atBase.Latched = owned.Latched = withPresets.Latched = false;
        fleetQuery.text = "";
        RefreshFleet();
    }

    private bool HasPresets(AircraftDefinition type)
    {
        for (int i = 0; i < HangarPresets.Slots; i++)
            if (presets.Get(type.jsonKey, i) != null) return true;
        return false;
    }

    // Only the original buttons participate. The game retains ordering, ownership badges,
    // tooltips, purchase state, clicks and selection, including unavailable aircraft.
    private void RefreshFleet()
    {
        nextFleetRefresh = Time.unscaledTime + .5f;
        AircraftInventoryMenu inventory = menu.aircraftInventoryMenu;
        if (inventory == null || inventory.listAircraftButtons == null ||
            !(inventory.buttonsContainer is RectTransform container) || menu.localPlayer == null) return;

        if (gridLayout == null || gridLayout.transform != container)
        {
            RestoreInventory();
            if (gridLayout != null) Destroy(gridLayout);
            gridLayout = container.gameObject.AddComponent<HangarGridLayout>();
            gridLayout.SetSpan(gridSpan);
        }
        bool dirty = !gridLayout.enabled;
        gridLayout.enabled = true;
        int matches = 0, total = 0;
        foreach (AircraftSelectionButton button in inventory.listAircraftButtons)
        {
            if (button == null || button.definition == null) continue;
            AircraftDefinition type = button.definition;
            if (!button.gameObject.activeSelf && !hidden.Contains(button)) continue;
            total++;
            bool show = fleetSearch.Matches(type.code, type.unitName) &&
                (!atBase.Latched || menu.CanFlyAircraft(type)) &&
                (!owned.Latched || menu.localPlayer.OwnsAirframe(type, true)) &&
                (!withPresets.Latched || HasPresets(type));
            if (show != button.gameObject.activeSelf)
            {
                if (show) hidden.Remove(button);
                else hidden.Add(button);
                button.gameObject.SetActive(show);
                dirty = true;
            }
            if (!show) continue;
            var cell = (RectTransform)button.transform;
            if (matches == gridLayout.Cells.Count) { gridLayout.Cells.Add(cell); dirty = true; }
            else if (gridLayout.Cells[matches] != cell) { gridLayout.Cells[matches] = cell; dirty = true; }
            matches++;
        }
        if (gridLayout.Cells.Count > matches)
        {
            gridLayout.Cells.RemoveRange(matches, gridLayout.Cells.Count - matches);
            dirty = true;
        }
        if (dirty)
        {
            // The native refresh can rebuild just the buttons while the parent fitter
            // still reserves the filtered row count. Size the whole inventory together.
            var root = (RectTransform)inventory.transform;
            if (CanvasUpdateRegistry.IsRebuildingLayout()) LayoutRebuilder.MarkLayoutForRebuild(root);
            else LayoutRebuilder.ForceRebuildLayoutImmediate(root);
        }
        bool filtering = !string.IsNullOrWhiteSpace(fleetQuery.text) || atBase.Latched || owned.Latched || withPresets.Latched;
        clearFleet.Interactable = filtering;
        tabs[Filters].Label = filtering && page != Filters ? "Filters " + matches + "/" + total : "Filters";
        if (page == Filters)
        {
            AvText.Set(title, "Filter aircraft");
            AvText.Set(detail, matches == 0 ? "No matches" : matches + " / " + total + " shown");
        }
        if (!owned.Latched && !atBase.Latched) nextFleetRefresh = float.PositiveInfinity;
    }

    private void RestoreInventory()
    {
        if (gridLayout == null || !gridLayout.enabled) return;
        gridLayout.enabled = false;
        gridLayout.Cells.Clear();
        foreach (AircraftSelectionButton button in hidden)
            if (button != null) button.gameObject.SetActive(true);
        hidden.Clear();
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)gridLayout.transform);
    }
}

// Run after the stock grid in Unity's own layout pass, including the forced rebuild in
// AircraftInventoryMenu.Refresh. Its original layout and settings stay intact for teardown.
internal sealed class HangarGridLayout : MonoBehaviour, ILayoutGroup, ILayoutElement
{
    internal const float Pitch = 65f;
    internal readonly List<RectTransform> Cells = new();
    private float span;

    // Let the native ContentSizeFitter follow the three visible rows. Its stock grid
    // would otherwise keep reserving space (and catching clicks) for a fourth row.
    public int layoutPriority => 1;
    public float minWidth => -1f;
    public float preferredWidth => -1f;
    public float flexibleWidth => -1f;
    public float flexibleHeight => -1f;
    public float minHeight => preferredHeight;
    public float preferredHeight { get; private set; }

    public void CalculateLayoutInputHorizontal() { }
    public void CalculateLayoutInputVertical()
    {
        var grid = new HangarGrid(Cells.Count);
        preferredHeight = grid.Rows == 0 ? 0f : grid.Rows * CellPitch(grid) + 5f;
    }

    private float CellPitch(HangarGrid grid) => Mathf.Min(Pitch, span / grid.Columns);

    internal void SetSpan(float width)
    {
        if (Mathf.Approximately(span, width)) return;
        span = width;
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
    }

    public void SetLayoutHorizontal() { }

    public void SetLayoutVertical()
    {
        if (Cells.Count == 0 || span <= 0f) return;
        var grid = new HangarGrid(Cells.Count);
        float pitch = CellPitch(grid);
        float size = pitch * (60f / Pitch);
        float center = ((RectTransform)transform).rect.width * .5f;
        for (int i = 0; i < Cells.Count; i++)
        {
            RectTransform cell = Cells[i];
            if (cell == null) continue;
            cell.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Left, center + grid.Offset(i) * pitch - size * .5f, size);
            cell.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, 5f + grid.Row(i) * pitch, size);
        }
    }
}
