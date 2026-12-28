using System;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The frame of the SET settings page: builds the This pilot and Server consoles, switches between them, tells the map
/// about changed settings, and makes the shared toggle and slider rows.
/// </summary>
internal sealed partial class SettingsMfdPanel : MfdPage
{
    private const int CPanels = 0, CMap = 1, CHud = 2, CVisuals = 3, CPerf = 4, CSaves = 5, CCredits = 6;
    private const int SSession = 0, SSystems = 1, SRules = 2;

    private static bool lastServerMode;

    private readonly UiSettings ui;
    private readonly SettingsRegistry registry;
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
    private bool layoutPending;
    private bool tickerPending;

    public SettingsMfdPanel(SettingsRegistry settings, HostSettingsBoard hostBoard, ClientSettingsBoard clientBoard)
        : base(MfdSlots.Set, MfdStrings.Settings.Title, "BoscaliSummer.SET", false, MfdMount.Host | MfdMount.Wrap)
    {
        this.ui = settings?.Ui;
        registry = settings;
        this.hostBoard = hostBoard;
        this.clientBoard = clientBoard;
        ShortName = "SET";
        Rail = new MfdRailInfo(MfdStrings.Settings.Title, AvIcon.Settings, MfdRailGroup.System, 0);
        configFile = settings?.File;
        if (configFile != null) configFile.SettingChanged += OnSettingChanged;
    }

    /// <summary>The systems a player can switch per mission, as the mission prompt offers them. The SYSTEMS tab shows the host-owned ones.</summary>
    internal ModuleMetadata[] Systems { get; set; }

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
            case "NewsTicker": tickerPending = true; break;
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

    private static string AmbientStatus(bool server) =>
        server && !HostAuthority() ? MfdStrings.Settings.LockedHostOnly : "";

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
        AvConsole c = AvConsole.Build(body, server ? "SET.SERVER" : "SET", MfdStrings.Settings.Title, server ? 3 : 7, AvTokens.PanelWidth, height);
        c.SetTitle(MfdStrings.Settings.Title);
        c.SetEyebrow(MfdStrings.Settings.System);

        var mode = new ModeSwitch(c.Root, SwitchMode);
        c.HeaderRight(mode, 224f);

