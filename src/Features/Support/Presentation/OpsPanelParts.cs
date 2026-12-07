using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation;

internal readonly struct OpsActionPresentation
{
    public readonly AvIcon Icon;
    public readonly string FrontEffect, CockpitEffect;
    public OpsActionPresentation(AvIcon icon, string frontEffect, string cockpitEffect) { Icon = icon; FrontEffect = frontEffect; CockpitEffect = cockpitEffect; }

    public static OpsActionPresentation For(WarOpsActionId id) => id switch
    {
        WarOpsActionId.Barrage => new OpsActionPresentation(AvIcon.Bomb, "FRONT: -18% zone strength & -45% regiment readiness", "COCKPIT: Fires 8-round artillery salvo on target zone"),
        WarOpsActionId.PrecisionStrike => new OpsActionPresentation(AvIcon.Target, "FRONT: -35% air defense & strikes enemy SAM/OPS site", "COCKPIT: Guided kinetic penetrator on priority target"),
        WarOpsActionId.SmokeEmp => new OpsActionPresentation(AvIcon.Cloud, "FRONT: Freezes enemy regiment readiness for 30s", "COCKPIT: Airburst EMP & radar/optical smoke screen"),
        WarOpsActionId.ReconPass => new OpsActionPresentation(AvIcon.Satellite, "FRONT: +20% attack odds & reveals zone defense", "COCKPIT: Sweeps & reveals hostile units and SAMs"),
        WarOpsActionId.MoverTracking => new OpsActionPresentation(AvIcon.ChartLine, "FRONT: +20% strike accuracy on target zone", "COCKPIT: Continuous GMTI ground convoy tracking"),
        WarOpsActionId.AsatLaunch => new OpsActionPresentation(AvIcon.Rocket, "FRONT: Denies hostile space recon for 45s on hit", "COCKPIT: Launches interceptable ASAT rocket (20s ascent)"),
        WarOpsActionId.JamRadar => new OpsActionPresentation(AvIcon.Radar2, "FRONT: -45% enemy air defense rating in zone", "COCKPIT: +4s enemy radar lock delay & -45% range"),
        WarOpsActionId.AdNetDown => new OpsActionPresentation(AvIcon.ShieldLock, "FRONT: Drops hostile zone air defense by 80%", "COCKPIT: Blocks enemy SAM & AAA launches in zone"),
        WarOpsActionId.CommsBlackout => new OpsActionPresentation(AvIcon.Unlink, "FRONT: Cuts hostile regiment readiness by 75%", "COCKPIT: Severs hostile C2 & datalink track sharing"),
        WarOpsActionId.Lase => new OpsActionPresentation(AvIcon.Designator, "FRONT: +35% strike accuracy on target zone", "COCKPIT: Heli-inserts SOF laser designator on target"),
        WarOpsActionId.Sabotage => new OpsActionPresentation(AvIcon.Flame, "FRONT: Cuts zone supply by 55% & hits enemy site", "COCKPIT: SOF raid inflicts heavy blast damage on site"),
        WarOpsActionId.WatchPost => new OpsActionPresentation(AvIcon.Eye, "FRONT: Early warning & recon watch over zone (90s)", "COCKPIT: Live ground contact spotting near LZ"),
        _ => new OpsActionPresentation(AvIcon.CallDown, "FRONT: Tactical support effect", "COCKPIT: Field support action"),
    };
}

internal static class OpsUiHelper
{
    public static AvGaugeGraphic MakeBar(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<AvGaugeGraphic>();
        g.Shape = AvGaugeShape.Bar;
        g.raycastTarget = false;
        return g;
    }

    public static void PaintBar(AvGaugeGraphic g, Color ink, bool muted = false)
    {
        Color track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        Color fill = muted ? AvInk.Muted : ink;
        if (g.Track == track && g.FillColor == fill && g.FillEnd == fill) return;
        g.Track = track;
        g.FillColor = g.FillEnd = fill;
        g.SetVerticesDirty();
    }

    public static void SetBracket(AvFrame frame, float bracket, Color color)
    {
        if (frame.Bracket == bracket && frame.BracketColor == color) return;
        frame.Bracket = bracket;
        frame.BracketColor = color;
        frame.SetVerticesDirty();
    }
}

