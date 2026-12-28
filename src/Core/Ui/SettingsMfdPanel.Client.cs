using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The "This pilot" side of the SET page: colour scheme, panel opacity, map, TAC BOARD and visor, visuals, performance
/// presets, key bindings, cache and factory reset, battle saves.
/// </summary>
internal sealed partial class SettingsMfdPanel
{
    private static readonly AvThemeId[] SchemeDisplayOrder =
    {
        AvThemeId.Tactical, AvThemeId.Portal, AvThemeId.Steel, AvThemeId.Ace, AvThemeId.Phosphor,
        AvThemeId.FieldOps, AvThemeId.Amber, AvThemeId.Glass, AvThemeId.NightOps, AvThemeId.Custom,
    };

    private static readonly string[] BoardScopeNames = { MfdStrings.Settings.On, MfdStrings.Settings.Off };
    private static readonly BoardScopeMode[] ScopeModes = { BoardScopeMode.Auto, BoardScopeMode.Off };
    private static readonly string[] BoardScopeBriefs =
    {
        "Show extra panels when they have information to display.",
        "Show stores and systems only.",
    };

    private static readonly (string Section, AvIcon Icon)[] KnownClientSections =
    {
        ("SCREENS", AvIcon.Stack2),
        ("MAP DISPLAY", AvIcon.Map2),
        ("MAP CONSOLE", AvIcon.Map2),
        ("CONTACTS & MOUSE", AvIcon.Crosshair),
        ("QUICK MAP", AvIcon.MapPin),
        ("TERRAIN", AvIcon.Eye),
        ("FLIGHT AIDS", AvIcon.FlightPath),
        ("COMMS", AvIcon.Message2),
        ("CONTROLLER", AvIcon.AdjustmentsHorizontal),
        ("COCKPIT MENU", AvIcon.Target),
        ("COLOUR GRADE", AvIcon.AdjustmentsHorizontal),
        ("IMMERSION", AvIcon.Pilot),
        ("COCKPIT MOTION", AvIcon.Activity),
        ("COCKPIT VISUALS", AvIcon.Eye),
        ("AUDIO", AvIcon.Volume),
        ("WORLD FX", AvIcon.World),
        ("SKY", AvIcon.Star),
        ("CLOUDS", AvIcon.Cloud),
        ("RAIN", AvIcon.CloudRain),
        ("SEA", AvIcon.WaveSine),
        ("SQUADRON", AvIcon.Crest),
        ("MISSIONS", AvIcon.Flag),
        ("RADIO COMMS", AvIcon.Radio),
        ("WEATHER", AvIcon.CloudRain),
        ("ATMOSPHERE", AvIcon.WaveSine),
        ("EFFECTS", AvIcon.Flame),
        ("DAMAGE", AvIcon.Burst),
        ("NIGHT", AvIcon.EyeOff),
        ("CAMERAS", AvIcon.Camera),
        ("OTHER MODS", AvIcon.Link),
        ("MAP GRID", AvIcon.Map2),
        ("RENDERING", AvIcon.Activity),
        ("WORLD", AvIcon.World),
    };


    private enum MaintenanceAction { None, ClearCache, FactoryReset }

    private MaintenanceAction maintenanceAction;
    private string maintenanceMessage;
    private AvState maintenanceState = AvState.Inert;
    private Action refreshMaintenance;
    private string savesArmed;
    private bool savesDirty = true;

    private void BuildPanelsPage(AvFlow flow, int page)
    {
        BuildSchemeSection(flow, page);

        var opacityRow = flow.Add(new SetRingRow(flow.Content));
        PercentRing(flow, opacityRow, page, MfdStrings.Settings.PanelOpacity, ui.DeckOpacity, .1f, 1f, .05f,
            "Opacity of MFD panels and their backdrop. Lower values make panels more transparent.");

        flow.Section(AvIcon.Bolt, MfdStrings.Settings.MotionAndSound, null);
        var motionGrid = flow.Add(new SetToggleGrid(flow.Content));
        ToggleCell(flow, page, "Reduced motion",
            "Snap panel animations and tab glides immediately. OFF enables smooth transitions.",
            () => ui.AvionicsReducedMotion.Value,
            v => ui.AvionicsReducedMotion.Value = v,
            grid: motionGrid);
        ToggleCell(flow, page, "Hover help",
            "Show a description when you pause over a panel control.",
            () => ui.PanelHoverHelp.Value, v => ui.PanelHoverHelp.Value = v,
            grid: motionGrid, divider: false);

        var tone = flow.Add(new SetRingRow(flow.Content));
        PercentRing(flow, tone, page, MfdStrings.Settings.UiVolume, ui.UiSoundVolume, 0f, 1f, .05f,
            "Volume of interface clicks and hover sounds. 0% is silent.");

        BuildBoardRows(flow, page, SettingsTab.Panels);
    }

    private void BuildMapPage(AvFlow flow, int page)
    {
        if (!HasAnyVisibleRows(SettingsTab.Map))
        {
            flow.Section(AvIcon.Map2, MfdStrings.Settings.MapDisplay, MfdStrings.Settings.Unavailable);
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set(MfdStrings.Settings.NothingInstalledForThisPage);
            return;
        }
        BuildBoardRows(flow, page, SettingsTab.Map);
    }

    private void BuildHudPage(AvFlow flow, int page)
    {
        AvTabs tabs = AvTabs.Segmented(flow, new[] { MfdStrings.Settings.Board, MfdStrings.Settings.Visor, MfdStrings.Settings.FlightAids, MfdStrings.Settings.Controls });

        BuildTacBoardRows(tabs.Page(0), tabs.Page(1), page);
        BuildBoardRows(tabs.Page(1), page, SettingsTab.Hud, section => section == "TERRAIN");
        BuildBoardRows(tabs.Page(2), page, SettingsTab.Hud, section => section != "TERRAIN" && section != "CONTROLLER" && section != "COCKPIT MENU");
        BuildBoardRows(tabs.Page(3), page, SettingsTab.Hud, section => section == "CONTROLLER" || section == "COCKPIT MENU");
        BuildKeyRows(tabs.Page(3), page);
    }

