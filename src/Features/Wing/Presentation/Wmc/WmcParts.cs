using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

internal interface IWmcPage
{
    void Build(AvFlow flow, AvTicker ticker, int pageIndex);
    void Refresh(WmcContext c);
    string Hint { get; }
    string Alert { get; }
    void Shown(WmcContext c);
}

internal static class WmcState
{
    public const float RowH = 26f, RowGap = 2f, CtlH = 22f;
    private static readonly Vector3[] Corners = new Vector3[4];

    public static AvState Of(string cls) =>
        cls == "danger" ? AvState.Danger : cls == "warn" || cls == "armed" || cls == "caution" ? AvState.Caution
        : cls == "live" || cls == "ready" ? AvState.Ready : cls == "info" ? AvState.Info : AvState.Inert;

    public static Color Color(string cls) =>
        cls == "live" || cls == "ready" ? AvInk.State(AvState.Ready)
        : cls == "caution" || cls == "armed" || cls == "warn" ? AvInk.State(AvState.Caution)
        : cls == "danger" ? AvInk.State(AvState.Danger)
        : cls == "info" ? AvInk.State(AvState.Info) : AvStyleHost.FuiColor("hairline", AvTheme.RailInert);

    public static Color Level(string level) =>
        level == "ok" ? Color("ready") : level == "bad" ? Color("danger") : level == "warn" ? Color("caution")
        : level == "info" ? Color("info") : level == "inert" ? AvInk.Dim : Color(level);

    public static float ChipW(string label) => Mathf.Max(44f, (label ?? "").Length * 7.2f + 14f);

    public static TextMeshProUGUI Text(RectTransform parent, string name, AvTextRole role,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, string text = "")
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    public static void PaintRow(AvFrame frame, Image rail, AvState state, string interaction)
    {
        AvStyle r = AvStyleHost.FuiStyle("row " + AvStates.Class(state), interaction);
        frame.Paint(AvStyleHost.Resolve(r.Background, AvTheme.SurfaceInert), r.Border.HasValue ? AvStyleHost.Resolve(r.Border, UnityEngine.Color.clear) : UnityEngine.Color.clear);
        if (rail != null) AvBind.Color(rail, AvStyleHost.Resolve(r.Rail, AvTheme.RailInfo));
    }

    public static AvControl Chevron(RectTransform parent, Action click, bool left, string help)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec("", click, AvButtonStyle.Quiet, left ? AvIcon.ChevronLeft : AvIcon.ChevronRight));
        if (help != null) c.Help = help;
        return c;
    }

    public static Rect RectIn(RectTransform root, RectTransform target)
    {
        target.GetWorldCorners(Corners);
        Vector3 tl = root.InverseTransformPoint(Corners[1]);
        Rect r = root.rect;
        return new Rect(tl.x - r.xMin, tl.y - r.yMax, target.rect.width, target.rect.height);
    }
}

internal sealed class WmcSubPages : AvPart
{
    private readonly AvFlow outer;
    private readonly AvFlow[] flows;
    private readonly RectTransform[] rects;
    private int current = -1;
    private AvControl[] tabs;

    public WmcSubPages(AvFlow outerFlow, int count)
    {
        outer = outerFlow; Rect = AvLay.Child(outerFlow.Content, "SubPages");
        flows = new AvFlow[count]; rects = new RectTransform[count];
        for (int i = 0; i < count; i++)
        {
            rects[i] = AvLay.Child(Rect, "Sub" + i);
            flows[i] = new AvFlow(rects[i], outerFlow.Ticker, outerFlow.Width) { Host = this };
            rects[i].gameObject.SetActive(false);
        }
    }

    public static AvControl[] Tabs(AvFlow flow, string[] labels, AvIcon[] icons, Action<int> show)
    {
        var specs = new AvControl.Spec[labels.Length];
        for (int i = 0; i < specs.Length; i++) { int k = i; specs[i] = new AvControl.Spec(labels[i], () => show(k), AvButtonStyle.Quiet, icons[i]); }
        AvControl[] controls = flow.Buttons(specs).Controls;
        foreach (AvControl control in controls) { control.SingleLine(); control.Cue = AvUiCue.Navigate; }
        return controls;
    }

    public static WmcSubPages AddTabbed(AvFlow flow, string[] labels, AvIcon[] icons)
    {
        var pages = new WmcSubPages(flow, labels.Length);
        pages.tabs = Tabs(flow, labels, icons, pages.Show);
        flow.Add(pages); pages.Show(0);
        return pages;
    }

    public int Current => current;
    public AvFlow Flow(int i) => flows[i];

    public void Show(int i)
    {
        if (i < 0 || i >= flows.Length || i == current) return;
        bool switching = current >= 0;
        if (switching) { WmcNameField.BlurAny(); AvPopup.CloseAny(); }
        current = i;
        for (int k = 0; k < rects.Length; k++) { AvBind.Active(rects[k], k == i); if (tabs != null) tabs[k].Latched = k == i; }
        if (switching && outer.Content.gameObject.activeInHierarchy) outer.Relayout(); else outer.RequestRelayout();
    }

    public override float Measure(float width)
    {
        if (current < 0) return 0f;
        flows[current].EnsureLayout(width + 2f * AvGridTokens.Pad);
        return Mathf.Max(0f, flows[current].ContentHeight - 2f * AvGridTokens.Pad);
    }