internal sealed class OpsTopDeck : AvPart
{
    private const float KpiH = 40f, GapH = 4f, DockH = 82f, PadX = 8f;
    private readonly AvStatRow kpiRow;
    private readonly AvFrame dockFrame;
    private readonly Image dockRail, dockRule;
    private readonly TMP_Text dockIcon, dockTitle, dockSiteStatus;
    private readonly AvControl dockSiteBtn;
    private readonly FiresDockTile[] firesTiles = new FiresDockTile[3];
    private AvState dockState = AvState.Info;

    public OpsTopDeck(RectTransform parent, Action onSiteClick, Action<int> onFiresTileClick)
    {
        Rect = AvLay.Child(parent, "OpsTopDeck");
        kpiRow = new AvStatRow(Rect, "POOL", "GAIN RATE", "ACTIVE OPS") { CellHeight = KpiH };
        kpiRow.SetHelp(0, "War OPS pool balance used to launch support operations and priority rebuilds.");
        kpiRow.SetHelp(1, "Pool gain rate per minute and live friendly OPS site count.");
        kpiRow.SetHelp(2, "Currently active OPS missions across all domains.");

        dockFrame = AvFrame.Add(Rect, "FireSupportFrame", AvChamfer.Diagonal(6f));
        dockFrame.Bracket = 5f;
        dockRail = AvLay.Solid(Rect, "FireSupportRail", Color.clear);
        dockRule = AvLay.Solid(Rect, "FireSupportRule", Color.clear);
        dockIcon = AvIcons.Make(Rect, AvIcon.Target, AvGridTokens.IconInline, AvInk.Ink);
        dockTitle = AvText.Make(Rect, "FireSupportTitle", AvTextRole.Head, "FIRE SUPPORT", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(dockTitle, false);
        dockSiteStatus = AvText.Make(Rect, "FireSupportSite", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight);
        AvText.Fit(dockSiteStatus, false);
        dockSiteBtn = AvControl.Make(Rect, new AvControl.Spec("FOCUS", onSiteClick, AvButtonStyle.Quiet));
        dockSiteBtn.SingleLine();

        for (int i = 0; i < firesTiles.Length; i++) firesTiles[i] = new FiresDockTile(Rect, i, onFiresTileClick);
        Restyle();
    }

    public void SetKpi(
        string poolVal, string poolUnit, float poolFill, AvState poolState,
        string rateVal, string rateUnit, float rateFill, AvState rateState,
        string activeVal, string activeUnit, float activeFill, AvState activeState)
    {
        kpiRow.Set(0, poolVal, poolUnit, poolState, poolFill);
        kpiRow.Set(1, rateVal, rateUnit, rateState, rateFill);
        kpiRow.Set(2, activeVal, activeUnit, activeState, activeFill);
    }

    public void SetFiresSite(
        string siteText, AvState state, string btnLabel, AvButtonStyle btnStyle,
        bool btnEnabled, bool btnLatched, string btnHelp)
    {
        AvText.Set(dockSiteStatus, siteText);
        dockSiteBtn.Label = btnLabel;
        dockSiteBtn.SetStyle(btnStyle);
        dockSiteBtn.Interactable = btnEnabled;
        dockSiteBtn.Latched = btnLatched;
        dockSiteBtn.Help = btnHelp;
        if (dockState != state) { dockState = state; RestyleDockChrome(); }
    }

    public void SetFiresTile(
        int index, string label, string costMeta, string statusText, float fill01,
        AvState tileState, bool interactable, bool armed, string help)
    {
        if ((uint)index < (uint)firesTiles.Length)
            firesTiles[index].Bind(label, costMeta, statusText, fill01, tileState, interactable, armed, help);
    }

    public override float Measure(float width) => KpiH + GapH + DockH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        kpiRow.Place(new AvSlot(0f, 0f, s.W, KpiH));
        float dy = KpiH + GapH;
        AvLay.Place(dockFrame.rectTransform, 0f, dy, s.W, DockH);
        AvLay.Place(dockRail.rectTransform, 0f, dy + 2f, 2f, DockH - 4f);
        AvLay.Place(dockIcon.rectTransform, PadX, dy + 6f, 14f, 14f);

        const float btnW = 78f, titleW = 108f;
        AvLay.Place(dockTitle.rectTransform, PadX + 18f, dy + 3f, titleW, 20f);
        float statusX = PadX + 18f + titleW + 6f;
        AvLay.Place(dockSiteStatus.rectTransform, statusX, dy + 3f, Mathf.Max(60f, s.W - statusX - btnW - PadX - 8f), 20f);
        AvLay.Place(dockSiteBtn.Rect, s.W - btnW - PadX, dy + 3f, btnW, 21f);
        AvLay.Place(dockRule.rectTransform, PadX, dy + 26f, Mathf.Max(0f, s.W - 2f * PadX), 1f);

        float innerW = Mathf.Max(0f, s.W - 2f * PadX);
        float tileW = AvFlowMath.ColumnWidth(innerW, firesTiles.Length, 5f);
        for (int i = 0; i < firesTiles.Length; i++)
            firesTiles[i].Place(new AvSlot(PadX + i * (tileW + 5f), dy + 30f, tileW, DockH - 35f));
    }

