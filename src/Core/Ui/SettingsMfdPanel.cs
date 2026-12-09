using System;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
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
        : base(MfdSlots.Set, "Settings", "BoscaliSummer.SET", false, MfdMount.Wrap)
    {
        this.ui = settings?.Ui;
        this.hostBoard = hostBoard;
        this.clientBoard = clientBoard;
        ShortName = "SET";
        Rail = new MfdRailInfo("Settings", AvIcon.AdjustmentsHorizontal, MfdRailGroup.System, 0);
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
        if (surface != null) AvBind.Active(surface, visible);
    }

    private static bool HostAuthority() => GameAccess.IsServer();

    private static string AmbientStatus(bool server)
    {
        if (server)
            return HostAuthority()
                ? "Server: host controls are saved automatically."
                : "Locked. These are the host's values for this server.";
        return "This pilot: saved on this machine. Host controls are saved automatically.";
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
        clientCon.PageChanged += p => { CancelMaintenance(); if (p == CSaves) savesDirty = true; };
        serverCon = BuildConsole(body, height, true);
        ApplyMode(lastServerMode);
    }

    private AvConsole BuildConsole(RectTransform body, float height, bool server)
    {
        AvConsole c = AvConsole.Build(body, server ? "SET.SERVER" : "SET", "Settings", server ? 1 : 6, AvTokens.PanelWidth, height);
        c.SetEyebrow("SYSTEM");

        var mode = new ModeSwitch(c.Root, SwitchMode);
        c.HeaderRight(mode, 208f);

        if (server) BuildServerPage(c.Page(SRules), SRules);
        else
        {
            AvTabBar tabs = c.Tabs(
                (AvIcon.Typography, "Panels"),
                (AvIcon.Map2, "Map"),
                (AvIcon.Target, "HUD"),
                (AvIcon.Eye, "Visuals"),
                (AvIcon.Gauge, "Perf"),
                (AvIcon.DeviceFloppy, "Saves"));
            TabHelp.Apply(tabs,
                "How every MFD panel looks: colour scheme, screen finish, panel motion and sound, and which screens the bezel offers.",
                "Map display, mouse controls and the in-flight quick map.",
                "TAC BOARD, visor overlays, flight aids, comms and cockpit controls.",
                "What you feel and see: head motion, shakes, glare, pilot body, cockpit sound, sky, rain, sea, world effects and colour grade.",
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

    private void ApplyPending()
    {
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
        Action<bool> set, Func<bool> enabled = null, Func<string> reason = null, SetToggleGrid grid = null, bool divider = true)
    {
        SetToggleBar bar = new SetToggleBar(grid != null ? grid.Rect : flow.Content, title, get, v =>
        {
            if (enabled != null && !enabled()) return;
            set(v);
            Echo(title + " — " + (get() ? "ON" : "OFF"));
            Changed();
        }, divider);
        if (grid != null) grid.Add(bar);
        else flow.Add(bar);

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

    private SetSliderRow Ring(AvFlow flow, SetRingRow row, int page, string title, Func<string> get, Func<float> level01,
        Action<float> setNorm, Action<int> step, string help, Func<bool> enabled = null, Func<string> reason = null)
    {
        SetSliderRow slider = null;
        bool init = false, lastAvail = false;
        float lastLevel = -1f;
        string lastText = null, lastWhy = null;
        void Refresh()
        {
            bool avail = enabled == null || enabled();
            string text = get();
            float lvl = level01();
            string why = avail ? help : (reason != null ? reason() : help);
            if (init && avail == lastAvail && Mathf.Approximately(lvl, lastLevel) && text == lastText && why == lastWhy)
                return;
            init = true; lastAvail = avail; lastLevel = lvl; lastText = text; lastWhy = why;
            slider.Bind(text, lvl, avail, avail ? help + " Now " + text + "." : why);
        }
        slider = new SetSliderRow(flow.Content, title,
            setNorm != null ? norm =>
            {
                if (enabled != null && !enabled()) return;
                setNorm(norm);
                Echo(title + " — " + get());
                Changed();
                Refresh();
            } : (Action<float>)null,
            step != null ? d =>
            {
                if (enabled != null && !enabled()) return;
                step(d);
                Echo(title + " — " + get());
                Changed();
                Refresh();
            } : (Action<int>)null);
        row.Add(slider);
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        return slider;
    }

    private SetSliderRow EntryRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
        float min, float max, float step, Func<float, string> text, string help, Func<bool> enabled = null, Func<string> reason = null) =>
        Ring(flow, row, page, title, () => text(entry.Value), () => Mathf.Clamp01((entry.Value - min) / (max - min)),
            norm =>
            {
                float raw = Mathf.Lerp(min, max, norm);
                float snapped = step > 0f ? Mathf.Round(raw / step) * step : raw;
                entry.Value = Mathf.Clamp(Mathf.Round(snapped * 100f) / 100f, min, max);
            },
            d => entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * step) * 100f) / 100f, min, max),
            help, enabled, reason);

    private SetSliderRow PercentRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
        float min, float max, float step, string help, Func<bool> enabled = null, Func<string> reason = null) =>
        EntryRing(flow, row, page, title, entry, min, max, step, v => AvNum.Percent(v), help, enabled, reason);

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
        private const float H = 32f;
        private readonly AvFrame well, pilotBtn, serverBtn;
        private readonly Image pilotBar, serverBar;
        private readonly TMP_Text pilotGlyph, pilotText, serverText, serverGlyph;
        private readonly AvHit pilotHit, serverHit;
        private bool serverMode, host = true, hoverPilot, hoverServer;
        private int styledGen = -1;
        private bool styledServer, styledHost = true, styledHoverP, styledHoverS;

        public ModeSwitch(RectTransform parent, Action<bool> pick)
        {
            Rect = AvLay.Child(parent, "Mode");
            AvLay.Nest(Rect, true);

            well = AvLay.Framed(Rect, "SegWell", default, Color.clear, Color.clear, 0f);
            well.Radius = 0f;
            well.Recessed = true;

            pilotBtn = AvLay.Framed(Rect, "ThisPilot", default, Color.clear, Color.clear, 0f);
            pilotBtn.Radius = 0f;
            pilotBar = AvLay.Solid(pilotBtn.rectTransform, "Bar", Color.clear);
            pilotGlyph = AvIcons.Make(pilotBtn.rectTransform, AvIcon.Pilot, 13f, Color.white);
            pilotText = AvText.Make(pilotBtn.rectTransform, "Label", AvTextRole.Label, "THIS PILOT", TextAlignmentOptions.Center);
            AvText.Fit(pilotText, false);
            pilotHit = AvHit.On(pilotBtn);
            pilotHit.Hover = h => { hoverPilot = h; Restyle(); };
            pilotHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(false); };

            serverBtn = AvLay.Framed(Rect, "Server", default, Color.clear, Color.clear, 0f);
            serverBtn.Radius = 0f;
            serverBar = AvLay.Solid(serverBtn.rectTransform, "Bar", Color.clear);
            serverGlyph = AvIcons.Make(serverBtn.rectTransform, AvIcon.Database, 13f, Color.white);
            serverText = AvText.Make(serverBtn.rectTransform, "Label", AvTextRole.Label, "SERVER", TextAlignmentOptions.Center);
            AvText.Fit(serverText, false);
            serverHit = AvHit.On(serverBtn);
            serverHit.Hover = h => { hoverServer = h; Restyle(); };
            serverHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(true); };

            AvHelpTip.Attach(pilotBtn.gameObject,
                "Settings for your own machine: panels, map, HUD, visuals and performance. Saved automatically and never shared.", pilotText);
            AvHelpTip.Attach(serverBtn.gameObject,
                "Rules of this game. Host-authoritative: the host can change them, everyone else sees them locked.", serverText);
            Restyle();
        }

        public void Set(bool server, bool isHost)
        {
            if (serverMode == server && host == isHost) return;
            serverMode = server;
            host = isHost;
            AvIcons.Set(serverGlyph, isHost ? AvIcon.Database : AvIcon.Lock, 13f);
            Restyle();
        }

        public override float Measure(float width) => H;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = s.W;
            AvLay.Place(well.rectTransform, 0f, 0f, w, H);
            float bw = (w - 6f) * 0.5f;
            float bh = H - 4f;
            AvLay.Place(pilotBtn.rectTransform, 2f, 2f, bw, bh);
            AvLay.Place(serverBtn.rectTransform, 4f + bw, 2f, bw, bh);
            AvLay.Place(pilotBar.rectTransform, 0f, bh - 2f, bw, 2f);
            AvLay.Place(serverBar.rectTransform, 0f, bh - 2f, bw, 2f);
            AvLay.Place(pilotGlyph.rectTransform, 7f, (bh - 13f) * 0.5f, 13f, 13f);
            AvLay.Place(pilotText.rectTransform, 21f, 0f, Mathf.Max(10f, bw - 25f), bh);
            AvLay.Place(serverGlyph.rectTransform, 8f, (bh - 13f) * 0.5f, 13f, 13f);
            AvLay.Place(serverText.rectTransform, 22f, 0f, Mathf.Max(10f, bw - 26f), bh);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen && serverMode == styledServer && host == styledHost &&
                hoverPilot == styledHoverP && hoverServer == styledHoverS)
                return;
            styledGen = gen;
            styledServer = serverMode;
            styledHost = host;
            styledHoverP = hoverPilot;
            styledHoverS = hoverServer;

            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
            Color ink = AvInk.Ink;
            Color dim = AvInk.Dim;
            Color cy = AvInk.Select;

            well.Paint(s0, Color.clear);

            bool pilotOn = !serverMode;
            pilotBtn.Paint(pilotOn ? s4.WithAlpha(1f) : hoverPilot ? s3 : Color.clear, Color.clear);
            pilotBar.color = pilotOn ? cy : Color.clear;
            pilotText.color = pilotOn ? ink : dim;
            pilotGlyph.color = pilotOn ? cy : dim;

            serverBtn.Paint(serverMode ? s4.WithAlpha(1f) : hoverServer ? s3 : Color.clear, Color.clear);
            serverBar.color = serverMode ? cy : Color.clear;
            serverText.color = serverMode ? ink : dim;
            serverGlyph.color = serverMode ? cy : dim;
        }
    }
}