    public override void Place(AvSlot slot)
    {
        float h = slot.H + 2f * AvGridTokens.Pad, w = slot.W + 2f * AvGridTokens.Pad;
        AvLay.Place(Rect, slot.X - AvGridTokens.Pad, slot.Y - AvGridTokens.Pad, w, h);
        if (current >= 0) AvLay.Place(rects[current], 0f, 0f, w, h);
    }
}

internal sealed class WmcLabeledButtons : AvPart
{
    private const float KeyW = WmcCommandCard.Gutter, BtnH = 26f, IconSize = 12f;
    private readonly TMP_Text key, keyIcon;
    private readonly AvControl[] controls;

    public WmcLabeledButtons(RectTransform parent, string keyText, AvState railState, AvControl.Spec[] specs, AvIcon icon = AvIcon.None)
    {
        Rect = AvLay.Child(parent, "Buttons " + keyText);
        if (icon != AvIcon.None) keyIcon = AvIcons.Make(Rect, icon, IconSize, Color.white);
        key = WmcState.Text(Rect, "Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, keyText);
        controls = new AvControl[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            controls[i] = AvControl.Make(Rect, specs[i]);
            controls[i].SingleLine();
            controls[i].Bracket = 0f;
            controls[i].SetRadius(0f);
        }
        Restyle();
    }

    public AvControl[] Controls => controls;

    public override float Measure(float width) => BtnH;

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        float gap = AvGridTokens.Gap, w = AvFlowMath.ColumnWidth(slot.W - KeyW, controls.Length, gap);
        if (keyIcon != null)
        {
            AvBind.Place(keyIcon.rectTransform, 0f, (slot.H - IconSize) * 0.5f, IconSize, IconSize);
            AvBind.Place(key.rectTransform, IconSize + 3f, 0f, KeyW - IconSize - 7f, slot.H);
        }
        else AvBind.Place(key.rectTransform, 0f, 0f, KeyW - 4f, slot.H);
        for (int i = 0; i < controls.Length; i++) AvBind.Place(controls[i].Rect, KeyW + i * (w + gap), 0f, w, slot.H);
    }

    public override void Restyle()
    {
        if (keyIcon != null) AvBind.Color(keyIcon, AvInk.Dim);
        AvBind.Color(key, AvInk.Muted);
        foreach (AvControl c in controls) c.Restyle();
    }
}

internal static class WmcPopup
{
    public static Rect Area(RectTransform content, RectTransform anchor, int entries, float width = 0f)
    {
        Rect r = WmcState.RectIn(content, anchor);
        float popupH = BezelLayout.PopupHeight(entries);
        var viewport = content.parent as RectTransform;
        float view = viewport != null ? viewport.rect.height : content.rect.height, scrolled = Mathf.Max(0f, content.anchoredPosition.y);
        float depth = BezelLayout.PopupPlace(-r.y - scrolled, r.height, popupH, view, 0f, out _) + scrolled;
        return new Rect(r.x, -depth, width > 0f ? width : r.width, popupH);
    }
}

internal sealed class WmcNameField : AvPart
{
    private const float ButtonW = 92f;
    private static WmcNameField focusedField;
    private readonly TMP_Text key;
    private readonly AvField inner;
    private readonly TMP_InputField input;
    private readonly Action<string, string> commit;
    private readonly float height, keyWidth;
    private string idAtFocus, shown;
    private bool focused, blurPending, committing;

    public static bool Typing => focusedField != null || Time.frameCount <= MapTool.TypingUntilFrame;

    public WmcNameField(RectTransform parent, string keyText, int limit, Action<string, string> onCommit, string tip,
        string placeholder = "NAME", bool multiline = false, float height = AvGridTokens.Row, float keyWidth = 56f,
        AvControl.Spec? button = null)
    {
        commit = onCommit; this.height = height; this.keyWidth = keyWidth;
        Rect = AvLay.Child(parent, "NameField " + (keyText ?? placeholder));
        if (keyText != null) key = WmcState.Text(Rect, "Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, keyText);
        inner = new AvField(Rect, placeholder, limit, null);
        input = inner.Rect.GetComponent<TMP_InputField>();
        input.richText = false; input.restoreOriginalTextOnEscape = true;
        if (multiline)
        {
            input.lineType = TMP_InputField.LineType.MultiLineNewline;
            foreach (TMP_Text t in inner.Rect.GetComponentsInChildren<TMP_Text>(true)) { t.enableWordWrapping = true; t.alignment = TextAlignmentOptions.TopLeft; }
        }
        input.onEndEdit.AddListener(OnEndEdit);
        input.onSelect.AddListener(_ => OnFocus());
        input.onDeselect.AddListener(_ => OnBlur());
        AvHelpTip.Attach(inner.Rect.gameObject, tip);
        inner.Rect.gameObject.AddComponent<BlurOnDisable>().Owner = this;
        if (button.HasValue) Button = AvControl.Make(Rect, button.Value);
        Restyle();
    }

    public AvControl Button { get; }
    public string EditingId { get; set; }
    public bool Dirty => focused && input != null && input.text != shown;
    public string Text => input != null ? input.text : "";
    public override float Measure(float width) => height;

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        float x = key != null ? keyWidth : 0f, right = Button != null ? ButtonW + AvGridTokens.Gap : 0f;
        if (key != null) AvBind.Place(key.rectTransform, 0f, 0f, keyWidth - 6f, slot.H);
        inner.Place(new AvSlot(x, 0f, slot.W - x - right, slot.H));
        if (Button != null) AvBind.Place(Button.Rect, slot.W - ButtonW, 0f, ButtonW, AvGridTokens.Row);
    }

