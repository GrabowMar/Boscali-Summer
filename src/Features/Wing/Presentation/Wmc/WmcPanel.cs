using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;

using BoscaliSummer.Core.Ai.Tactical;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

internal sealed class WmcPanel : MfdPage, IWingService
{
    public static WmcPanel Instance { get; private set; }
    public string Name => "WMC";

    private readonly WmcContext context = new WmcContext();
    private readonly WmcMapOverlay overlay = new WmcMapOverlay();
    private readonly int[] headerKeys = { -1, -1, -1, -1 };
    private IWmcPage[] pages;
    private WmcTactical tactical;
    private WmcForm form;
    private WmcRoute route;
    private WmcWingTable band;
    private float bandHeight = -1f, fitAt;
    private WmcBehaviour behaviour;
    private WmcSupply supply;
    private int shownPage = -1, fitStep = -1;
    private readonly HashSet<int> pageFaults = new HashSet<int>();
    private bool wasVisible, warned;
    private static readonly string[] FitLabels = { "FIT", "ALL", "FOLLOW" };
    private AvControl fitButton;
    private string[] shownGuide;
    private string statusAlert, statusPrompt, statusAmbient;

    public WmcPanel()
        : base("WMC", "WING", "Wmc", true, MfdMount.Wrap | MfdMount.Plate | MfdMount.NoClamp | MfdMount.PreferNative, TabItems())
    {
        Rail = new MfdRailInfo("WING", AvIcon.Formation, MfdRailGroup.Sortie, 0);
        Instance = this;
        context.Map.Placed += overlay.Ping;
    }

