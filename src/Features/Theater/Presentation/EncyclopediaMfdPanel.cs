using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Lean docked Encyclopedia MFD quick-index (ENC) on the AUX rail: fast live search, 8 shelves
/// (EVN shelf gated on EventsSettings.Enabled), compact selected summary card, and 1-click FULL VIEW
/// launcher into the wide 2-pane Field Encyclopedia window (which owns the single lazy 3D turntable rig).
/// </summary>
internal sealed class EncyclopediaMfdPanel : MfdPage
{
    private const int IndexPageSize = 6;

    private readonly EventsSettings settings;
    private readonly List<int> filtered = new List<int>(180);

    private readonly AvControl[] shelfButtons = new AvControl[EncyclopediaShelf.Count];
    private AvField searchField;
    private AvButtons clearSearchRow;

    // Compact unified selected-entry summary card (3D turntable & full specs live in EncyclopediaWindow)
    private AvCard summaryCard;
    private AvRow summaryHeaderRow;
    private AvNote summarySubNote, summaryBodyNote;
    private AvControl openFullBtn;

    // Paged index list
    private AvSection indexSection;
    private AvNote emptySearchNote;
    private readonly IndexRow[] indexRows = new IndexRow[IndexPageSize];
    private AvControl prevBtn, nextBtn;

    private int currentShelf = EncyclopediaShelf.Aircraft;
    private int selectedIndex;
    private int indexPage;
    private string query = string.Empty;
    private bool dirty = true;
    private bool lastEventsEnabled = true;

    public EncyclopediaMfdPanel(EventsSettings eventsSettings)
        : base(MfdSlots.Encyclopedia, MfdStrings.Encyclopedia.Title, "BoscaliEncyclopedia.Screen", false, MfdMount.Host | MfdMount.Wrap)
    {
        settings = eventsSettings;
        Rail = new MfdRailInfo(MfdStrings.Encyclopedia.Title, AvIcon.Codex, MfdRailGroup.Aux, 0);
    }

    public override bool Enabled => true;
    protected override float RefreshInterval => 1.0f;
    private bool EventsEnabled => settings == null || settings.Enabled.Value;

    protected override void Clear()
    {
        Array.Clear(shelfButtons, 0, shelfButtons.Length);
        searchField = null;
        clearSearchRow = null;
        summaryCard = null;
        summaryHeaderRow = null;
        summarySubNote = summaryBodyNote = null;
        openFullBtn = null;
        indexSection = null;
        emptySearchNote = null;
        Array.Clear(indexRows, 0, indexRows.Length);
        prevBtn = nextBtn = null;
        dirty = true;
    }