    public override void Restyle() { if (key != null) AvBind.Color(key, AvStyleHost.FuiInk("row-sub", AvTheme.Dim)); inner.Restyle(); if (Button != null) Button.Restyle(); }

    public void SetText(string text) { if ((focused && !committing) || input == null) return; shown = text ?? ""; if (input.text != shown) input.SetTextWithoutNotify(shown); }
    public void SetInteractable(bool on) { if (input == null || input.interactable == on) return; if (!on) Blur(); input.interactable = on; }

    private void OnFocus() { blurPending = false; focused = true; idAtFocus = EditingId; focusedField = this; PauseKeyHold.Set(KeyHold.Field, true); }

    private void OnEndEdit(string text)
    {
        if (idAtFocus != null) { committing = true; try { commit?.Invoke(idAtFocus, text); } finally { committing = false; } }
        blurPending = true;
    }

    private void OnBlur()
    {
        blurPending = false; focused = false;
        if (ReferenceEquals(focusedField, this)) focusedField = null;
        MapTool.TypingUntilFrame = Time.frameCount + 1;
        PauseKeyHold.Set(KeyHold.Field, false);
    }

    public void Blur()
    {
        blurPending = false;
        EventSystem es = EventSystem.current;
        if (input != null && es != null && es.currentSelectedGameObject == input.gameObject) es.SetSelectedGameObject(null);
        if (!focused) return;
        focused = false; if (ReferenceEquals(focusedField, this)) focusedField = null;
        PauseKeyHold.Set(KeyHold.Field, false, now: true);
    }

    public static void BlurAny() { focusedField?.Blur(); if (focusedField == null) PauseKeyHold.Set(KeyHold.Field, false, now: true); }
    public static void TickAll() { if (focusedField != null && focusedField.blurPending) focusedField.Blur(); PauseKeyHold.Tick(); }
    private sealed class BlurOnDisable : MonoBehaviour { public WmcNameField Owner; internal void OnDisable() => Owner?.Blur(); }
}

internal sealed class WmcStripBlock : AvPart
{
    private sealed class Strip
    {
        public RectTransform Root;
        public AvFrame Frame;
        public Image Rail;
        public AvGaugeGraphic Gauge;
        public TMP_Text Icon, Tag, Main, Sub, Num;
        public string TagFull, MainFull, SubFull, NumFull;
        public AvControl[] Buttons;
        public AvState State = AvState.Info, TagState = AvState.Info, NumState = AvState.Info;
        public float Bar = -1f;
        public bool Shown, HasIcon;
    }

    private readonly Strip[] strips;
    private readonly float[] buttonW;
    private readonly AvControl pagerPrev, pagerNext;
    private readonly TMP_Text pagerRange;
    private float width;
    private bool paged;