    private void BuildVisualsPage(AvFlow flow, int page)
    {
        bool hasVisuals = HasAnyVisibleRows(SettingsTab.Visuals);
        bool hasCompat = HasAnyVisibleRows(SettingsTab.Compat);
        if (!hasVisuals && !hasCompat)
        {
            flow.Section(AvIcon.Eye, MfdStrings.Settings.Visuals, MfdStrings.Settings.Unavailable);
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set(MfdStrings.Settings.NothingInstalledForThisPage);
            return;
        }
        if (hasVisuals)
        {
            BuildBoardRows(flow, page, SettingsTab.Visuals, collapsible: true);
            BoardResetButton(flow, SettingsTab.Visuals, "VISUALS");
        }
        if (hasCompat) BuildBoardRows(flow, page, SettingsTab.Compat, collapsible: true);
    }

    private void BuildPerformancePage(AvFlow flow, int page)
    {
        if (clientBoard != null)
        {
            flow.Section(AvIcon.Gauge, MfdStrings.Settings.VisualPresets);
            AvSegmented strip = null;
            strip = flow.Add(AvSegmented.Strip(flow.Content, ClientPreset.Names, () =>
            {
                for (int i = 0; i < ClientPreset.Names.Length; i++) if (clientBoard.MatchesPreset(i)) return i;
                return -1;
            }, i =>
            {
                clientBoard.ApplyPreset(i);
                Echo(MfdStrings.Settings.Preset(ClientPreset.Names[i]));
                Changed();
                flow.Ticker.TickNow();
            }));
            AvTip.Set(strip.Rect, "Apply a preset to all visual settings.");
            flow.Ticker.Add(page, AvTickRate.Slow, strip.Refresh);
        }

        BuildBoardRows(flow, page, SettingsTab.Performance);
        if (HasAnyVisibleRows(SettingsTab.Performance)) BoardResetButton(flow, SettingsTab.Performance, "PERFORMANCE");
        BuildMaintenance(flow, page);
    }