    public override void Restyle()
    {
        kpiRow.Restyle();
        RestyleDockChrome();
        dockSiteBtn.Restyle();
        for (int i = 0; i < firesTiles.Length; i++) firesTiles[i].Restyle();
    }

    private void RestyleDockChrome()
    {
        dockFrame.PaintCard("card", AvTheme.Surface, AvTheme.Hairline);
        OpsUiHelper.SetBracket(dockFrame, 5f, AvStyleHost.FuiFill("card-bracket", AvTheme.Frame));
        Color ink = AvInk.State(dockState);
        dockRail.color = ink;
        dockIcon.color = AvStyleHost.FuiInk("section-icon", AvTheme.RailInfo);
        dockTitle.color = AvInk.Ink;
        dockSiteStatus.color = dockState == AvState.Danger ? ink : AvInk.Dim;
        dockRule.color = AvStyleHost.FuiBorder("section", AvTheme.Hairline);
    }

    private sealed class FiresDockTile : AvPart
    {
        private readonly int slotIndex;
        private readonly Action<int> onTileClick;
        private readonly AvFrame frame;
        private readonly Image rail;
        private readonly TMP_Text label, meta, status;
        private readonly AvGaugeGraphic gauge;
        private readonly AvHit hit;
        private readonly AvHelpTip helpTip;
        private AvState state = AvState.Info;
        private bool hover, pressed, interactable = true, armed;

        public FiresDockTile(RectTransform parent, int slotIndex, Action<int> onTileClick)
        {
            this.slotIndex = slotIndex;
            this.onTileClick = onTileClick;
            Rect = AvLay.Child(parent, "FiresDockTile");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
            frame.raycastTarget = true;
            AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            label = AvText.Make(Rect, "Label", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);
            meta = AvText.Make(Rect, "Meta", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(meta, false);
            status = AvText.Make(Rect, "Status", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(status, false);
            gauge = OpsUiHelper.MakeBar(Rect, "Gauge");
            helpTip = AvHelpTip.Attach(frame.gameObject, string.Empty, label);
            hit = AvHit.On(frame);
            hit.Refuses = true;
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Press = p => { pressed = p; Restyle(); };
            hit.Click = _ => this.onTileClick?.Invoke(this.slotIndex);
            Restyle();
        }

        public void Bind(string actionLabel, string costMeta, string statusText, float fill01,
            AvState nextState, bool canClick, bool isArmed, string help)
        {
            AvText.Set(label, actionLabel);
            AvText.Set(meta, costMeta);
            AvText.Set(status, statusText);
            gauge.Value = Mathf.Clamp01(fill01);
            helpTip.Text = help;
            bool changed = state != nextState || interactable != canClick || armed != isArmed;
            state = nextState; interactable = canClick; armed = isArmed;
            hit.Interactable = canClick;
            if (changed) Restyle();
        }

        public override float Measure(float width) => 46f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(rail.rectTransform, 0f, 2f, 2f, s.H - 4f);
            float inner = Mathf.Max(20f, s.W - 12f), metaW = Mathf.Min(42f, inner * 0.38f);
            AvLay.Place(label.rectTransform, 6f, 3f, Mathf.Max(20f, inner - metaW - 2f), 17f);
            AvLay.Place(meta.rectTransform, 6f + inner - metaW, 3f, metaW, 17f);
            AvLay.Place(status.rectTransform, 6f, 21f, inner, 15f);
            AvLay.Place((RectTransform)gauge.transform, 6f, s.H - 6f, inner, 3f);
        }

        public override void Restyle()
        {
            string st = !interactable ? "disabled" : pressed ? "pressed" : armed ? "armed" : hover ? "hover" : null;
            AvStyle s = AvStyleHost.FuiStyle("control" + (armed ? " primary" : string.Empty), st);
            Color ink = AvInk.State(armed ? AvState.Caution : state);
            frame.Paint(AvStyleHost.Resolve(s.Background, AvTheme.SurfaceInert), armed ? ink : AvStyleHost.Resolve(s.Border, AvTheme.Hairline));
            OpsUiHelper.SetBracket(frame, armed ? 4f : 0f, ink);
            rail.color = !interactable ? AvInk.Muted : ink;
            label.color = !interactable ? AvInk.Muted : AvInk.Ink;
            meta.color = !interactable ? AvInk.Muted : (armed ? ink : AvInk.Dim);
            status.color = !interactable ? AvInk.Muted : (armed || state == AvState.Caution || state == AvState.Danger ? ink : AvInk.Dim);
            OpsUiHelper.PaintBar(gauge, ink, !interactable);
        }
    }
}

internal sealed class OpsTargetBar : AvPart
{
    private const float BarH = 40f, PadX = 8f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text key, meta, targetName;
    private readonly AvControl prevBtn, nextBtn, mapBtn, pingBtn;
    private AvState state = AvState.Ready;