    internal void ReleaseInstance()
    {
        Clear();
        context.Map.ReleaseActive();
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public override bool Visible => base.Visible && DynamicMap.mapMaximized;
    public override bool Enabled => MissionProfile.AllowsModule("wing") && WingManager.InPlayableState && WingSettings.Instance.ShowWmc.Value;
    protected override float RefreshInterval => 0.2f;
    public bool CommandShowing => Visible && Console != null && pages != null && Console.CurrentPage != WmcTabs.Route && Console.CurrentPage != WmcTabs.Supply;
    public bool OrdersShowing => Visible && Console != null && pages != null && Console.CurrentPage == WmcTabs.Orders;
    public WmcContext Context => context;
    public WmcMapOverlay Overlay => overlay;
    public WmcTactical Tactical => tactical;

    public void Activate() { Reset(); DynamicMap.onMapChanged -= overlay.Dirty; DynamicMap.onMapChanged += overlay.Dirty; }
    public void Deactivate() { DynamicMap.onMapChanged -= overlay.Dirty; Reset(); }
    public void FixedTick(float dt) { }

    public void Tick(float dt)
    {
        WingMarkers.Tick(WingService.Instance);
        WmcNameField.TickAll();
        bool visible = Visible;
        if (wasVisible && !visible) { WmcNameField.BlurAny(); form?.CloseShapes(); shownPage = -1; }
        wasVisible = visible;
        if (Failed && !warned)
        { warned = true; WingLog.Logger?.LogWarning("[WMC] could not install the panel. The radial menu still gives the orders; the WMC hotkey says why it cannot open."); }
        if (Failed || !Enabled) { context.Map.Update(context, false); overlay.Hide(); return; }
        if (Screen == null) return;
        context.Map.Update(context, visible);
        overlay.Tick(context, visible);
    }

    public override bool Open()
    {
        if (!Failed) return base.Open();
        WingToast.Show("The WMC could not install on the map's bezel (see the log); orders stay on the radial menu");
        return false;
    }

    public void Show(int tab)
    {
        if (Console == null || tab < 0 || tab >= WmcTabs.Labels.Length || pages[tab] == null) return;
        Console.SetPage(tab);
        RefreshSoon();
    }

    protected override void Clear()
    {
        WmcNameField.BlurAny();
        form?.CloseShapes(true);
        pages = null; tactical = null; form = null; route = null; band = null; bandHeight = -1f;
        behaviour = null; supply = null; shownPage = -1; shownGuide = null;
        pageFaults.Clear(); wasVisible = false; statusAlert = statusPrompt = statusAmbient = null;
        fitButton = null; fitStep = -1;
        for (int i = 0; i < headerKeys.Length; i++) headerKeys[i] = -1;
        context.Selection.Clear(); context.Map.Disarm(); PauseKeyHold.ReleaseAll(); context.Draft.Clear();
        overlay.Destroy(); WingMarkers.Reset(); WmcMotion.Reset(); warned = false;
    }

    private static readonly AvIcon[] TabIcons = { AvIcon.Flag, AvIcon.LayersSubtract, AvIcon.MapPin, AvIcon.AdjustmentsHorizontal, AvIcon.Coins };

    private static (AvIcon icon, string label)[] TabItems()
    {
        var items = new (AvIcon icon, string label)[WmcTabs.Labels.Length];
        for (int i = 0; i < items.Length; i++) items[i] = (TabIcons[i], WmcTabs.Labels[i]);
        return items;
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        base.Build(host, height);
        AvDisplayGlass.Attach(host);
        return null;
    }

    protected override void Compose(AvConsole console)
    {
        WmcMotion.Attach(Root);
        BuildFitButton();
        tactical = new WmcTactical(); form = new WmcForm(); route = new WmcRoute(); behaviour = new WmcBehaviour(); supply = new WmcSupply();
        band = tactical.BuildBand(console.Root);
        console.HeaderBand(band);
        band.Resized = SeatBand;
        pages = new IWmcPage[] { tactical, form, route, behaviour, supply };
        for (int i = 0; i < pages.Length; i++) pages[i].Build(console.Page(i), console.Ticker, i);
        console.PageChanged += OnPage;
    }

    private void SeatBand()
    {
        if (Console == null || band == null) return;
        float h = band.Measure(AvTokens.PanelWidth - 2f * AvGridTokens.Pad);
        if (Mathf.Abs(h - bandHeight) < 0.5f) return;
        bandHeight = h; Console.Relayout();
    }

    private void BuildFitButton()
    {
        fitButton = AvControl.Make(Console.Root, new AvControl.Spec("FIT", PressFit, AvButtonStyle.Quiet));
        AvLay.Place(fitButton.Rect, AvTokens.PanelWidth - AvGridTokens.Pad - 56f, 3f, 56f, AvGridTokens.Header - 6f);
        SetFit(0);
    }

    private void PressFit()
    {
        fitAt = Time.unscaledTime;
        switch (fitStep)
        {
            case 0:
                var box = new MapBox();
                Aircraft player = context.Wing?.Player;
                if (player != null) box.Add(player.GlobalPosition().x, player.GlobalPosition().z);
                for (int i = 0; i < context.Count; i++)
                {
                    Unit u = WmcContext.UnitOf(context.Rows[i].Id);
                    if (u == null) continue;
                    GlobalPosition g = u.GlobalPosition(); box.Add(g.x, g.z);
                }
                WmcMap.Fit(box); SetFit(1);
                break;
            case 1: WmcMap.All(); SetFit(2); break;
            default: WmcMap.Follow(); SetFit(0); break;
        }
    }

    private void SetFit(int step)
    {
        if (fitButton == null || step == fitStep) return;
        fitStep = step;
        fitButton.Label = FitLabels[step];
        fitButton.Help = step == 0 ? "Frame your aircraft and wing on the map." : step == 1 ? "Show the whole map." : "Follow your aircraft on the map.";
    }

    private void OnPage(int tab) { WmcNameField.BlurAny(); AvPopup.CloseAny(); form?.CloseShapes(); RefreshSoon(); }
    public void FillContext() => Fill();

    private void Fill()
    {
        WingService wing = WingService.Instance;
        context.Wing = wing; context.Client = WingNet.ClientOnly; context.MissionTime = wing?.MissionTime ?? 0f;
        if (!context.Client) { context.Count = wing != null ? wing.FillSnapshot(context.Rows) : 0; context.Stale = false; }
        else
        {
            WingMirror mirror = WingNet.Mirror;
            context.Stale = mirror == null || mirror.Stale(Time.unscaledTime);
            context.Count = 0;
            if (mirror != null) for (int i = 0; i < mirror.Count && i < context.Rows.Length; i++) context.Rows[context.Count++] = mirror[i];
        }
        context.Selection.Prune(context.Rows, context.Count);
        context.Rescope();
    }

    public override void Refresh()
    {
        if (Console == null || pages == null) return;
        Fill();
        int page = Console.CurrentPage;
        RefreshHeader();
        try { tactical.RefreshBand(context, page); }
        catch (Exception e) { if (pageFaults.Add(-1)) WingLog.Logger?.LogError("[WMC] the flight strip failed to refresh: " + e); }
        SeatBand();
        IWmcPage p = page >= 0 && page < pages.Length ? pages[page] : null;
        if (p != null)
        {
            try { if (page != shownPage) p.Shown(context); p.Refresh(context); }
            catch (Exception e) { if (pageFaults.Add(page)) WingLog.Logger?.LogError("[WMC] the " + WmcTabs.Labels[page] + " page failed to refresh: " + e); }
        }
        bool emptyOrders = page == WmcTabs.Orders && context.Count == 0;
        string[] guide = context.Client || emptyOrders ? null : GuideFor(p);
        if (page != shownPage || !ReferenceEquals(guide, shownGuide)) { Console.Orders(page, guide); shownGuide = guide; }
        shownPage = page;
        bool fresh = WingToast.Last != null && Time.unscaledTime - WingToast.LastAt < 6f;
        WriteStatus(tactical.Alert, context.Map.Prompt(context.ScopeLabel), fresh ? WingToast.Last : p?.Hint ?? "");
    }

    private static string[] GuideFor(IWmcPage p) =>
        p is WmcTactical ? GuideWords.Orders : p is WmcForm ? GuideWords.Formation : p is WmcRoute ? GuideWords.Route
        : p is WmcBehaviour ? GuideWords.Behaviour : p is WmcSupply ? GuideWords.Supply : null;

    private void RefreshHeader()
    {
        if (fitStep > 0 && Time.unscaledTime - fitAt > 1f && WmcMap.Following) SetFit(0);
        int airborne = 0;
        for (int i = 0; i < context.Count; i++)
        {
            var duty = (MemberDuty)context.Rows[i].Duty;
            if (duty != MemberDuty.Grounded && duty != MemberDuty.Settled) airborne++;
        }
        int max = WingService.MaxMembers, pending = !context.Client && SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0;
        if (Changed(0, context.Count * 100000 + max * 1000 + airborne * 100 + pending * 4 + (context.Client ? 2 : 0) + (context.Stale ? 1 : 0)))
            Console.SetTitle(WmcHeader.Title(context.Count, max, airborne, pending, context.Client, context.Stale, out _));
        int hostiles = context.Wing != null && !context.Client ? context.Wing.HostilesNear() : -1;
        band.SetVitals(WingVitals.Of(context.Rows, context.Count), hostiles);
    }

    private bool Changed(int slot, int key) { if (headerKeys[slot] == key) return false; headerKeys[slot] = key; return true; }

    private void WriteStatus(string alert, string prompt, string ambient)
    {
        if (alert == statusAlert && prompt == statusPrompt && ambient == statusAmbient) return;
        statusAlert = alert; statusPrompt = prompt; statusAmbient = ambient;
        if (!string.IsNullOrEmpty(prompt)) Console.Footer.Set(prompt, AvState.Caution);
        else if (!string.IsNullOrEmpty(alert)) Console.Footer.Set(alert, AvState.Danger);
        else Console.Footer.Set(ambient, AvState.Inert);
    }
}

internal static class GuideWords
{
    public static readonly string[] Orders = { "Wing key + the letter on a button gives that order. Click a flight-list row to address one aircraft; shift-click adds another." };
    public static readonly string[] Formation = { "The shape is the scope element's; stack moves the whole wing." };
    public static readonly string[] Route = { "DRAW, then right-click the map to drop points; SEND TO WING flies them." };
    public static readonly string[] Behaviour = { "Tap a profile to fly it; TUNE changes the scope's AI at once." };
    public static readonly string[] Supply = { "Choose an airframe, crew, base and equipment. REQUISITION sends the aircraft shown above." };
}

internal sealed class WmcContext
{
    public WingService Wing;
    public readonly SnapshotMember[] Rows = new SnapshotMember[WcSnapshot.MaxMembers];
    public int Count, ScopeElement;
    public bool Client, Stale;
    public float MissionTime;
    public readonly WmcSelection Selection = new WmcSelection();
    public WingScope Scope;
    public string ScopeLabel = "WING";
    public readonly RouteDraft Draft = new RouteDraft();
    public readonly WmcMapInput Map = new WmcMapInput();