    private void BuildMaintenance(AvFlow flow, int page)
    {
        flow.Section(AvIcon.Trash, MfdStrings.Settings.Maintenance);

        if (registry != null)
        {
            var devGrid = flow.Add(new SetToggleGrid(flow.Content));
            bool hasWing = registry.TryGet("Debug", "WingVerboseLogging", out ConfigEntry<bool> wingVerbose);
            bool hasDev = registry.TryGet("Debug", "DevTools", out ConfigEntry<bool> devTools);
            ToggleCell(flow, page, MfdStrings.Extras.VerboseLog,
                registry.Diagnostics.VerboseLogging.Description.Description,
                () => registry.Diagnostics.VerboseLogging.Value,
                v => registry.Diagnostics.VerboseLogging.Value = v,
                grid: devGrid, divider: hasWing || hasDev);
            if (hasWing)
                ToggleCell(flow, page, MfdStrings.Extras.WingLog,
                    wingVerbose.Description.Description,
                    () => wingVerbose.Value,
                    v => wingVerbose.Value = v,
                    grid: devGrid, divider: hasDev);
            if (hasDev)
                ToggleCell(flow, page, MfdStrings.Extras.DevTools,
                    devTools.Description.Description,
                    () => devTools.Value,
                    v => devTools.Value = v,
                    grid: devGrid, divider: false);
        }

        var note = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        note.Set("", AvState.Inert);

        AvButtons row = flow.Buttons(
            new AvControl.Spec(MfdStrings.Settings.ClearCache, () => OnMaintenanceButton(MaintenanceAction.ClearCache), AvButtonStyle.Default, AvIcon.Trash),
            new AvControl.Spec(MfdStrings.Settings.FactoryReset, () => OnMaintenanceButton(MaintenanceAction.FactoryReset), AvButtonStyle.Danger, AvIcon.Refresh));
        AvControl cacheBtn = row.Controls[0];
        AvControl resetBtn = row.Controls[1];
        AvButtons cancelRow = flow.Buttons(new AvControl.Spec(MfdStrings.Settings.Cancel, CancelMaintenance, AvButtonStyle.Quiet, AvIcon.X));
        const string clearHelp = "Remove cached files and unused render textures.";
        const string resetHelp = "Restore all defaults. Saves and presets are kept. Restart required.";
        AvTip.Set(cacheBtn.Rect, clearHelp);
        AvTip.Set(resetBtn.Rect, resetHelp);

        void Refresh()
        {
            bool armCache = maintenanceAction == MaintenanceAction.ClearCache;
            bool armReset = maintenanceAction == MaintenanceAction.FactoryReset;
            cacheBtn.Label = armCache ? MfdStrings.Settings.ConfirmClear : MfdStrings.Settings.ClearCache;
            cacheBtn.Armed = armCache;
            resetBtn.Label = armReset ? MfdStrings.Settings.ConfirmReset : MfdStrings.Settings.FactoryReset;
            resetBtn.Armed = armReset;
            cancelRow.SetShown(maintenanceAction != MaintenanceAction.None);


            string message = maintenanceAction == MaintenanceAction.ClearCache
                ? "Remove BepInEx/cache/BoscaliSummer files and unused render textures?"
                : maintenanceAction == MaintenanceAction.FactoryReset
                ? resetHelp
                : maintenanceMessage;
            AvState state = maintenanceAction != MaintenanceAction.None ? AvState.Caution : maintenanceState;
            note.Set(message, state);
        }

        refreshMaintenance = Refresh;
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void OnMaintenanceButton(MaintenanceAction action)
    {
        if (maintenanceAction != action)
        {
            maintenanceAction = action;
            maintenanceMessage = null;
            maintenanceState = AvState.Inert;
            refreshMaintenance?.Invoke();
            return;
        }

        maintenanceAction = MaintenanceAction.None;
        MaintenanceResult result = action == MaintenanceAction.ClearCache
            ? SettingsMaintenance.ClearCache()
            : SettingsMaintenance.FactoryReset(configFile);
        maintenanceMessage = result.Message;
        maintenanceState = result.Success ? (result.RestartRequired ? AvState.Caution : AvState.Ready) : AvState.Danger;
        if (action == MaintenanceAction.FactoryReset && result.Success)
        {
            ApplyPending();
            if (con != null) con.Ticker.TickNow();
        }
        Echo(result.Success
            ? (action == MaintenanceAction.ClearCache ? MfdStrings.Settings.CacheCleared : MfdStrings.Settings.FactorySettingsRestored)
            : MfdStrings.Settings.MaintenanceFinishedWithWarnings);
        refreshMaintenance?.Invoke();
    }

    private void CancelMaintenance()
    {
        savesArmed = null;
        if (maintenanceAction == MaintenanceAction.None) return;
        maintenanceAction = MaintenanceAction.None;
        refreshMaintenance?.Invoke();
    }

    private const string DeleteArmPrefix = "del:";

    private sealed class SaveRow : AvPart
    {
        public readonly AvRow Row;
        public readonly AvControl LoadBtn;
        public readonly AvControl DeleteBtn;
        public string BoundKey;

        public SaveRow(RectTransform parent, Action<string> onLoad, Action<string> onDelete)
        {
            Row = new AvRow(parent) { Parent = this };
            Rect = Row.Rect;
            LoadBtn = Row.AddTrailing(new AvControl.Spec(MfdStrings.Settings.Load, () => { if (BoundKey != null) onLoad(BoundKey); }, AvButtonStyle.Default, AvIcon.Folder));
            DeleteBtn = Row.AddTrailing(new AvControl.Spec(MfdStrings.Settings.Delete, () => { if (BoundKey != null) onDelete(BoundKey); }, AvButtonStyle.Danger, AvIcon.Trash));
        }

        public override float Measure(float width) => Row.Measure(width);
        public override void Place(AvSlot slot) => Row.Place(slot);
        public override void Restyle() => Row.Restyle();
    }

    private sealed class SaveScrollList : AvPart
    {
        private const float RowGap = 3f;
        private readonly AvTicker ticker;
        private readonly Action<string> onLoad, onDelete;
        private readonly List<SaveRow> rows = new List<SaveRow>();
        private int activeCount;
        private float placedWidth = -1f;

        public SaveScrollList(RectTransform parent, AvTicker ticker, Action<string> onLoad, Action<string> onDelete)
        {
            Rect = AvLay.Child(parent, "Saves");
            this.ticker = ticker;
            this.onLoad = onLoad;
            this.onDelete = onDelete;
        }

        public void SetItems(string[] keys, string armedKey, string blocked)
        {
            int count = keys != null ? keys.Length : 0;
            activeCount = count;
            while (rows.Count < count)
            {
                var row = new SaveRow(Rect, onLoad, onDelete) { Parent = this };
                rows.Add(row);
                if (ticker != null) ticker.Register(row);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                bool shown = i < count;
                AvBind.Active(rows[i].Rect, shown);
                if (!shown) continue;
                string key = keys[i];
                SaveRow r = rows[i];
                r.BoundKey = key;
                bool canLoad = blocked == null;
                bool confirmLoad = canLoad && armedKey == key;
                bool confirmDel = armedKey == DeleteArmPrefix + key;
                r.LoadBtn.Interactable = canLoad;
                AvTip.Set(r.LoadBtn.Rect, blocked ?? "Restore this battle. Confirm to replace the current session.");
                AvTip.Set(r.DeleteBtn.Rect, confirmDel ? "Click again to permanently delete this save." : "Permanently delete this save. Click again to confirm.");
                r.LoadBtn.Armed = confirmLoad;
                r.LoadBtn.Label = confirmLoad ? MfdStrings.Settings.ConfirmLabel : MfdStrings.Settings.Load;
                r.DeleteBtn.Armed = confirmDel;
                r.DeleteBtn.Label = confirmDel ? MfdStrings.Settings.ConfirmLabel : MfdStrings.Settings.Delete;
                r.Row.Armed = confirmLoad || confirmDel;
                r.Row.Set(BattleSaves.Title(key), BattleSaves.When(key),
                    confirmDel ? MfdStrings.Settings.Delete : confirmLoad ? MfdStrings.Settings.Load : BattleSaveFiles.IsAuto(key) ? "Auto" : "",
                    confirmDel ? AvState.Danger : confirmLoad ? AvState.Caution : AvState.Info);
            }
            if (placedWidth > 0f) Arrange(placedWidth);
            Changed();
        }

        public override float Measure(float width)
        {
            if (activeCount <= 0) return 0f;
            float h = 0f;
            for (int i = 0; i < activeCount; i++)
                h += rows[i].Measure(width) + (i > 0 ? RowGap : 0f);
            return h;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            placedWidth = slot.W;
            Arrange(slot.W);
        }

        private void Arrange(float width)
        {
            float y = 0f;
            for (int i = 0; i < activeCount; i++)
            {
                float h = rows[i].Measure(width);
                rows[i].Place(new AvSlot(0f, y, width, h));
                y += h + RowGap;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < activeCount; i++) rows[i].Restyle();
        }
    }

    private void BuildSavesPage(AvFlow flow, int page)
    {
        flow.Section(AvIcon.DeviceFloppy, MfdStrings.Settings.BattleSaves, MfdStrings.Settings.SinglePlayer);
        AvControl saveButton = null;
        AvNote status = null;
        AvNote feedback = null;
        string[] keys = Array.Empty<string>();
        SaveScrollList list = null;
        string lastBlocked = null;
        DateTime lastDirWriteUtc = DateTime.MinValue;
        float nextFolderCheck = 0f;
        AvControl autoButton = null;

        string AutosaveLabel() => registry.Core.AutosaveMinutes.Value > 0
            ? "Autosave: every " + registry.Core.AutosaveMinutes.Value + " min" : "Autosave: off";

        void CycleAutosave()
        {
            savesArmed = null;
            int minutes = registry.Core.AutosaveMinutes.Value;
            registry.Core.AutosaveMinutes.Value = minutes <= 0 ? 5 : minutes < 10 ? 10 : minutes < 20 ? 20 : 0;
            RefreshSaves();
        }

        void RefreshSaves()
        {
            savesDirty = false;
            keys = BattleSaves.List();
            string blocked = BattleSaves.Blocked;
            lastBlocked = blocked;
            try
            {
                lastDirWriteUtc = System.IO.Directory.Exists(BattleSaves.Folder)
                    ? System.IO.Directory.GetLastWriteTimeUtc(BattleSaves.Folder)
                    : DateTime.MinValue;
            }
            catch (System.IO.IOException) { lastDirWriteUtc = DateTime.MinValue; }
            catch (UnauthorizedAccessException) { lastDirWriteUtc = DateTime.MinValue; }

            if (saveButton != null)
            {
                saveButton.Interactable = blocked == null;
                AvTip.Set(saveButton.Rect, blocked ?? "Save this battle to BepInEx/config/BoscaliSummer/saves.");
            }
            if (status != null)
            {
                status.Set(blocked ?? (keys.Length == 0 ? "No battle saves yet." : ""),
                    blocked != null ? AvState.Caution : AvState.Inert);
                status.SetShown(status.Text.Length != 0);
            }
            if (feedback != null) feedback.SetShown(feedback.Text.Length != 0);
            if (autoButton != null) autoButton.Label = AutosaveLabel();
            list?.SetItems(keys, savesArmed, blocked);
        }

        void PollSaves()
        {
            if (savesDirty) { RefreshSaves(); return; }
            string blocked = BattleSaves.Blocked;
            if (blocked != lastBlocked) { RefreshSaves(); return; }
            float now = Time.unscaledTime;
            if (now < nextFolderCheck) return;
            nextFolderCheck = now + 2f;
            try
            {
                DateTime writeUtc = System.IO.Directory.Exists(BattleSaves.Folder)
                    ? System.IO.Directory.GetLastWriteTimeUtc(BattleSaves.Folder)
                    : DateTime.MinValue;
                if (writeUtc != lastDirWriteUtc) RefreshSaves();
            }
            catch (System.IO.IOException ex) { ModLog.WarnOnce("SettingsMfdPanel.SavesStat", ex); }
            catch (UnauthorizedAccessException ex) { ModLog.WarnOnce("SettingsMfdPanel.SavesStatAuth", ex); }
        }

        void SaveNow()
        {
            savesArmed = null;
            bool ok = BattleSaves.Save(out string message);
            feedback?.Set(message, ok ? AvState.Ready : AvState.Caution);
            RefreshSaves();
        }

        void LoadKey(string key)
        {
            if (savesArmed != key)
            {
                // Says what a load would lose before the player confirms it; a save that cannot load is never armed.
                savesArmed = BattleSaves.Check(key, out string note) ? key : null;
                feedback?.Set(note ?? "", AvState.Caution);
                RefreshSaves();
                return;
            }
            savesArmed = null;
            bool ok = BattleSaves.Load(key, out string message);
            feedback?.Set(message, ok ? AvState.Ready : AvState.Caution);
            RefreshSaves();
        }

        void DeleteKey(string key)
        {
            string token = DeleteArmPrefix + key;
            if (savesArmed != token) { savesArmed = token; RefreshSaves(); return; }
            savesArmed = null;
            feedback?.Set(BattleSaves.Delete(key) ? MfdStrings.Settings.Deleted(BattleSaves.Title(key)) : MfdStrings.Settings.CouldNotDeleteThatSave, AvState.Inert);
            RefreshSaves();
        }

        AvButtons actions = flow.Buttons(
            new AvControl.Spec(MfdStrings.Settings.SaveBattle, SaveNow, AvButtonStyle.Primary, AvIcon.DeviceFloppy),
            new AvControl.Spec(MfdStrings.Settings.Refresh, () => { savesArmed = null; RefreshSaves(); }, AvButtonStyle.Default, AvIcon.Refresh));
        saveButton = actions.Controls[0];
        AvTip.Set(actions.Controls[1].Rect, "Check the saves folder for changes.");
        autoButton = flow.Buttons(new AvControl.Spec(AutosaveLabel(), CycleAutosave, AvButtonStyle.Default, AvIcon.Clock)).Controls[0];
        AvTip.Set(autoButton.Rect, "Saves the battle by itself, keeping the newest 6 of each mission. It waits until you land, open the map or pause, at most half that time. Click: 5, 10, 20 minutes or off.");
        feedback = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        status = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        list = flow.Add(new SaveScrollList(flow.Content, flow.Ticker, LoadKey, DeleteKey));

        RefreshSaves();
        flow.Ticker.Add(page, AvTickRate.Slow, PollSaves);
    }

    private void BuildTacBoardRows(AvFlow flow, AvFlow visor, int page)
    {
        if (!TacBoardState.Available)
        {
            flow.Section(AvIcon.Target, MfdStrings.Settings.TacBoard, MfdStrings.Settings.Unavailable);
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set(MfdStrings.Settings.TacBoardNotInstalled);
            return;
        }

        Func<bool> on = () => TacBoardState.Enabled;
        Func<string> off = () => "Turn on TAC BOARD first.";

        BoardStrip(flow, page, "MOD HUD", new[] { "GAME", "LIGHT", "FULL" },
            new[]
            {
                "The game's own HUD: no mod board, markers, alerts or visor extras.",
                "The board in its combat form, with markers and alerts, without visor extras.",
                "Everything the mod draws in the cockpit.",
            },
            () => TacBoardState.Look, i => { TacBoardState.Look = i; flow.Ticker.TickNow(); }, () => true, off);

        flow.Section(AvIcon.Target, MfdStrings.Settings.TacBoard, null);
        ToggleCell(flow, page, MfdStrings.Settings.TacBoardUpper,
            "Off hides the board and restores the game's own weapon, countermeasure and power panels.",
            () => TacBoardState.Enabled, v => TacBoardState.Enabled = v);
        BoardStrip(flow, page, MfdStrings.Settings.Scope, BoardScopeNames, BoardScopeBriefs,
            () => Array.IndexOf(ScopeModes, TacBoardState.ScopeMode),
            i => TacBoardState.ScopeMode = ScopeModes[i], on, off);
        BoardStrip(flow, page, "BOARD LAYOUT", new[] { "WIDE", "STACK" },
            new[] { "Arrange the board horizontally.", "Stack board panels vertically." },
            () => (int)TacBoardState.Layout, i => TacBoardState.Layout = (BoardLayout)i, on, off);
        BoardStrip(flow, page, "INSTRUMENT SPAN", new[] { "FULL", "21:9", "16:9" },
            new[] { "Use the full screen width.", "Keep instruments within 21:9.", "Keep instruments within 16:9." },
            () => (int)TacBoardState.Span, i => TacBoardState.Span = (HudSpan)i, () => true, off);

        var look = flow.Add(new SetRingRow(flow.Content));
        BoardRing(flow, look, page, MfdStrings.Settings.Size, () => TacBoardState.Scale, v => TacBoardState.Scale = v, 0.6f, 1.4f, .05f, v => AvNum.Percent(v),
            "How big the whole board is.", on, off);
        BoardRing(flow, look, page, MfdStrings.Settings.Backdrops, () => TacBoardState.Shade, v => TacBoardState.Shade = v, 0f, 1f, .05f, v => AvNum.Percent(v),
            "The soft backdrop behind every block of the HUD. 0% draws none.", () => true, off);
        BoardRing(flow, look, page, MfdStrings.Settings.TextEdge, () => TacBoardState.TextEdge, v => TacBoardState.TextEdge = v, 0f, 0.25f, .01f, v => v < .005f ? MfdStrings.Settings.Off : AvNum.Fixed(v, 2),
            "Thin dark edge around every HUD letter. Keeps small text readable on bright sky.", () => true, off);

        flow.Section(AvIcon.ListDetails, MfdStrings.Settings.TacBoardParts, null);
        var partsGrid = flow.Add(new SetToggleGrid(flow.Content));
        ToggleCell(flow, page, MfdStrings.Settings.StoresAndPower, "The weapon, countermeasure and power readouts.",
            () => TacBoardState.ShowStores, v => TacBoardState.ShowStores = v, on, off, partsGrid);
        ToggleCell(flow, page, MfdStrings.Settings.LampsAndGauges, "The lamp line and the gauge row.",
            () => TacBoardState.ShowLamps || TacBoardState.ShowGauges,
            v => { TacBoardState.ShowLamps = v; TacBoardState.ShowGauges = v; }, on, off, partsGrid);
        ToggleCell(flow, page, MfdStrings.Settings.Notices, "The NOTICE line in the left column. Needs FEED AND MAP on.",
            () => TacBoardState.ShowTicker, v => TacBoardState.ShowTicker = v,
            () => TacBoardState.Enabled && TacBoardState.Corners,
            () => !TacBoardState.Enabled ? "Turn on TAC BOARD first." : "Turn on FEED AND MAP first.", partsGrid);
        ToggleCell(flow, page, MfdStrings.Settings.SystemsBlock, "The fire, engine and fuel strip under the lamps.",
            () => TacBoardState.ShowSystems, v => TacBoardState.ShowSystems = v, on, off, partsGrid);
        ToggleCell(flow, page, MfdStrings.Settings.FeedAndMap, "Draw the kill feed and map frame in the board's look.",
            () => TacBoardState.Corners, v => TacBoardState.Corners = v, grid: partsGrid, divider: false);

        visor.Section(AvIcon.Eye, MfdStrings.Settings.CockpitVisor, null);
        var visorGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, MfdStrings.Settings.CentreAlerts, "MISSILE / PULL UP / LOCKED banner at the top centre.",
            () => TacBoardState.CentreAlerts, v => TacBoardState.CentreAlerts = v, grid: visorGrid);
        ToggleCell(visor, page, MfdStrings.Settings.VisorFrame, "The curved brow rail at top centre and visor rim ticks.",
            () => TacBoardState.Brow, v => TacBoardState.Brow = v, grid: visorGrid);
        ToggleCell(visor, page, MfdStrings.Settings.VisorPowerOn, "The visor boots when you take the seat.",
            () => TacBoardState.Boot, v => TacBoardState.Boot = v, grid: visorGrid, divider: false);
        ToggleCell(visor, page, MfdStrings.Settings.FuelThrottleArcs, "Segmented arcs around the reticle.",
            () => TacBoardState.Arcs, v => TacBoardState.Arcs = v, grid: visorGrid, divider: false);

        visor.Section(AvIcon.Target, MfdStrings.Settings.WorldMarkers, null);
        var worldGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, MfdStrings.Settings.MissileLines, "Your missiles joined to targets with seconds to impact.",
            () => TacBoardState.ArMissiles, v => TacBoardState.ArMissiles = v, grid: worldGrid, divider: false);
        ToggleCell(visor, page, MfdStrings.Settings.Beacons, "Active NAV waypoint, time to reach it, objective and low-fuel or damage home marker.",
            () => TacBoardState.ArBeacons, v => TacBoardState.ArBeacons = v, grid: worldGrid, divider: false);