    public OpsTargetBar(RectTransform parent, Action onPrev, Action onNext, Action onMapPick, Action onPing)
    {
        Rect = AvLay.Child(parent, "OpsTargetBar");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        key = AvText.Make(Rect, "Key", AvTextRole.Micro, "TARGET", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(key, false);
        meta = AvText.Make(Rect, "Meta", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        AvText.Fit(meta, false);
        targetName = AvText.Make(Rect, "Name", AvTextRole.Head, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(targetName, false);

        prevBtn = AvControl.Make(Rect, new AvControl.Spec(string.Empty, onPrev, AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        prevBtn.SingleLine(); prevBtn.Help = "Cycle to previous target zone.";
        nextBtn = AvControl.Make(Rect, new AvControl.Spec(string.Empty, onNext, AvButtonStyle.Quiet, AvIcon.ChevronRight));
        nextBtn.SingleLine(); nextBtn.Help = "Cycle to next target zone.";
        mapBtn = AvControl.Make(Rect, new AvControl.Spec("MAP", onMapPick, AvButtonStyle.Default, AvIcon.MapPin));
        mapBtn.SingleLine(); mapBtn.Help = "Pick target zone directly by clicking on the tactical map.";
        pingBtn = AvControl.Make(Rect, new AvControl.Spec("PING", onPing, AvButtonStyle.Quiet, AvIcon.Focus2));
        pingBtn.SingleLine(); pingBtn.Help = "Focus the tactical map on the selected target zone.";
        Restyle();
    }

    public void Bind(string nameText, string metaText, AvState nextState, bool canCycle, bool mapPickActive, bool canPing)
    {
        AvText.Set(targetName, nameText);
        AvText.Set(meta, metaText);
        prevBtn.Interactable = canCycle;
        nextBtn.Interactable = canCycle;
        mapBtn.Latched = mapPickActive;
        mapBtn.Armed = mapPickActive;
        pingBtn.Interactable = canPing;
        if (state != nextState) { state = nextState; Restyle(); }
    }

    public override float Measure(float width) => BarH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(rail.rectTransform, 0f, 2f, 2f, s.H - 4f);
        const float navW = 28f, mapW = 58f, pingW = 60f, gap = 3f;
        float rightW = navW * 2f + mapW + pingW + gap * 3f, textX = PadX + 2f;
        float textW = Mathf.Max(80f, s.W - textX - rightW - PadX - 6f);
        AvLay.Place(key.rectTransform, textX, 3f, 56f, 15f);
        AvLay.Place(meta.rectTransform, textX + 58f, 3f, Mathf.Max(40f, textW - 58f), 15f);
        AvLay.Place(targetName.rectTransform, textX, 18f, textW, 19f);

        float x = s.W - PadX - rightW, by = (s.H - 26f) * 0.5f;
        AvLay.Place(prevBtn.Rect, x, by, navW, 26f); x += navW + gap;
        AvLay.Place(nextBtn.Rect, x, by, navW, 26f); x += navW + gap;
        AvLay.Place(mapBtn.Rect, x, by, mapW, 26f); x += mapW + gap;
        AvLay.Place(pingBtn.Rect, x, by, pingW, 26f);
    }

    public override void Restyle()
    {
        AvStyle st = AvStyleHost.FuiStyle("row " + AvStates.Class(state));
        frame.Paint(AvStyleHost.Resolve(st.Background, AvTheme.SurfaceInert), AvStyleHost.FuiBorder("section", AvTheme.Hairline));
        Color ink = AvInk.State(state);
        rail.color = ink;
        key.color = AvStyleHost.FuiInk("metric-key", AvTheme.RailInfo);
        meta.color = state == AvState.Caution || state == AvState.Danger ? ink : AvInk.Dim;
        targetName.color = AvInk.Ink;
        prevBtn.Restyle(); nextBtn.Restyle(); mapBtn.Restyle(); pingBtn.Restyle();
    }
}

internal sealed class OpsDomainSiteCard : AvPart
{
    private const float CardH = 64f, PadX = 8f;
    private readonly int slotId;
    private readonly Action<int> onFocus, onButton;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text icon, title, status, zoneText;
    private readonly AvGaugeGraphic healthBar;
    private readonly AvControl actionBtn;
    private readonly AvHit hit;
    private AvState state = AvState.Info;
    private bool hover;

    public OpsDomainSiteCard(RectTransform parent, int slotId, Action<int> onFocus, Action<int> onButton)
    {
        this.slotId = slotId;
        this.onFocus = onFocus;
        this.onButton = onButton;
        Rect = AvLay.Child(parent, "OpsDomainSiteCard");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.Satellite, AvGridTokens.IconInline, AvInk.Ink);
        title = AvText.Make(Rect, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);
        status = AvText.Make(Rect, "Status", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
        AvText.Fit(status, false);
        zoneText = AvText.Make(Rect, "Zone", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft, wrap: true);
        AvText.Fit(zoneText, true);
        zoneText.overflowMode = TextOverflowModes.Truncate;
        healthBar = OpsUiHelper.MakeBar(Rect, "HealthBar");
        hit = AvHit.On(frame);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = _ => this.onFocus?.Invoke(this.slotId);
        actionBtn = AvControl.Make(Rect, new AvControl.Spec("FOCUS", OnActionButtonClick, AvButtonStyle.Quiet));
        actionBtn.SingleLine();
        Restyle();
    }

    private void OnActionButtonClick() => onButton?.Invoke(slotId);

    public void Bind(AvIcon glyph, string siteTitle, string statusLabel, string zoneLabel,
        AvState nextState, float health01, string btnLabel, AvButtonStyle btnStyle, bool btnEnabled,
        bool btnLatched, string btnHelp)
    {
        AvIcons.Set(icon, glyph, AvGridTokens.IconInline);
        AvText.Set(title, siteTitle);
        AvText.Set(status, statusLabel);
        AvText.Set(zoneText, zoneLabel);
        healthBar.Value = Mathf.Clamp01(health01);
        actionBtn.Label = btnLabel; actionBtn.SetStyle(btnStyle);
        actionBtn.Interactable = btnEnabled; actionBtn.Latched = btnLatched; actionBtn.Help = btnHelp;
        if (state != nextState) { state = nextState; Restyle(); }
    }

    public override float Measure(float width) => CardH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(rail.rectTransform, 0f, 2f, 2f, s.H - 4f);
        AvLay.Place(icon.rectTransform, PadX, 6f, 14f, 14f);
        const float statW = 72f, btnW = 78f;
        float titleX = PadX + 18f;
        AvLay.Place(title.rectTransform, titleX, 4f, Mathf.Max(50f, s.W - titleX - statW - PadX - 4f), 18f);
        AvLay.Place(status.rectTransform, s.W - statW - PadX, 4f, statW, 18f);
        AvLay.Place(zoneText.rectTransform, PadX, 22f, Mathf.Max(50f, s.W - PadX - btnW - PadX - 6f), 31f);
        AvLay.Place(actionBtn.Rect, s.W - btnW - PadX, 26f, btnW, 24f);
        AvLay.Place((RectTransform)healthBar.transform, PadX, s.H - 6f, Mathf.Max(20f, s.W - 2f * PadX), 3f);
    }

    public override void Restyle()
    {
        AvStyle r = AvStyleHost.FuiStyle("row " + AvStates.Class(state), hover ? "hover" : null);
        frame.Paint(AvStyleHost.Resolve(r.Background, AvTheme.SurfaceInert),
            r.Border.HasValue ? AvStyleHost.Resolve(r.Border, Color.clear) : AvStyleHost.FuiBorder("section", AvTheme.Hairline));
        Color ink = AvInk.State(state);
        rail.color = ink; icon.color = ink;
        title.color = AvInk.Ink;
        status.color = state == AvState.Danger || state == AvState.Caution ? ink : AvInk.Ink;
        zoneText.color = AvInk.Dim;
        OpsUiHelper.PaintBar(healthBar, ink);
        actionBtn.Restyle();
    }
}

internal sealed class OpsActionCard : AvPart
{
    private const float MinCardH = 98f, PadX = 10f;
    private readonly int slotId;
    private readonly Action<int> onPrimary;
    private readonly AvFrame frame;
    private readonly Image rail, topRule, bottomRule;
    private readonly TMP_Text icon, title, costMeta, readinessTag, frontLine, cockpitLine, targetStatus;
    private readonly AvGaugeGraphic readinessBar;
    private readonly AvControl primaryBtn, cancelBtn;
    private AvState state = AvState.Info;
    private bool armed, affordable = true;

    public OpsActionCard(RectTransform parent, int slotId, Action<int> onPrimary, Action onCancel)
    {
        this.slotId = slotId;
        this.onPrimary = onPrimary;
        Rect = AvLay.Child(parent, "OpsActionCard");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(8f));
        frame.Bracket = 6f;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        topRule = AvLay.Solid(Rect, "TopRule", Color.clear);
        bottomRule = AvLay.Solid(Rect, "BottomRule", Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.Satellite, AvGridTokens.IconHead, AvInk.Ink);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);
        costMeta = AvText.Make(Rect, "CostMeta", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(costMeta, false);
        readinessTag = AvText.Make(Rect, "ReadinessTag", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight);
        AvText.Fit(readinessTag, false);
        frontLine = AvText.Make(Rect, "FrontEffect", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, wrap: true);
        cockpitLine = AvText.Make(Rect, "CockpitEffect", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, wrap: true);
        targetStatus = AvText.Make(Rect, "TargetStatus", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(targetStatus, false);
        readinessBar = OpsUiHelper.MakeBar(Rect, "ReadinessBar");

        primaryBtn = AvControl.Make(Rect, new AvControl.Spec("ARM", OnPrimaryClick, AvButtonStyle.Primary));
        primaryBtn.SingleLine();
        cancelBtn = AvControl.Make(Rect, new AvControl.Spec("CANCEL", onCancel, AvButtonStyle.Quiet));
        cancelBtn.SingleLine();
        cancelBtn.Help = "Cancel armed operation.";
        AvBind.Active(cancelBtn, false);
        Restyle();
    }

    private void OnPrimaryClick() => onPrimary?.Invoke(slotId);

    public void Bind(AvIcon glyph, string actionName, string costTimingText, string readinessText,
        string frontEffectText, string cockpitEffectText, string targetStatusText, float readiness01,
        AvState nextState, bool canAfford, bool isArmed, string ctaLabel, AvButtonStyle ctaStyle,
        bool ctaInteractable, string ctaHelp)
    {
        AvIcons.Set(icon, glyph, AvGridTokens.IconHead);
        AvText.Set(title, actionName);
        AvText.Set(costMeta, costTimingText);
        AvText.Set(readinessTag, readinessText);
        bool textChanged = AvText.Set(frontLine, frontEffectText) | AvText.Set(cockpitLine, cockpitEffectText);
        AvText.Set(targetStatus, targetStatusText);
        readinessBar.Value = Mathf.Clamp01(readiness01);

        primaryBtn.Label = ctaLabel; primaryBtn.SetStyle(ctaStyle);
        primaryBtn.Interactable = ctaInteractable; primaryBtn.Armed = isArmed; primaryBtn.Help = ctaHelp;
        AvBind.Active(cancelBtn, isArmed);

        bool lookChanged = state != nextState || armed != isArmed || affordable != canAfford;
        state = nextState; armed = isArmed; affordable = canAfford;
        if (lookChanged) Restyle();
        if (textChanged) Changed();
    }

    public override float Measure(float width)
    {
        float innerW = Mathf.Max(120f, width - 2f * PadX);
        return Mathf.Max(MinCardH, 76f + AvText.Height(frontLine, innerW) + 3f + AvText.Height(cockpitLine, innerW));
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        AvLay.Place(icon.rectTransform, PadX, 7f, 16f, 16f);
        const float titleW = 128f, tagW = 104f;
        float metaX = PadX + 20f + titleW + 6f;
        AvLay.Place(title.rectTransform, PadX + 20f, 5f, titleW, 20f);
        AvLay.Place(costMeta.rectTransform, metaX, 5f, Mathf.Max(80f, s.W - metaX - tagW - PadX - 6f), 20f);
        AvLay.Place(readinessTag.rectTransform, s.W - tagW - PadX, 5f, tagW, 20f);
        AvLay.Place(topRule.rectTransform, PadX, 28f, Mathf.Max(0f, s.W - 2f * PadX), 1f);

        float innerW = Mathf.Max(120f, s.W - 2f * PadX);
        float fh = AvText.Height(frontLine, innerW), ch = AvText.Height(cockpitLine, innerW);
        float startY = 30f + Mathf.Max(3f, (s.H - 68f - (fh + 4f + ch)) * 0.5f);
        AvLay.Place(frontLine.rectTransform, PadX, startY, innerW, fh);
        AvLay.Place(cockpitLine.rectTransform, PadX, startY + fh + 4f, innerW, ch);
        AvLay.Place(bottomRule.rectTransform, PadX, s.H - 38f, Mathf.Max(0f, s.W - 2f * PadX), 1f);

        float ctaW = armed ? 92f : 114f, cancelW = armed ? 64f : 0f;
        float rightTotal = ctaW + (armed ? cancelW + 4f : 0f);
        float leftW = Mathf.Max(80f, s.W - 2f * PadX - rightTotal - 8f), footerY = s.H - 33f;
        AvLay.Place(targetStatus.rectTransform, PadX, footerY, leftW, 16f);
        AvLay.Place((RectTransform)readinessBar.transform, PadX, s.H - 11f, leftW, 4f);

        float btnX = s.W - PadX - rightTotal;
        if (armed) { AvLay.Place(cancelBtn.Rect, btnX, footerY, cancelW, 26f); btnX += cancelW + 4f; }
        AvLay.Place(primaryBtn.Rect, btnX, footerY, ctaW, 26f);
    }

    public override void Restyle()
    {
        Color ink = AvInk.State(armed ? AvState.Caution : state);
        if (armed)
            frame.Paint(AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised), ink);
        else
            frame.PaintCard("card", AvTheme.Surface, AvTheme.Hairline);
        OpsUiHelper.SetBracket(frame, 6f, armed ? ink : AvStyleHost.FuiFill("card-bracket", AvTheme.Frame));
        rail.color = ink;
        topRule.color = bottomRule.color = AvStyleHost.FuiBorder("section", AvTheme.Hairline);
        icon.color = ink;
        title.color = AvInk.Ink;
        costMeta.color = affordable ? AvInk.Ink : AvInk.State(AvState.Caution);
        readinessTag.color = state == AvState.Ready || state == AvState.Caution || state == AvState.Danger ? ink : AvInk.Dim;
        frontLine.color = AvInk.Ink;
        cockpitLine.color = AvInk.Dim;
        targetStatus.color = state == AvState.Caution || state == AvState.Danger ? ink : AvInk.Dim;
        OpsUiHelper.PaintBar(readinessBar, ink);
        primaryBtn.Restyle();
        cancelBtn.Restyle();
    }
}
