using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed partial class SettingsMfdPanel
{
    private static readonly AvThemeId[] SchemeDisplayOrder =
    {
        AvThemeId.Tactical, AvThemeId.Portal, AvThemeId.Steel, AvThemeId.Ace, AvThemeId.Phosphor,
        AvThemeId.FieldOps, AvThemeId.Amber, AvThemeId.Glass, AvThemeId.NightOps, AvThemeId.Custom,
    };

    private static readonly string[] BoardScopeNames = { "ON", "OFF" };
    private static readonly BoardScopeMode[] ScopeModes = { BoardScopeMode.Auto, BoardScopeMode.Off };
    private static readonly string[] BoardScopeBriefs =
    {
        "ON: RWR, FIRES and WING panels appear while they have something to show.",
        "OFF: No panels; stores and systems only.",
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
        ("CLOUDS", AvIcon.Cloud),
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

    private static readonly string[] PresetBriefs =
    {
        "QUALITY: everything on, full clouds and atmosphere, high detail.",
        "BALANCED: keeps the visible features while trimming the heaviest shader passes.",
        "FAST: drops heavy visuals and limits work for higher frame rates.",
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

        flow.Section(AvIcon.Typography, "Screen finish", null);
        var finishGrid = flow.Add(new SetToggleGrid(flow.Content));
        ToggleCell(flow, page, "Glass",
            "Sky light, canopy reflection and the glass rim across the maximized MFD.",
            () => ui.DisplayEffects.Value && ui.DisplayGlass.Value > 0.05f,
            v => { ui.DisplayEffects.Value = true; ui.DisplayGlass.Value = v ? 0.5f : 0f; },
            grid: finishGrid);
        ToggleCell(flow, page, "Scanlines",
            "Phosphor scanlines and the slow refresh band across the display.",
            () => ui.DisplayEffects.Value && ui.DisplayScanlines.Value > 0.05f,
            v => { ui.DisplayEffects.Value = true; ui.DisplayScanlines.Value = v ? 0.55f : 0f; },
            grid: finishGrid);
        ToggleCell(flow, page, "Vignette",
            "Narrow square bezel shadow around the display.",
            () => ui.DisplayEffects.Value && ui.DisplayVignette.Value > 0.05f,
            v => { ui.DisplayEffects.Value = true; ui.DisplayVignette.Value = v ? 0.35f : 0f; },
            grid: finishGrid);
        ToggleCell(flow, page, "Screen life",
            "Brief edge sweep on opening and subtle signal motion.",
            () => ui.DisplayEffects.Value && ui.DisplayLife.Value > 0.05f,
            v => { ui.DisplayEffects.Value = true; ui.DisplayLife.Value = v ? 0.5f : 0f; },
            grid: finishGrid);
        ToggleCell(flow, page, "Auto light",
            "Let ambient light vary the glass reflection. OFF keeps it steady.",
            () => ui.DisplayAutoLight.Value,
            v => { ui.DisplayEffects.Value = true; ui.DisplayAutoLight.Value = v; },
            grid: finishGrid, divider: false);
        ToggleCell(flow, page, "Effects",
            "Enable client-local MFD glass and display overlays. OFF gives a clean display.",
            () => ui.DisplayEffects.Value,
            v => ui.DisplayEffects.Value = v,
            grid: finishGrid, divider: false);

        var opacityRow = flow.Add(new SetRingRow(flow.Content));
        PercentRing(flow, opacityRow, page, "Panel opacity", ui.DeckOpacity, .1f, 1f, .05f,
            "Opacity of MFD panels and their backdrop. Lower values make panels more transparent.");

        flow.Section(AvIcon.Bolt, "Motion and sound", null);
        var motionGrid = flow.Add(new SetToggleGrid(flow.Content));
        ToggleCell(flow, page, "Page motion",
            "Smooth panel animations and tab glides. OFF snaps animations immediately.",
            () => !ui.AvionicsReducedMotion.Value,
            v => ui.AvionicsReducedMotion.Value = !v,
            grid: motionGrid);
        ToggleCell(flow, page, "Frosted glass",
            "Blurred world shows faintly through the MFD deck. OFF keeps plain tinted glass.",
            () => ui.AvionicsBlurBehind.Value,
            v => ui.AvionicsBlurBehind.Value = v,
            grid: motionGrid);
        ToggleCell(flow, page, "Standing orders",
            "Each page's usage notes turn over in the footer under the status line.",
            () => ui.PanelOrders.Value,
            v => ui.PanelOrders.Value = v,
            grid: motionGrid, divider: false);
        ToggleCell(flow, page, "Hover help",
            "Control help in the footer while the pointer is over a button.",
            () => ui.PanelHoverHelp.Value,
            v => ui.PanelHoverHelp.Value = v,
            grid: motionGrid, divider: false);

        var fx = flow.Add(new AvSegmented(flow.Content, "Panel FX", new[] { "OFF", "LITE", "FULL" },
            () => (int)ui.AvionicsFxTier.Value, i =>
            {
                ui.AvionicsFxTier.Value = (AvFxTier)i;
                Echo("Panel FX — " + ui.AvionicsFxTier.Value.ToString().ToUpperInvariant());
                Changed();
            }));
        fx.Options[0].Help = "OFF: stop animated panel effects.";
        fx.Options[1].Help = "LITE: keep scan and shine effects, drop heavier passes.";
        fx.Options[2].Help = "FULL: every panel effect the scheme defines.";
        flow.Ticker.Add(page, AvTickRate.Slow, fx.Refresh);

        var tone = flow.Add(new SetRingRow(flow.Content));
        PercentRing(flow, tone, page, "UI volume", ui.UiSoundVolume, 0f, 1f, .05f,
            "Volume of interface clicks and hover sounds. 0% is silent.");

        BuildBoardRows(flow, page, SettingsTab.Panels);
    }

    private void BuildMapPage(AvFlow flow, int page)
    {
        flow.Section(AvIcon.Map2, "Map display", "deck");
        var levels = flow.Add(new SetRingRow(flow.Content));
        PercentRing(flow, levels, page, "Panel opacity", ui.DeckOpacity, .1f, 1f, .05f,
            "Opacity of MFD panels and their backdrop. Lower values make the panels more transparent.");

        BuildBoardRows(flow, page, SettingsTab.Map);
    }

    private void BuildHudPage(AvFlow flow, int page)
    {
        AvTabs tabs = AvTabs.Segmented(flow, new[] { "Board", "Visor", "Flight aids", "Controls" });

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
            flow.Section(AvIcon.Eye, "Visuals", "unavailable");
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set("Nothing installed for this page.");
            return;
        }
        if (hasVisuals)
        {
            BuildBoardRows(flow, page, SettingsTab.Visuals);
            BoardResetButton(flow, SettingsTab.Visuals, "VISUALS");
        }
        if (hasCompat) BuildBoardRows(flow, page, SettingsTab.Compat);
    }

    private void BuildPerformancePage(AvFlow flow, int page)
    {
        if (clientBoard != null)
        {
            flow.Section(AvIcon.Gauge, "Visual presets", "one click · every visual");
            AvSegmented strip = null;
            strip = flow.Add(AvSegmented.Strip(flow.Content, ClientPreset.Names, () =>
            {
                for (int i = 0; i < ClientPreset.Names.Length; i++) if (clientBoard.MatchesPreset(i)) return i;
                return -1;
            }, i =>
            {
                clientBoard.ApplyPreset(i);
                Echo("PRESET — " + ClientPreset.Names[i]);
                Changed();
                flow.Ticker.TickNow();
            }));
            for (int i = 0; i < strip.Options.Length; i++) strip.Options[i].Help = PresetBriefs[i];
            flow.Ticker.Add(page, AvTickRate.Slow, strip.Refresh);
        }

        BuildBoardRows(flow, page, SettingsTab.Performance);
        if (HasAnyVisibleRows(SettingsTab.Performance)) BoardResetButton(flow, SettingsTab.Performance, "PERFORMANCE");
        BuildMaintenance(flow, page);
    }

    private void BuildMaintenance(AvFlow flow, int page)
    {
        flow.Section(AvIcon.Trash, "Maintenance", "client");

        var note = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        note.Set("", AvState.Inert);

        AvButtons row = flow.Buttons(
            new AvControl.Spec("Clear cache", () => OnMaintenanceButton(MaintenanceAction.ClearCache), AvButtonStyle.Default, AvIcon.Trash),
            new AvControl.Spec("Factory reset", () => OnMaintenanceButton(MaintenanceAction.FactoryReset), AvButtonStyle.Danger, AvIcon.Refresh));
        AvControl cacheBtn = row.Controls[0];
        AvControl resetBtn = row.Controls[1];
        AvButtons cancelRow = flow.Buttons(new AvControl.Spec("Cancel", CancelMaintenance, AvButtonStyle.Quiet, AvIcon.X));
        AvControl cancelBtn = cancelRow.Controls[0];

        void Refresh()
        {
            bool armCache = maintenanceAction == MaintenanceAction.ClearCache;
            bool armReset = maintenanceAction == MaintenanceAction.FactoryReset;
            cacheBtn.Label = armCache ? "Confirm clear" : "Clear cache";
            cacheBtn.Armed = armCache;
            resetBtn.Label = armReset ? "Confirm reset" : "Factory reset";
            resetBtn.Armed = armReset;
            cancelRow.SetShown(maintenanceAction != MaintenanceAction.None);

            cacheBtn.Help = armCache
                ? "Click again to delete cached Boscali Summer files and unused render textures."
                : "Delete cached Boscali Summer files and unused render textures under BepInEx/cache. Safe during flight.";
            resetBtn.Help = armReset
                ? "Click again to reset every Boscali Summer setting to its default. Saves and saved presets are kept; restart required."
                : "Restore every Boscali Summer setting in BoscaliSummer.cfg to its default. Saves and saved presets stay.";
            cancelBtn.Help = "Cancel the armed maintenance action.";

            string message = maintenanceAction == MaintenanceAction.ClearCache
                ? "CONFIRM CLEAR CACHE: removes BepInEx/cache/BoscaliSummer files and unused render textures."
                : maintenanceAction == MaintenanceAction.FactoryReset
                ? "CONFIRM FACTORY RESET: resets all settings to defaults (keeps saves and presets). Game restart required."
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
            ? (action == MaintenanceAction.ClearCache ? "Cache cleared." : "Factory settings restored.")
            : "Maintenance finished with warnings.");
        refreshMaintenance?.Invoke();
    }

    private void CancelMaintenance()
    {
        if (maintenanceAction == MaintenanceAction.None) return;
        maintenanceAction = MaintenanceAction.None;
        refreshMaintenance?.Invoke();
    }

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
            LoadBtn = Row.AddTrailing(new AvControl.Spec("Load", () => { if (BoundKey != null) onLoad(BoundKey); }, AvButtonStyle.Primary, AvIcon.Refresh));
            DeleteBtn = Row.AddTrailing(new AvControl.Spec("Delete", () => { if (BoundKey != null) onDelete(BoundKey); }, AvButtonStyle.Danger, AvIcon.Trash));
        }

        public override float Measure(float width) => Row.Measure(width);
        public override void Place(AvSlot slot) => Row.Place(slot);
        public override void Restyle() => Row.Restyle();
    }

    private void BuildSavesPage(AvFlow flow, int page)
    {
        flow.Section(AvIcon.DeviceFloppy, "Battle saves", "single player");
        var status = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        AvControl saveButton = null;
        AvNote feedback = null;
        string[] keys = Array.Empty<string>();
        AvPagedStack<SaveRow> list = null;
        string lastBlocked = null;
        DateTime lastDirWriteUtc = DateTime.MinValue;
        float nextFolderCheck = 0f;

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

            if (saveButton != null) saveButton.Interactable = blocked == null;
            status.Set(blocked ?? (keys.Length == 0 ? "No battle saves yet. Saves live under BepInEx/config/BoscaliSummer/saves." : ""),
                blocked != null ? AvState.Caution : AvState.Inert);
            list?.SetCount(keys.Length);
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
            if (savesArmed != key) { savesArmed = key; RefreshSaves(); return; }
            savesArmed = null;
            bool ok = BattleSaves.Load(key, out string message);
            feedback?.Set(message, ok ? AvState.Ready : AvState.Caution);
            RefreshSaves();
        }

        void DeleteKey(string key)
        {
            savesArmed = null;
            feedback?.Set(BattleSaves.Delete(key) ? "Deleted " + BattleSaves.Title(key) + "." : "Could not delete that save.", AvState.Inert);
            RefreshSaves();
        }

        AvButtons actions = flow.Buttons(
            new AvControl.Spec("Save battle", SaveNow, AvButtonStyle.Primary, AvIcon.DeviceFloppy),
            new AvControl.Spec("Refresh", RefreshSaves, AvButtonStyle.Default, AvIcon.Refresh));
        saveButton = actions.Controls[0];
        saveButton.Help = "Write the running battle to disk as a mission file with live positions, health, ammo, funds, airbases and module state.";
        actions.Controls[1].Help = "Rescan the BoscaliSummer/saves folder.";
        feedback = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        list = flow.Add(new AvPagedStack<SaveRow>(flow.Content, flow.Ticker, 5, 3f,
            (p, _) => new SaveRow(p, LoadKey, DeleteKey),
            (i, r) =>
            {
                string key = keys[i];
                r.BoundKey = key;
                r.Row.Set(BattleSaves.Title(key), BattleSaves.When(key), BattleSaves.Blocked == null && savesArmed == key ? "CONFIRM" : "",
                    savesArmed == key ? AvState.Caution : AvState.Info);
                r.Row.Help = "LOAD replaces the running battle; DELETE removes the file from BoscaliSummer/saves.";
                bool canLoad = BattleSaves.Blocked == null;
                r.LoadBtn.Interactable = canLoad;
                r.LoadBtn.Label = savesArmed == key ? "Confirm" : "Load";
                r.LoadBtn.SetStyle(savesArmed == key ? AvButtonStyle.Danger : AvButtonStyle.Primary);
                r.LoadBtn.Help = !canLoad ? BattleSaves.Blocked
                    : savesArmed == key ? "Click again to replace the running battle with this save."
                    : "End the running battle and load this save.";
                r.DeleteBtn.Help = "Delete this save file from disk.";
            }, "Saves", 12, pagerLead: 2f));

        RefreshSaves();
        flow.Ticker.Add(page, AvTickRate.Slow, PollSaves);
    }

    private void BuildTacBoardRows(AvFlow flow, AvFlow visor, int page)
    {
        if (!TacBoardState.Available)
        {
            flow.Section(AvIcon.Target, "Tac board", "unavailable");
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set("TAC BOARD not installed.");
            return;
        }

        Func<bool> on = () => TacBoardState.Enabled;
        Func<string> off = () => "Turn on TAC BOARD first.";

        flow.Section(AvIcon.Target, "Tac board", null);
        ToggleCell(flow, page, "TAC BOARD",
            "Off hides the board and gives back the game's own weapon, countermeasure and power panels.",
            () => TacBoardState.Enabled, v => TacBoardState.Enabled = v);
        BoardStrip(flow, page, "SCOPE", BoardScopeNames, BoardScopeBriefs,
            () => Array.IndexOf(ScopeModes, TacBoardState.ScopeMode),
            i => TacBoardState.ScopeMode = ScopeModes[i], on, off);

        var look = flow.Add(new SetRingRow(flow.Content));
        BoardRing(flow, look, page, "Size", () => TacBoardState.Scale, v => TacBoardState.Scale = v, 0.6f, 1.4f, .05f, v => AvNum.Percent(v),
            "How big the whole board is.", on, off);
        BoardRing(flow, look, page, "Backdrops", () => TacBoardState.Shade, v => TacBoardState.Shade = v, 0f, 1f, .05f, v => AvNum.Percent(v),
            "The soft backdrop behind every block of the HUD. 0% draws none.", () => true, off);
        BoardRing(flow, look, page, "Text edge", () => TacBoardState.TextEdge, v => TacBoardState.TextEdge = v, 0f, 0.25f, .01f, v => v < .005f ? "OFF" : v.ToString("0.00"),
            "Hair-thin dark edge round every letter of the HUD so small words stay sharp on bright sky.", () => true, off);

        flow.Section(AvIcon.ListDetails, "Tac board parts", null);
        var partsGrid = flow.Add(new SetToggleGrid(flow.Content));
        ToggleCell(flow, page, "Stores and power", "The weapon, countermeasure and power readouts.",
            () => TacBoardState.ShowStores, v => TacBoardState.ShowStores = v, on, off, partsGrid);
        ToggleCell(flow, page, "Lamps and gauges", "The lamp line and the gauge row.",
            () => TacBoardState.ShowLamps || TacBoardState.ShowGauges,
            v => { TacBoardState.ShowLamps = v; TacBoardState.ShowGauges = v; }, on, off, partsGrid);
        ToggleCell(flow, page, "Notices", "The NOTICE line in the left column. Needs FEED AND MAP on.",
            () => TacBoardState.ShowTicker, v => TacBoardState.ShowTicker = v,
            () => TacBoardState.Enabled && TacBoardState.Corners,
            () => !TacBoardState.Enabled ? "Turn on TAC BOARD first." : "Turn on FEED AND MAP first.", partsGrid);
        ToggleCell(flow, page, "Systems block", "The fire, engine and fuel strip under the lamps.",
            () => TacBoardState.ShowSystems, v => TacBoardState.ShowSystems = v, on, off, partsGrid);
        ToggleCell(flow, page, "Feed and map", "Draw the kill feed and map frame in the board's look.",
            () => TacBoardState.Corners, v => TacBoardState.Corners = v, grid: partsGrid, divider: false);

        visor.Section(AvIcon.Eye, "Cockpit visor", null);
        var visorGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, "Centre alerts", "MISSILE / PULL UP / LOCKED banner at the top centre.",
            () => TacBoardState.CentreAlerts, v => TacBoardState.CentreAlerts = v, grid: visorGrid);
        ToggleCell(visor, page, "Visor frame", "The curved brow rail at top centre and visor rim ticks.",
            () => TacBoardState.Brow, v => TacBoardState.Brow = v, grid: visorGrid);
        ToggleCell(visor, page, "Visor power-on", "The visor boots when you take the seat.",
            () => TacBoardState.Boot, v => TacBoardState.Boot = v, grid: visorGrid, divider: false);
        ToggleCell(visor, page, "Fuel & throttle arcs", "Segmented arcs hugging the reticle.",
            () => TacBoardState.Arcs, v => TacBoardState.Arcs = v, grid: visorGrid, divider: false);

        visor.Section(AvIcon.Target, "World markers", null);
        var worldGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, "Missile lines", "Your missiles joined to targets with seconds to impact.",
            () => TacBoardState.ArMissiles, v => TacBoardState.ArMissiles = v, grid: worldGrid, divider: false);
        ToggleCell(visor, page, "Beacons", "A pillar over the nearest friendly field at JOKER/BINGO/damage.",
            () => TacBoardState.ArBeacons, v => TacBoardState.ArBeacons = v, grid: worldGrid, divider: false);

        visor.Section(AvIcon.Activity, "Motion and sound", null);
        var vMotionGrid = visor.Add(new SetToggleGrid(visor.Content));
        ToggleCell(visor, page, "Visor reactions", "Symbols shake under heavy G and glitch on hit.",
            () => TacBoardState.Reactive, v => TacBoardState.Reactive = v, grid: vMotionGrid);
        ToggleCell(visor, page, "Visor sway", "Symbols lag behind head movement.",
            () => TacBoardState.Sway, v => TacBoardState.Sway = v, on, off, vMotionGrid);
        ToggleCell(visor, page, "HUD reactions", "Brackets spin in on a new target.",
            () => TacBoardState.HudFx, v => TacBoardState.HudFx = v, grid: vMotionGrid, divider: false);
        var snd = visor.Add(new SetRingRow(visor.Content));
        BoardRing(visor, snd, page, "Visor sound", () => TacBoardState.VisorSound, v => TacBoardState.VisorSound = v, 0f, 1f, .05f, v => v < .025f ? "OFF" : AvNum.Percent(v),
            "Set the volume of visor, warning and menu cues. Set to OFF to mute them.", () => true, off);

        AvControl reset = flow.Buttons(new AvControl.Spec("Reset TAC BOARD", () =>
        {
            TacBoardState.ResetToDefaults();
            Echo("TAC BOARD options reset to defaults.");
            Changed();
            flow.Ticker.TickNow();
        }, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
        reset.Help = "Restore TAC BOARD defaults, including its visor effects and camera cards.";
    }

    private AvSegmented BoardStrip(AvFlow flow, int page, string label, string[] names, string[] briefs, Func<int> get, Action<int> set,
        Func<bool> enabled, Func<string> reason)
    {
        Func<int> current = () => Mathf.Clamp(get(), 0, names.Length - 1);
        var strip = flow.Add(new AvSegmented(flow.Content, label, names, current, i =>
        {
            if (!enabled()) return;
            set(i);
            Echo(label + " — " + names[i]);
            Changed();
        }));
        bool init = false, lastAvail = false;
        string lastReason = null;
        void Refresh()
        {
            bool avail = enabled();
            strip.Refresh();
            string why = avail ? null : reason();
            if (init && avail == lastAvail && why == lastReason) return;
            init = true; lastAvail = avail; lastReason = why;
            for (int i = 0; i < strip.Options.Length; i++)
            {
                strip.Options[i].Interactable = avail;
                strip.Options[i].Help = avail ? briefs[i] : why;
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

    private void BuildBoardRows(AvFlow flow, int page, SettingsTab tab, Func<string, bool> sectionFilter = null)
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
            flow.Section(ClientSectionIcon(section), ClientSectionTitle(section), tab == SettingsTab.Compat ? "COMPAT" : null);

            SetToggleGrid toggles = null;
            SetRingRow dials = null;
            string activeRingGroup = null;
            bool inDials = false;

            for (int rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                ClientSetting row = rows[rIdx];
                if (row.Tab != tab || !string.Equals(row.Section, section, StringComparison.OrdinalIgnoreCase)) continue;
                if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;

                if (row is ClientSettingToggle t)
                {
                    inDials = false;
                    dials = null;
                    if (toggles == null) toggles = flow.Add(new SetToggleGrid(flow.Content));
                    ToggleCell(flow, page, ClientSettingLabel(t.Label), t.Help, () => t.Value, v => { t.Set(v); }, () => t.Available, () => t.Reason, toggles);
                }
                else if (row is ClientSettingLevel l)
                {
                    toggles = null;
                    if (!inDials || (l.RingGroup != null && l.RingGroup != activeRingGroup))
                    {
                        dials = flow.Add(new SetRingRow(flow.Content));
                        inDials = true;
                        activeRingGroup = l.RingGroup;
                    }
                    Ring(flow, dials, page, l.Label, () => l.Text, () => l.Level01,
                        null, d => l.Nudge(d),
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
                            Echo(ch.Label + " — " + ch.Names[i]);
                            Changed();
                        }));
                    void RefreshChoice()
                    {
                        seg.Refresh();
                        bool avail = ch.Available;
                        string tip = avail ? ch.Help : ch.Reason;
                        foreach (AvControl opt in seg.Options) { opt.Interactable = avail; opt.Help = tip; }
                    }
                    RefreshChoice();
                    flow.Ticker.Add(page, AvTickRate.Slow, RefreshChoice);
                }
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
        if (string.IsNullOrEmpty(section) || section != section.ToUpperInvariant()) return section;
        return (char.ToUpperInvariant(section[0]) + section.Substring(1).ToLowerInvariant()).Replace(" fx", " FX");
    }

    private static string ClientSettingLabel(string label)
    {
        if (string.Equals(label, "WING PANEL", StringComparison.OrdinalIgnoreCase)) return "Wing panel";
        if (string.Equals(label, "REDUCE WMC MOTION", StringComparison.OrdinalIgnoreCase)) return "Reduce wing motion";
        return label;
    }

    private void BoardResetButton(AvFlow flow, SettingsTab tab, string name)
    {
        AvControl reset = flow.Buttons(new AvControl.Spec("Reset " + name.ToLowerInvariant(), () =>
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
            Echo(name + " options reset to defaults.");
            Changed();
            flow.Ticker.TickNow();
        }, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
        reset.Help = "Restore the " + name.ToLowerInvariant() + " switches and levels to their defaults.";
    }

    private void BuildKeyRows(AvFlow flow, int page)
    {
        IReadOnlyList<ClientKeySetting> keys = clientBoard?.Keys;
        if (keys == null || keys.Count == 0) return;
        flow.Section(AvIcon.AdjustmentsHorizontal, "Keys", "click, then press a key");
        foreach (ClientKeySetting key in keys) KeyBindControl.Add(flow, key);
    }

    private static void ApplyOrders(AvConsole c, bool server)
    {
        if (server)
        {
            c.Orders(SRules,
                "Rules here are host-authoritative: only the host can change them.",
                "Clients see the host's live values.");
            return;
        }
        c.Orders(CPanels,
            "Schemes, finish and panel motion apply across every Boscali console.",
            "Reset or restart-sensitive options live on PERF > MAINTENANCE.");
        c.Orders(CMap,
            "Right-drag turns the 3D tactical map; double-click zooms into empty ground.",
            "Hold the Quick Map key in flight for a fast tactical overview.");
        c.Orders(CHud,
            "TAC BOARD settings sync between the helmet visor and MFD.",
            "Click any keybind button then press a key or mouse button to rebind.");
        c.Orders(CVisuals,
            "Weather, clouds and lighting stay local unless enforced by the host.",
            "Compat sections appear automatically when supported mods are detected.");
        c.Orders(CPerf,
            "One-click presets set the heavy visual switches together.",
            "Clear cache drops stale files safely; factory reset keeps saves and presets.");
        c.Orders(CSaves,
            "Battle saves work in single player only.",
            "Tap LOAD twice to confirm replacing the running battle.");
    }

    private void BuildSchemeSection(AvFlow flow, int page)
    {
        flow.Section(AvIcon.Star, "Colour scheme", null);
        var board = flow.Add(new SetSchemeBoard(flow.Content, ui.AvionicsTheme, () =>
        {
            Echo("SCHEME — " + AvThemes.Names[(int)ui.AvionicsTheme.Value]);
            Changed();
        }));
        flow.Ticker.Add(page, AvTickRate.Slow, board.Refresh);

        var custom = flow.Add(new SetRingRow(flow.Content));
        EntryRing(flow, custom, page, "Key hue", ui.AvionicsCustomKeyHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of keys and selection for CUSTOM.");
        EntryRing(flow, custom, page, "Glass hue", ui.AvionicsCustomGlassHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of the panel glass for CUSTOM.");
        PercentRing(flow, custom, page, "Glass tint", ui.AvionicsCustomGlassTint, 0f, 1f, .05f,
            "How much of its hue the CUSTOM panel glass carries.");
        void RefreshCustom() => custom.SetShown(ui.AvionicsTheme.Value == AvThemeId.Custom);
        RefreshCustom();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshCustom);
    }

    private sealed class SetSchemeBoard : AvPart
    {
        private const float Gap = 6f, CardHeight = 62f;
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
                cells[i] = new SchemeCell(Rect, AvThemes.Names[(int)id], id == AvThemeId.Tactical, id == AvThemeId.Custom, () =>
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
                Ground = AvTheme.Unity(p.Ground),
                Surface = AvTheme.Unity(p.Surface),
                SurfaceRaised = AvTheme.Unity(p.SurfaceRaised),
                Ink = AvTheme.Unity(p.Ink),
                Dim = AvTheme.Unity(p.InkDim),
                Muted = AvTheme.Unity(p.InkMuted),
                Key = AvTheme.Unity(p.Key),
                Caution = AvTheme.Unity(p.Caution),
                Ready = AvTheme.Unity(p.Ready),
                Select = AvInk.Select,
                Picked = AvStyleHost.FuiColor("picked", AvTheme.Picked),
            };
        }

        public override float Measure(float width)
        {
            int rows = Mathf.CeilToInt(cells.Length / 5f);
            return rows * CardHeight + (rows - 1) * Gap;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float w = AvFlowMath.ColumnWidth(slot.W, 5, Gap);
            for (int i = 0; i < cells.Length; i++)
                cells[i].Place((i % 5) * (w + Gap), (i / 5) * (CardHeight + Gap), w, CardHeight);
        }

        public override void Restyle() => Refresh();

        private struct SchemePreview { public Color Ground, Surface, SurfaceRaised, Ink, Dim, Muted, Key, Caution, Ready, Select, Picked; }

        private sealed class SchemeCell
        {
            private readonly RectTransform rect;
            private readonly AvFrame card, dot0, dot1, dot2;
            private readonly TMP_Text name, badge, plusIcon;
            private readonly AvHit hit;
            private readonly bool isNew, isCustom;
            private bool hover, selected;
            private SchemePreview preview;

            public SchemeCell(RectTransform parent, string label, bool showNew, bool custom, Action pick)
            {
                isNew = showNew;
                isCustom = custom;
                rect = AvLay.Child(parent, "Scheme " + label);
                card = AvLay.Framed(rect, "Card", default, Color.clear, Color.clear, 1f);
                card.Radius = 0f;
                AvLay.Fill(card.rectTransform);

                dot0 = AvLay.Framed(rect, "Dot0", default, Color.clear, Color.clear, 0.75f);
                dot0.Radius = 0f;
                dot1 = AvLay.Framed(rect, "Dot1", default, Color.clear, Color.clear, 0.75f);
                dot1.Radius = 0f;
                dot2 = AvLay.Framed(rect, "Dot2", default, Color.clear, Color.clear, 0.75f);
                dot2.Radius = 0f;
                if (isCustom)
                {
                    dot0.gameObject.SetActive(false);
                    dot1.gameObject.SetActive(false);
                    dot2.gameObject.SetActive(false);
                    plusIcon = AvIcons.Make(rect, AvIcon.Plus, 14f, Color.white);
                }
                else if (isNew)
                {
                    badge = AvText.Make(rect, "New", AvTextRole.Micro, "NEW", TextAlignmentOptions.MidlineRight);
                    AvText.Fit(badge, false);
                }

                name = AvText.Make(rect, "Name", AvTextRole.Micro, label, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(name, false);
                hit = AvHit.On(card);
                hit.Hover = h => { hover = h; Paint(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(); };
                AvHelpTip.Attach(card.gameObject, isCustom ? "Uses your CustomKeyHue, CustomGlassHue and CustomGlassTint sliders below." : label + " panel theme.", name);
            }

            public void Bind(bool on, SchemePreview p) { selected = on; preview = p; Paint(); }

            public void Place(float x, float y, float w, float h)
            {
                AvLay.Place(rect, x, y, w, h);
                if (plusIcon != null)
                {
                    AvLay.Place(plusIcon.rectTransform, 10f, 10f, 14f, 14f);
                }
                else
                {
                    AvLay.Place(dot0.rectTransform, 10f, 11f, 12f, 12f);
                    AvLay.Place(dot1.rectTransform, 25f, 11f, 12f, 12f);
                    AvLay.Place(dot2.rectTransform, 40f, 11f, 12f, 12f);
                    if (badge != null) AvLay.Place(badge.rectTransform, 56f, 10f, Mathf.Max(20f, w - 64f), 14f);
                }
                AvLay.Place(name.rectTransform, 10f, h - 24f, Mathf.Max(12f, w - 20f), 14f);
            }

            private void Paint()
            {
                Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
                Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
                Color ring = selected ? preview.Picked.WithAlpha(0.75f) : Color.clear;
                card.Paint(selected || hover ? s3 : s2, ring);
                card.SetLeftBar(selected ? 3f : 0f, preview.Picked);
                card.SetBracket(selected ? 4f : 0f, preview.Picked.WithAlpha(0.75f));
                Color dotEdge = new Color(1f, 1f, 1f, 0.14f);
                if (!isCustom)
                {
                    dot0.Paint(preview.Ground.WithAlpha(1f), dotEdge);
                    dot1.Paint(preview.Key.WithAlpha(1f), dotEdge);
                    dot2.Paint(preview.Caution.WithAlpha(1f), dotEdge);
                }
                else if (plusIcon != null)
                {
                    plusIcon.color = selected ? AvInk.Ink : AvInk.Muted;
                }
                if (badge != null) badge.color = AvInk.State(AvState.Ready);
                name.color = selected ? AvInk.Ink : AvInk.Dim;
            }
        }
    }
}
