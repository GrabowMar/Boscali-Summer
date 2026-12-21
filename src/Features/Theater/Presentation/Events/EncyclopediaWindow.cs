using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

/// <summary>
/// Full-screen 2-pane Field Encyclopedia reading room (AvWindow, 1320x840):
/// top 8-shelf bar, left searchable/sortable recognition index, right wide 3D turntable +
/// 2-column comparative telemetry bars + role profile + event posters + updated field manuals.
/// </summary>
[DefaultExecutionOrder(76)]
internal sealed class EncyclopediaWindow : MonoBehaviour, ISceneService
{
    private const float WinW = 1320f;
    private const float WinH = 840f;
    private const float LeftW = 340f;
    private const float PaneGap = 16f;
    private const int PageSize = 11;
    private const int SortOrder = 28500;

    private static readonly string[] SortLabels = { "CLASS", "METRIC", "COST" };

    private static EncyclopediaWindow active;

    private readonly WindowInput input = new WindowInput();
    private EventsSettings settings;
    private AvWindow window;
    private readonly List<int> filtered = new List<int>(180);

    // Top shelf bar
    private readonly AvControl[] shelfTabs = new AvControl[EncyclopediaShelf.Count];

    // Left pane (index)
    private AvField searchField;
    private AvControl[] sortBtns = new AvControl[3];
    private AvNote indexHeaderNote, emptyNote, pageNote;
    private readonly EventListRow[] indexRows = new EventListRow[PageSize];
    private AvControl prevBtn, nextBtn;

    // Right pane: Unit recognition sheet
    private AvFlow unitPane;
    private RectTransform unitPaneRect;
    private UnitHeaderBanner unitBanner;
    private EncyclopediaPreviewPlate previewPlate;
    private EncyclopediaSpecGrid specGrid;
    private RoleProfileStrip roleStrip;
    private AvNote unitDimsNote, unitNotesLabel, unitNotesBody;

    // Right pane: Event dossier
    private AvFlow eventPane;
    private RectTransform eventPaneRect;
    private EventDispatchCard eventCard;
    private AvNote eventMetaNote;

    // Right pane: World / Manual doc
    private AvFlow docPane;
    private RectTransform docPaneRect;
    private AvNote docCode, docTitle, docBody;

    private int currentShelf = EncyclopediaShelf.Aircraft;
    private int selectedIndex;
    private int currentPage;
    private EncyclopediaSort currentSort = EncyclopediaSort.Default;
    private string query = string.Empty;

    internal void Configure(EventsSettings eventsSettings)
    {
        settings = eventsSettings;
        active = this;
    }

    internal static void OpenTo(int shelf, int index, string initialQuery = "")
    {
        if (active == null) return;
        active.OpenInternal(shelf, index, initialQuery);
    }

    internal static void CloseIfOpen()
    {
        if (active != null && active.window != null && active.window.Visible)
            active.window.Hide();
    }

    private bool EventsEnabled => settings == null || settings.Enabled.Value;

    public void ResetForScene()
    {
        CloseIfOpen();
        input.Force();
        EncyclopediaLibrary.Shared.Clear();
        EventArt.Clear();
        DisposeWindow();
    }

    private void OnDisable() => input.Force();

    private void OnDestroy()
    {
        input.Force();
        DisposeWindow();
        if (ReferenceEquals(active, this)) active = null;
    }

