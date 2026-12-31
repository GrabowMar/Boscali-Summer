using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What the aircraft screen works on: the preview, its setup, undo, saved setups and tuning. HangarScreen draws it.
// Every change goes through the native menu's controls, which keep running underneath.
internal sealed partial class HangarConsole : MonoBehaviour
{
    private const float MessageSeconds = 4f;
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<string> SavedPresets;
    private static HangarConsole live;
    // The player asked for the game's own menu. The game makes a new menu for every visit, and that one opens with this screen.
    private bool classic;

    internal static HangarConsole Live => live;
    private HangarScreen screen;
    private AvControl comeBack;
    private int comeBackStyleGen = -1;
    private string message;
    private bool caution;
    private float messageUntil;

    private AircraftSelectionMenu menu;
    private LoadoutSelector selector;
    private Aircraft aircraft;
    internal AircraftDefinition Definition => aircraft != null ? aircraft.definition : null;
    private string Key => Definition != null ? Definition.jsonKey : null;
    private TuningReadout readout;
    private HangarPresets presets;
    private HangarPreset current;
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
            tools.screen = new HangarScreen(tools, menu);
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

    internal static bool KeepsOpen(AircraftSelectionMenu menu) => live != null && live.menu == menu && live.screen.Shown && live.screen.Inspect.KeepsMenu();

    internal static void CloseAll()
    {
        if (live != null) live.Close();
    }

    private void Close()
    {
        if (live == this) live = null;
        SaveMemory();
        screen?.Show(false);
        enabled = false;
        Destroy(this);
    }

    private void OnDisable() => RestoreLog();