    protected override void Compose(AvConsole console)
    {
        var fullAction = new FullViewHeaderPart(console.Root, OpenFullWindow);
        AvTip.Set(fullAction.Button.Rect, MfdStrings.Encyclopedia.FullViewTip);
        console.HeaderRight(fullAction, 136f);

        AvFlow p = console.Page(0);

        var rowA = new AvControl.Spec[4];
        var rowB = new AvControl.Spec[4];
        for (int i = 0; i < 4; i++)
        {
            int sA = i, sB = i + 4;
            rowA[i] = new AvControl.Spec(EncyclopediaShelf.ShortNames[sA], () => SelectShelf(sA), AvButtonStyle.Default, EncyclopediaShelf.Icons[sA]);
            rowB[i] = new AvControl.Spec(EncyclopediaShelf.ShortNames[sB], () => SelectShelf(sB), AvButtonStyle.Default, EncyclopediaShelf.Icons[sB]);
        }
        AvControl[] ctrlsA = p.Buttons(rowA).Controls;
        AvControl[] ctrlsB = p.Buttons(rowB).Controls;
        for (int i = 0; i < 4; i++)
        {
            ctrlsA[i].SingleLine(); ctrlsA[i].Cue = AvUiCue.Navigate; shelfButtons[i] = ctrlsA[i];
            ctrlsB[i].SingleLine(); ctrlsB[i].Cue = AvUiCue.Navigate; shelfButtons[i + 4] = ctrlsB[i];
            AvTip.Set(ctrlsA[i].Rect, MfdStrings.Encyclopedia.BrowseShelfTip(EncyclopediaShelf.Names[i]));
            AvTip.Set(ctrlsB[i].Rect, MfdStrings.Encyclopedia.BrowseShelfTip(EncyclopediaShelf.Names[i + 4]));
        }

        searchField = p.Add(new AvField(p.Content, MfdStrings.Encyclopedia.SearchPlaceholder, 48, OnSearchChanged, OnSearchChanged));
        clearSearchRow = p.Buttons(new AvControl.Spec(MfdStrings.Encyclopedia.ClearFilter, ClearSearch, AvButtonStyle.Quiet, AvIcon.X));
        clearSearchRow.Controls[0].SingleLine();
        clearSearchRow.SetShown(false);

        summaryCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, null, false));
        summaryHeaderRow = summaryCard.Flow.Add(new AvRow(summaryCard.Flow.Content));
        summarySubNote = summaryCard.Flow.Add(new AvNote(summaryCard.Flow.Content, AvTextRole.Micro));
        summaryBodyNote = summaryCard.Flow.Add(new AvNote(summaryCard.Flow.Content, AvTextRole.ProseSmall));
        AvButtons openRow = summaryCard.Flow.Buttons(
            new AvControl.Spec(MfdStrings.Encyclopedia.OpenTurntable, OpenFullWindow, AvButtonStyle.Primary, AvIcon.Maximize));
        openFullBtn = openRow.Controls[0];
        openFullBtn.SingleLine();
        openFullBtn.Cue = AvUiCue.Open;

        indexSection = p.Section(AvIcon.ListDetails, MfdStrings.Encyclopedia.Index, MfdStrings.Encyclopedia.ZeroEntries);
        emptySearchNote = p.Add(new AvNote(p.Content, AvTextRole.Micro));
        emptySearchNote.Set(MfdStrings.Encyclopedia.EmptyFilter);
        emptySearchNote.SetShown(false);

        for (int i = 0; i < IndexPageSize; i++)
        {
            int slot = i;
            indexRows[i] = p.Add(new IndexRow(p.Content, "IndexRow" + i, () => PickIndexSlot(slot)));
            indexRows[i].SetShown(false);
        }

        AvButtons nav = p.Buttons(
            new AvControl.Spec(MfdStrings.Console.Prev, () => StepPage(-1), AvButtonStyle.Default, AvIcon.ChevronLeft),
            new AvControl.Spec(MfdStrings.Console.Next, () => StepPage(1), AvButtonStyle.Default, AvIcon.ChevronRight, iconRight: true));
        prevBtn = nav.Controls[0];
        nextBtn = nav.Controls[1];
        AvTip.Set(prevBtn.Rect, MfdStrings.EncyclopediaPanel.PrevPageTip);
        AvTip.Set(nextBtn.Rect, MfdStrings.EncyclopediaPanel.NextPageTip);

        lastEventsEnabled = EventsEnabled;
        dirty = true;
    }

    public override void Refresh()
    {
        if (Console == null) return;
        EncyclopediaLibrary lib = EncyclopediaLibrary.Shared;
        lib.EnsureLoaded();
        bool evOn = EventsEnabled;
        if (evOn != lastEventsEnabled)
        {
            lastEventsEnabled = evOn;
            dirty = true;
        }
        if (!dirty && (filtered.Count > 0 || lib.Loaded)) return;
        dirty = false;
        RebuildView();
    }

    private void SelectShelf(int shelf)
    {
        if (shelf < 0 || shelf >= EncyclopediaShelf.Count) return;
        if (shelf == EncyclopediaShelf.Events && !EventsEnabled) return;
        currentShelf = shelf;
        indexPage = 0;
        RebuildView(resetSelection: true);
    }

    private void OnSearchChanged(string next)
    {
        string trimmed = next ?? string.Empty;
        if (string.Equals(trimmed, query, StringComparison.Ordinal)) return;
        query = trimmed;
        indexPage = 0;
        RebuildView();
    }

    private void ClearSearch()
    {
        if (searchField != null) searchField.Text = string.Empty;
        OnSearchChanged(string.Empty);
    }

    private void PickIndexSlot(int slot)
    {
        int i = indexPage * IndexPageSize + slot;
        if (i < 0 || i >= filtered.Count) return;
        selectedIndex = filtered[i];
        RebuildView();
    }

    private void StepPage(int delta)
    {
        int totalPages = Mathf.Max(1, (filtered.Count + IndexPageSize - 1) / IndexPageSize);
        int next = Mathf.Clamp(indexPage + delta, 0, totalPages - 1);
        if (next == indexPage) return;
        indexPage = next;
        RebuildView();
    }

    private void OpenFullWindow() =>
        EncyclopediaWindow.OpenTo(currentShelf, selectedIndex, query);

    private void RebuildView(bool resetSelection = false)
    {
        bool evOn = EventsEnabled;
        if (!evOn && currentShelf == EncyclopediaShelf.Events)
        {
            currentShelf = EncyclopediaShelf.Aircraft;
            indexPage = 0;
            resetSelection = true;
        }

        EncyclopediaLibrary lib = EncyclopediaLibrary.Shared;
        lib.Filter(currentShelf, query, EncyclopediaSort.Default, filtered);
        if (resetSelection)
            selectedIndex = filtered.Count > 0 ? filtered[0] : 0;
        else if (filtered.Count > 0 && !filtered.Contains(selectedIndex))
            selectedIndex = filtered[0];

        for (int i = 0; i < shelfButtons.Length; i++)
        {
            if (shelfButtons[i] == null) continue;
            bool allow = i != EncyclopediaShelf.Events || evOn;
            shelfButtons[i].Interactable = allow;
            shelfButtons[i].Latched = allow && i == currentShelf;
            if (i == EncyclopediaShelf.Events)
                AvTip.Set(shelfButtons[i].Rect, evOn
                    ? MfdStrings.Encyclopedia.BrowseShelfTip(EncyclopediaShelf.Names[i])
                    : MfdStrings.Encyclopedia.EventsDisabledTip);
        }

        bool hasQuery = !string.IsNullOrEmpty(query.Trim());
        clearSearchRow?.SetShown(hasQuery);

        bool hasSelection = filtered.Count > 0;
        bool isUnit = hasSelection && currentShelf < EncyclopediaShelf.Units;
        bool isEvent = hasSelection && currentShelf == EncyclopediaShelf.Events;
        bool isDoc = hasSelection && currentShelf >= EncyclopediaShelf.World;

        summaryCard.SetShown(hasSelection);
        if (isUnit) BindUnitSummary(lib.Unit(currentShelf, selectedIndex));
        else if (isEvent) BindEventSummary(WarEventCatalog.All[Mathf.Clamp(selectedIndex, 0, WarEventCatalog.All.Length - 1)]);
        else if (isDoc) BindDocSummary(currentShelf, selectedIndex);

        int totalPages = Mathf.Max(1, (filtered.Count + IndexPageSize - 1) / IndexPageSize);
        indexPage = Mathf.Clamp(indexPage, 0, totalPages - 1);
        int start = indexPage * IndexPageSize;

        string countStr = filtered.Count.ToString(CultureInfo.InvariantCulture);
        string pStr = (indexPage + 1).ToString(CultureInfo.InvariantCulture);
        string tStr = totalPages.ToString(CultureInfo.InvariantCulture);
        indexSection.SetCaption(totalPages > 1
            ? MfdStrings.EncyclopediaPanel.IndexHeaderPaged(EncyclopediaShelf.Names[currentShelf], countStr, MfdStrings.Encyclopedia.PageSlash(pStr, tStr))
            : MfdStrings.EncyclopediaPanel.IndexHeader(EncyclopediaShelf.Names[currentShelf], countStr));
        emptySearchNote.SetShown(!hasSelection);

        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        for (int i = 0; i < IndexPageSize; i++)
        {
            int fi = start + i;
            bool show = fi < filtered.Count;
            indexRows[i].SetShown(show);
            if (!show) continue;
            int itemIdx = filtered[fi];
            bool isSel = itemIdx == selectedIndex;

            if (currentShelf < EncyclopediaShelf.Units)
            {
                EncyclopediaUnitRecord u = lib.Unit(currentShelf, itemIdx);
                string meta = !string.IsNullOrEmpty(u.Brief) ? u.Brief : EncyclopediaLibrary.RoleName(u.Role);
                indexRows[i].Bind(u.Name, meta, u.Code, AvState.Info, isSel);
            }
            else if (currentShelf == EncyclopediaShelf.Events)
            {
                WarEventDef ev = WarEventCatalog.All[itemIdx];
                indexRows[i].Bind(ev.Title, ev.BuildSummary(strength),
                    WarEventCatalog.TierLabel(ev.Tier), EventArt.AccentFor(ev), isSel);
            }
            else
            {
                EncyclopediaDocEntry[] docs = currentShelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
                EncyclopediaDocEntry d = docs[itemIdx];
                indexRows[i].Bind(d.Title, d.Code, MfdStrings.Encyclopedia.FileBadge, AvState.Info, isSel);
            }
        }

        prevBtn.Interactable = indexPage > 0;
        nextBtn.Interactable = indexPage + 1 < totalPages;
        Console.Footer.Set(string.Empty, AvState.Inert);
        Console.Page(0).RequestRelayout();
    }

    private void BindUnitSummary(EncyclopediaUnitRecord u)
    {
        if (u == null) return;
        string costText = u.Figures.Length > 0 ? u.Figures[u.Figures.Length - 1].Text + " " + u.Figures[u.Figures.Length - 1].Unit : string.Empty;
        summaryHeaderRow.Set(u.Name.ToUpperInvariant(), u.Code, costText, AvState.Info);

        string sub = EncyclopediaLibrary.RoleName(u.Role);
        if (!string.IsNullOrEmpty(u.Reported) && !string.Equals(u.Reported, u.Name, StringComparison.OrdinalIgnoreCase))
            sub += MfdStrings.Encyclopedia.ReportedCompact(u.Reported.ToUpperInvariant());
        if (!string.IsNullOrEmpty(u.Detail))
            sub += " · " + u.Detail;
        if (u.Length > 0.1f || u.Span > 0.1f || u.Height > 0.1f)
            sub += "\n" + MfdStrings.Encyclopedia.DimensionsCompact(
                u.Length.ToString("0.0", CultureInfo.InvariantCulture),
                u.Span.ToString("0.0", CultureInfo.InvariantCulture),
                u.Height.ToString("0.0", CultureInfo.InvariantCulture));
        summarySubNote.Set(sub);

        string body = !string.IsNullOrEmpty(u.Notes) ? u.Notes : u.Brief;
        bool hasBody = !string.IsNullOrEmpty(body);
        summaryBodyNote.SetShown(hasBody);
        if (hasBody) summaryBodyNote.Set(body);
        openFullBtn.Label = MfdStrings.Encyclopedia.OpenTurntable;
    }

    private void BindEventSummary(WarEventDef ev)
    {
        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        summaryHeaderRow.Set(ev.Title, WarEventCatalog.TierLabel(ev.Tier) + " · " + WarEventCatalog.CategoryLabel(ev.Category),
            EventArt.Clock(ev.DurationS), EventArt.AccentFor(ev));
        summarySubNote.Set(MfdStrings.Encyclopedia.TargetShort(WarEventCatalog.TargetLabel(ev.Target)) + " · " + ev.BuildSummary(strength));
        summaryBodyNote.SetShown(!string.IsNullOrEmpty(ev.Briefing));
        if (!string.IsNullOrEmpty(ev.Briefing)) summaryBodyNote.Set(ev.Briefing);
        openFullBtn.Label = MfdStrings.Encyclopedia.OpenDossier;
    }

    private void BindDocSummary(int shelf, int index)
    {
        EncyclopediaDocEntry[] docs = shelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
        EncyclopediaDocEntry d = docs[Mathf.Clamp(index, 0, docs.Length - 1)];
        summaryHeaderRow.Set(d.Title, d.Code, MfdStrings.Encyclopedia.FileBadge, AvState.Info);
        summarySubNote.Set(EncyclopediaShelf.Names[shelf]);
        summaryBodyNote.SetShown(!string.IsNullOrEmpty(d.Body));
        if (!string.IsNullOrEmpty(d.Body)) summaryBodyNote.Set(d.Body);
        openFullBtn.Label = MfdStrings.Encyclopedia.OpenDossier;
    }

    private sealed class FullViewHeaderPart : AvPart
    {
        public readonly AvControl Button;

        public FullViewHeaderPart(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "FullViewAction");
            Button = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Encyclopedia.FullView, onClick, AvButtonStyle.Quiet, AvIcon.Maximize));
            Button.SingleLine();
            Button.Cue = AvUiCue.Open;
        }

        public override float Measure(float width) => 26f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(Button.Rect, 0f, 0f, s.W, s.H);
        }

        public override void Restyle() => Button.Restyle();
    }

    private sealed class IndexRow : AvPart
    {
        private const float Height = 40f;
        private readonly AvFrame frame;
        private readonly TMP_Text titleText, metaText, tagText;
        private bool selected, hover;
        private AvState accent = AvState.Inert;

        public IndexRow(RectTransform parent, string name, Action onClick)
        {
            Rect = AvLay.Child(parent, name);
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);

            titleText = AvText.Make(Rect, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            metaText = AvText.Make(Rect, "Meta", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            tagText = AvText.Make(Rect, "Tag", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight, false);
            titleText.overflowMode = TextOverflowModes.Ellipsis;
            metaText.overflowMode = TextOverflowModes.Ellipsis;
            AvText.Fit(tagText, false);

            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = _ => onClick?.Invoke();
            hit.Cue = AvUiCue.Press;
            Restyle();
        }

        public void Bind(string title, string meta, string rightTag, AvState rowAccent, bool isSelected)
        {
            AvText.Set(titleText, title ?? string.Empty);
            AvText.Set(metaText, meta ?? string.Empty);
            AvText.Set(tagText, rightTag ?? string.Empty);
            if (accent != rowAccent || selected != isSelected)
            {
                accent = rowAccent;
                selected = isSelected;
                Restyle();
            }
        }

        public override float Measure(float width) => Height;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tagW = Mathf.Clamp(AvText.Width(tagText) + 6f, 44f, 108f);
            float textW = Mathf.Max(60f, s.W - 11f - tagW - 14f);
            AvLay.Place(titleText.rectTransform, 11f, 3f, textW, 18f);
            AvLay.Place(metaText.rectTransform, 11f, 20f, textW, 18f);
            AvLay.Place(tagText.rectTransform, s.W - tagW - 10f, 0f, tagW, s.H);
        }

        public override void Restyle()
        {
            Color acc = accent == AvState.Inert ? AvInk.Dim : AvInk.State(accent);
            Color back = selected ? AvInk.Select.WithAlpha(0.18f) : hover ? AvInk.Raised : AvInk.Surface;
            float nextStroke = selected || hover ? 1f : 0f;
            bool strokeChanged = !Mathf.Approximately(frame.Stroke, nextStroke);
            frame.Stroke = nextStroke;
            Color border = selected ? AvInk.Select : hover ? AvInk.Frame : Color.clear;
            frame.Paint(back, border);
            if (strokeChanged) frame.SetVerticesDirty();
            frame.SetLeftBar(selected ? 2.5f : 0f, selected ? AvInk.Select : Color.clear);
            titleText.color = AvInk.Ink;
            metaText.color = AvInk.Dim;
            tagText.color = selected ? AvInk.Select : acc;
        }
    }
}