        visor.Section(AvIcon.Activity, MfdStrings.Settings.MotionAndSound, null);
        var vMotionGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, MfdStrings.Settings.VisorReactions, "Symbols shake under heavy G and glitch on hit.",
            () => TacBoardState.Reactive, v => TacBoardState.Reactive = v, grid: vMotionGrid);
        ToggleCell(visor, page, MfdStrings.Settings.VisorSway, "Symbols lag behind head movement.",
            () => TacBoardState.Sway, v => TacBoardState.Sway = v, on, off, vMotionGrid);
        ToggleCell(visor, page, MfdStrings.Settings.HudReactions, "Brackets spin in on a new target.",
            () => TacBoardState.HudFx, v => TacBoardState.HudFx = v, grid: vMotionGrid, divider: false);
        var snd = visor.Add(new SetRingRow(visor.Content));
        BoardRing(visor, snd, page, MfdStrings.Settings.VisorSound, () => TacBoardState.VisorSound, v => TacBoardState.VisorSound = v, 0f, 1f, .05f, v => v < .025f ? MfdStrings.Settings.Off : AvNum.Percent(v),
            "Set the volume of visor, warning and menu cues. Set to OFF to mute them.", () => true, off);

        AvControl reset = flow.Buttons(new AvControl.Spec(MfdStrings.Settings.ResetTacBoard, () =>
        {
            TacBoardState.ResetToDefaults();
            Echo(MfdStrings.Settings.TacBoardOptionsResetToDefaults);
            Changed();
            flow.Ticker.TickNow();
        }, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
        AvTip.Set(reset.Rect, "Restore the default TAC Board settings.");
    }

    private AvSegmented BoardStrip(AvFlow flow, int page, string label, string[] names, string[] briefs, Func<int> get, Action<int> set,
        Func<bool> enabled, Func<string> reason)
    {
        Func<int> current = () => Mathf.Clamp(get(), -1, names.Length - 1); // -1 lights no segment
        var strip = flow.Add(new AvSegmented(flow.Content, label, names, current, i =>
        {
            if (!enabled()) return;
            set(i);
            Echo(label + ": " + names[i]);
            Changed();
        }));
        bool init = false, lastAvail = false;
        void Refresh()
        {
            bool avail = enabled();
            strip.Refresh();
            if (init && avail == lastAvail) return;
            init = true; lastAvail = avail;
            for (int i = 0; i < strip.Options.Length; i++)
            {
                strip.Options[i].Interactable = avail;
                AvTip.Set(strip.Options[i].Rect, avail ? briefs[i] : reason());
            }
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        return strip;
    }

    private SetSliderRow BoardRing(AvFlow flow, SetRingRow row, int page, string title, Func<float> get, Action<float> set, float min, float max,
        float step, Func<float, string> text, string help, Func<bool> enabled, Func<string> reason) =>
        Ring(flow, row, page, title, () => text(get()), () => Mathf.Clamp01((get() - min) / (max - min)),
            norm =>
            {
                float raw = Mathf.Lerp(min, max, norm);
                float snapped = step > 0f ? Mathf.Round(raw / step) * step : raw;
                set(Mathf.Clamp(Mathf.Round(snapped * 100f) / 100f, min, max));
            },
            d => set(Mathf.Clamp(Mathf.Round((get() + d * step) * 100f) / 100f, min, max)),
            help, enabled, reason);

    private void BuildBoardRows(AvFlow flow, int page, SettingsTab tab, Func<string, bool> sectionFilter = null, bool collapsible = false)
    {
        if (clientBoard == null) return;
        IReadOnlyList<ClientSetting> rows = clientBoard.Rows;
        if (rows.Count == 0) return;

        var sections = new List<string>(8);
        for (int i = 0; i < KnownClientSections.Length; i++)
        {
            string s = KnownClientSections[i].Section;
            if ((sectionFilter == null || sectionFilter(s)) && HasVisibleRows(rows, tab, s) && !sections.Contains(s))
                sections.Add(s);
        }
        for (int i = 0; i < rows.Count; i++)
        {
            ClientSetting row = rows[i];
            if (row.Tab != tab) continue;
            if (sectionFilter != null && !sectionFilter(row.Section)) continue;
            if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;
            if (!sections.Contains(row.Section)) sections.Add(row.Section);
        }

        for (int sIdx = 0; sIdx < sections.Count; sIdx++)
        {
            string section = sections[sIdx];
            AvSection head = flow.Section(ClientSectionIcon(section), ClientSectionTitle(section), tab == SettingsTab.Compat ? MfdStrings.Settings.Compat : null);
            List<AvPart> sectionParts = collapsible ? new List<AvPart>(4) : null;
            int itemCount = 0;

            SetToggleGrid toggles = null;
            SetRingRow dials = null;
            string activeRingGroup = null;
            bool inDials = false;

            for (int rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                ClientSetting row = rows[rIdx];
                if (row.Tab != tab || !string.Equals(row.Section, section, StringComparison.OrdinalIgnoreCase)) continue;
                if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;
                itemCount++;

                if (row is ClientSettingToggle t)
                {
                    inDials = false;
                    dials = null;
                    if (toggles == null)
                    {
                        toggles = flow.Add(new SetToggleGrid(flow.Content));
                        sectionParts?.Add(toggles);
                    }
                    ToggleCell(flow, page, t.Label, t.Help, () => t.Value, v => { t.Set(v); }, () => t.Available, () => t.Reason, toggles);
                }
                else if (row is ClientSettingLevel l)
                {
                    toggles = null;
                    if (!inDials || (l.RingGroup != null && l.RingGroup != activeRingGroup))
                    {
                        dials = flow.Add(new SetRingRow(flow.Content));
                        sectionParts?.Add(dials);
                        inDials = true;
                        activeRingGroup = l.RingGroup;
                    }
                    Ring(flow, dials, page, l.Label, () => l.Text, () => l.Level01,
                        norm => l.SetNormalized(norm), d => l.Nudge(d),
                        l.Help, () => l.Available, () => l.Reason);
                }
                else if (row is ClientSettingChoice ch)
                {
                    toggles = null;
                    inDials = false;
                    dials = null;
                    AvSegmented seg = flow.Add(new AvSegmented(flow.Content, ch.Label, ch.Names,
                        () => Mathf.Clamp(ch.Index, 0, ch.Names.Length - 1), i =>
                        {
                            if (!ch.Available) return;
                            ch.Select(i);
                            Echo(ch.Label + ": " + ch.Names[i]);
                            Changed();
                        }));
                    sectionParts?.Add(seg);
                    bool choiceInit = false, lastChoiceAvail = false;
                    string lastChoiceTip = null;
                    void RefreshChoice()
                    {
                        seg.Refresh();
                        bool avail = ch.Available;
                        if (!choiceInit || avail != lastChoiceAvail || !avail)
                        {
                            string tip = avail ? ch.Help : ch.Reason ?? ch.Help;
                            if (!choiceInit || tip != lastChoiceTip)
                            {
                                lastChoiceTip = tip;
                                AvTip.Set(seg.Rect, tip);
                            }
                            if (!choiceInit || avail != lastChoiceAvail)
                                foreach (AvControl opt in seg.Options) opt.Interactable = avail;
                            choiceInit = true;
                            lastChoiceAvail = avail;
                        }
                    }
                    RefreshChoice();
                    flow.Ticker.Add(page, AvTickRate.Slow, RefreshChoice);
                }
            }

            if (collapsible && sectionParts != null && sectionParts.Count > 0)
            {
                bool startCollapsed = tab == SettingsTab.Compat || sIdx > 0;
                head.SetCaption(tab == SettingsTab.Compat
                    ? MfdStrings.Settings.Compat + " · " + itemCount
                    : itemCount + (itemCount == 1 ? " option" : " options"));
                for (int i = 0; i < sectionParts.Count; i++) sectionParts[i].SetShown(!startCollapsed);
                head.SetCollapsible(startCollapsed, collapsed =>
                {
                    for (int i = 0; i < sectionParts.Count; i++) sectionParts[i].SetShown(!collapsed);
                    flow.RequestRelayout();
                });
            }
        }
    }

    private bool HasAnyVisibleRows(SettingsTab tab) =>
        clientBoard != null && HasVisibleRows(clientBoard.Rows, tab, null);

    private static bool HasVisibleRows(IReadOnlyList<ClientSetting> rows, SettingsTab tab, string section)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            ClientSetting row = rows[i];
            if (row.Tab != tab) continue;
            if (section != null && !string.Equals(row.Section, section, StringComparison.OrdinalIgnoreCase)) continue;
            if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;
            return true;
        }
        return false;
    }

    private static AvIcon ClientSectionIcon(string section)
    {
        for (int i = 0; i < KnownClientSections.Length; i++)
            if (string.Equals(KnownClientSections[i].Section, section, StringComparison.OrdinalIgnoreCase)) return KnownClientSections[i].Icon;
        return AvIcon.Settings;
    }

    // Registry sections are declared in capitals; every other section title in the console is sentence case.
    private static string ClientSectionTitle(string section)
    {
        string caption = MfdStrings.SectionCaption(section);
        if (caption != section) return caption;
        if (string.IsNullOrEmpty(section) || section != section.ToUpperInvariant()) return section;
        return (char.ToUpperInvariant(section[0]) + section.Substring(1).ToLowerInvariant()).Replace(" fx", " FX");
    }

    private void BoardResetButton(AvFlow flow, SettingsTab tab, string name)
    {
        AvControl reset = flow.Buttons(new AvControl.Spec(MfdStrings.Settings.Reset(name.ToLowerInvariant()), () =>
        {
            if (clientBoard != null)
                BatchSave(() =>
                {
                    foreach (ClientSetting row in clientBoard.Rows)
                    {
                        if (row.Tab != tab) continue;
                        row.Reset();
                        row.Changed?.Invoke();
                    }
                });
            Echo(MfdStrings.Settings.OptionsResetToDefaults(name));
            Changed();
            flow.Ticker.TickNow();
        }, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
        AvTip.Set(reset.Rect, "Restore the default " + name.ToLowerInvariant() + " settings.");
    }

    private void BuildKeyRows(AvFlow flow, int page)
    {
        IReadOnlyList<ClientKeySetting> keys = clientBoard?.Keys;
        if (keys == null || keys.Count == 0) return;
        KeyBindingReview.AddList(flow, keys);
    }


    private void BuildSchemeSection(AvFlow flow, int page)
    {
        flow.Section(AvIcon.Star, MfdStrings.Settings.ColourScheme, null);
        var board = flow.Add(new SetSchemeBoard(flow.Content, ui.AvionicsTheme, () =>
        {
            Echo(MfdStrings.Settings.SelectedScheme(AvThemes.Names[(int)ui.AvionicsTheme.Value]));
            Changed();
        }));
        flow.Ticker.Add(page, AvTickRate.Slow, board.Refresh);

        var custom = flow.Add(new SetRingRow(flow.Content));
        EntryRing(flow, custom, page, MfdStrings.Settings.KeyHue, ui.AvionicsCustomKeyHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of keys and selection for CUSTOM.");
        EntryRing(flow, custom, page, MfdStrings.Settings.GlassHue, ui.AvionicsCustomGlassHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of the panel glass for CUSTOM.");
        PercentRing(flow, custom, page, MfdStrings.Settings.GlassTint, ui.AvionicsCustomGlassTint, 0f, 1f, .05f,
            "How strongly the hue tints the CUSTOM panel glass.");
        void RefreshCustom() => custom.SetShown(ui.AvionicsTheme.Value == AvThemeId.Custom);
        RefreshCustom();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshCustom);
    }

    private sealed class SetSchemeBoard : AvPart
    {
        private const float Gap = 5f, CardHeight = 56f;
        private readonly ConfigEntry<AvThemeId> entry;
        private readonly Action picked;
        private readonly SchemeCell[] cells = new SchemeCell[SchemeDisplayOrder.Length];
        private int selected = -1, generation = -1, customGeneration = -1;

        public SetSchemeBoard(RectTransform parent, ConfigEntry<AvThemeId> themeEntry, Action onPick)
        {
            entry = themeEntry;
            picked = onPick;
            Rect = AvLay.Child(parent, "SchemeBoard");
            for (int i = 0; i < cells.Length; i++)
            {
                AvThemeId id = SchemeDisplayOrder[i];
                cells[i] = new SchemeCell(Rect, AvThemes.Names[(int)id], () =>
                {
                    entry.Value = id;
                    Refresh();
                    picked?.Invoke();
                });
            }
            Refresh();
        }

        public void Refresh()
        {
            int now = (int)entry.Value;
            if (now == selected && generation == AvStyleHost.FuiGeneration && customGeneration == AvStyleHost.CustomGeneration) return;
            selected = now; generation = AvStyleHost.FuiGeneration; customGeneration = AvStyleHost.CustomGeneration;
            for (int i = 0; i < cells.Length; i++)
            {
                AvThemeId id = SchemeDisplayOrder[i];
                cells[i].Bind((int)id == now, Preview(id));
            }
        }

        private static SchemePreview Preview(AvThemeId id)
        {
            AvPalette p = AvStyleHost.PreviewPalette(id);
            return new SchemePreview
            {
                Ground = AvTheme.Unity(p.Ground), Surface = AvTheme.Unity(p.SurfaceRaised),
                Key = AvTheme.Unity(p.Key), Ink = AvTheme.Unity(p.Ink), Select = AvTheme.Unity(p.Select),
            };
        }

        // Keep all ten schemes in two rows on the standard MFD, in reading order.
        private static int Columns(float width) => width >= 440f ? 5 : width >= 180f ? 2 : 1;

        public override float Measure(float width)
        {
            int columns = Columns(width);
            int rows = (cells.Length + columns - 1) / columns;
            return rows * CardHeight + (rows - 1) * Gap;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            int columns = Columns(slot.W);
            float w = AvFlowMath.ColumnWidth(slot.W, columns, Gap);
            for (int i = 0; i < cells.Length; i++)
                cells[i].Place((i % columns) * (w + Gap), (i / columns) * (CardHeight + Gap), w, CardHeight);
        }

        public override void Restyle() => Refresh();

        private struct SchemePreview { public Color Ground, Surface, Key, Ink, Select; }

        private sealed class SchemeCell
        {
            private readonly RectTransform rect;
            private readonly AvFrame row;
            private readonly Image example, exampleRail, exampleHeader, exampleLine, exampleKey;
            private readonly TMP_Text name, check;
            private bool hover, selected;
            private SchemePreview preview;

            public SchemeCell(RectTransform parent, string label, Action pick)
            {
                rect = AvLay.Child(parent, "Scheme " + label);
                AvTip.Set(rect, "Apply the " + label + " colour scheme.");
                row = AvLay.Framed(rect, "Row", default, Color.clear, Color.clear, 1f);
                row.Radius = 0f;
                AvLay.Fill(row.rectTransform);
                example = AvLay.Solid(rect, "Preview ground", Color.clear);
                exampleRail = AvLay.Solid(rect, "Preview rail", Color.clear);
                exampleHeader = AvLay.Solid(rect, "Preview selection", Color.clear);
                exampleLine = AvLay.Solid(rect, "Preview label", Color.clear);
                exampleKey = AvLay.Solid(rect, "Preview key", Color.clear);
                name = AvText.Make(rect, "Name", AvTextRole.Head, MfdStrings.Settings.SchemeCaption(label), TextAlignmentOptions.Center);
                AvText.Fit(name, false);
                check = AvIcons.Make(rect, AvIcon.Check, 16f, Color.white);
                AvHit hit = AvHit.On(row);
                hit.Hover = h => { hover = h; Paint(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(); };
            }

            public void Bind(bool on, SchemePreview p) { selected = on; preview = p; Paint(); }

            public void Place(float x, float y, float w, float h)
            {
                AvLay.Place(rect, x, y, w, h);
                // Sample the actual deck colours, independent of the currently installed scheme.
                AvLay.Place(example.rectTransform, 4f, 4f, w - 8f, 26f);
                AvLay.Place(exampleRail.rectTransform, 4f, 4f, 14f, 26f);
                AvLay.Place(exampleHeader.rectTransform, 4f, 7f, 14f, 6f);
                AvLay.Place(exampleLine.rectTransform, 23f, 10f, w - 53f, 3f);
                AvLay.Place(exampleKey.rectTransform, 23f, 18f, (w - 53f) * .65f, 6f);
                AvLay.Place(name.rectTransform, 4f, 30f, w - 8f, h - 32f);
                AvLay.Place(check.rectTransform, w - 24f, 9f, 16f, 16f);
            }

            private void Paint()
            {
                Color accent = AvInk.Select;
                Color border = selected ? accent : hover ? AvInk.Frame : AvInk.Hairline.WithAlpha(.35f);
                row.Paint(selected ? Color.Lerp(AvInk.Raised, accent, .12f)
                    : hover ? AvInk.Raised : AvInk.Surface, border);
                row.SetBottomBar(selected ? 2f : 0f, accent);
                example.color = preview.Ground;
                exampleRail.color = preview.Surface;
                exampleHeader.color = preview.Select;
                exampleLine.color = preview.Ink;
                exampleKey.color = preview.Key;
                name.color = selected || hover ? AvInk.Ink : AvInk.Dim;
                check.color = accent;
                AvBind.Active(check, selected);
            }
        }
    }
}