    public WmcStripBlock(RectTransform parent, string name, int rowCount, Action<int> turn, Action<int, int> onButton, params AvControl.Spec[] buttonSpecs)
    {
        Rect = AvLay.Child(parent, name);
        if (turn != null)
        {
            pagerPrev = WmcState.Chevron(Rect, () => turn(-1), true, "Previous page");
            pagerNext = WmcState.Chevron(Rect, () => turn(1), false, "Next page");
            pagerRange = WmcState.Text(Rect, "Range", AvTextRole.DataSmall, TextAlignmentOptions.Center);
            pagerPrev.gameObject.SetActive(false); pagerNext.gameObject.SetActive(false);
        }
        strips = new Strip[rowCount]; buttonW = new float[buttonSpecs.Length];
        for (int k = 0; k < buttonSpecs.Length; k++) buttonW[k] = Mathf.Max(56f, WmcState.ChipW(buttonSpecs[k].Label));
        for (int i = 0; i < rowCount; i++)
        {
            var s = new Strip { Root = AvLay.Child(Rect, "Strip" + i) };
            s.Frame = AvFrame.Add(s.Root, "Frame", default); s.Frame.Radius = 0f; s.Frame.Stroke = 0f; AvLay.Fill(s.Frame.rectTransform);
            s.Rail = AvLay.Solid(s.Root, "Rail", Color.clear);
            s.Gauge = SqdTone.MakeSegments(s.Root, "Bar", 10, 1.5f);
            s.Icon = AvIcons.Make(s.Root, AvIcon.None, 12f, Color.white);
            s.Icon.gameObject.SetActive(false);
            s.Tag = WmcState.Text(s.Root, "Tag", AvTextRole.Micro); s.Main = WmcState.Text(s.Root, "Main", AvTextRole.Label);
            s.Sub = WmcState.Text(s.Root, "Sub", AvTextRole.ProseSmall); s.Num = WmcState.Text(s.Root, "Num", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            s.Buttons = new AvControl[buttonSpecs.Length];
            for (int k = 0; k < buttonSpecs.Length; k++)
            {
                int row = i, button = k; AvControl.Spec b = buttonSpecs[k];
                s.Buttons[k] = AvControl.Make(s.Root, new AvControl.Spec(b.Label, () => onButton?.Invoke(row, button), b.Style, b.Icon, b.IconRight));
            }
            s.Root.gameObject.SetActive(false); strips[i] = s;
        }
        Restyle();
    }

    public int Capacity => strips.Length;
    public AvControl Button(int row, int k) => strips[row].Buttons[k];

    public void SetPaging(int page, int pages, string range)
    {
        if (pagerPrev == null) return;
        bool on = pages > 1;
        AvBind.Active(pagerPrev, on); AvBind.Active(pagerNext, on); AvBind.Active(pagerRange, on);
        pagerPrev.Interactable = page > 0; pagerNext.Interactable = page < pages - 1;
        AvBind.Text(pagerRange, range);
        if (on != paged) { paged = on; Changed(); }
    }

    public int ShownCount { get { int n = 0; foreach (Strip s in strips) if (s.Shown) n++; return n; } }

    public void SetIcon(int i, AvIcon icon)
    {
        if (i < 0 || i >= strips.Length) return;
        Strip s = strips[i];
        bool has = icon != AvIcon.None;
        s.HasIcon = has;
        if (has) AvIcons.Set(s.Icon, icon, 12f);
        AvBind.Active(s.Icon, has);
    }

    public void Set(int i, string tag, AvState tagState, string main, string sub, float bar, string number, AvState numState, AvState state)
    {
        Strip s = strips[i];
        if (!s.Shown) { s.Shown = true; AvBind.Active(s.Root, true); }
        s.TagFull = tag; s.TagState = tagState; s.MainFull = main; s.SubFull = sub;
        s.NumFull = number; s.NumState = numState; s.Bar = bar; s.State = state;
        Fit(s); Paint(s); Changed();
    }

    public void Hide(int i) { Strip s = strips[i]; if (!s.Shown) return; s.Shown = false; AvBind.Active(s.Root, false); Changed(); }

    public override float Measure(float w)
    { int n = ShownCount; return n == 0 ? 0f : n * (WmcState.RowH + WmcState.RowGap) - WmcState.RowGap + (paged ? WmcState.RowH + 4f : 0f); }

    public override void Place(AvSlot slot)
    {
        base.Place(slot); width = slot.W; int at = 0;
        foreach (Strip s in strips) { if (!s.Shown) continue; AvBind.Place(s.Root, 0f, at * (WmcState.RowH + WmcState.RowGap), slot.W, WmcState.RowH); at++; Fit(s); }
        if (paged)
        {
            float y = at * (WmcState.RowH + WmcState.RowGap) + 2f;
            AvBind.Place(pagerPrev.Rect, 0f, y, 60f, WmcState.RowH); AvBind.Place(pagerNext.Rect, slot.W - 60f, y, 60f, WmcState.RowH);
            AvBind.Place(pagerRange.rectTransform, 64f, y, slot.W - 128f, WmcState.RowH);
        }
    }

    private void Fit(Strip s)
    {
        float w = width > 0f ? width : 400f, h = WmcState.RowH;
        AvBind.Place(s.Rail.rectTransform, 0f, 0f, 2f, h);
        float x = 10f, right = w - 8f;
        for (int k = s.Buttons.Length - 1; k >= 0; k--)
        { AvBind.Place(s.Buttons[k].Rect, right - buttonW[k], (h - WmcState.CtlH) * 0.5f, buttonW[k], WmcState.CtlH); right -= buttonW[k] + 3f; }
        AvBind.Text(s.Num, s.NumFull);
        float nw = s.Num.text.Length == 0 ? 0f : Mathf.Clamp(AvText.Width(s.Num) + 4f, 20f, 90f);
        if (nw > 0f) { AvBind.Place(s.Num.rectTransform, right - nw, 0f, nw, h); right -= nw + 6f; }
        bool bar = s.Bar >= 0f; AvBind.Active(s.Gauge, bar);
        if (bar)
        {
            const float bw = 54f;
            AvBind.Place(s.Gauge.rectTransform, right - bw, (h - 5f) * 0.5f, bw, 5f);
            right -= bw + 6f;
        }
        if (s.HasIcon)
        {
            AvBind.Place(s.Icon.rectTransform, x, (h - 12f) * 0.5f, 12f, 12f);
            x += 16f;
        }
        AvBind.Text(s.Tag, s.TagFull); float tw = s.Tag.text.Length == 0 ? 0f : AvText.Width(s.Tag) + 4f;
        AvBind.Place(s.Tag.rectTransform, x, 0f, tw, h); x += tw > 0f ? tw + 8f : 0f;
        AvBind.Text(s.Main, s.MainFull); float mw = Mathf.Max(0f, Mathf.Min(AvText.Width(s.Main) + 4f, right - x));
        AvBind.Place(s.Main.rectTransform, x, 0f, mw, h); x += mw > 0f ? mw + 8f : 0f;
        AvBind.Text(s.Sub, s.SubFull); AvBind.Place(s.Sub.rectTransform, x, 0f, Mathf.Max(0f, right - x), h);
    }

    private void Paint(Strip s)
    {
        Color tagColor = WmcState.Color(AvStates.Class(s.TagState));
        s.Frame.SetBracket(s.State == AvState.Ready ? 3.5f : 0f, s.State == AvState.Ready ? tagColor.WithAlpha(0.55f) : Color.clear);
        s.Frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);
        AvBind.Color(s.Rail, s.State == AvState.Inert ? Color.clear : tagColor);
        if (s.HasIcon) AvBind.Color(s.Icon, tagColor);
        AvBind.Color(s.Tag, tagColor); AvBind.Color(s.Main, AvInk.Ink); AvBind.Color(s.Sub, AvInk.Dim);
        AvBind.Color(s.Num, s.NumState == AvState.Info ? AvInk.Ink : WmcState.Color(AvStates.Class(s.NumState)));
        SqdTone.SetBar(s.Gauge, s.Bar >= 0f ? s.Bar : 0f, tagColor, AvStyleHost.FuiFill("metric-track", AvTheme.Hairline));
    }