        if (server)
        {
            AvTabBar tabs = c.Tabs(
                (AvIcon.UsersGroup, MfdStrings.SettingsUi.TabSession),
                (AvIcon.AdjustmentsHorizontal, MfdStrings.SettingsUi.TabSystems),
                (AvIcon.Flag, MfdStrings.SettingsUi.TabRules));
            tabs.SetTip(SSession, MfdStrings.SettingsUi.TipTabSession);
            tabs.SetTip(SSystems, MfdStrings.SettingsUi.TipTabSystems);
            tabs.SetTip(SRules, MfdStrings.SettingsUi.TipTabRules);
            BuildSessionPage(c.Page(SSession), SSession);
            BuildSystemsPage(c.Page(SSystems), SSystems);
            BuildServerPage(c.Page(SRules), SRules);
        }
        else
        {
            AvTabBar tabs = c.Tabs(
                (AvIcon.Typography, MfdStrings.SettingsUi.TabPanels),
                (AvIcon.Map2, MfdStrings.SettingsUi.TabMap),
                (AvIcon.Target, MfdStrings.SettingsUi.TabHud),
                (AvIcon.Eye, MfdStrings.SettingsUi.TabVisuals),
                (AvIcon.Gauge, MfdStrings.SettingsUi.TabPerf),
                (AvIcon.DeviceFloppy, MfdStrings.SettingsUi.TabSaves),
                (AvIcon.Heart, MfdStrings.SettingsUi.TabCredits));
            tabs.SetTip(CPanels, MfdStrings.SettingsUi.TipTabPanels);
            tabs.SetTip(CMap, MfdStrings.SettingsUi.TipTabMap);
            tabs.SetTip(CHud, MfdStrings.SettingsUi.TipTabHud);
            tabs.SetTip(CVisuals, MfdStrings.SettingsUi.TipTabVisuals);
            tabs.SetTip(CPerf, MfdStrings.SettingsUi.TipTabPerf);
            tabs.SetTip(CSaves, MfdStrings.SettingsUi.TipTabSaves);
            tabs.SetTip(CCredits, MfdStrings.SettingsUi.TipTabCredits);
            BuildPanelsPage(c.Page(CPanels), CPanels);
            BuildMapPage(c.Page(CMap), CMap);
            BuildHudPage(c.Page(CHud), CHud);
            BuildVisualsPage(c.Page(CVisuals), CVisuals);
            BuildPerformancePage(c.Page(CPerf), CPerf);
            BuildSavesPage(c.Page(CSaves), CSaves);
            BuildCreditsPage(c.Page(CCredits), CCredits);
        }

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
        Console = con = server ? serverCon : clientCon;
        con.Ticker.TickNow();
    }

    private void RefreshChrome(AvConsole c, ModeSwitch mode, bool server)
    {
        if (ui != null) AvUiSound.Volume = ui.UiSoundVolume.Value;
        mode.Set(serverMode, HostAuthority());
        RefreshFooter(c, server);
    }

    private void RefreshFooter(AvConsole c, bool server)
    {
        string echo = Time.unscaledTime < actionEchoUntil ? actionEcho : null;
        c.Footer.Set(echo ?? AmbientStatus(server), echo != null ? AvState.Info : AvState.Inert);
    }

    private void Echo(string text)
    {
        actionEcho = text;
        actionEchoUntil = Time.unscaledTime + 1.6f;
        if (con != null) RefreshFooter(con, serverMode);
    }

    private void ApplyPending()
    {
        if (layoutPending) CommandOverlayState.NotifyLayoutChanged();
        if (appearancePending || layoutPending) CommandOverlayState.NotifyAppearanceChanged();
        if (tickerPending) CommandOverlayState.NotifyTickerChanged();
        appearancePending = layoutPending = tickerPending = false;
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
            Echo(MfdStrings.SettingsUi.EchoPair(title, get() ? MfdStrings.SettingsUi.On : MfdStrings.SettingsUi.Off));
            Changed();
        }, divider);
        if (grid != null) grid.Add(bar);
        else flow.Add(bar);

        bool init = false, lastAvail = false;
        string lastTip = null;
        void RefreshBar()
        {
            bool avail = enabled == null || enabled();
            bar.Interactable = avail;
            if (!init || avail != lastAvail || !avail)
            {
                string tip = avail ? help : reason?.Invoke() ?? help;
                if (!init || tip != lastTip)
                {
                    lastTip = tip;
                    AvTip.Set(bar.Rect, tip);
                }
                init = true;
                lastAvail = avail;
            }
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
            float lvl = level01();
            if (init && avail == lastAvail && Mathf.Approximately(lvl, lastLevel))
            {
                if (avail) return;
                string nextWhy = reason != null ? reason() : help;
                if (nextWhy == lastWhy) return;
                lastWhy = nextWhy;
                slider.Bind(lastText, lvl, avail, nextWhy);
                return;
            }
            string text = get();
            string why = avail ? help : (reason != null ? reason() : help);
            init = true; lastAvail = avail; lastLevel = lvl; lastText = text; lastWhy = why;
            slider.Bind(text, lvl, avail, why);
        }
        slider = new SetSliderRow(flow.Content, title,
            setNorm != null ? norm =>
            {
                if (enabled != null && !enabled()) return;
                setNorm(norm);
                Echo(MfdStrings.SettingsUi.EchoPair(title, get()));
                Changed();
                Refresh();
            } : (Action<float>)null,
            step != null ? d =>
            {
                if (enabled != null && !enabled()) return;
                step(d);
                Echo(MfdStrings.SettingsUi.EchoPair(title, get()));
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
        // Reset handles the active console. Release the other side of the mode switch as well.
        if (clientCon != Console) clientCon?.Unregister();
        if (serverCon != Console) serverCon?.Unregister();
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
            pilotText = AvText.Make(pilotBtn.rectTransform, "Label", AvTextRole.Label, MfdStrings.Settings.ThisPilot, TextAlignmentOptions.Center);
            AvText.Fit(pilotText, false);
            pilotHit = AvHit.On(pilotBtn);
            pilotHit.Hover = h => { hoverPilot = h; Restyle(); };
            pilotHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(false); };

            serverBtn = AvLay.Framed(Rect, "Server", default, Color.clear, Color.clear, 0f);
            serverBtn.Radius = 0f;
            serverBar = AvLay.Solid(serverBtn.rectTransform, "Bar", Color.clear);
            serverGlyph = AvIcons.Make(serverBtn.rectTransform, AvIcon.Database, 13f, Color.white);
            serverText = AvText.Make(serverBtn.rectTransform, "Label", AvTextRole.Label, MfdStrings.Settings.Server, TextAlignmentOptions.Center);
            AvText.Fit(serverText, false);
            serverHit = AvHit.On(serverBtn);
            serverHit.Hover = h => { hoverServer = h; Restyle(); };
            serverHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) pick(true); };
            AvTip.Set(pilotBtn.rectTransform, MfdStrings.SettingsUi.TipThisPilot);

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
            PlaceLabel(pilotGlyph, pilotText, bw, bh);
            PlaceLabel(serverGlyph, serverText, bw, bh);
        }

        private static void PlaceLabel(TMP_Text glyph, TMP_Text caption, float width, float height)
        {
            const float icon = 13f, gap = 6f;
            float labelW = Mathf.Min(AvText.Width(caption) + 2f, Mathf.Max(10f, width - icon - gap - 8f));
            float x = Mathf.Floor((width - icon - gap - labelW) * .5f);
            AvLay.Place(glyph, x, (height - icon) * .5f, icon, icon);
            AvLay.Place(caption, x + icon + gap, 0f, labelW, height);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen && serverMode == styledServer && host == styledHost &&
                hoverPilot == styledHoverP && hoverServer == styledHoverS)
                return;
            styledGen = gen;
            AvTip.Set(serverBtn.rectTransform, host ? MfdStrings.Settings.HostAuthorityChangesApplyLiveToThe
                : MfdStrings.Settings.ClientReadOnlyShowingLiveServerRules);
            styledServer = serverMode;
            styledHost = host;
            styledHoverP = hoverPilot;
            styledHoverS = hoverServer;

            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color ink = AvInk.Ink;
            Color dim = AvInk.Dim;
            Color cy = AvInk.Select;
            Color selected = Color.Lerp(s3, cy, .12f);

            well.Paint(s0, Color.clear);

            bool pilotOn = !serverMode;
            pilotBtn.Paint(pilotOn ? selected : hoverPilot ? s3 : Color.clear, Color.clear);
            pilotBar.color = pilotOn ? cy : Color.clear;
            pilotText.color = pilotOn || hoverPilot ? ink : dim;
            pilotGlyph.color = pilotOn ? cy : dim;

            serverBtn.Paint(serverMode ? selected : hoverServer ? s3 : Color.clear, Color.clear);
            serverBar.color = serverMode ? cy : Color.clear;
            serverText.color = serverMode || hoverServer ? ink : dim;
            serverGlyph.color = serverMode ? cy : dim;
        }
    }
}
