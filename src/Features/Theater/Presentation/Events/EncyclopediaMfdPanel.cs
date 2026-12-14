using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

/// <summary>
/// Docked Encyclopedia MFD panel (ENC) on the sidebar rail: fast live search, 8 shelves,
/// interactive 3D unit turntable, comparative telemetry bars, and 1-click FULL VIEW expansion
/// into the wide 2-pane Field Encyclopedia window.
/// </summary>
internal sealed class EncyclopediaMfdPanel : MfdPage
{
    private const int IndexPageSize = 6;

    private readonly EventsSettings settings;
    private readonly List<int> filtered = new List<int>(180);

    private readonly AvControl[] shelfButtons = new AvControl[EncyclopediaShelf.Count];
    private AvField searchField;
    private AvButtons clearSearchRow;

    // Selected detail views (only the active shelf's view is shown)
    private AvCard unitCard;
    private AvRow unitHeaderRow;
    private AvNote unitSubNote, unitDimsNote, unitDescNote;
    private EncyclopediaPreviewPlate previewPlate;
    private EncyclopediaSpecGrid specGrid;

    private EventDispatchCard eventCard;

    private AvCard docCard;
    private AvNote docCodeNote, docTitleNote, docBodyNote;

    // Paged index list
    private AvSection indexSection;
    private AvNote emptySearchNote;
    private readonly EventListRow[] indexRows = new EventListRow[IndexPageSize];
    private AvControl prevBtn, nextBtn;
    private AvNote pageNote;

    private int currentShelf = EncyclopediaShelf.Aircraft;
    private int selectedIndex;
    private int indexPage;
    private string query = string.Empty;
    private bool dirty = true;

    public EncyclopediaMfdPanel(EventsSettings eventsSettings)
        : base(MfdSlots.Encyclopedia, "Encyclopedia", "BoscaliEncyclopedia.Screen", false, MfdMount.Host | MfdMount.Wrap)
    {
        settings = eventsSettings;
        ShortName = "ENC";
        Rail = new MfdRailInfo("Encyclopedia", AvIcon.Database, MfdRailGroup.Aux, 0);
    }

    public override bool Enabled => true;
    protected override float RefreshInterval => 0.5f;

    protected override void Clear()
    {
        previewPlate?.Dispose();
        previewPlate = null;
        Array.Clear(shelfButtons, 0, shelfButtons.Length);
        searchField = null;
        clearSearchRow = null;
        unitCard = null;
        unitHeaderRow = null;
        unitSubNote = unitDimsNote = unitDescNote = null;
        specGrid = null;
        eventCard = null;
        docCard = null;
        docCodeNote = docTitleNote = docBodyNote = null;
        indexSection = null;
        emptySearchNote = null;
        Array.Clear(indexRows, 0, indexRows.Length);
        prevBtn = nextBtn = null;
        pageNote = null;
        dirty = true;
    }