    public override void Restyle()
    {
        if (strips == null) return;
        foreach (Strip s in strips) { Paint(s); foreach (AvControl c in s.Buttons) c.Restyle(); }
        if (pagerPrev == null) return;
        AvBind.Color(pagerRange, AvInk.Dim); pagerPrev.Restyle(); pagerNext.Restyle();
    }
}

internal sealed class WmcStationBoard : AvPart
{
    public const int MaxStations = 24, RowsPerPage = 8;
    private const float BoxSize = 16f, RowMin = 22f, RowGap = 2f, Clear = 24f, NumW = 20f;
    private static readonly float[] OutlineX = { 0, 7, 11, 14, 96, 100, 16, 15, 46, 46, 12, 8, -8, -12, -46, -46, -15, -16, -100, -96, -14, -11, -7 };
    private static readonly float[] OutlineY = { -118, -90, -52, -30, 18, 32, 22, 54, 82, 92, 86, 98, 98, 86, 92, 82, 54, 22, 32, 18, -30, -52, -90 };
    private static readonly float[] OutlineXs = new float[OutlineX.Length], OutlineYs = new float[OutlineY.Length];

    private sealed class Row
    {
        public RectTransform Root; public AvFrame Frame; public Image Rail; public TMP_Text Num, Store;
        public AvControl Clear, Link; public string StoreFull, StateClass = "inert"; public bool Shown, CanClear, Enabled = true, Hover;
    }

    private sealed class Box { public RectTransform Root; public AvFrame Frame; public TMP_Text Label; public int Station = -1; }

    private readonly Row[] rows = new Row[RowsPerPage];
    private readonly Box[] boxes = new Box[MaxStations * 2];
    private readonly RectTransform mapRoot;
    private readonly AvVector outline;
    private readonly AvControl prev, next;
    private readonly TMP_Text range;
    private readonly string[] states = new string[MaxStations], stationStore = new string[MaxStations];
    private readonly int[] pylons = new int[MaxStations], linkState = new int[MaxStations];
    private readonly bool[] mirrored = new bool[MaxStations], canClear = new bool[MaxStations], enabled = new bool[MaxStations];
    private readonly StationMapMath.Spot[] spots = new StationMapMath.Spot[MaxStations * 2];
    private int count, page, selected = -1;
    private float mapW, mapH;
    private int[] subset = Array.Empty<int>();

    public WmcStationBoard(RectTransform parent, Action<int> onSelect, Action<int> onClear, Action<int> onPage, Action<int> onLink)
    {
        Rect = AvLay.Child(parent, "StationBoard"); mapRoot = AvLay.Child(Rect, "Map"); outline = AvVector.Create(mapRoot, "Outline", 96);
        for (int i = 0; i < boxes.Length; i++)
        {
            var b = new Box { Root = AvLay.Child(mapRoot, "Box" + i) };
            b.Frame = AvFrame.Add(b.Root, "Frame", default); b.Frame.Radius = 0f; AvLay.Fill(b.Frame.rectTransform);
            b.Label = WmcState.Text(b.Root, "N", AvTextRole.DataSmall, TextAlignmentOptions.Center);
            AvLay.Fill(b.Label.rectTransform);
            Box self = b; AvHit.On(b.Frame).Click = e => { if (self.Station >= 0) onSelect(self.Station); };
            b.Root.gameObject.SetActive(false); boxes[i] = b;
        }
        for (int i = 0; i < RowsPerPage; i++)
        {
            int slot = i;
            var r = new Row { Root = AvLay.Child(Rect, "Row" + i) };
            r.Frame = AvFrame.Add(r.Root, "Frame", default); r.Frame.Radius = 0f; r.Frame.Stroke = 0f; AvLay.Fill(r.Frame.rectTransform);
            r.Rail = AvLay.Solid(r.Root, "Rail", Color.clear);
            r.Num = WmcState.Text(r.Root, "Num", AvTextRole.DataSmall, TextAlignmentOptions.Center);
            r.Store = AvText.Make(r.Root, "Store", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft, true);
            r.Clear = AvControl.Make(r.Root, new AvControl.Spec("", () => onClear(page * RowsPerPage + slot), AvButtonStyle.Quiet, AvIcon.X));
            r.Clear.Help = "Empty this station.";
            r.Link = AvControl.Make(r.Root, new AvControl.Spec("", () => onLink(page * RowsPerPage + slot), AvButtonStyle.Quiet, AvIcon.Link));
            AvHit hit = AvHit.On(r.Frame); hit.Hover = h => { r.Hover = h; Paint(r); }; hit.Click = e => onSelect(page * RowsPerPage + slot);
            r.Root.gameObject.SetActive(false); rows[i] = r;
        }
        prev = WmcState.Chevron(Rect, () => onPage(-1), true, "Previous stations");
        next = WmcState.Chevron(Rect, () => onPage(1), false, "Next stations");
        range = WmcState.Text(Rect, "Range", AvTextRole.DataSmall, TextAlignmentOptions.Center);
        Restyle();
    }

