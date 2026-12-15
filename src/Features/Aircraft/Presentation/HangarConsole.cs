using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// A single expandable toolbar inside the real selection menu. Its controls, dialogs, preview,
// dropdowns and launch checks stay live, including aircraft-specific UI such as the Groza's.
internal sealed partial class HangarConsole : MonoBehaviour
{
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<string> SavedPresets;
    private static HangarConsole live;

    private AircraftSelectionMenu menu;
    private LoadoutSelector selector;
    private Aircraft aircraft;
    private AircraftDefinition Definition => aircraft != null ? aircraft.definition : null;
    private string Key => Definition != null ? Definition.jsonKey : null;
    private TuningReadout readout;
    private HangarPresets presets;
    private HangarPreset current, initial;
    private bool pending, allowed, updating;
    private int revision;
    private readonly List<HangarPreset> undo = new(), redo = new();
    private const int HistoryLimit = 12;

    public static void Attach(AircraftSelectionMenu menu)
    {
        if (menu == null || Application.isBatchMode || Enabled == null || menu.loadoutSelector == null ||
            !(menu.transform is RectTransform) || menu.GetComponent<HangarConsole>() != null) return;
        var tools = menu.gameObject.AddComponent<HangarConsole>();
        try
        {
            tools.menu = menu;
            tools.selector = menu.loadoutSelector;
            tools.presets = HangarPresets.Parse(SavedPresets.Value);
            tools.Build((RectTransform)menu.transform);
            tools.selector.onLoadoutChange += tools.NativeChanged;
            tools.selector.liveryDropdown.onValueChanged.AddListener(tools.NativePaint);
            // A mission restart can open a new menu before the old one releases the shared feed.
            if (live != null) live.RestoreLog();
            live = tools;
            tools.BeginPreview();
        }
        catch (Exception e)
        {
            tools.Close();
            ModLog.WarnOnce("Hangar.Attach", e);
        }
    }

    public static void OnPreviewSpawned(AircraftSelectionMenu menu)
    {
        if (menu == null || menu.previewAircraft == null) return;
        if (live != null && live.menu == menu) live.BeginPreview();
        else Fit(menu.previewAircraft);
    }

    internal static void CloseAll()
    {
        if (live != null) live.Close();
    }

    private void Close()
    {
        if (live == this) live = null;
        RestoreInventory();
        if (overlay != null) overlay.gameObject.SetActive(false);
        enabled = false;
        Destroy(this);
    }

    private void OnDisable() => RestoreLog();

    private void OnDestroy()
    {
        if (live == this) live = null;
        RestoreInventory();
        if (gridLayout != null) Destroy(gridLayout);
        if (selector != null)
        {
            selector.onLoadoutChange -= NativeChanged;
            if (selector.liveryDropdown != null) selector.liveryDropdown.onValueChanged.RemoveListener(NativePaint);
        }
        if (overlay != null) Destroy(overlay.gameObject);
    }

    private static TuningReadout Fit(Aircraft preview) =>
        AircraftTuning.Apply(preview, AircraftTuning.Allowed ? AircraftTuning.Equipped(preview.definition) : Array.Empty<string>());

    private void Refit(Aircraft preview)
    {
        allowed = AircraftTuning.Allowed;
        revision = AircraftTuning.Revision;
        readout = Fit(preview);
        menu.AircraftSelectionMenu_OnChange();
    }

    private void BeginPreview()
    {
        aircraft = menu.previewAircraft;
        hoveredPart = -1;
        lastFocusedPart = -1;
        ResetTuningScroll();
        undo.Clear();
        redo.Clear();
        pending = false;
        if (aircraft == null) { UpdateVisibility(); return; }
        groza = MegaplaneTemplate.Is(aircraft) ? MegaplanePresets.StripOf(selector) : null;
        Refit(aircraft);
        initial = current = Capture();
        int slot = 0;
        for (int i = 0; i < HangarPresets.Slots; i++)
            if (current.Matches(presets.Get(Key, i), allowed)) { slot = i; break; }
        SelectSlot(slot);
        Layout();
        UpdateVisibility();
    }

    private void NativePaint(int _) => NativeChanged();

    // A native change can raise several events (paired dropdowns, refuelling). Observe the
    // resulting selection after the controls settle and coalesce an entire slider drag.
    private void NativeChanged()
    {
        if (!updating) pending = true;
    }

