using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed partial class SettingsMfdPanel
{
    private static readonly string[] FinishNames = { "CLEAR", "GLASS", "CRT", "CUSTOM" };
    private static readonly string[] FinishBriefs =
    {
        "CLEAR: a clean display with no surface finish. Panel feedback and interference remain controlled separately.",
        "GLASS: smoked cover glass, restrained reflections, square edge glints and a fine bezel shadow. The default.",
        "CRT: fine phosphor scanlines and a slow refresh band, with a little glass and square edge shading.",
        "CUSTOM: tune reflection, texture, edge shading and signal yourself on the dials that open below.",
    };
    private static readonly float[] FinishGlass = { 0f, .5f, .2f }, FinishScan = { 0f, 0f, .55f },
        FinishEdge = { 0f, .35f, .6f }, FinishLife = { 0f, .5f, .6f };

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

    private bool fineTune;
    private MaintenanceAction maintenanceAction;
    private string maintenanceMessage;
    private AvState maintenanceState = AvState.Inert;
    private Action refreshMaintenance;
    private string savesArmed;
    private bool savesDirty = true;

    private void BuildPanelsPage(AvFlow flow, int page)
    {
        AvCard schemeCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "COLOUR SCHEME · AVIONICS"));
        BuildSchemeSection(schemeCard.Flow, page);

        AvCard finishCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "SCREEN FINISH · SURFACE"));
        AvFlow ff = finishCard.Flow;
        ff.Section(AvIcon.Typography, "DISPLAY FINISH", "PICK ONE · OR CUSTOM");
        var finishStrip = ff.Add(AvSegmented.Strip(ff.Content, FinishNames, () =>
        {
            int i = DisplayFinishIndex();
            return fineTune || i < 0 ? 3 : i;
        }, i =>
        {
            fineTune = i == 3;
            if (i < 3) SetDisplayFinish(i);
            Echo("SCREEN FINISH — " + FinishNames[i]);
            Changed();
        }));
        for (int i = 0; i < finishStrip.Options.Length; i++) finishStrip.Options[i].Help = FinishBriefs[i];

        var tune = ff.Add(new SetRingRow(ff.Content));
        FinishRing(ff, tune, page, "GLASS REFLECTION", ui.DisplayGlass,
            "Sky light, canopy reflection and the glass rim across the maximized MFD. 0% is a matte screen.");
        FinishRing(ff, tune, page, "SCAN TEXTURE", ui.DisplayScanlines,
            "Phosphor scanlines (one dark row in three screen pixels) and the refresh band. 0% is off.");
        FinishRing(ff, tune, page, "EDGE SHADING", ui.DisplayVignette,
            "A narrow square bezel shadow around the display. 0% is off.");
        FinishRing(ff, tune, page, "LIVE SIGNAL", ui.DisplayLife,
            "A brief edge sweep marks display opening; a slow refresh band and interference add signal motion. Content stays readable throughout. 0% is still.");
        void RefreshFinish()
        {
            finishStrip.Refresh();
            tune.SetShown(fineTune || DisplayFinishIndex() < 0);
        }
        RefreshFinish();
        ff.Ticker.Add(page, AvTickRate.Slow, RefreshFinish);

        AvCard motionCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "PANEL MOTION & SOUND"));
        AvFlow mf = motionCard.Flow;
        mf.Section(AvIcon.Bolt, "CONSOLE FEEDBACK", "EVERY CONSOLE");
        var fx = mf.Add(new AvSegmented(mf.Content, "PANEL FX", new[] { "OFF", "LITE", "FULL" },
            () => (int)ui.AvionicsFxTier.Value, i =>
            {
                ui.AvionicsFxTier.Value = (AvFxTier)i;
                Echo("PANEL FX — " + ui.AvionicsFxTier.Value.ToString().ToUpperInvariant());
                Changed();
            }));
        fx.Options[0].Help = "OFF: stop animated panel effects. SCREEN FINISH still controls the display surface.";
        fx.Options[1].Help = "LITE: keep the scan and shine effects, drop the heavier passes.";
        fx.Options[2].Help = "FULL: every panel effect the scheme defines.";
        mf.Ticker.Add(page, AvTickRate.Slow, fx.Refresh);

        ToggleCell(mf, page, "REDUCED MOTION", "Snap every panel animation to its end state, WMC included.",
            () => ui.AvionicsReducedMotion.Value, v => ui.AvionicsReducedMotion.Value = v);
        ToggleCell(mf, page, "FROSTED GLASS", "The blurred world shows faintly through the MFD and its panels. OFF keeps plain tinted glass.",
            () => ui.AvionicsBlurBehind.Value, v => ui.AvionicsBlurBehind.Value = v);
        ToggleCell(mf, page, "ADAPT TO LIGHT", "Let ambient light vary the glass reflection. OFF keeps it steady.",
            () => ui.DisplayAutoLight.Value, v => { ui.DisplayEffects.Value = true; ui.DisplayAutoLight.Value = v; });
        ToggleCell(mf, page, "STANDING ORDERS", "Each page's usage notes (SOP) turn over in the footer under the status line.",
            () => ui.PanelOrders.Value, v => ui.PanelOrders.Value = v);
        ToggleCell(mf, page, "HOVER HELP", "A control's help (TIP) in the footer while the pointer is over it.",
            () => ui.PanelHoverHelp.Value, v => ui.PanelHoverHelp.Value = v);
        var tone = mf.Add(new SetRingRow(mf.Content));
        PercentRing(mf, tone, page, "UI VOLUME", ui.UiSoundVolume, 0f, 1f, .1f,
            "Volume of interface clicks and hover sounds. 0% is silent.");

        BuildBoardRows(flow, page, SettingsTab.Panels);
    }

    private SetRingCell FinishRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry, string help) =>
        Ring(flow, row, page, title, () => AvNum.Percent(entry.Value), () => Mathf.Clamp01(entry.Value), d =>
            {
                ui.DisplayEffects.Value = true;
                entry.Value = Mathf.Clamp01(Mathf.Round((entry.Value + d * .1f) * 100f) / 100f);
            },
            () => entry.Value > .001f, () => entry.Value < .999f, help);

    private void SetDisplayFinish(int index)
    {
        BatchSave(() =>
        {
            ui.DisplayEffects.Value = true;
            ui.DisplayGlass.Value = FinishGlass[index];
            ui.DisplayScanlines.Value = FinishScan[index];
            ui.DisplayVignette.Value = FinishEdge[index];
            ui.DisplayLife.Value = FinishLife[index];
        });
    }

    private int DisplayFinishIndex()
    {
        if (!ui.DisplayEffects.Value) return -1;
        for (int i = 0; i < 3; i++)
            if (Mathf.Approximately(ui.DisplayGlass.Value, FinishGlass[i]) &&
                Mathf.Approximately(ui.DisplayScanlines.Value, FinishScan[i]) &&
                Mathf.Approximately(ui.DisplayVignette.Value, FinishEdge[i]) &&
                Mathf.Approximately(ui.DisplayLife.Value, FinishLife[i])) return i;
        return -1;
    }

    private void BuildMapPage(AvFlow flow, int page)
    {
        AvCard deckCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "MAP DISPLAY · DECK"));
        AvFlow df = deckCard.Flow;
        df.Section(AvIcon.Map2, "DECK OPACITY", "MAXIMIZED MFD");
        var levels = df.Add(new SetRingRow(df.Content));
        PercentRing(df, levels, page, "MFD OPACITY", ui.DeckOpacity, .1f, 1f, .05f,
            "Opacity of MFD panels and their backdrop. Lower values make the panels more transparent.");

        BuildBoardRows(flow, page, SettingsTab.Map);
    }

    private void BuildHudPage(AvFlow flow, int page)
    {
        AvTabs tabs = AvTabs.Segmented(flow, new[] { "BOARD", "VISOR", "FLIGHT AIDS", "CONTROLS" });

        BuildTacBoardRows(tabs.Page(0), tabs.Page(1), page);
        BuildBoardRows(tabs.Page(1), page, SettingsTab.Hud, section => section == "TERRAIN", wrapCards: false);
        BuildBoardRows(tabs.Page(2), page, SettingsTab.Hud, section => section != "TERRAIN" && section != "CONTROLLER" && section != "COCKPIT MENU", wrapCards: false);
        BuildBoardRows(tabs.Page(3), page, SettingsTab.Hud, section => section == "CONTROLLER" || section == "COCKPIT MENU", wrapCards: false);
        BuildKeyRows(tabs.Page(3), page);
    }

    private void BuildVisualsPage(AvFlow flow, int page)
    {
        bool hasVisuals = HasAnyVisibleRows(SettingsTab.Visuals);
        bool hasCompat = HasAnyVisibleRows(SettingsTab.Compat);
        if (!hasVisuals && !hasCompat)
        {
            AvCard emptyCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "VISUALS"));
            emptyCard.Flow.Section(AvIcon.Eye, "VISUALS", "UNAVAILABLE");
            emptyCard.Flow.Add(new AvNote(emptyCard.Flow.Content) { MinHeight = 18f }).Set("NOTHING INSTALLED FOR THIS PAGE");
            return;
        }
        if (hasVisuals)
        {
            BuildBoardRows(flow, page, SettingsTab.Visuals);
            AvCard resetCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "VISUAL DEFAULTS"));
            BoardResetButton(resetCard.Flow, SettingsTab.Visuals, "VISUALS");
        }
        if (hasCompat) BuildBoardRows(flow, page, SettingsTab.Compat);
    }

    private void BuildPerformancePage(AvFlow flow, int page)
    {
        if (clientBoard != null)
        {
            AvCard presetCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "VISUAL PRESETS"));
            AvFlow pf = presetCard.Flow;
            pf.Section(AvIcon.Gauge, "QUALITY PRESETS", "ONE CLICK · EVERY VISUAL");
            AvSegmented strip = null;
            strip = pf.Add(AvSegmented.Strip(pf.Content, ClientPreset.Names, () =>
            {
                for (int i = 0; i < ClientPreset.Names.Length; i++) if (clientBoard.MatchesPreset(i)) return i;
                return -1;
            }, i =>
            {
                clientBoard.ApplyPreset(i);
                Echo("PRESET — " + ClientPreset.Names[i]);
                Changed();
                pf.Ticker.TickNow();
            }));
            for (int i = 0; i < strip.Options.Length; i++) strip.Options[i].Help = PresetBriefs[i];
            pf.Ticker.Add(page, AvTickRate.Slow, strip.Refresh);
        }

        BuildBoardRows(flow, page, SettingsTab.Performance);
        if (HasAnyVisibleRows(SettingsTab.Performance))
        {
            AvCard resetCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "PERFORMANCE DEFAULTS"));
            BoardResetButton(resetCard.Flow, SettingsTab.Performance, "PERFORMANCE");
        }
        BuildMaintenance(flow, page);
    }

    private void BuildMaintenance(AvFlow flow, int page)
    {
        AvCard card = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "MAINTENANCE · CLIENT"));
        AvFlow cf = card.Flow;
        cf.Section(AvIcon.Trash, "MAINTENANCE", "CLIENT");

        var note = cf.Add(new AvNote(cf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        note.Set("", AvState.Inert);

        AvButtons row = cf.Buttons(
            new AvControl.Spec("CLEAR CACHE", () => OnMaintenanceButton(MaintenanceAction.ClearCache), AvButtonStyle.Default, AvIcon.Trash),
            new AvControl.Spec("FACTORY RESET", () => OnMaintenanceButton(MaintenanceAction.FactoryReset), AvButtonStyle.Danger, AvIcon.Refresh));
        AvControl cacheBtn = row.Controls[0];
        AvControl resetBtn = row.Controls[1];
        AvButtons cancelRow = cf.Buttons(new AvControl.Spec("CANCEL", CancelMaintenance, AvButtonStyle.Quiet, AvIcon.X));
        AvControl cancelBtn = cancelRow.Controls[0];

        void Refresh()
        {
            bool armCache = maintenanceAction == MaintenanceAction.ClearCache;
            bool armReset = maintenanceAction == MaintenanceAction.FactoryReset;
            cacheBtn.Label = armCache ? "CONFIRM CLEAR" : "CLEAR CACHE";
            cacheBtn.Armed = armCache;
            resetBtn.Label = armReset ? "CONFIRM RESET" : "FACTORY RESET";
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
        cf.Ticker.Add(page, AvTickRate.Slow, Refresh);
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
            LoadBtn = Row.AddTrailing(new AvControl.Spec("LOAD", () => { if (BoundKey != null) onLoad(BoundKey); }, AvButtonStyle.Primary));
            DeleteBtn = Row.AddTrailing(new AvControl.Spec("DELETE", () => { if (BoundKey != null) onDelete(BoundKey); }, AvButtonStyle.Danger));
        }

        public override float Measure(float width) => Row.Measure(width);
        public override void Place(AvSlot slot) => Row.Place(slot);
        public override void Restyle() => Row.Restyle();
    }

    private void BuildSavesPage(AvFlow flow, int page)
    {
        AvCard card = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "BATTLE SAVES · SINGLE PLAYER"));
        AvFlow sf = card.Flow;
        sf.Section(AvIcon.DeviceFloppy, "BATTLE SAVES", "SINGLE PLAYER");
        var status = sf.Add(new AvNote(sf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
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

        AvButtons actions = sf.Buttons(
            new AvControl.Spec("SAVE BATTLE", SaveNow, AvButtonStyle.Primary, AvIcon.DeviceFloppy),
            new AvControl.Spec("REFRESH", RefreshSaves, AvButtonStyle.Default, AvIcon.Refresh));
        saveButton = actions.Controls[0];
        saveButton.Help = "Write the running battle to disk as a mission file with live positions, health, ammo, funds, airbases and module state.";
        actions.Controls[1].Help = "Rescan the BoscaliSummer/saves folder.";
        feedback = sf.Add(new AvNote(sf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        list = sf.Add(new AvPagedStack<SaveRow>(sf.Content, sf.Ticker, 5, 3f,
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
                r.LoadBtn.Label = savesArmed == key ? "CONFIRM" : "LOAD";
                r.LoadBtn.SetStyle(savesArmed == key ? AvButtonStyle.Danger : AvButtonStyle.Primary);
                r.LoadBtn.Help = !canLoad ? BattleSaves.Blocked
                    : savesArmed == key ? "Click again to replace the running battle with this save."
                    : "End the running battle and load this save.";
                r.DeleteBtn.Help = "Delete this save file from disk.";
            }, "Saves", 12, pagerLead: 2f));

        RefreshSaves();
        sf.Ticker.Add(page, AvTickRate.Slow, PollSaves);
    }

    private void BuildTacBoardRows(AvFlow flow, AvFlow visor, int page)
    {
        if (!TacBoardState.Available)
        {
            flow.Section(AvIcon.Target, "TAC BOARD", "UNAVAILABLE");
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set("TAC BOARD NOT INSTALLED");
            return;
        }

        Func<bool> on = () => TacBoardState.Enabled;
        Func<string> off = () => "Turn on TAC BOARD first.";

        flow.Section(AvIcon.Target, "TAC BOARD", null);
        ToggleCell(flow, page, "TAC BOARD",
            "Off hides the board and gives back the game's own weapon, countermeasure and power panels.",
            () => TacBoardState.Enabled, v => TacBoardState.Enabled = v);
        BoardStrip(flow, page, "SCOPE", BoardScopeNames, BoardScopeBriefs,
            () => Array.IndexOf(ScopeModes, TacBoardState.ScopeMode),
            i => TacBoardState.ScopeMode = ScopeModes[i], on, off);

        var look = flow.Add(new SetRingRow(flow.Content));
        BoardRing(flow, look, page, "SIZE", () => TacBoardState.Scale, v => TacBoardState.Scale = v, 0.6f, 1.4f, .05f, v => AvNum.Percent(v),
            "How big the whole board is.", on, off);
        BoardRing(flow, look, page, "BACKGROUNDS", () => TacBoardState.Shade, v => TacBoardState.Shade = v, 0f, 1f, .05f, v => AvNum.Percent(v),
            "The one soft backdrop behind every block of the HUD: the board, the left column, the map, the wing strip and the centre alerts. 0% draws none.", () => true, off);
        BoardRing(flow, look, page, "TEXT EDGE", () => TacBoardState.TextEdge, v => TacBoardState.TextEdge = v, 0f, 0.25f, .01f, v => v < .005f ? "OFF" : v.ToString("0.00"),
            "A hair-thin dark edge round every letter of the HUD so small words stay sharp on bright sky. OFF draws none.", () => true, off);

        flow.Section(AvIcon.ListDetails, "TAC BOARD PARTS", null);
        ToggleCell(flow, page, "STORES AND POWER", "The weapon, countermeasure and power readouts.",
            () => TacBoardState.ShowStores, v => TacBoardState.ShowStores = v, on, off);
        ToggleCell(flow, page, "LAMPS AND GAUGES", "The lamp line and the gauge row.",
            () => TacBoardState.ShowLamps || TacBoardState.ShowGauges,
            v => { TacBoardState.ShowLamps = v; TacBoardState.ShowGauges = v; }, on, off);
        ToggleCell(flow, page, "NOTICES", "The NOTICE line in the left column. Needs FEED AND MAP on.",
            () => TacBoardState.ShowTicker, v => TacBoardState.ShowTicker = v,
            () => TacBoardState.Enabled && TacBoardState.Corners,
            () => !TacBoardState.Enabled ? "Turn on TAC BOARD first." : "Turn on FEED AND MAP first.");
        ToggleCell(flow, page, "SYSTEMS BLOCK", "The fire, engine and fuel strip under the lamps. Its warnings still post when hidden.",
            () => TacBoardState.ShowSystems, v => TacBoardState.ShowSystems = v, on, off);
        ToggleCell(flow, page, "FEED AND MAP", "Draw the kill feed and map frame in the board's look. Stays on with the board off.",
            () => TacBoardState.Corners, v => TacBoardState.Corners = v);

        visor.Section(AvIcon.Eye, "COCKPIT VISOR", null);
        ToggleCell(visor, page, "CENTRE ALERTS", "MISSILE / PULL UP / LOCKED banner at the top centre, missile arrows round the reticle, HIT and DESTROYED calls. Stays on with the board off.",
            () => TacBoardState.CentreAlerts, v => TacBoardState.CentreAlerts = v);
        ToggleCell(visor, page, "VISOR FRAME", "The curved brow rail at the top centre with bearing marks, and the visor's rim: corner lines, side ticks and the etched line of identity along the bottom edge. Cockpit view. Stays on with the board off.",
            () => TacBoardState.Brow, v => TacBoardState.Brow = v);
        ToggleCell(visor, page, "VISOR POWER-ON", "The visor boots when you take the seat: a self-test of what the aircraft really reports, then the zones come alive one by one. A respawn only re-syncs. A real warning cuts it short. Cockpit view.",
            () => TacBoardState.Boot, v => TacBoardState.Boot = v);
        ToggleCell(visor, page, "FUEL AND THROTTLE ARCS", "Two segmented arcs hugging the reticle in place of the game's plain fuel and throttle arcs. Cockpit view. Stays on with the board off.",
            () => TacBoardState.Arcs, v => TacBoardState.Arcs = v);

        visor.Section(AvIcon.Target, "WORLD MARKERS", null);
        ToggleCell(visor, page, "MISSILE LINES", "Your missiles joined to their targets with the seconds to impact; every missile coming at you boxed with its next two seconds.",
            () => TacBoardState.ArMissiles, v => TacBoardState.ArMissiles = v);
        ToggleCell(visor, page, "BEACONS", "A pillar over the nearest friendly field at JOKER, BINGO or with damage, and over a live contract zone.",
            () => TacBoardState.ArBeacons, v => TacBoardState.ArBeacons = v);

        visor.Section(AvIcon.Activity, "MOTION AND SOUND", null);
        ToggleCell(visor, page, "VISOR REACTIONS", "The visor reacts like a helmet display: symbols shake and dim under heavy G, glitch when you are hit, stutter out under an EMP, flash once for a new warning, breathe faintly when calm. Never with reduced motion. Cockpit view.",
            () => TacBoardState.Reactive, v => TacBoardState.Reactive = v);
        ToggleCell(visor, page, "VISOR SWAY", "The symbols lag a little behind head movement, as if hung just off the glass.",
            () => TacBoardState.Sway, v => TacBoardState.Sway = v, on, off);
        var snd = visor.Add(new SetRingRow(visor.Content));
        BoardRing(visor, snd, page, "VISOR SOUND", () => TacBoardState.VisorSound, v => TacBoardState.VisorSound = v, 0f, 1f, .05f, v => v < .025f ? "OFF" : AvNum.Percent(v),
            "Set the volume of visor, warning and menu cues. Set to OFF to mute them.", () => true, off);

        ToggleCell(visor, page, "HUD REACTIONS", "Brackets spin in on a new target; the HUD glitches for a moment when a hit damages the aircraft. REDUCED MOTION keeps it still.",
            () => TacBoardState.HudFx, v => TacBoardState.HudFx = v);

        AvControl reset = flow.Buttons(new AvControl.Spec("RESET TAC BOARD", () =>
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

    private SetRingCell BoardRing(AvFlow flow, SetRingRow row, int page, string title, Func<float> get, Action<float> set, float min, float max,
        float step, Func<float, string> text, string help, Func<bool> enabled, Func<string> reason) =>
        Ring(flow, row, page, title, () => text(get()), () => Mathf.Clamp01((get() - min) / (max - min)),
            d => set(Mathf.Clamp(Mathf.Round((get() + d * step) * 100f) / 100f, min, max)),
            () => get() > min + .001f, () => get() < max - .001f, help, enabled, reason);

    private void BuildBoardRows(AvFlow flow, int page, SettingsTab tab, Func<string, bool> sectionFilter = null, bool wrapCards = true)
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
            AvFlow targetFlow = flow;
            if (wrapCards)
            {
                string cardTitle = tab == SettingsTab.Compat ? section + " · COMPAT" : section;
                AvCard card = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, cardTitle));
                targetFlow = card.Flow;
            }
            targetFlow.Section(ClientSectionIcon(section), section, tab == SettingsTab.Compat ? "COMPAT" : null);

            SetRingRow dials = null;
            string activeRingGroup = null;
            bool inDials = false;

            for (int rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                ClientSetting row = rows[rIdx];
                if (row.Tab != tab || row.Section != section) continue;
                if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;

                if (row is ClientSettingToggle t)
                {
                    inDials = false;
                    dials = null;
                    ToggleCell(targetFlow, page, t.Label, t.Help, () => t.Value, v => { t.Set(v); }, () => t.Available, () => t.Reason);
                }
                else if (row is ClientSettingLevel l)
                {
                    if (!inDials || (l.RingGroup != null && l.RingGroup != activeRingGroup))
                    {
                        dials = targetFlow.Add(new SetRingRow(targetFlow.Content));
                        inDials = true;
                        activeRingGroup = l.RingGroup;
                    }
                    Ring(targetFlow, dials, page, l.Label, () => l.Text, () => l.Level01,
                        d => l.Nudge(d), () => l.CanStep(-1), () => l.CanStep(1),
                        l.Help, () => l.Available, () => l.Reason);
                }
                else if (row is ClientSettingChoice ch)
                {
                    inDials = false;
                    dials = null;
                    AvSegmented seg = targetFlow.Add(new AvSegmented(targetFlow.Content, ch.Label, ch.Names,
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
                    targetFlow.Ticker.Add(page, AvTickRate.Slow, RefreshChoice);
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
            if (section != null && row.Section != section) continue;
            if (tab == SettingsTab.Compat && (row.Gate == null || row.Gate() != null)) continue;
            return true;
        }
        return false;
    }

    private static AvIcon ClientSectionIcon(string section)
    {
        for (int i = 0; i < KnownClientSections.Length; i++)
            if (KnownClientSections[i].Section == section) return KnownClientSections[i].Icon;
        return AvIcon.Settings;
    }

    private void BoardResetButton(AvFlow flow, SettingsTab tab, string name)
    {
        AvControl reset = flow.Buttons(new AvControl.Spec("RESET " + name, () =>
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
        flow.Section(AvIcon.AdjustmentsHorizontal, "KEYS", "CLICK, THEN PRESS A KEY");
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
        flow.Section(AvIcon.Star, "COLOUR SCHEME", "AVIONICS");
        var board = flow.Add(new SetSchemeBoard(flow.Content, ui.AvionicsTheme, () =>
        {
            Echo("SCHEME — " + AvThemes.Names[(int)ui.AvionicsTheme.Value]);
            Changed();
        }));
        flow.Ticker.Add(page, AvTickRate.Slow, board.Refresh);

        var custom = flow.Add(new SetRingRow(flow.Content));
        EntryRing(flow, custom, page, "KEY HUE", ui.AvionicsCustomKeyHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of keys and selection for CUSTOM.");
        EntryRing(flow, custom, page, "GLASS HUE", ui.AvionicsCustomGlassHue, 0f, 360f, 15f, v => Mathf.RoundToInt(v) + "\u00b0",
            "Hue of the panel glass for CUSTOM.");
        PercentRing(flow, custom, page, "GLASS TINT", ui.AvionicsCustomGlassTint, 0f, 1f, .05f,
            "How much of its hue the CUSTOM panel glass carries.");
        void RefreshCustom() => custom.SetShown(ui.AvionicsTheme.Value == AvThemeId.Custom);
        RefreshCustom();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshCustom);
    }

    private sealed class SetSchemeBoard : AvPart
    {
        private const float Gap = 5f, CardHeight = 76f;
        private readonly ConfigEntry<AvThemeId> entry;
        private readonly Action picked;
        private readonly SchemeCell[] cells = new SchemeCell[AvThemes.Names.Length];
        private int selected = -1, generation = -1, customGeneration = -1;

        public SetSchemeBoard(RectTransform parent, ConfigEntry<AvThemeId> themeEntry, Action onPick)
        {
            entry = themeEntry;
            picked = onPick;
            Rect = AvLay.Child(parent, "SchemeBoard");
            for (int i = 0; i < cells.Length; i++)
            {
                int index = i;
                cells[i] = new SchemeCell(Rect, AvThemes.Names[i], i == (int)AvThemeId.Custom, () =>
                {
                    entry.Value = (AvThemeId)index;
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
            for (int i = 0; i < cells.Length; i++) cells[i].Bind(i == now, Preview(i));
        }

        private static SchemePreview Preview(int index)
        {
            AvPalette p = AvStyleHost.PreviewPalette((AvThemeId)index);
            return new SchemePreview
            {
                Ground = AvTheme.Unity(p.Ground),
                Surface = AvTheme.Unity(p.SurfaceRaised),
                Frame = AvTheme.Unity(p.Frame),
                Ink = AvTheme.Unity(p.Ink),
                Dim = AvTheme.Unity(p.InkDim),
                Key = AvTheme.Unity(p.Key),
                Ready = AvTheme.Unity(p.Ready),
                Caution = AvTheme.Unity(p.Caution),
                Danger = AvTheme.Unity(p.Danger),
            };
        }

        public override float Measure(float width)
        {
            int rows = Mathf.CeilToInt(cells.Length / 3f);
            return rows * CardHeight + (rows - 1) * Gap;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float w = AvFlowMath.ColumnWidth(slot.W, 3, Gap);
            for (int i = 0; i < cells.Length; i++)
                cells[i].Place((i % 3) * (w + Gap), (i / 3) * (CardHeight + Gap), w, CardHeight);
        }

        public override void Restyle() => Refresh();

        private struct SchemePreview { public Color Ground, Surface, Frame, Ink, Dim, Key, Ready, Caution, Danger; }

        private sealed class SchemeCell
        {
            private readonly RectTransform rect;
            private readonly AvFrame card, swatch, checkBadge;
            private readonly Image border, rail, headerBar, band, c1, c2, c3, c4;
            private readonly TMP_Text name, tag, checkIcon;
            private readonly AvHit hit;
            private readonly bool isCustom;
            private bool hover, selected;
            private SchemePreview preview;

            public SchemeCell(RectTransform parent, string label, bool isCustom, Action pick)
            {
                this.isCustom = isCustom;
                rect = AvLay.Child(parent, "Scheme " + label);
                card = AvFrame.Add(rect, "Card", AvChamfer.Diagonal(5f));
                card.Stroke = 1f;
                AvLay.Fill(card.rectTransform);
                card.Bracket = 5f;
                swatch = AvFrame.Add(rect, "Swatch", AvChamfer.Diagonal(3f));
                swatch.Stroke = 1f;
                headerBar = AvLay.Solid(rect, "MiniHeader", Color.clear);
                border = AvLay.Solid(rect, "Edge", Color.clear);
                rail = AvLay.Solid(rect, "Rail", Color.clear);
                band = AvLay.Solid(rect, "Band", Color.clear);
                c1 = AvLay.Solid(rect, "Key", Color.clear);
                c2 = AvLay.Solid(rect, "Ready", Color.clear);
                c3 = AvLay.Solid(rect, "Caution", Color.clear);
                c4 = AvLay.Solid(rect, "Danger", Color.clear);
                checkBadge = AvFrame.Add(rect, "CheckBadge", AvChamfer.Diagonal(2f));
                checkBadge.Stroke = 1f;
                checkIcon = AvIcons.Make(rect, AvIcon.Check, 13f, Color.black);
                name = AvText.Make(rect, "Name", AvTextRole.Label, label, TextAlignmentOptions.MidlineLeft);
                tag = AvText.Make(rect, "Tag", AvTextRole.Micro, isCustom ? "EDIT" : "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(name, false); AvText.Fit(tag, false);
                hit = AvHit.On(card);
                hit.Hover = h => { hover = h; Paint(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(); };
                AvHelpTip.Attach(card.gameObject, isCustom ? "Uses your CustomKeyHue, CustomGlassHue and CustomGlassTint sliders below." : label + " panel theme.", name);
            }

            public void Bind(bool on, SchemePreview p) { selected = on; preview = p; Paint(); }

            public void Place(float x, float y, float w, float h)
            {
                AvLay.Place(rect, x, y, w, h);
                float swW = w - 12f;
                AvLay.Place(swatch.rectTransform, 6f, 6f, swW, 38f);
                AvLay.Place(headerBar.rectTransform, 7f, 7f, swW - 2f, 8f);
                AvLay.Place(border.rectTransform, 6f, 15f, swW, 1f);
                AvLay.Place(rail.rectTransform, 6f, 16f, 3f, 28f);
                AvLay.Place(band.rectTransform, 13f, 19f, Mathf.Max(12f, swW - 60f), 20f);
                float sx = w - 50f;
                AvLay.Place(c1.rectTransform, sx, 22f, 8f, 14f);
                AvLay.Place(c2.rectTransform, sx + 10f, 22f, 8f, 14f);
                AvLay.Place(c3.rectTransform, sx + 20f, 22f, 8f, 14f);
                AvLay.Place(c4.rectTransform, sx + 30f, 22f, 8f, 14f);
                AvLay.Place(checkBadge.rectTransform, w - 24f, 4f, 18f, 18f);
                AvLay.Place(checkIcon.rectTransform, w - 24f, 4f, 18f, 18f);
                AvLay.Place(name.rectTransform, 8f, 48f, Mathf.Max(1f, w - 58f), 20f);
                AvLay.Place(tag.rectTransform, w - 48f, 48f, 40f, 20f);
            }

            private void Paint()
            {
                Color key = preview.Key;
                card.Paint(selected ? key.WithAlpha(.18f) : hover ? preview.Surface.WithAlpha(.96f) : preview.Ground.WithAlpha(.92f),
                    selected ? key : hover ? preview.Frame : preview.Frame.WithAlpha(.55f));
                card.BracketColor = selected ? key : hover ? key.WithAlpha(.75f) : Color.clear;
                card.SetVerticesDirty();
                swatch.Paint(preview.Ground.WithAlpha(1f), preview.Frame.WithAlpha(.65f));
                headerBar.color = preview.Surface.WithAlpha(0.9f);
                border.color = preview.Frame;
                rail.color = key;
                band.color = preview.Surface.WithAlpha(1f);
                c1.color = key;
                c2.color = preview.Ready;
                c3.color = preview.Caution;
                c4.color = preview.Danger;
                checkBadge.enabled = selected;
                checkIcon.enabled = selected;
                if (selected)
                {
                    checkBadge.Paint(key, preview.Ink);
                    checkIcon.color = preview.Ground.WithAlpha(1f);
                }
                AvText.Set(tag, selected ? "ACTIVE" : isCustom ? "EDIT" : "");
                name.color = preview.Ink;
                tag.color = selected ? preview.Ink : preview.Dim;
            }
        }
    }
}