    public void Rescope()
    {
        Scope = Selection.Scope(Count);
        ScopeLabel = Selection.Label(Rows, Count);
        ScopeElement = 0;
        if (Scope.Kind == ScopeKind.Element) ScopeElement = Scope.Element;
        else if (Scope.Kind == ScopeKind.Members)
        {
            int i = WingRows.IndexOf(Rows, Count, Scope.Members[0]);
            if (i >= 0) ScopeElement = Rows[i].Element;
        }
    }

    public bool HasElement(int e) { for (int i = 0; i < Count; i++) if (Rows[i].Element == e) return true; return false; }

    public bool InScope(in SnapshotMember m)
    {
        switch (Scope.Kind)
        {
            case ScopeKind.Element: return m.Element == Scope.Element;
            case ScopeKind.Members:
                if (Scope.Members == null) return false;
                foreach (uint id in Scope.Members) if (id == m.Id) return true;
                return false;
            default: return true;
        }
    }

    public int ScopeValue(DoctrineAxis axis)
    {
        if (Wing == null || Client) return -1;
        int v = -2;
        for (int i = 0; i < Count; i++)
        {
            if (!InScope(Rows[i])) continue;
            WingMember m = MemberOf(Rows[i].Id);
            if (m == null) continue;
            int x = Wing.DoctrineFor(m).Get(axis);
            if (v == -2) v = x; else if (v != x) return -1;
        }
        return v == -2 ? Wing.DoctrineOf(ScopeElement).Get(axis) : v;
    }