    public int Page => page;
    public int Pages => Mathf.Max(1, (count + RowsPerPage - 1) / RowsPerPage);

    public void SetStations(int n, IList<int> pylonCounts, IList<bool> withPrev = null)
    {
        count = Mathf.Clamp(n, 0, MaxStations);
        for (int i = 0; i < count; i++)
        {
            pylons[i] = pylonCounts != null && i < pylonCounts.Count ? pylonCounts[i] : 1;
            mirrored[i] = withPrev != null && i < withPrev.Count && withPrev[i];
            if (stationStore[i] == null) stationStore[i] = ""; if (states[i] == null) states[i] = "inert";
        }
        page = Mathf.Clamp(page, 0, Pages - 1); Rebuild();
    }

    public void SetPage(int p) { page = Mathf.Clamp(p, 0, Pages - 1); Rebuild(); }
    public void SetSelected(int station) { selected = station; Rebuild(); }

    public void Bind(int station, string store, string stateClass, bool clearable, bool canPick, string tip, int link = 0)
    {
        if (station < 0 || station >= MaxStations) return;
        stationStore[station] = store ?? ""; states[station] = stateClass; canClear[station] = clearable;
        enabled[station] = canPick; linkState[station] = link;
        int slot = station - page * RowsPerPage;
        if (slot >= 0 && slot < RowsPerPage) AvHelpTip.Attach(rows[slot].Frame.gameObject, tip);
    }

    public void Rebuild()
    {
        int first = page * RowsPerPage;
        for (int i = 0; i < RowsPerPage; i++)
        {
            Row r = rows[i]; int st = first + i; bool on = st < count;
            if (r.Shown != on) { r.Shown = on; AvBind.Active(r.Root, on); }
            if (!on) continue;
            r.StoreFull = stationStore[st]; r.StateClass = states[st]; r.CanClear = canClear[st]; r.Enabled = enabled[st];
            AvBind.Text(r.Num, (st + 1).ToString()); AvBind.Text(r.Store, r.StoreFull);
            AvBind.Active(r.Clear, r.CanClear); r.Clear.Interactable = true;
            AvBind.Active(r.Link, linkState[st] != 0);
            if (linkState[st] != 0)
            {
                r.Link.SetIcon(linkState[st] == 1 ? AvIcon.Link : AvIcon.Unlink);
                r.Link.Help = linkState[st] == 1 ? "Linked with the other side: a pick fits both. Click to split the pair."
                    : "Split: each side takes its own store. Click to link, the other side taking this one's store.";
            }
            if (r.Frame.TryGetComponent<AvHit>(out var hit)) hit.Interactable = r.Enabled;
            Paint(r);
        }
        bool paged = Pages > 1;
        AvBind.Active(prev, paged); AvBind.Active(next, paged); AvBind.Active(range, paged);
        prev.Interactable = page > 0; next.Interactable = page < Pages - 1;
        AvBind.Text(range, count == 0 ? "" : (first + 1) + "–" + Mathf.Min(count, first + RowsPerPage) + " OF " + count);
        AvBind.Active(mapRoot, count > 0);
        LayoutMap(); Changed();
    }

    private float RowHeight(Row r, float w) => Mathf.Max(RowMin, AvText.Height(r.Store, StoreW(w)) + 8f);
    private float StoreW(float w) => Mathf.Max(40f, w - 3f - NumW - 2f * Clear - 16f);
    private float TableWidth(float w) => w - Mathf.Clamp(w * 0.31f, 112f, 150f) - 6f;

    private float TableHeight(float w)
    {
        float h = 0f; int n = 0;
        foreach (Row r in rows) { if (!r.Shown) continue; h += RowHeight(r, TableWidth(w)) + RowGap; n++; }
        if (n > 0) h -= RowGap;
        return h + (Pages > 1 ? WmcState.RowH + 4f : 0f);
    }

    public override float Measure(float w) => count == 0 ? 0f : Mathf.Max(150f, TableHeight(w));

    public override void Place(AvSlot s)
    {
        base.Place(s); mapW = Mathf.Clamp(s.W * 0.31f, 112f, 150f); mapH = Mathf.Max(150f, TableHeight(s.W));
        AvBind.Place(mapRoot, 0f, 0f, mapW, mapH);
        float tx = mapW + 6f, tw = s.W - tx, y = 0f;
        foreach (Row r in rows)
        {
            if (!r.Shown) continue;
            float h = RowHeight(r, tw);
            AvBind.Place(r.Root, tx, y, tw, h); AvBind.Place(r.Rail.rectTransform, 0f, 0f, 3f, h);
            AvBind.Place(r.Num.rectTransform, 5f, 0f, NumW, h); AvBind.Place(r.Store.rectTransform, 5f + NumW + 2f, 0f, StoreW(tw), h);
            AvBind.Place(r.Link.Rect, tw - 2f * Clear - 6f, (h - 22f) * 0.5f, Clear, 22f);
            AvBind.Place(r.Clear.Rect, tw - Clear - 4f, (h - 22f) * 0.5f, Clear, 22f);
            y += h + RowGap;
        }
        if (Pages > 1)
        {
            y += 2f; AvBind.Place(prev.Rect, tx, y, 60f, WmcState.RowH); AvBind.Place(next.Rect, tx + tw - 60f, y, 60f, WmcState.RowH);
            AvBind.Place(range.rectTransform, tx + 64f, y, tw - 128f, WmcState.RowH);
        }
        LayoutMap();
    }