    private void OnDestroy()
    {
        if (live == this) live = null;
        SaveMemory();
        screen?.Dispose();
        if (comeBack != null) Destroy(comeBack.gameObject);
        if (selector != null)
        {
            selector.onLoadoutChange -= NativeChanged;
            if (selector.liveryDropdown != null) selector.liveryDropdown.onValueChanged.RemoveListener(NativePaint);
        }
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
        Remember();
        setupKey = null;
        aircraft = menu.previewAircraft;
        repaint = false;
        undo.Clear();
        redo.Clear();
        pending = false;
        if (aircraft == null) { UpdateVisibility(); return; }
        // The first one that is free to arm.
        stationIndex = Mathf.Max(0, selector.weaponSelectors.FindIndex(station => Usable(station) && station.dropdown.interactable));
        groza = MegaplaneTemplate.Is(aircraft) ? MegaplanePresets.StripOf(selector) : null;
        Refit(aircraft);
        current = Capture();
        setupKey = SetupKey(Definition, menu.airbase.CurrentHQ);
        CollectReadyMade();
        ClearMessage();
        // Before the screen shows, because showing it works from this aircraft's viewing distance.
        screen.NewAircraft();
        UpdateVisibility();
        AircraftDefinition wanted = Wanted;
        if (wanted != Definition) Message(MfdStrings.Hangar.NoAircraftAtAirfield(wanted.code), true);
        else if (recalled) Message(MfdStrings.Hangar.LastSetupRestored);
        recalled = false;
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
            if (aircraft == null || aircraft != menu.previewAircraft) return;
            // Changes made in the classic menu count as well, for undo and for the setup remembered until next time.
            if ((pending && !Input.GetMouseButton(0)) || VariantChanged()) RecordChange();
            if (revision != AircraftTuning.Revision || allowed != AircraftTuning.Allowed)
            {
                if (allowed != AircraftTuning.Allowed)
                {
                    undo.Clear();
                    redo.Clear();
                }
                Refit(aircraft);
                current = Capture();
                Refresh();
            }
            if (AircraftTuning.SyncLiveRcs(aircraft, ref readout)) Refresh();
            if (repaint) Repaint();
            if (screen.Shown) screen.Tick();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Refresh", e);
            Close();
        }
    }

    private void UpdateVisibility()
    {
        // Switching the screen off and on again also ends a stay in the classic menu.
        if (!Enabled.Value) classic = false;
        bool ready = Enabled.Value && aircraft != null && aircraft == menu.previewAircraft && !string.IsNullOrEmpty(Key);
        screen.Show(ready && !classic);
        if (ready && classic && comeBack == null) comeBack = MakeComeBack();
        AvLay.Show(comeBack, ready && classic);
        if (comeBack != null && comeBack.gameObject.activeSelf && comeBackStyleGen != AvStyleHost.FuiGeneration)
        {
            comeBackStyleGen = AvStyleHost.FuiGeneration;
            comeBack.Restyle();
        }
        if (screen.Shown && live == this && isActiveAndEnabled) PositionLog();
        else RestoreLog();
    }

    internal void SetClassic(bool on)
    {
        classic = on;
        UpdateVisibility();
    }

    // The native menu leaves the space above its BACK button free, and no message covers it there.
    private AvControl MakeComeBack()
    {
        AvControl made = AvControl.Make((RectTransform)menu.transform, new AvControl.Spec(MfdStrings.Hangar.ReturnToNewMenu, () => SetClassic(false), AvButtonStyle.Primary));
        made.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        RectTransform at = made.Rect;
        at.anchorMin = at.anchorMax = at.pivot = Vector2.zero;
        at.anchoredPosition = new Vector2(6f, 56f);
        at.sizeDelta = new Vector2(Mathf.Max(272f, made.PreferredWidth + 16f), 36f);
        return made;
    }

    private RectTransform logBox;
    private CanvasGroup logGroup;
    private Vector2 originalLogPivot;
    private Vector3 originalLogPosition;
    private float originalLogAlpha;
    private bool originalLogRaycasts, addedLogGroup;

    internal void OpenPage(string id) => screen?.Open(id);

    private void PositionLog()
    {
        MessageUI ui = SceneSingleton<MessageUI>.i;
        if (ui == null || ui.messageBackground == null || ui.messageBackground.transform is not RectTransform box) return;
        if (logBox != box)
        {
            RestoreLog();
            logBox = box;
            originalLogPivot = box.pivot;
            originalLogPosition = box.anchoredPosition3D;
            addedLogGroup = !ui.messageBackground.TryGetComponent(out logGroup);
            if (addedLogGroup) logGroup = ui.messageBackground.AddComponent<CanvasGroup>();
            originalLogAlpha = logGroup.alpha;
            originalLogRaycasts = logGroup.blocksRaycasts;
        }
        bool chatOpen = ui.chat != null && ui.chat.gameObject.activeSelf;
        if (chatOpen)
        {
            logGroup.alpha = 1f;
            logGroup.blocksRaycasts = true;
            box.pivot = Vector2.zero;
            Vector3 at = screen.LogCorner;
            if (box.position != at) box.position = at;
        }
        else
        {
            box.pivot = originalLogPivot;
            box.anchoredPosition3D = originalLogPosition;
            logGroup.alpha = 0f;
            logGroup.blocksRaycasts = false;
        }
    }

    private void RestoreLog()
    {
        if (logBox == null) return;
        logBox.pivot = originalLogPivot;
        logBox.anchoredPosition3D = originalLogPosition;
        if (logGroup != null)
        {
            logGroup.alpha = addedLogGroup ? 1f : originalLogAlpha;
            logGroup.blocksRaycasts = addedLogGroup ? true : originalLogRaycasts;
        }
        logBox = null;
        logGroup = null;
        addedLogGroup = false;
    }

    internal void Act(Action action)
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
            Message(MfdStrings.Hangar.ChangeApplyFailed, true);
        }
    }

    private void RecordChange()
    {
        pending = false;
        HangarPreset next = Capture();
        // What lies in a cargo hold is no part of a setup, but its tile shows it.
        if (next.Matches(current)) { Refresh(); return; }
        Push(undo, current);
        redo.Clear();
        current = next;
        Adopt();
        ClearMessage();
        Refresh();
    }

    private static void Push(List<HangarPreset> stack, HangarPreset setup)
    {
        if (stack.Count == HistoryLimit) stack.RemoveAt(0);
        stack.Add(setup);
    }

    internal bool CanUndo => undo.Count > 0;
    internal bool CanRedo => redo.Count > 0;
    internal void Undo() => Travel(undo, redo);
    internal void Redo() => Travel(redo, undo);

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

    internal void Refresh() => screen.Refresh();

    // ---- what the status line says ----

    internal void Message(string text, bool warn = false)
    {
        message = text;
        caution = warn;
        messageUntil = Time.unscaledTime + MessageSeconds;
        Refresh();
    }

    private void ClearMessage() => message = null;

    internal (string Text, AvState State) Status()
    {
        (string Text, AvState State) flight = Flight();
        // News must not cover a reason not to fly.
        bool fresh = message != null && Time.unscaledTime < messageUntil;
        return fresh && (caution || flight.State is AvState.Ready or AvState.Info) ? (message, caution ? AvState.Caution : AvState.Ready) : flight;
    }

    private (string Text, AvState State) Flight()
    {
        if (menu.flyButton.interactable)
            return menu.overWeight.enabled ? (MfdStrings.Hangar.StatusOverweight, AvState.Caution) : (MfdStrings.Hangar.StatusReady, AvState.Ready);
        if (!menu.localPlayer.OwnsAirframe(Definition, true)) return (MfdStrings.Hangar.StatusAcquireToFly, AvState.Info);
        if (menu.loadoutUnaffordable.enabled) return (MfdStrings.Hangar.StatusStoresUnaffordable, AvState.Danger);
        if (menu.insufficientWarheads.enabled) return (MfdStrings.Hangar.StatusLowWarheads, AvState.Danger);
        return (MfdStrings.Hangar.StatusPreparing, AvState.Info);
    }

    internal static AvState StateOf(HangarAccess access) => access switch
    {
        HangarAccess.Owned or HangarAccess.OnLoan => AvState.Ready,
        HangarAccess.Rank => AvState.Caution,
        _ => AvState.Info,
    };

    internal static void Press(Button native)
    {
        if (native != null && native.isActiveAndEnabled && native.interactable) native.onClick.Invoke();
    }

    internal static string Percent(float fraction) => MfdStrings.Hangar.Percent(Mathf.RoundToInt(fraction * 100f));
}
