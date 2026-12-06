using System;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed partial class SettingsMfdPanel : MfdPage
{
    private const int CPanels = 0, CMap = 1, CHud = 2, CVisuals = 3, CPerf = 4, CSaves = 5;
    private const int SRules = 0;

    private static bool lastServerMode;

    private readonly UiSettings ui;
    private readonly HostSettingsBoard hostBoard;
    private readonly ClientSettingsBoard clientBoard;
    private readonly ConfigFile configFile;

    private GameObject surface;
    private AvConsole con;
    private AvConsole clientCon;
    private AvConsole serverCon;
    private bool serverMode;
    private float nextTick;
    private string actionEcho;
    private float actionEchoUntil;
    private bool appearancePending;
    private bool overlayPending;
    private bool layoutPending;
    private bool tickerPending;

    public SettingsMfdPanel(SettingsRegistry settings, HostSettingsBoard hostBoard, ClientSettingsBoard clientBoard)
        : base(MfdSlots.Set, "SETTINGS", "BoscaliSummer.SET", false, MfdMount.Wrap)
    {
        this.ui = settings?.Ui;
        this.hostBoard = hostBoard;
        this.clientBoard = clientBoard;
        ShortName = "SET";
        Rail = new MfdRailInfo("SETTINGS", AvIcon.AdjustmentsHorizontal, MfdRailGroup.System, 0);
        ApplyDisplayEffects();
        configFile = settings?.File;
        if (configFile != null) configFile.SettingChanged += OnSettingChanged;
    }

    public void Release()
    {
        if (configFile != null) configFile.SettingChanged -= OnSettingChanged;
    }

    protected override float RefreshInterval => 0f;

    private void OnSettingChanged(object sender, SettingChangedEventArgs args)
    {
        string section = args?.ChangedSetting?.Definition?.Section;
        string key = args?.ChangedSetting?.Definition?.Key;
        if (section != "Command" && section != "Avionics") return;
        switch (key)
        {
            case "ExpandedMapUi": layoutPending = true; break;
            case "GridRefreshInterval": overlayPending = true; break;
            case "NewsTicker": tickerPending = true; break;
            case "DisplayEffects":
            case "DisplayAutoLight":
            case "DisplayGlass":
            case "DisplayScanlines":
            case "DisplayVignette":
            case "DisplayLife":
            case "DeckOpacity":
            case "MapTerrainOpacity":
            case "MapTrayOpacity":
            case "MapTerrainImage":
                appearancePending = true;
                break;
        }
    }

    protected override void Poll()
    {
        if (Application.isBatchMode || Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + (Screen == null ? 1f : 0.25f);
        ApplyPending();
        bool visible = Visible && DynamicMap.mapMaximized;
        if (!visible && maintenanceAction != MaintenanceAction.None) CancelMaintenance();
        if (surface != null && surface.activeSelf != visible) surface.SetActive(visible);
    }

    private static bool HostAuthority() => GameAccess.IsServer();

    private static string AmbientStatus(bool server)
    {
        if (server)
            return HostAuthority()
                ? "Host controls are saved automatically."
                : "Locked. These are the host's values for this server.";
        return "Changes apply now and are saved automatically.";
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        surface = host.gameObject;
        BuildConsoles(host, height);
        return null;
    }

    protected override void OnInstalled()
    {
        CommandOverlayState.NotifyLayoutChanged();
        CommandOverlayState.NotifyAppearanceChanged();
    }

    private void BuildConsoles(RectTransform body, float height)
    {
        clientCon = BuildConsole(body, height, false);
        clientCon.PageChanged += _ => CancelMaintenance();
        serverCon = BuildConsole(body, height, true);
        ApplyMode(lastServerMode);
    }

    private AvConsole BuildConsole(RectTransform body, float height, bool server)
    {
        AvConsole c = AvConsole.Build(body, server ? "SET.SERVER" : "SET", "SETTINGS", server ? 1 : 6, AvTokens.PanelWidth, height);

        var mode = new ModeSwitch(c.Root, SwitchMode);
        c.HeaderBand(mode);

        if (server) BuildServerPage(c.Page(SRules), SRules);
        else
        {
            AvTabBar tabs = c.Tabs(
                (AvIcon.Typography, "PANELS"),
                (AvIcon.Map2, "MAP"),
                (AvIcon.Target, "HUD"),
                (AvIcon.Eye, "VISUALS"),
                (AvIcon.Gauge, "PERF"),
                (AvIcon.DeviceFloppy, "SAVES"));
            TabHelp.Apply(tabs,
                "How every MFD panel looks: colour scheme, screen finish, panel motion and sound, and which screens the bezel offers.",
                "Map display, mouse controls and the in-flight quick map.",
                "TAC BOARD, visor overlays, flight aids, comms and cockpit controls.",
                "What you feel and see: head motion, shakes, glare, pilot body, cockpit sound, sky, rain, sea, world effects and colour grade. Compat mod links close the page.",
                "One-click quality presets, client work budgets and maintenance. Factory reset requires a game restart.",
                "Save the battle as it stands and load it later. Single player only.");
            BuildPanelsPage(c.Page(CPanels), CPanels);
            BuildMapPage(c.Page(CMap), CMap);
            BuildHudPage(c.Page(CHud), CHud);
            BuildVisualsPage(c.Page(CVisuals), CVisuals);
            BuildPerformancePage(c.Page(CPerf), CPerf);
            BuildSavesPage(c.Page(CSaves), CSaves);
        }

        ApplyOrders(c, server);
        c.Ticker.Add(-1, AvTickRate.Slow, () => RefreshChrome(c, mode, server));
        c.Finish();
        return c;
    }

    private void SwitchMode(bool server)
    {
        if (serverMode == server || clientCon == null || serverCon == null) return;
        ApplyMode(server);
    }

    private void ApplyMode(bool server)
    {
        CancelMaintenance();
        serverMode = lastServerMode = server;
        clientCon.Root.gameObject.SetActive(!server);
        serverCon.Root.gameObject.SetActive(server);
        con = server ? serverCon : clientCon;
        con.Ticker.TickNow();
    }

    private void RefreshChrome(AvConsole c, ModeSwitch mode, bool server)
    {
        if (ui != null) AvUiSound.Volume = ui.UiSoundVolume.Value;
        mode.Set(serverMode, HostAuthority());
        string echo = Time.unscaledTime < actionEchoUntil ? actionEcho : null;
        c.Footer.Set(echo ?? AmbientStatus(server), echo != null ? AvState.Info : AvState.Inert);
    }

    private void Echo(string text)
    {
        actionEcho = text;
        actionEchoUntil = Time.unscaledTime + 1.6f;
    }

    private void ApplyDisplayEffects()
    {
        if (ui == null) return;
        AvDisplayGlass.Configure(ui.DisplayEffects.Value, ui.DisplayGlass.Value,
            ui.DisplayAutoLight.Value, ui.DisplayScanlines.Value, ui.DisplayVignette.Value);
    }

    private void ApplyPending()
    {
        if (appearancePending || layoutPending) ApplyDisplayEffects();
        if (layoutPending) CommandOverlayState.NotifyLayoutChanged();
        if (appearancePending || layoutPending) CommandOverlayState.NotifyAppearanceChanged();
        if (overlayPending) CommandOverlayState.NotifyGridOverlayChanged();
        if (tickerPending) CommandOverlayState.NotifyTickerChanged();
        appearancePending = overlayPending = layoutPending = tickerPending = false;
    }

    private void Changed() => ApplyPending();

    private void BatchSave(Action work)
    {
        if (configFile == null) { work(); return; }
        bool save = configFile.SaveOnConfigSet;
        configFile.SaveOnConfigSet = false;
        try { work(); }
        finally { configFile.SaveOnConfigSet = save; }
        if (save) configFile.Save();
    }

    private SetToggleBar ToggleCell(AvFlow flow, int page, string title, string help, Func<bool> get,
        Action<bool> set, Func<bool> enabled = null, Func<string> reason = null)
    {
        SetToggleBar bar = null;
        bar = flow.Add(new SetToggleBar(flow.Content, title, get, v =>
        {
            if (enabled != null && !enabled()) return;
            set(v);
            Echo(title + " — " + (get() ? "ON" : "OFF"));
            Changed();
        }));
        void RefreshBar()
        {
            bool avail = enabled == null || enabled();
            bar.Interactable = avail;
            bar.Help = avail ? help : (reason != null ? reason() : help);
            bar.Refresh();
        }
        RefreshBar();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshBar);
        return bar;
    }

    private SetRingCell Ring(AvFlow flow, SetRingRow row, int page, string title, Func<string> get, Func<float> level01,
        Action<int> change, Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
        Func<string> reason = null, Func<string> ringText = null)
    {
        SetRingCell cell = null;
        bool init = false, lastAvail = false, lastDec = false, lastInc = false;
        float lastLevel = -1f;
        string lastText = null, lastShown = null, lastWhy = null;
        void Refresh()
        {
            bool avail = enabled == null || enabled();
            string text = get();
            string shown = ringText != null ? ringText() : text;
            float lvl = level01();
            bool dec = decrease();
            bool inc = increase();
            string why = avail ? help : (reason != null ? reason() : help);
            if (init && avail == lastAvail && dec == lastDec && inc == lastInc &&
                Mathf.Approximately(lvl, lastLevel) && text == lastText && shown == lastShown && why == lastWhy)
                return;
            init = true; lastAvail = avail; lastDec = dec; lastInc = inc;
            lastLevel = lvl; lastText = text; lastShown = shown; lastWhy = why;
            cell.Bind(shown, lvl, avail, dec, inc,
                avail ? help + " Now " + text + "." : why,
                avail ? help + " Decrease. Now " + text + "." : why,
                avail ? help + " Increase. Now " + text + "." : why);
        }
        void Nudge(int d)
        {
            if ((enabled != null && !enabled()) || !(d < 0 ? decrease() : increase())) return;
            change(d);
            Echo(title + " — " + get());
            Changed();
            Refresh();
        }
        cell = new SetRingCell(flow.Content, title, () => Nudge(-1), () => Nudge(1));
        row.Add(cell);
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        return cell;
    }

    private SetRingCell EntryRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
        float min, float max, float step, Func<float, string> text, string help, Func<bool> enabled = null, Func<string> reason = null) =>
        Ring(flow, row, page, title, () => text(entry.Value), () => Mathf.Clamp01((entry.Value - min) / (max - min)),
            d => entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * step) * 100f) / 100f, min, max),
            () => entry.Value > min + .001f, () => entry.Value < max - .001f, help, enabled, reason);

    private SetRingCell PercentRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
        float min, float max, float step, string help, Func<bool> enabled = null, Func<string> reason = null) =>
        EntryRing(flow, row, page, title, entry, min, max, step, v => AvNum.Percent(v), help, enabled, reason);

    private AvRow Stepper(AvFlow flow, int page, string title, Func<string> get, Action<int> change,
        Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
        Func<string> reason = null, bool readOnlyValue = false)
    {
        var row = new AvRow(flow.Content);
        AvControl minus = row.AddTrailing(new AvControl.Spec("", () =>
        {
            if ((enabled != null && !enabled()) || !decrease()) return;
            change(-1);
            Echo(title + " — " + get());
            Changed();
        }, AvButtonStyle.Quiet, AvIcon.Minus));
        AvControl plus = row.AddTrailing(new AvControl.Spec("", () =>
        {
            if ((enabled != null && !enabled()) || !increase()) return;
            change(1);
            Echo(title + " — " + get());
            Changed();
        }, AvButtonStyle.Quiet, AvIcon.Plus));
        bool init = false, lastAvail = false, lastDec = false, lastInc = false;
        string lastText = null, lastWhy = null;
        void Refresh()
        {
            bool avail = enabled == null || enabled();
            bool dec = avail && decrease();
            bool inc = avail && increase();
            string text = avail || readOnlyValue ? get() : "--";
            string why = avail ? help : (reason != null ? reason() : help);
            if (init && avail == lastAvail && dec == lastDec && inc == lastInc && text == lastText && why == lastWhy)
                return;
            init = true; lastAvail = avail; lastDec = dec; lastInc = inc; lastText = text; lastWhy = why;
            minus.Interactable = dec;
            plus.Interactable = inc;
            row.Help = why;
            minus.Help = avail ? help + " Previous / decrease. " + text : why;
            plus.Help = avail ? help + " Next / increase. " + text : why;
            row.Set(title, avail ? "" : why, text, AvState.Info);
        }
        flow.Add(row);
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        return row;
    }

    protected override void Clear()
    {
        maintenanceAction = MaintenanceAction.None;
        savesArmed = null;
        maintenanceMessage = null;
        maintenanceState = AvState.Inert;
        refreshMaintenance = null;
        surface = null;
        con = clientCon = serverCon = null;
        nextTick = 0f;
        actionEcho = null;
        actionEchoUntil = 0f;
        AvUiSound.Reset();
    }

    private sealed class ModeSwitch : AvPart
    {
        private readonly AvControl pilot, server;
        private readonly TMP_Text serverGlyph;
        private bool lockedIcon;

        public ModeSwitch(RectTransform parent, Action<bool> pick)
        {
            Rect = AvLay.Child(parent, "Mode");
            AvLay.Nest(Rect, true);
            pilot = AvControl.Make(Rect, new AvControl.Spec("THIS PILOT", () => pick(false), AvButtonStyle.Default, AvIcon.User));
            server = AvControl.Make(Rect, new AvControl.Spec("SERVER", () => pick(true), AvButtonStyle.Default, AvIcon.Database));
            pilot.Help = "Settings for your own machine: panels, map, HUD, visuals and performance. Saved automatically and never shared.";
            server.Help = "Rules of this game. Host-authoritative: the host can change them, everyone else sees them locked.";
            Transform glyph = server.transform.Find("Icon " + AvIcon.Database);
            serverGlyph = glyph != null ? glyph.GetComponent<TMP_Text>() : null;
        }

        public void Set(bool serverMode, bool host)
        {
            pilot.Latched = !serverMode;
            server.Latched = serverMode;

            bool locked = !host;
            if (serverGlyph != null && locked != lockedIcon)
            {
                lockedIcon = locked;
                AvIcons.Set(serverGlyph, locked ? AvIcon.Lock : AvIcon.Database, AvGridTokens.IconInline);
            }
        }

        public override float Measure(float width)
        {
            float half = AvFlowMath.ColumnWidth(width, 2, AvGridTokens.Gap);
            return Mathf.Max(AvGridTokens.ToolCell, Mathf.Max(pilot.PreferredHeight(half), server.PreferredHeight(half)));
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float half = AvFlowMath.ColumnWidth(s.W, 2, AvGridTokens.Gap);
            AvLay.Place(pilot.Rect, 0f, 0f, half, s.H);
            AvLay.Place(server.Rect, half + AvGridTokens.Gap, 0f, half, s.H);
        }

        public override void Restyle()
        {
            pilot.Restyle();
            server.Restyle();
        }
    }
}