    private void LayoutMap()
    {
        if (mapW <= 0f) return;
        float k = Mathf.Min(mapW / 230f, mapH / 240f), cx = mapW * 0.5f, cy = mapH * 0.5f + 10f * k;
        AvQuadBuffer b = outline.Buffer; b.Clear();
        for (int i = 0; i < OutlineXs.Length; i++) { OutlineXs[i] = cx + OutlineX[i] * k; OutlineYs[i] = mapH - (cy + OutlineY[i] * k); }
        Color line = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        AvStrokes.Polyline(b, OutlineXs, OutlineYs, OutlineXs.Length, true, 1.4f, new Rgba(line.r, line.g, line.b, line.a));
        outline.Commit();
        int n = StationMapMath.Spots(Subset(), 92f * k, 100f * k, BoxSize, spots, mirrored);
        for (int i = 0; i < boxes.Length; i++)
        {
            Box box = boxes[i]; bool on = i < n; box.Station = on ? spots[i].Station : -1;
            AvBind.Active(box.Root, on);
            if (!on) continue;
            AvBind.Place(box.Root, cx + spots[i].X - BoxSize * 0.5f, cy - 10f * k + spots[i].Y - BoxSize * 0.5f, BoxSize, BoxSize);
            int st = spots[i].Station; AvBind.Text(box.Label, (st + 1).ToString()); bool sel = st == selected;
            Color c = states[st] == "ready" ? WmcState.Color("ready") : states[st] == "caution" ? WmcState.Color("caution") : AvInk.Dim;
            box.Frame.Fill = true;
            box.Frame.Paint(sel ? c.WithAlpha(0.35f) : AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert), sel ? WmcState.Color("caution") : c);
            box.Frame.Stroke = sel ? 1.6f : 0.9f; AvBind.Color(box.Label, c);
            if (box.Frame.TryGetComponent<AvHit>(out var hit)) hit.Interactable = enabled[st];
        }
    }

    private int[] Subset() { if (subset.Length != count) subset = new int[count]; for (int i = 0; i < count; i++) subset[i] = pylons[i]; return subset; }

    private void Paint(Row r)
    {
        AvState st = WmcState.Of(r.StateClass);
        int slot = Array.IndexOf(rows, r); bool sel = page * RowsPerPage + slot == selected;
        Color picked = AvTheme.Picked;
        Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        r.Frame.Paint(sel ? raised : r.Hover ? Color.Lerp(surface, raised, 0.7f) : surface, Color.clear);
        r.Frame.SetBracket(sel ? 3.5f : 0f, sel ? picked.WithAlpha(0.65f) : Color.clear);
        AvBind.Color(r.Rail, sel ? picked : WmcState.Color(AvStates.Class(st)));
        AvBind.Color(r.Num, sel ? picked : AvInk.Dim);
        AvBind.Color(r.Store, !r.Enabled ? AvTheme.Disabled : AvInk.Ink);
        r.Clear.Restyle(); r.Link.Restyle();
    }

    public override void Restyle() { if (rows == null) return; foreach (Row r in rows) Paint(r); AvBind.Color(range, AvInk.Dim); prev.Restyle(); next.Restyle(); if (mapW > 0f) LayoutMap(); }
}

internal sealed class WmcStorePicker : AvPart
{
    public const int PerPage = 12;
    private const float HeadH = 24f, CellH = 34f, CellGap = 2f;

    private sealed class Cell
    {
        public RectTransform Root; public AvFrame Frame; public Image Rail; public TMP_Text Name, Verdict;
        public string NameFull, VerdictFull, Level = ""; public bool Selected, Hover, Shown;
    }

    private readonly Cell[] cells = new Cell[PerPage];
    private readonly TMP_Text headIcon, head, note, noteBody;
    private readonly AvControl prev, next;
    private string headFull = "", noteFull = "", bodyFull = "";
    private int shown, page, total;
    private float width;