    private void LateUpdate()
    {
        try
        {
            if (Enabled == null) { Close(); return; }
            UpdateVisibility();
            if (!overlay.gameObject.activeSelf) return;
            if ((pending && !Input.GetMouseButton(0)) || VariantChanged()) RecordChange();
            if (revision != AircraftTuning.Revision || allowed != AircraftTuning.Allowed)
            {
                if (allowed != AircraftTuning.Allowed)
                {
                    undo.Clear();
                    redo.Clear();
                }
                ClearStaleFocusedPart(AircraftTuning.Equipped(Definition));
                Refit(aircraft);
                current = Capture();
                Refresh();
            }
            if (AircraftTuning.SyncLiveRcs(aircraft, ref readout) && page == 2) RefreshTuning();
            if (host.rect.size != canvasSize || !Mathf.Approximately(inventoryWidth, InventoryWidth) ||
                rosterSize != InventoryCount) Layout();
            if (Time.unscaledTime >= nextFleetRefresh && !Input.GetMouseButton(0)) RefreshFleet();
            PositionShortcuts();
            if (messageUntil > 0f && Time.unscaledTime >= messageUntil)
            {
                ClearMessage();
                Refresh();
            }
            UpdateStatus();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Refresh", e);
            Close();
        }
    }

    private void UpdateVisibility()
    {
        bool show = Enabled.Value && aircraft != null && aircraft == menu.previewAircraft &&
            !string.IsNullOrEmpty(Key) && !(menu.contributePanel != null && menu.contributePanel.activeInHierarchy) &&
            !(menu.noHangarsPanel != null && menu.noHangarsPanel.activeInHierarchy);
        AvLay.Show(overlay, show);
        if (!show)
        {
            RestoreLog();
            RestoreInventory();
            return;
        }
        if (live == this && isActiveAndEnabled) PositionLog();
        if (gridLayout == null || !gridLayout.enabled) RefreshFleet();
    }

    private RectTransform logBox;
    private Vector2 originalLogPivot;
    private Vector3 originalLogPosition;

    private void PositionLog()
    {
        MessageUI ui = SceneSingleton<MessageUI>.i;
        var row = menu.weaponSelectionPanel as RectTransform;
        if (row == null || !row.gameObject.activeInHierarchy || ui == null || ui.messageBackground == null ||
            ui.messageBackground.transform is not RectTransform box)
        {
            RestoreLog();
            return;
        }
        if (logBox != box)
        {
            RestoreLog();
            logBox = box;
            originalLogPivot = box.pivot;
            originalLogPosition = box.anchoredPosition3D;
            // Let the native content fitter grow the message list up from the selection row.
            box.pivot = Vector2.zero;
        }
        Rect bounds = row.rect;
        float xLocal = bounds.xMin;
        if (page != 0 && panel != null && panel.gameObject.activeInHierarchy)
        {
            Rect pRect = panel.rect;
            Vector3 panelRightInRow = row.InverseTransformPoint(panel.TransformPoint(new Vector3(pRect.xMax, pRect.yMin, 0f)));
            float clearedX = panelRightInRow.x + 8f;
            if (clearedX > xLocal)
            {
                float boxWInRow = Mathf.Abs(row.InverseTransformVector(box.TransformVector(new Vector3(box.rect.width, 0f, 0f))).x);
                float maxX = Mathf.Max(bounds.xMin, bounds.xMax - boxWInRow);
                xLocal = Mathf.Min(clearedX, maxX);
            }
        }
        Vector3 bottomLeft = row.TransformPoint(new Vector3(xLocal, bounds.yMax + 6f));
        if (box.position != bottomLeft) box.position = bottomLeft;
    }

    private void RestoreLog()
    {
        if (logBox == null) return;
        logBox.pivot = originalLogPivot;
        logBox.anchoredPosition3D = originalLogPosition;
        logBox = null;
    }

    private void Act(Action action)
    {
        try
        {
            if (aircraft == null || aircraft != menu.previewAircraft) return;
            if (pending || VariantChanged()) RecordChange();
            action();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Action", e);
            pending = true;
            Message("Could not apply this change. Check the current setup.", true);
        }
    }

    private void RecordChange()
    {
        pending = false;
        HangarPreset next = Capture();
        if (next.Matches(current)) return;
        Push(undo, current);
        redo.Clear();
        current = next;
        ClearMessage();
        Refresh();
    }

    private static void Push(List<HangarPreset> stack, HangarPreset setup)
    {
        if (stack.Count == HistoryLimit) stack.RemoveAt(0);
        stack.Add(setup);
    }

    private void Undo() => Travel(undo, redo);
    private void Redo() => Travel(redo, undo);