    public bool ScopeDoctrine(out WingDoctrine d)
    {
        d = Wing != null && !Client ? Wing.DoctrineOf(ScopeElement) : WingDoctrine.Reserve;
        if (Wing == null || Client) return true;
        bool first = true;
        for (int i = 0; i < Count; i++)
        {
            if (!InScope(Rows[i])) continue;
            WingMember m = MemberOf(Rows[i].Id);
            if (m == null) continue;
            WingDoctrine x = Wing.DoctrineFor(m);
            if (first) { d = x; first = false; } else if (x != d) return false;
        }
        return true;
    }

    public bool CanOrder => !Client && Wing != null && Wing.Selection != null;

    public WingMember MemberOf(uint id)
    {
        if (Wing == null || id == 0u) return null;
        foreach (WingMember m in Wing.Members) if (!m.Released && m.Aircraft != null && m.Aircraft.persistentID.Id == id) return m;
        return null;
    }

    public static Unit UnitOf(uint id) => id != 0u && new PersistentID { Id = id }.TryGetUnit(out Unit u) ? u : null;
}

internal static class WmcUi
{
    public static Color LevelColor(string level) =>
        level == "bad" ? AvTheme.RailDanger : level == "warn" ? AvTheme.RailCaution : level == "ok" ? AvTheme.RailReady : AvTheme.TextPrimary;