    private void Update()
    {
        input.Tick();
        if (window == null || !window.Visible) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            window.Hide();
            return;
        }
        input.Keep();
        input.Pointer(window.Root, Input.mousePosition, Input.GetMouseButtonDown(0));
    }

    private void OnWindowClosed()
    {
        if (window != null && window.Root != null)
            MapControlRects.Unregister(window.Root);
        input.GiveBack();
        AvUiSound.Play(AvUiCue.Release);
    }

    private void OpenInternal(int shelf, int index, string initialQuery)
    {
        EnsureBuilt();
        if (window == null) return;
        EncyclopediaLibrary.Shared.EnsureLoaded();

        currentShelf = Mathf.Clamp(shelf, 0, EncyclopediaShelf.Count - 1);
        if (currentShelf == EncyclopediaShelf.Events && !EventsEnabled)
            currentShelf = EncyclopediaShelf.Aircraft;
        query = initialQuery ?? string.Empty;
        if (searchField != null) searchField.Text = query;
        currentSort = EncyclopediaSort.Default;

        EncyclopediaLibrary.Shared.Filter(currentShelf, query, currentSort, filtered);
        int pos = filtered.IndexOf(index);
        if (pos >= 0)
        {
            selectedIndex = index;
            currentPage = pos / PageSize;
        }
        else
        {
            selectedIndex = filtered.Count > 0 ? filtered[0] : 0;
            currentPage = 0;
        }

        window.Show();
        MapControlRects.Register(window.Root);
        input.Take();
        AvUiSound.Play(AvUiCue.Open);
        RefreshContent();
    }

    private void EnsureBuilt()
    {
        if (window != null) return;

        window = AvWindow.Build(null, "Encyclopedia", MfdStrings.Encyclopedia.WindowTitle, WinW, WinH, SortOrder);
        window.Opaque = true;
        window.Closed += OnWindowClosed;

        AvFlow body = window.Body;
        float inner = body.Inner;

        // Top 8-shelf bar
        var tabSpecs = new AvControl.Spec[EncyclopediaShelf.Count];
        for (int i = 0; i < EncyclopediaShelf.Count; i++)
        {
            int s = i;
            tabSpecs[i] = new AvControl.Spec(EncyclopediaShelf.Names[i], () => SelectShelf(s), AvButtonStyle.Tab, EncyclopediaShelf.Icons[i]);
        }
        AvControl[] tabs = body.Buttons(tabSpecs).Controls;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].SingleLine();
            tabs[i].Cue = AvUiCue.Navigate;
            shelfTabs[i] = tabs[i];
        }

        // Two-pane split container
        float rightW = inner - LeftW - PaneGap;
        var split = body.Add(new TwoPaneSplit(body.Content, LeftW, rightW, PaneGap, window.Ticker));

        // Left pane: search + sort + paged index
        AvFlow left = split.Left;
        searchField = left.Add(new AvField(left.Content, MfdStrings.Encyclopedia.FilterPlaceholder, 48, OnSearchChanged, OnSearchChanged));

        var sortSpecs = new AvControl.Spec[3];
        for (int i = 0; i < 3; i++)
        {
            var sort = (EncyclopediaSort)i;
            sortSpecs[i] = new AvControl.Spec(SortLabels[i], () => SetSort(sort), AvButtonStyle.Quiet);
        }
        sortBtns = left.Buttons(sortSpecs).Controls;
        for (int i = 0; i < sortBtns.Length; i++) sortBtns[i].SingleLine();

        indexHeaderNote = left.Add(new AvNote(left.Content, AvTextRole.Micro));
        emptyNote = left.Add(new AvNote(left.Content, AvTextRole.Micro));
        emptyNote.Set(MfdStrings.Encyclopedia.EmptyRecords);
        emptyNote.SetShown(false);

        for (int i = 0; i < PageSize; i++)
        {
            int slot = i;
            indexRows[i] = left.Add(new EventListRow(left.Content, "WinIdx" + i, () => PickSlot(slot)));
            indexRows[i].SetShown(false);
        }

        AvButtons nav = left.Buttons(
            new AvControl.Spec(MfdStrings.Console.Prev, () => StepPage(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec(MfdStrings.Console.Next, () => StepPage(1), AvButtonStyle.Quiet, AvIcon.ChevronRight, iconRight: true));
        prevBtn = nav.Controls[0];
        nextBtn = nav.Controls[1];
        pageNote = left.Add(new AvNote(left.Content, AvTextRole.Micro));

        // Right pane: 3 mutually exclusive content flows inside split.RightRoot
        unitPaneRect = AvLay.Child(split.RightRoot, "UnitPane");
        unitPane = new AvFlow(unitPaneRect, window.Ticker, rightW);
        unitBanner = unitPane.Add(new UnitHeaderBanner(unitPane.Content));
        previewPlate = unitPane.Add(new EncyclopediaPreviewPlate(unitPane.Content, "WidePreview", 296f, 1024, 384));
        specGrid = unitPane.Add(new EncyclopediaSpecGrid(unitPane.Content, "WideSpecs", twoColumnLayout: true));
        roleStrip = unitPane.Add(new RoleProfileStrip(unitPane.Content));
        unitDimsNote = unitPane.Add(new AvNote(unitPane.Content, AvTextRole.Micro));
        unitNotesLabel = unitPane.Add(new AvNote(unitPane.Content, AvTextRole.Micro));
        unitNotesLabel.Set(MfdStrings.Encyclopedia.FieldNotes);
        unitNotesBody = unitPane.Add(new AvNote(unitPane.Content, AvTextRole.ProseSmall));

        eventPaneRect = AvLay.Child(split.RightRoot, "EventPane");
        eventPane = new AvFlow(eventPaneRect, window.Ticker, rightW);
        eventCard = eventPane.Add(new EventDispatchCard(eventPane.Content, "WideEventCard", plateHeight: 224f));
        eventMetaNote = eventPane.Add(new AvNote(eventPane.Content, AvTextRole.Micro));

        docPaneRect = AvLay.Child(split.RightRoot, "DocPane");
        docPane = new AvFlow(docPaneRect, window.Ticker, rightW);
        docCode = docPane.Add(new AvNote(docPane.Content, AvTextRole.Micro));
        docTitle = docPane.Add(new AvNote(docPane.Content, AvTextRole.Headline));
        docBody = docPane.Add(new AvNote(docPane.Content, AvTextRole.Prose));

        split.BindRightPanes(unitPaneRect, unitPane, eventPaneRect, eventPane, docPaneRect, docPane);
    }

    private void SelectShelf(int shelf)
    {
        if (shelf < 0 || shelf >= EncyclopediaShelf.Count) return;
        if (shelf == EncyclopediaShelf.Events && !EventsEnabled) return;
        currentShelf = shelf;
        currentPage = 0;
        EncyclopediaLibrary.Shared.Filter(currentShelf, query, currentSort, filtered);
        selectedIndex = filtered.Count > 0 ? filtered[0] : 0;
        RefreshContent();
    }

    private void SetSort(EncyclopediaSort sort)
    {
        if (currentSort == sort) return;
        currentSort = sort;
        currentPage = 0;
        RefreshContent();
    }

    private void OnSearchChanged(string next)
    {
        string trimmed = next ?? string.Empty;
        if (string.Equals(trimmed, query, StringComparison.Ordinal)) return;
        query = trimmed;
        currentPage = 0;
        EncyclopediaLibrary.Shared.Filter(currentShelf, query, currentSort, filtered);
        if (filtered.Count > 0 && !filtered.Contains(selectedIndex))
            selectedIndex = filtered[0];
        RefreshContent();
    }

    private void PickSlot(int slot)
    {
        int i = currentPage * PageSize + slot;
        if (i < 0 || i >= filtered.Count) return;
        selectedIndex = filtered[i];
        RefreshContent();
    }

    private void StepPage(int delta)
    {
        int totalPages = Mathf.Max(1, (filtered.Count + PageSize - 1) / PageSize);
        int next = Mathf.Clamp(currentPage + delta, 0, totalPages - 1);
        if (next == currentPage) return;
        currentPage = next;
        RefreshContent();
    }

    private void RefreshContent()
    {
        if (window == null) return;
        bool evOn = EventsEnabled;
        if (!evOn && currentShelf == EncyclopediaShelf.Events)
        {
            currentShelf = EncyclopediaShelf.Aircraft;
            currentPage = 0;
        }
        EncyclopediaLibrary lib = EncyclopediaLibrary.Shared;
        lib.Filter(currentShelf, query, currentSort, filtered);
        if (filtered.Count > 0 && !filtered.Contains(selectedIndex))
            selectedIndex = filtered[0];

        for (int i = 0; i < shelfTabs.Length; i++)
        {
            bool allow = i != EncyclopediaShelf.Events || evOn;
            shelfTabs[i].Interactable = allow;
            shelfTabs[i].Latched = allow && i == currentShelf;
            if (i == EncyclopediaShelf.Events)
                AvTip.Set(shelfTabs[i].Rect, evOn
                    ? MfdStrings.Encyclopedia.BrowseShelfTip(EncyclopediaShelf.Names[i])
                    : MfdStrings.Encyclopedia.EventsDisabledTip);
        }

        bool unitShelf = currentShelf < EncyclopediaShelf.Units;
        for (int i = 0; i < sortBtns.Length; i++)
        {
            sortBtns[i].Interactable = unitShelf;
            sortBtns[i].Latched = unitShelf && (int)currentSort == i;
        }

        int totalPages = Mathf.Max(1, (filtered.Count + PageSize - 1) / PageSize);
        currentPage = Mathf.Clamp(currentPage, 0, totalPages - 1);
        int start = currentPage * PageSize;

        indexHeaderNote.Set(MfdStrings.Encyclopedia.IndexCount(
            EncyclopediaShelf.Names[currentShelf],
            filtered.Count.ToString(CultureInfo.InvariantCulture),
            lib.Count(currentShelf).ToString(CultureInfo.InvariantCulture)));
        emptyNote.SetShown(filtered.Count == 0);

        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        for (int i = 0; i < PageSize; i++)
        {
            int fi = start + i;
            bool show = fi < filtered.Count;
            indexRows[i].SetShown(show);
            if (!show) continue;
            int itemIdx = filtered[fi];
            bool sel = itemIdx == selectedIndex;

            if (unitShelf)
            {
                EncyclopediaUnitRecord u = lib.Unit(currentShelf, itemIdx);
                indexRows[i].Bind(EncyclopediaShelf.Icons[currentShelf], u.Name, u.Brief, u.Code, AvState.Info, sel);
            }
            else if (currentShelf == EncyclopediaShelf.Events)
            {
                WarEventDef ev = WarEventCatalog.All[itemIdx];
                indexRows[i].Bind(EventArt.IconFor(ev.Category), ev.Title, ev.BuildSummary(strength),
                    WarEventCatalog.TierLabel(ev.Tier), EventArt.AccentFor(ev), sel);
            }
            else
            {
                EncyclopediaDocEntry[] docs = currentShelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
                EncyclopediaDocEntry d = docs[itemIdx];
                indexRows[i].Bind(EncyclopediaShelf.Icons[currentShelf], d.Title, d.Code, MfdStrings.Encyclopedia.FileBadge, AvState.Info, sel);
            }
        }

        prevBtn.Interactable = currentPage > 0;
        nextBtn.Interactable = currentPage + 1 < totalPages;
        pageNote.Set(MfdStrings.Encyclopedia.PageSlash(
            (currentPage + 1).ToString(CultureInfo.InvariantCulture),
            totalPages.ToString(CultureInfo.InvariantCulture)));

        bool hasSel = filtered.Count > 0;
        bool showUnit = hasSel && unitShelf;
        bool showEvent = hasSel && currentShelf == EncyclopediaShelf.Events;
        bool showDoc = hasSel && currentShelf >= EncyclopediaShelf.World;

        unitPaneRect.gameObject.SetActive(showUnit);
        eventPaneRect.gameObject.SetActive(showEvent);
        docPaneRect.gameObject.SetActive(showDoc);

        if (showUnit) BindUnitPane(lib, lib.Unit(currentShelf, selectedIndex));
        else if (showEvent) BindEventPane(WarEventCatalog.All[Mathf.Clamp(selectedIndex, 0, WarEventCatalog.All.Length - 1)]);
        else if (showDoc) BindDocPane(currentShelf, selectedIndex);

        window.Footer.Set(
            showUnit ? MfdStrings.Encyclopedia.FooterUnit : MfdStrings.Encyclopedia.FooterDoc,
            AvState.Info);
        window.Body.Relayout();
    }

    private void BindUnitPane(EncyclopediaLibrary lib, EncyclopediaUnitRecord u)
    {
        if (u == null) return;
        string cost = u.Figures.Length > 0 ? u.Figures[u.Figures.Length - 1].Text + " " + u.Figures[u.Figures.Length - 1].Unit : string.Empty;
        string sub = EncyclopediaShelf.Names[currentShelf] + " · " + EncyclopediaLibrary.RoleName(u.Role);
        if (!string.IsNullOrEmpty(u.Reported) && !string.Equals(u.Reported, u.Name, StringComparison.OrdinalIgnoreCase))
            sub += MfdStrings.Encyclopedia.ReportedFull(u.Reported.ToUpperInvariant());
        if (!string.IsNullOrEmpty(u.Detail))
            sub += MfdStrings.Encyclopedia.Seeker(u.Detail);

        unitBanner.Bind(u.Code, u.Name, sub, cost);
        previewPlate.ShowUnit(u, resetAngle: true);
        specGrid.Bind(lib, currentShelf, u, maxItems: 8);
        roleStrip.Bind(u.Weights);

        bool hasDims = u.Length > 0.1f || u.Span > 0.1f || u.Height > 0.1f;
        unitDimsNote.SetShown(hasDims);
        if (hasDims)
            unitDimsNote.Set(MfdStrings.Encyclopedia.DimensionsFull(
                u.Length.ToString("0.0", CultureInfo.InvariantCulture),
                u.Span.ToString("0.0", CultureInfo.InvariantCulture),
                u.Height.ToString("0.0", CultureInfo.InvariantCulture)));

        bool hasNotes = !string.IsNullOrEmpty(u.Notes);
        unitNotesLabel.SetShown(hasNotes);
        unitNotesBody.SetShown(hasNotes);
        if (hasNotes) unitNotesBody.Set(u.Notes);
        unitPane.Relayout();
    }

    private void BindEventPane(WarEventDef ev)
    {
        bool pics = settings == null || settings.PicturesEnabled.Value;
        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        WarSpineService spine = WarSpineService.Active;
        WarStateAdapters adapters = spine != null ? spine.Adapters : null;
        string activeId = WarState.Available && WarState.Snapshot.ActiveWorldEvent.Active ? WarState.Snapshot.ActiveWorldEvent.Id : string.Empty;
        bool isLive = string.Equals(ev.Id, activeId, StringComparison.OrdinalIgnoreCase);
        bool seen = adapters != null && adapters.HasEventOccurred(ev.Id);

        eventCard.Bind(
            ev.PosterId, pics, EventArt.IconFor(ev.Category),
            WarEventCatalog.TierLabel(ev.Tier) + " · " + WarEventCatalog.CategoryLabel(ev.Category),
            isLive ? MfdStrings.Encyclopedia.LiveNow : seen ? MfdStrings.Encyclopedia.LoggedThisMission : EventArt.Clock(ev.DurationS),
            ev.Title,
            MfdStrings.Encyclopedia.TargetRule(WarEventCatalog.TargetLabel(ev.Target), EventArt.Clock(ev.DurationS)),
            ev.Briefing, ev.Modifiers, strength, EventArt.AccentFor(ev));

        eventMetaNote.Set(MfdStrings.Encyclopedia.CatalogMeta(ev.Id.ToUpperInvariant(), Mathf.RoundToInt(strength * 100f)));
        eventPane.Relayout();
    }

    private void BindDocPane(int shelf, int index)
    {
        EncyclopediaDocEntry[] docs = shelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
        EncyclopediaDocEntry d = docs[Mathf.Clamp(index, 0, docs.Length - 1)];
        docCode.Set(d.Code);
        docTitle.Set(d.Title);
        docBody.Set(d.Body);
        docPane.Relayout();
    }

    private void DisposeWindow()
    {
        previewPlate?.Dispose();
        previewPlate = null;
        if (window != null && window.Root != null)
        {
            MapControlRects.Unregister(window.Root);
            Destroy(window.Root.gameObject);
        }
        window = null;
    }

    private sealed class TwoPaneSplit : AvPart
    {
        private readonly float leftW, rightW, gap;
        private readonly RectTransform leftRect;
        private readonly Image divider;
        private RectTransform uRect, eRect, dRect;
        private AvFlow uFlow, eFlow, dFlow;

        public readonly AvFlow Left;
        public readonly RectTransform RightRoot;

        public TwoPaneSplit(RectTransform parent, float leftWidth, float rightWidth, float splitGap, AvTicker ticker)
        {
            leftW = leftWidth;
            rightW = rightWidth;
            gap = splitGap;
            Rect = AvLay.Child(parent, "Split");
            leftRect = AvLay.Child(Rect, "LeftPane");
            Left = new AvFlow(leftRect, ticker, leftWidth) { Host = this };
            divider = AvLay.Solid(Rect, "SplitRule", AvTheme.Hairline);
            RightRoot = AvLay.Child(Rect, "RightPane");
            Restyle();
        }

        public void BindRightPanes(RectTransform ur, AvFlow uf, RectTransform er, AvFlow ef, RectTransform dr, AvFlow df)
        {
            uRect = ur; uFlow = uf;
            eRect = er; eFlow = ef;
            dRect = dr; dFlow = df;
        }

        private AvFlow ActiveRight()
        {
            if (uRect != null && uRect.gameObject.activeSelf) return uFlow;
            if (eRect != null && eRect.gameObject.activeSelf) return eFlow;
            if (dRect != null && dRect.gameObject.activeSelf) return dFlow;
            return null;
        }

        public override float Measure(float width)
        {
            Left.EnsureLayout(leftW);
            AvFlow rf = ActiveRight();
            float rightH = 0f;
            if (rf != null) { rf.EnsureLayout(rightW); rightH = rf.ContentHeight; }
            return Mathf.Max(680f, Mathf.Max(Left.ContentHeight, rightH));
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(leftRect, 0f, 0f, leftW, s.H);
            AvLay.Place(divider.rectTransform, leftW + gap * 0.5f, 0f, 1f, s.H);
            float rx = leftW + gap;
            float rw = Mathf.Max(200f, s.W - rx);
            AvLay.Place(RightRoot, rx, 0f, rw, s.H);
            if (uRect != null) AvLay.Place(uRect, 0f, 0f, rw, s.H);
            if (eRect != null) AvLay.Place(eRect, 0f, 0f, rw, s.H);
            if (dRect != null) AvLay.Place(dRect, 0f, 0f, rw, s.H);
        }

        public override void Restyle() => divider.color = AvInk.Hairline.WithAlpha(0.75f);
    }

    private sealed class UnitHeaderBanner : AvPart
    {
        private const float BoxH = 44f;

        private readonly AvFrame codeBox;
        private readonly TMP_Text codeText, nameText, subText, costText;
        private readonly Image rule;
        private AvSlot lastSlot;

        public UnitHeaderBanner(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "UnitHeader");
            codeBox = AvFrame.Add(Rect, "CodeBox", AvChamfer.Diagonal(4f));
            codeBox.Stroke = 1f;
            codeBox.Bracket = 4f;
            codeText = AvText.Make(Rect, "Code", AvTextRole.Title, string.Empty, TextAlignmentOptions.Center);
            AvText.Fit(codeText, false);
            nameText = AvText.Make(Rect, "Name", AvTextRole.Headline, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            subText = AvText.Make(Rect, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            costText = AvText.Make(Rect, "Cost", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight, false);
            AvText.Fit(nameText, false);
            nameText.overflowMode = subText.overflowMode = TextOverflowModes.Ellipsis;
            AvText.Fit(costText, false);
            rule = AvLay.Solid(Rect, "Rule", AvTheme.Hairline);
            Restyle();
        }

        public void Bind(string code, string name, string sub, string cost)
        {
            AvText.Set(codeText, code ?? "—");
            AvText.Set(nameText, (name ?? string.Empty).ToUpperInvariant());
            AvText.Set(subText, sub ?? string.Empty);
            AvText.Set(costText, cost ?? string.Empty);
            if (lastSlot.W > 40f) Place(lastSlot);
        }

        public override float Measure(float width) => BoxH + 10f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            float boxW = Mathf.Clamp(AvText.Width(codeText) + 22f, 68f, 150f);
            float costW = string.IsNullOrEmpty(costText.text) ? 0f : Mathf.Clamp(AvText.Width(costText) + 10f, 64f, 140f);
            float tx = boxW + 12f;
            float tw = Mathf.Max(80f, s.W - tx - costW - 8f);
            AvLay.Place(codeBox.rectTransform, 0f, 0f, boxW, BoxH);
            AvLay.Place(codeText.rectTransform, 4f, 0f, boxW - 8f, BoxH);
            AvLay.Place(nameText.rectTransform, tx, -2f, tw, 28f);
            AvLay.Place(subText.rectTransform, tx, 26f, tw, 18f);
            if (costW > 0f) AvLay.Place(costText.rectTransform, s.W - costW, 4f, costW, 34f);
            AvLay.Place(rule.rectTransform, 0f, BoxH + 7f, s.W, 1f);
        }

        public override void Restyle()
        {
            codeBox.Paint(AvInk.Inert, AvInk.Select);
            codeBox.BracketColor = AvInk.Select;
            codeText.color = AvInk.Ink;
            nameText.color = AvInk.Ink;
            subText.color = AvInk.Key;
            costText.color = AvInk.Select;
            rule.color = AvInk.Hairline;
        }
    }

    private sealed class RoleProfileStrip : AvPart
    {
        private const float Height = 30f;

        private readonly TMP_Text[] labels = new TMP_Text[4];
        private readonly Image[] tracks = new Image[4];
        private readonly Image[] fills = new Image[4];
        private readonly float[] shares = new float[4];
        private bool hasAny;
        private AvSlot lastSlot;

        public RoleProfileStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "RoleProfile");
            for (int i = 0; i < 4; i++)
            {
                labels[i] = AvText.Make(Rect, "RL" + i, AvTextRole.Micro, EncyclopediaLibrary.RoleNames[i], TextAlignmentOptions.TopLeft, false);
                tracks[i] = AvLay.Solid(Rect, "RT" + i, AvTheme.Hairline);
                fills[i] = AvLay.Solid(Rect, "RF" + i, Color.clear);
            }
            Restyle();
        }

        public void Bind(float[] weights)
        {
            float max = 0f;
            if (weights != null)
                for (int i = 0; i < 4 && i < weights.Length; i++)
                    max = Mathf.Max(max, weights[i]);
            hasAny = max > 0.001f;
            SetShown(hasAny);
            if (!hasAny) return;
            for (int i = 0; i < 4; i++)
                shares[i] = weights != null && i < weights.Length ? Mathf.Clamp01(weights[i] / max) : 0f;
            if (lastSlot.W > 40f) Place(lastSlot);
        }

        public override float Measure(float width) => hasAny ? Height : 0f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            if (!hasAny) return;
            float gap = 12f;
            float colW = (s.W - gap * 3f) * 0.25f;
            for (int i = 0; i < 4; i++)
            {
                float x = i * (colW + gap);
                AvLay.Place(labels[i].rectTransform, x, 2f, colW, 14f);
                AvLay.Place(tracks[i].rectTransform, x, 19f, colW, 4f);
                AvLay.Place(fills[i].rectTransform, x, 19f, colW * shares[i], 4f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++)
            {
                labels[i].color = AvInk.Dim;
                tracks[i].color = AvInk.Hairline.WithAlpha(0.55f);
                fills[i].color = AvInk.Key;
            }
        }
    }
}