    protected override void Compose(AvConsole console)
    {
        // Header-right FULL VIEW launcher into the wide 2-pane Encyclopedia window
        var fullAction = new FullViewHeaderPart(console.Root, OpenFullWindow);
        AvTip.Set(fullAction.Button.Rect, "Open the full-screen 2-pane Field Encyclopedia with wide 3D turntable.");
        console.HeaderRight(fullAction, 124f);

        AvFlow p = console.Page(0);

        // Two compact 4-button shelf rows (all 8 shelves, single-line, zero wrapping)
        var rowA = new AvControl.Spec[4];
        var rowB = new AvControl.Spec[4];
        for (int i = 0; i < 4; i++)
        {
            int sA = i, sB = i + 4;
            rowA[i] = new AvControl.Spec(EncyclopediaShelf.ShortNames[sA], () => SelectShelf(sA), AvButtonStyle.Quiet, EncyclopediaShelf.Icons[sA]);
            rowB[i] = new AvControl.Spec(EncyclopediaShelf.ShortNames[sB], () => SelectShelf(sB), AvButtonStyle.Quiet, EncyclopediaShelf.Icons[sB]);
        }
        AvControl[] ctrlsA = p.Buttons(rowA).Controls;
        AvControl[] ctrlsB = p.Buttons(rowB).Controls;
        for (int i = 0; i < 4; i++)
        {
            ctrlsA[i].SingleLine(); ctrlsA[i].Cue = AvUiCue.Navigate; shelfButtons[i] = ctrlsA[i];
            ctrlsB[i].SingleLine(); ctrlsB[i].Cue = AvUiCue.Navigate; shelfButtons[i + 4] = ctrlsB[i];
            AvTip.Set(ctrlsA[i].Rect, "Browse " + EncyclopediaShelf.Names[i] + ".");
            AvTip.Set(ctrlsB[i].Rect, "Browse " + EncyclopediaShelf.Names[i + 4] + ".");
        }

        // Live search input
        searchField = p.Add(new AvField(p.Content, "Search airframe, unit, weapon, event...", 48, OnSearchChanged, OnSearchChanged));
        clearSearchRow = p.Buttons(new AvControl.Spec("CLEAR FILTER", ClearSearch, AvButtonStyle.Quiet, AvIcon.X));
        clearSearchRow.Controls[0].SingleLine();
        clearSearchRow.SetShown(false);

        // Unit Recognition Card (shelves 0..4)
        unitCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, null, true));
        unitHeaderRow = unitCard.Flow.Add(new AvRow(unitCard.Flow.Content));
        unitSubNote = unitCard.Flow.Add(new AvNote(unitCard.Flow.Content, AvTextRole.Micro));
        previewPlate = unitCard.Flow.Add(new EncyclopediaPreviewPlate(unitCard.Flow.Content, "UnitPreview", 156f, 640, 320));
        specGrid = unitCard.Flow.Add(new EncyclopediaSpecGrid(unitCard.Flow.Content, "UnitSpecs", twoColumnLayout: false));
        unitDimsNote = unitCard.Flow.Add(new AvNote(unitCard.Flow.Content, AvTextRole.Micro));
        unitDescNote = unitCard.Flow.Add(new AvNote(unitCard.Flow.Content, AvTextRole.ProseSmall));

        // Event Dossier Card (shelf 5)
        eventCard = p.Add(new EventDispatchCard(p.Content, "EncycEventCard"));
        eventCard.SetShown(false);

        // Editorial Doc Card (shelves 6..7)
        docCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, null, true));
        docCodeNote = docCard.Flow.Add(new AvNote(docCard.Flow.Content, AvTextRole.Micro));
        docTitleNote = docCard.Flow.Add(new AvNote(docCard.Flow.Content, AvTextRole.Title));
        docBodyNote = docCard.Flow.Add(new AvNote(docCard.Flow.Content, AvTextRole.ProseSmall));
        docCard.SetShown(false);

        // Compact Paged Index
        indexSection = p.Section(AvIcon.ListDetails, "INDEX", "0 ENTRIES");
        emptySearchNote = p.Add(new AvNote(p.Content, AvTextRole.Micro));
        emptySearchNote.Set("No entries match your search.");
        emptySearchNote.SetShown(false);

        for (int i = 0; i < IndexPageSize; i++)
        {
            int slot = i;
            indexRows[i] = p.Add(new EventListRow(p.Content, "IndexRow" + i, () => PickIndexSlot(slot)));
            indexRows[i].SetShown(false);
        }

        AvButtons nav = p.Buttons(
            new AvControl.Spec("PREV", () => StepPage(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec("NEXT", () => StepPage(1), AvButtonStyle.Quiet, AvIcon.ChevronRight, iconRight: true));
        prevBtn = nav.Controls[0];
        nextBtn = nav.Controls[1];
        pageNote = p.Add(new AvNote(p.Content, AvTextRole.Micro));

        dirty = true;
    }

    public override void Refresh()
    {
        if (Console == null) return;
        EncyclopediaLibrary.Shared.EnsureLoaded();
        if (!dirty && filtered.Count > 0) return;
        dirty = false;
        RebuildView();
    }

    private void SelectShelf(int shelf)
    {
        if (shelf < 0 || shelf >= EncyclopediaShelf.Count) return;
        currentShelf = shelf;
        indexPage = 0;
        EncyclopediaLibrary.Shared.Filter(currentShelf, query, EncyclopediaSort.Default, filtered);
        selectedIndex = filtered.Count > 0 ? filtered[0] : 0;
        RebuildView();
    }

    private void OnSearchChanged(string next)
    {
        string trimmed = next ?? string.Empty;
        if (string.Equals(trimmed, query, StringComparison.Ordinal)) return;
        query = trimmed;
        indexPage = 0;
        EncyclopediaLibrary.Shared.Filter(currentShelf, query, EncyclopediaSort.Default, filtered);
        if (filtered.Count > 0 && !filtered.Contains(selectedIndex))
            selectedIndex = filtered[0];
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

    private void RebuildView()
    {
        EncyclopediaLibrary lib = EncyclopediaLibrary.Shared;
        lib.Filter(currentShelf, query, EncyclopediaSort.Default, filtered);
        if (filtered.Count > 0 && !filtered.Contains(selectedIndex))
            selectedIndex = filtered[0];

        for (int i = 0; i < shelfButtons.Length; i++)
            if (shelfButtons[i] != null) shelfButtons[i].Latched = i == currentShelf;

        bool hasQuery = !string.IsNullOrEmpty(query.Trim());
        clearSearchRow?.SetShown(hasQuery);

        bool hasSelection = filtered.Count > 0;
        bool isUnit = hasSelection && currentShelf < EncyclopediaShelf.Units;
        bool isEvent = hasSelection && currentShelf == EncyclopediaShelf.Events;
        bool isDoc = hasSelection && currentShelf >= EncyclopediaShelf.World;

        unitCard.SetShown(isUnit);
        eventCard.SetShown(isEvent);
        docCard.SetShown(isDoc);

        if (isUnit) BindUnit(lib, lib.Unit(currentShelf, selectedIndex));
        else if (isEvent) BindEvent(WarEventCatalog.All[Mathf.Clamp(selectedIndex, 0, WarEventCatalog.All.Length - 1)]);
        else if (isDoc) BindDoc(currentShelf, selectedIndex);

        int totalPages = Mathf.Max(1, (filtered.Count + IndexPageSize - 1) / IndexPageSize);
        indexPage = Mathf.Clamp(indexPage, 0, totalPages - 1);
        int start = indexPage * IndexPageSize;

        indexSection.SetCaption(EncyclopediaShelf.Names[currentShelf] + " · " + filtered.Count.ToString(CultureInfo.InvariantCulture));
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
                indexRows[i].Bind(EncyclopediaShelf.Icons[currentShelf], u.Name, meta, u.Code, AvState.Info, isSel);
            }
            else if (currentShelf == EncyclopediaShelf.Events)
            {
                WarEventDef ev = WarEventCatalog.All[itemIdx];
                indexRows[i].Bind(EventArt.IconFor(ev.Category), ev.Title, ev.BuildSummary(strength),
                    WarEventCatalog.TierLabel(ev.Tier), EventArt.AccentFor(ev), isSel);
            }
            else
            {
                EncyclopediaDocEntry[] docs = currentShelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
                EncyclopediaDocEntry d = docs[itemIdx];
                indexRows[i].Bind(EncyclopediaShelf.Icons[currentShelf], d.Title, d.Code, "FILE", AvState.Info, isSel);
            }
        }

        prevBtn.Interactable = indexPage > 0;
        nextBtn.Interactable = indexPage + 1 < totalPages;
        pageNote.Set("Page " + (indexPage + 1).ToString(CultureInfo.InvariantCulture) + " of " +
                     totalPages.ToString(CultureInfo.InvariantCulture) + " · Drag 3D plate to orbit or press FULL VIEW.");
        Console.Footer.Set(EncyclopediaShelf.Names[currentShelf] + " · " +
            filtered.Count.ToString(CultureInfo.InvariantCulture) + " entries indexed.", AvState.Info);
        Console.Page(0).RequestRelayout();
    }

    private void BindUnit(EncyclopediaLibrary lib, EncyclopediaUnitRecord u)
    {
        if (u == null) return;
        string costText = u.Figures.Length > 0 ? u.Figures[u.Figures.Length - 1].Text + " " + u.Figures[u.Figures.Length - 1].Unit : string.Empty;
        unitHeaderRow.Set(u.Name.ToUpperInvariant(), u.Code, costText, AvState.Info);

        string sub = EncyclopediaLibrary.RoleName(u.Role);
        if (!string.IsNullOrEmpty(u.Reported) && !string.Equals(u.Reported, u.Name, StringComparison.OrdinalIgnoreCase))
            sub += " · REPORTED \"" + u.Reported.ToUpperInvariant() + "\"";
        if (!string.IsNullOrEmpty(u.Detail))
            sub += " · " + u.Detail;
        unitSubNote.Set(sub);

        previewPlate.ShowUnit(u, resetAngle: true);
        specGrid.Bind(lib, currentShelf, u, maxItems: 6);

        bool hasDims = u.Length > 0.1f || u.Span > 0.1f || u.Height > 0.1f;
        unitDimsNote.SetShown(hasDims);
        if (hasDims)
            unitDimsNote.Set("DIMENSIONS  L " + u.Length.ToString("0.0", CultureInfo.InvariantCulture) + " m · W " +
                             u.Span.ToString("0.0", CultureInfo.InvariantCulture) + " m · H " +
                             u.Height.ToString("0.0", CultureInfo.InvariantCulture) + " m");

        bool hasNotes = !string.IsNullOrEmpty(u.Notes);
        unitDescNote.SetShown(hasNotes);
        if (hasNotes) unitDescNote.Set(u.Notes);
    }

    private void BindEvent(WarEventDef ev)
    {
        bool pics = settings == null || settings.PicturesEnabled.Value;
        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        eventCard.Bind(
            ev.PosterId, pics, EventArt.IconFor(ev.Category),
            WarEventCatalog.TierLabel(ev.Tier) + " · " + WarEventCatalog.CategoryLabel(ev.Category),
            EventArt.Clock(ev.DurationS),
            ev.Title,
            "TARGET · " + WarEventCatalog.TargetLabel(ev.Target),
            ev.Briefing, ev.Modifiers, strength, EventArt.AccentFor(ev));
    }

    private void BindDoc(int shelf, int index)
    {
        EncyclopediaDocEntry[] docs = shelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
        EncyclopediaDocEntry d = docs[Mathf.Clamp(index, 0, docs.Length - 1)];
        docCodeNote.Set(d.Code);
        docTitleNote.Set(d.Title);
        docBodyNote.Set(d.Body);
    }

    private sealed class FullViewHeaderPart : AvPart
    {
        public readonly AvControl Button;

        public FullViewHeaderPart(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "FullViewAction");
            Button = AvControl.Make(Rect, new AvControl.Spec("FULL VIEW", onClick, AvButtonStyle.Primary, AvIcon.Maximize));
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
}