    private void Travel(List<HangarPreset> from, List<HangarPreset> to)
    {
        if (from.Count == 0) return;
        HangarPreset before = current;
        if (!Apply(from[from.Count - 1])) return;
        from.RemoveAt(from.Count - 1);
        Push(to, before);
        ClearMessage();
        Refresh();
    }

    private const float Width = 454f;
    private const float Inner = Width - 24f;
    private const float TuningPageHeight = 414f;
    private const float TuningPanelHeight = 464f;
    private const float MaxDrawerSpan = 86f + TuningPanelHeight + 2f;
    private RectTransform host, overlay, bar, panel;
    private AvMenuSkin skin;
    private Vector2 canvasSize;
    private float inventoryWidth;
    private int rosterSize;
    private int InventoryCount => menu.aircraftInventoryMenu != null ? menu.aircraftInventoryMenu.listAircraftButtons?.Count ?? 0 : 0;
    private float InventoryWidth => menu.aircraftInventoryMenu != null &&
        menu.aircraftInventoryMenu.transform is RectTransform inventory ? inventory.rect.width : 0f;
    private const int Filters = 3;
    private readonly RectTransform[] pages = new RectTransform[Filters + 1];
    private readonly AvControl[] tabs = new AvControl[Filters + 1];
    private AvControl back, forward, reset;
    private TMP_Text status, summary, title, detail;
    private int page, statusCode = -1;
    private float messageUntil;
    private string message;
    private bool caution;

    private AvControl Button(RectTransform parent, float x, float y, float w, float h,
        string label, Action click, AvButtonStyle style = AvButtonStyle.Default, AvTextRole role = AvTextRole.Head)
    {
        var control = AvControl.Make(parent, new AvControl.Spec(label, () => Act(click), style), "control", skin);
        AvLay.Place(control.Rect, x, y, w, h);
        control.SetLabelRole(role);
        control.SetLabelInsets(4f, 0f, 4f, 0f);
        control.SingleLine();
        control.GetComponentInChildren<TMP_Text>().overflowMode = TextOverflowModes.Ellipsis;
        return control;
    }