    public static void Order(WmcContext c, Action act)
    {
        if (c == null || !c.CanOrder)
        { WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready"); return; }
        act();
    }
}

internal static class PauseKeyHold
{
    private const string Owner = "wing.wmc";
    private static readonly KeyHold hold = new KeyHold();

    public static void Set(int owner, bool on, bool now = false) { hold.Set(owner, on, Time.frameCount, now); Apply(); }
    public static void ReleaseAll() { hold.Clear(); Apply(); }
    public static void Tick() => Apply();
    private static void Apply() => PauseKey.Hold(Owner, hold.Held(Time.frameCount));
}

internal static class WmcMotion
{
    public const float PunchFrom = 0.94f, PunchSeconds = 0.12f;
    private static AvReveal reveal;

    public static bool Reduced => AvFxDriver.ReducedMotion || (WingSettings.Instance != null && WingSettings.Instance.ReduceMotion.Value);
    public static void Attach(GameObject root) { if (root != null && reveal == null) reveal = root.AddComponent<AvReveal>(); }
    public static void Reset() => reveal = null;

    public static void Punch(Component target)
    {
        if (reveal == null || target == null) return;
        AvReveal.Snap = Reduced;
        reveal.Punch((RectTransform)target.transform, PunchFrom, PunchSeconds);
    }
}

internal sealed class WmcCollapsible : AvPart
{
    private readonly AvPart inner;
    public WmcCollapsible(AvPart part) { inner = part; Rect = part.Rect; }
    public bool Set(bool on) { if (on == Shown) return false; Rect.gameObject.SetActive(on); return true; }
    public override float Measure(float width) => Shown ? inner.Measure(width) : 0f;
    public override void Place(AvSlot slot) { if (Shown) inner.Place(slot); }
    public override void Restyle() => inner.Restyle();
}

internal static class WmcDraw
{
    public static void Place(RectTransform t, Rect r) => AvLay.Place(t, r.x, -r.y, r.width, r.height);
    public static AvFrame FillFrame(RectTransform parent, AvChamfer chamfer = default) { AvFrame f = AvFrame.Add(parent, "Frame", chamfer); AvLay.Fill(f.rectTransform); return f; }
    public static AvFrame Panel(RectTransform parent, Rect r, Color fill) { AvFrame f = AvFrame.Add(parent, "Panel", default); Place(f.rectTransform, r); f.Paint(fill, Color.clear); f.raycastTarget = false; return f; }
    public static AvFrame Outline(RectTransform parent, Rect r, Color color) { AvFrame f = AvFrame.Add(parent, "Outline", default); Place(f.rectTransform, r); f.Fill = false; f.Paint(Color.clear, color); f.raycastTarget = false; return f; }

    public static void PaintCard(AvFrame frame, string classes, Color fill, bool brackets = false)
    {
        AvStyle c = AvStyleHost.FuiStyle(classes);
        frame.Paint(AvStyleHost.Resolve(c.Background, fill), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        if (!brackets) return;
        frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
        frame.SetVerticesDirty();
    }

    public static void PaintRow(AvFrame frame, AvStyle row) =>
        frame.Paint(AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert), row.Border.HasValue ? AvStyleHost.Resolve(row.Border, Color.clear) : Color.clear);

    public static TMP_Text Label(RectTransform parent, Rect r, string text, AvTextRole role, string classes, Color fallback,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        TMP_Text t = AvText.Make(parent, "Label", role, text ?? "", align);
        t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
        Place(t.rectTransform, r);
        t.color = AvStyleHost.FuiInk(classes, fallback);
        return t;
    }

    public static Color RailColor(string railClass) =>
        railClass == "ready" || railClass == "live" ? AvInk.State(AvState.Ready)
        : railClass == "caution" || railClass == "armed" || railClass == "warn" ? AvInk.State(AvState.Caution)
        : railClass == "danger" ? AvInk.State(AvState.Danger)
        : railClass == "info" ? AvInk.State(AvState.Info) : AvStyleHost.FuiColor("hairline", AvTheme.RailInert);
}

internal static class WmcKit
{
    public static TMP_Text Text(RectTransform parent, Rect r, string classes, TextAlignmentOptions? align = null) =>
        WmcDraw.Label(parent, r, "", RoleFor(classes), classes, ColorFor(classes), align ?? TextAlignmentOptions.MidlineLeft);