    public WmcStorePicker(RectTransform parent, Action<int> pick, Action<int> turn)
    {
        Rect = AvLay.Child(parent, "StorePicker");
        headIcon = AvIcons.Make(Rect, AvIcon.Stack2, 12f, Color.white);
        head = WmcState.Text(Rect, "Head", AvTextRole.Label);
        note = WmcState.Text(Rect, "Note", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineRight);
        noteBody = AvText.Make(Rect, "Body", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        noteBody.gameObject.SetActive(false);
        prev = WmcState.Chevron(Rect, () => turn(-1), true, "Previous stores");
        next = WmcState.Chevron(Rect, () => turn(1), false, "Next stores");
        for (int i = 0; i < PerPage; i++)
        {
            int slot = i;
            var c = new Cell { Root = AvLay.Child(Rect, "Cell" + i) };
            c.Frame = AvFrame.Add(c.Root, "Frame", default); c.Frame.Radius = 0f; AvLay.Fill(c.Frame.rectTransform);
            c.Rail = AvLay.Solid(c.Root, "Rail", Color.clear);
            c.Name = WmcState.Text(c.Root, "Name", AvTextRole.ProseSmall); c.Verdict = WmcState.Text(c.Root, "Verdict", AvTextRole.Micro);
            AvHit hit = AvHit.On(c.Frame); hit.Hover = h => { c.Hover = h; Paint(c); }; hit.Click = e => pick(page * PerPage + slot);
            c.Root.gameObject.SetActive(false); cells[i] = c;
        }
        Restyle();
    }

    public void SetHead(string title, string holding) { headFull = title ?? ""; noteFull = holding ?? ""; Fit(); }
    public void SetBody(string text) { bodyFull = text ?? ""; AvBind.Active(noteBody, text != null); AvBind.Text(noteBody, bodyFull); Changed(); }

    public void SetPaging(int currentPage, int totalStores)
    {
        page = currentPage; total = totalStores; bool paged = totalStores > PerPage;
        AvBind.Active(prev, paged); AvBind.Active(next, paged);
        prev.Interactable = page > 0; next.Interactable = (page + 1) * PerPage < totalStores;
        Changed();
    }

    public void SetCount(int n)
    {
        shown = Mathf.Clamp(n, 0, PerPage);
        for (int i = 0; i < PerPage; i++) { bool on = i < shown; cells[i].Shown = on; AvBind.Active(cells[i].Root, on); }
        Changed();
    }

    public void Bind(int slot, string name, string verdict, string level, bool selected, string tip)
    {
        Cell c = cells[slot]; c.NameFull = name; c.VerdictFull = verdict; c.Level = level ?? ""; c.Selected = selected;
        AvHelpTip.Attach(c.Frame.gameObject, tip); FitCell(c); Paint(c);
    }

    private bool BodyOnly => noteBody.gameObject.activeSelf;
    private int Rows => (shown + 1) / 2;

    public override float Measure(float w)
    {
        float h = HeadH + 4f;
        if (BodyOnly) return h + Mathf.Max(WmcState.RowH, AvText.Height(noteBody, w - 16f) + 8f);
        return h + (Rows == 0 ? 0f : Rows * (CellH + CellGap) - CellGap);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W; float arrows = total > PerPage ? 2f * 36f : 0f;
        AvBind.Place(prev.Rect, s.W - arrows, 1f, 34f, HeadH - 2f); AvBind.Place(next.Rect, s.W - 36f, 1f, 34f, HeadH - 2f);
        Fit();
        AvBind.Place(noteBody.rectTransform, 8f, HeadH + 4f, s.W - 16f, AvText.Height(noteBody, s.W - 16f));
        float cw = (s.W - CellGap) * 0.5f;
        for (int i = 0; i < PerPage; i++)
        {
            Cell c = cells[i]; if (!c.Shown) continue;
            AvBind.Place(c.Root, i % 2 * (cw + CellGap), HeadH + 4f + i / 2 * (CellH + CellGap), cw, CellH);
            FitCell(c);
        }
    }

    private void Fit()
    {
        float w = width > 0f ? width : 400f, arrows = total > PerPage ? 2f * 36f : 0f;
        AvBind.Place(headIcon.rectTransform, 2f, (HeadH - 12f) * 0.5f, 12f, 12f);
        AvBind.Text(head, headFull); float hw = AvText.Width(head) + 4f;
        AvBind.Place(head.rectTransform, 18f, 0f, hw, HeadH);
        AvBind.Text(note, noteFull); AvBind.Place(note.rectTransform, 18f + hw + 8f, 0f, Mathf.Max(0f, w - arrows - 18f - hw - 10f), HeadH);
    }

    private void FitCell(Cell c)
    {
        float w = width > 0f ? (width - CellGap) * 0.5f : 200f;
        AvBind.Place(c.Rail.rectTransform, 0f, 0f, 2f, CellH);
        AvBind.Text(c.Name, c.NameFull); AvBind.Place(c.Name.rectTransform, 8f, 1f, Mathf.Max(0f, w - 20f), 18f);
        AvBind.Text(c.Verdict, c.VerdictFull); AvBind.Place(c.Verdict.rectTransform, 8f, 18f, Mathf.Max(0f, w - 14f), 15f);
    }

    private void Paint(Cell c)
    {
        Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color accent = AvStyleHost.FuiColor("select", AvTheme.Accent);
        c.Frame.Stroke = c.Selected ? 1f : 0f;
        c.Frame.SetBracket(c.Selected ? 3.5f : 0f, c.Selected ? accent.WithAlpha(0.65f) : Color.clear);
        c.Frame.Paint(c.Selected ? raised : c.Hover ? Color.Lerp(surface, raised, 0.7f) : surface, c.Selected ? accent : Color.clear);
        AvBind.Color(c.Rail, c.Selected ? accent : c.Level.Length > 0 ? WmcState.Level(c.Level) : AvTheme.RailInfo);
        AvBind.Color(c.Name, AvInk.Ink); AvBind.Color(c.Verdict, c.Level.Length > 0 ? WmcState.Level(c.Level) : AvInk.Dim);
    }

    public override void Restyle()
    {
        Color info = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
        AvBind.Color(headIcon, info); AvBind.Color(head, info); AvBind.Color(note, AvInk.Dim); AvBind.Color(noteBody, AvInk.Dim);
        prev.Restyle(); next.Restyle();
        foreach (Cell c in cells) Paint(c);
    }
}