    private TMP_Text Label(RectTransform parent, float x, float y, float w, float h, AvTextRole role,
        Color ink, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        TMP_Text t = AvText.Make(parent, "Text", role, "", align);
        AvLay.Place(t, x, y, w, h);
        skin.Match(t);
        t.color = ink;
        AvText.Fit(t, false);
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private RectTransform Surface(RectTransform parent, string name, Image source = null)
    {
        RectTransform root = AvLay.Child(parent, name);
        skin.Face(root, source);
        return root;
    }

    private void Build(RectTransform parent)
    {
        host = parent;
        var inventory = menu.aircraftInventoryMenu;
        skin = new AvMenuSkin(menu.aircraftName, inventory.GetComponent<Image>(), inventory.buyButton, selector.liveryDropdown);
        overlay = AvLay.Child(parent, "BS_HangarConsole");
        AvLay.Fill(overlay);
        bar = Surface(overlay, "Loadout tools");
        tabs[1] = Button(bar, 3, 3, 148, 31, "Presets", () => ShowPage(1), AvButtonStyle.Tab, AvTextRole.Title);
        tabs[2] = Button(bar, 153, 3, 148, 31, "Tuning", () => ShowPage(2), AvButtonStyle.Tab, AvTextRole.Title);
        tabs[Filters] = Button(bar, 303, 3, 148, 31, "Filters", () => ShowPage(Filters), AvButtonStyle.Tab, AvTextRole.Title);
        summary = Label(bar, 10, 37, 225, 21, AvTextRole.Head, skin.Ink);
        status = Label(bar, 10, 58, 225, 21, AvTextRole.Prose, skin.Dim);
        back = Button(bar, 240, 42, 66, 32, "Undo", Undo);
        forward = Button(bar, 308, 42, 66, 32, "Redo", Redo);
        reset = Button(bar, 376, 42, 75, 32, "Revert", () => Restore(initial));
        panel = Surface(overlay, "Setup");
        title = Label(panel, 12, 5, 210, 26, AvTextRole.Title, skin.Ink);
        detail = Label(panel, 224, 5, 178, 26, AvTextRole.Head, skin.Ink, TextAlignmentOptions.MidlineRight);
        Button(panel, 410, 4, 40, 28, "X", () => ShowPage(0), AvButtonStyle.Quiet);
        AvLay.Rule(panel, "Line", 4, 35, Width - 8, 1, skin.Rule);
        for (int i = 1; i < pages.Length; i++)
        {
            pages[i] = AvLay.Child(panel, tabs[i].Label);
            AvLay.Place(pages[i], 12, i == 2 ? 41 : 43, Inner, i == Filters ? 68 : i == 2 ? TuningPageHeight : 224);
        }
        BuildPresets(pages[1]);
        BuildTuning(pages[2]);
        BuildFleet(pages[Filters]);
        BuildShortcuts();
    }

    private void Layout() => LayoutForInventory(InventoryCount);

    private void LayoutForInventory(int count)
    {
        if (rosterSize != count) nextFleetRefresh = 0f;
        rosterSize = count;
        canvasSize = host.rect.size;
        float height = page switch { 1 => 246, 2 => TuningPanelHeight, Filters => 122, _ => 0 };
        // Reserve both sides of the centered aircraft grid, even when the drawer is closed.
        // Base its footprint on the complete roster so typing never moves the input field.
        const float inset = 2f;
        float gridWidth = new HangarGrid(count).Columns * HangarGridLayout.Pitch;
        float wing = Mathf.Clamp((canvasSize.x - gridWidth) * .5f, canvasSize.x * .25f, canvasSize.x / 3);
        // The native fitter settles after Initialize. Re-measure it before the first click.
        inventoryWidth = InventoryWidth;
        wing = Mathf.Min(wing, (canvasSize.x - inventoryWidth) * .5f);
        float scale = Mathf.Clamp(Mathf.Min((wing - 2 * inset) / Width, canvasSize.y * .72f / MaxDrawerSpan), .1f, 1.4f);
        AvLay.Place(bar, inset, 0, Width, 85);
        AvLay.Place(panel, inset, 86 * scale, Width, height);
        bar.localScale = panel.localScale = Vector3.one * scale;
        gridSpan = canvasSize.x - 2 * (Width * scale + 2 * inset);
        if (gridLayout != null) gridLayout.SetSpan(gridSpan);
        PositionShortcuts();
    }

    private void ShowPage(int next)
    {
        page = page == next ? 0 : next;
        if (page != 2) hoveredPart = -1;
        if (page == Filters) RevealInventory();
        ClearMessage();
        Layout();
        Refresh();
        if (live == this && isActiveAndEnabled && overlay != null && overlay.gameObject.activeSelf) PositionLog();
    }

    private void Message(string text, bool warn = false)
    {
        message = text;
        caution = warn;
        messageUntil = Time.unscaledTime + 4f;
        Refresh();
    }

    private void ClearMessage()
    {
        message = null;
        messageUntil = 0f;
        confirm = Confirm.None;
    }

    private void Refresh()
    {
        AvLay.Show(panel, page != 0);
        for (int i = 1; i < tabs.Length; i++)
        {
            tabs[i].Latched = i == page;
            AvLay.Show(pages[i], i == page);
        }
        back.Interactable = undo.Count > 0;
        forward.Interactable = redo.Count > 0;
        reset.Interactable = !initial.Matches(current, allowed);
        string name = reset.Interactable ? "Modified setup" : "Original setup";
        for (int i = 0; i < HangarPresets.Slots; i++)
        {
            HangarPreset item = presets.Get(Key, i);
            if (current.Matches(item, allowed)) { name = "0" + (i + 1) + "  " + item.Name; break; }
        }
        AvText.Set(summary, name);
        RefreshShortcuts();
        nextFleetRefresh = 0f;
        statusCode = -1;
        UpdateStatus();
        switch (page)
        {
            case 1: RefreshPresets(); break;
            case 2: RefreshTuning(); break;
            case Filters: RefreshFleet(); break;
        }
    }

    private static string Percent(float fraction) => Mathf.RoundToInt(fraction * 100f) + "%";

    private void UpdateStatus()
    {
        int next = message != null ? 0 : !menu.flyButton.interactable ?
            (menu.loadoutUnaffordable.enabled ? 1 : menu.insufficientWarheads.enabled ? 2 : 3) :
            menu.overWeight.enabled ? 4 : 5;
        if (next == statusCode) return;
        statusCode = next;
        status.color = next == 0 && !caution ? skin.Ink : next == 5 ? skin.Selected : AvInk.State(AvState.Caution);
        AvText.Set(status, next switch
        {
            0 => message,
            1 => "Loadout exceeds available funds",
            2 => "Insufficient stock at this airbase",
            3 => "Requisition or purchase to fly",
            4 => "Above maximum takeoff weight",
            _ => "Ready to fly"
        });
    }
}