    internal static AvTextRole RoleFor(string classes) =>
        classes == "section-title" || classes == "section-title-note" || classes == "metric-key" || classes == "kv-key" || classes == "row-name" ? AvTextRole.Label
        : classes == "kv-value" ? AvTextRole.DataStrong : AvTextRole.ProseSmall;

    internal static Color ColorFor(string classes) =>
        classes == "section-title" || classes == "section-title-note" ? AvTheme.RailInfo
        : classes == "row-name" || classes == "kv-value" ? AvTheme.TextPrimary : AvTheme.Dim;

    public static Rect RectIn(RectTransform root, RectTransform target)
    {
        var corners = new Vector3[4];
        target.GetWorldCorners(corners);
        Vector3 tl = root.InverseTransformPoint(corners[1]);
        Rect r = root.rect;
        return new Rect(tl.x - r.xMin, tl.y - r.yMax, target.rect.width, target.rect.height);
    }
}

internal sealed class WmcPortrait
{
    private Image image;
    private WingPilot shown;
    private int look = int.MinValue, faction = int.MinValue;
    private bool set;

    public static WmcPortrait Build(RectTransform p, Rect r)
    {
        AvFrame frame = WmcDraw.Panel(p, r, AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert));
        WmcDraw.Outline(p, r, AvStyleHost.FuiColor("frame", AvTheme.Frame));
        RectTransform go = AvLay.Child(frame.rectTransform, "Portrait");
        AvLay.Fill(go, 1f);
        var img = go.gameObject.AddComponent<Image>(); img.color = Color.white;
        var w = new WmcPortrait { image = img };
        w.image.preserveAspect = true; w.image.raycastTarget = false;
        return w;
    }

    public void Set(WingPilot pilot)
    {
        int currentFaction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
        if (set && ReferenceEquals(pilot, shown) && look == WingPilotRoster.LookVersion && faction == currentFaction) return;
        set = true; shown = pilot; look = WingPilotRoster.LookVersion; faction = currentFaction;
        image.sprite = PilotPortrait.For(pilot);
        image.enabled = image.sprite != null;
        image.color = pilot != null ? Color.white : Color.white.WithAlpha(0.3f);
    }
}

internal static class WmcSheet
{
    public const float RowH = 26f, RowGap = 2f, CtlH = 22f;

    public static TextMeshProUGUI Text(RectTransform parent, string name, AvTextRole role,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, string text = "")
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    public static Color Level(string level) =>
        level == "ok" ? WmcState.Color("ready") : level == "bad" ? WmcState.Color("danger") : level == "warn" ? WmcState.Color("caution")
        : level == "info" ? WmcState.Color("info") : level == "inert" ? AvInk.Dim : WmcState.Color(level);

    public static float ChipW(string label) => Mathf.Max(44f, (label ?? "").Length * 7.2f + 14f);

    public static void PaintRow(AvFrame frame, Image rail, AvState state, string interaction)
    {
        AvStyle r = AvStyleHost.FuiStyle("row " + AvStates.Class(state), interaction);
        WmcDraw.PaintRow(frame, r);
        if (rail != null) rail.color = AvStyleHost.Resolve(r.Rail, AvTheme.RailInfo);
    }

    public static AvControl Chevron(RectTransform parent, Action click, bool left, string help) =>
        Make(parent, new AvControl.Spec("", click, AvButtonStyle.Quiet, left ? AvIcon.ChevronLeft : AvIcon.ChevronRight), help);

    public static AvControl Make(RectTransform parent, AvControl.Spec spec, string help)
    {
        AvControl c = AvControl.Make(parent, spec);
        if (help != null) c.Help = help;
        return c;
    }
}
