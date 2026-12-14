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
/// Post-rework Events MFD panel (EVN): live world-event dispatch + mission history on DISPATCH,
/// and filterable 42-event catalog with full poster dossiers on DOSSIERS.
/// </summary>
internal sealed class EventsMfdPanel : MfdPage
{
    private const int TabDispatch = 0;
    private const int TabDossiers = 1;
    private const int HistorySlots = 8;
    private const int CatalogPageSize = 7;

    private static readonly string[] TierFilterLabels = { "ALL", "SUPER", "MEDIUM", "MINOR" };

    private readonly EventsSettings settings;
    private readonly List<int> filteredCatalog = new List<int>(64);

    // Header
    private AvControl encycHeaderBtn;

    // Tab 0: DISPATCH
    private AvRow cabinetAlert;
    private EventDispatchCard liveCard;
    private AvCard quietCard;
    private AvNote quietTitle, quietBody;
    private AvRow quietPostureRow;
    private AvSection historySection;
    private AvNote historyEmpty;
    private readonly EventListRow[] historyRows = new EventListRow[HistorySlots];

    // Tab 1: DOSSIERS
    private AvSegmented tierStrip;
    private EventDispatchCard dossierCard;
    private AvControl openInEncycBtn;
    private AvSection catalogSection;
    private readonly EventListRow[] catalogRows = new EventListRow[CatalogPageSize];
    private AvControl prevPageBtn, nextPageBtn;
    private AvNote pageCounter;

    private int tierFilter;
    private int catalogPage;
    private int selectedCatalogIndex;
    private int lastHistoryRev = -1;
    private int lastWarRev = -1;
    private bool lastPictures = true;

    public EventsMfdPanel(EventsSettings eventsSettings)
        : base(MfdSlots.Events, "Events", "BoscaliEvents.Screen", false, MfdMount.Host | MfdMount.Wrap,
            (AvIcon.Broadcast, "DISPATCH"), (AvIcon.ListDetails, "DOSSIERS"))
    {
        settings = eventsSettings;
        ShortName = "EVN";
        Rail = new MfdRailInfo("Events", AvIcon.Broadcast, MfdRailGroup.War, 4);
    }

    public override bool Enabled =>
        MissionProfile.AllowsModule("events") &&
        (settings == null || settings.Enabled.Value);

    protected override float RefreshInterval => 0.35f;

    protected override void Clear()
    {
        encycHeaderBtn = null;
        cabinetAlert = null;
        liveCard = null;
        quietCard = null;
        quietTitle = quietBody = null;
        quietPostureRow = null;
        historySection = null;
        historyEmpty = null;
        Array.Clear(historyRows, 0, historyRows.Length);

        tierStrip = null;
        dossierCard = null;
        openInEncycBtn = null;
        catalogSection = null;
        Array.Clear(catalogRows, 0, catalogRows.Length);
        prevPageBtn = nextPageBtn = null;
        pageCounter = null;
        lastHistoryRev = lastWarRev = -1;
    }

    protected override void Compose(AvConsole console)
    {
        console.SetTabTip(TabDispatch, "Live theater event dispatch, modifiers, and mission history.");
        console.SetTabTip(TabDossiers, "Browse all authored theater events and modifier dossiers.");
        console.PageChanged += _ => RefreshSoon();

        // Compact header action button to pop open the full Encyclopedia reading room
        var headerAction = new HeaderButtonPart(console.Root, "ENCYCLOPEDIA", AvIcon.Database, OpenEncyclopediaForCurrent);
        encycHeaderBtn = headerAction.Button;
        AvTip.Set(encycHeaderBtn.Rect, "Open the full Field Encyclopedia (units, ordnance, events, manual).");
        console.HeaderRight(headerAction, 142f);

        ComposeDispatch(console.Page(TabDispatch));
        ComposeDossiers(console.Page(TabDossiers));
        RebuildFilter();
    }

    private void ComposeDispatch(AvFlow p)
    {
        cabinetAlert = p.Add(new AvRow(p.Content));
        AvControl decide = cabinetAlert.AddTrailing(new AvControl.Spec("DECIDE", () => AvConsole.Open("FAC", "POLITICS"),
            AvButtonStyle.Primary, AvIcon.ArrowRight, iconRight: true));
        decide.SingleLine();
        AvTip.Set(decide.Rect, "Jump to Faction > Politics to resolve the cabinet decision.");
        cabinetAlert.SetShown(false);

        liveCard = p.Add(new EventDispatchCard(p.Content, "LiveEventCard"));
        liveCard.SetShown(false);

        quietCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, null, true));
        quietTitle = quietCard.Flow.Add(new AvNote(quietCard.Flow.Content, AvTextRole.Title));
        quietBody = quietCard.Flow.Add(new AvNote(quietCard.Flow.Content, AvTextRole.ProseSmall));
        quietPostureRow = quietCard.Flow.Add(new AvRow(quietCard.Flow.Content));

        historySection = p.Section(AvIcon.History, "MISSION LOG", "0 RECORDED");
        historyEmpty = p.Add(new AvNote(p.Content, AvTextRole.Micro));
        historyEmpty.Set("No completed events yet this mission. Active dispatches are logged when they rotate.");
        for (int i = 0; i < HistorySlots; i++)
        {
            int slot = i;
            historyRows[i] = p.Add(new EventListRow(p.Content, "HistoryRow" + i, () => OpenHistoryRow(slot)));
            historyRows[i].SetShown(false);
        }
    }

    private void ComposeDossiers(AvFlow p)
    {
        tierStrip = p.Add(new AvSegmented(p.Content, "TIER", TierFilterLabels,
            () => tierFilter,
            idx =>
            {
                tierFilter = idx;
                catalogPage = 0;
                RebuildFilter();
                if (filteredCatalog.Count > 0 && !filteredCatalog.Contains(selectedCatalogIndex))
                    selectedCatalogIndex = filteredCatalog[0];
                RefreshDossiers(force: true);
            }));

        dossierCard = p.Add(new EventDispatchCard(p.Content, "DossierCard"));

        AvButtons actions = p.Buttons(
            new AvControl.Spec("OPEN IN ENCYCLOPEDIA", OpenSelectedInEncyclopedia, AvButtonStyle.Quiet, AvIcon.Database));
        openInEncycBtn = actions.Controls[0];
        openInEncycBtn.SingleLine();

        catalogSection = p.Section(AvIcon.ListDetails, "EVENT ARCHIVE", "0 / 0");
        for (int i = 0; i < CatalogPageSize; i++)
        {
            int slot = i;
            catalogRows[i] = p.Add(new EventListRow(p.Content, "CatalogRow" + i, () => PickCatalogSlot(slot)));
            catalogRows[i].SetShown(false);
        }

        AvButtons nav = p.Buttons(
            new AvControl.Spec("PREV", () => StepCatalogPage(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec("NEXT", () => StepCatalogPage(1), AvButtonStyle.Quiet, AvIcon.ChevronRight, iconRight: true));
        prevPageBtn = nav.Controls[0];
        nextPageBtn = nav.Controls[1];
        pageCounter = p.Add(new AvNote(p.Content, AvTextRole.Micro));
    }

    public override void Refresh()
    {
        if (Console == null) return;
        bool pictures = settings == null || settings.PicturesEnabled.Value;
        bool picsChanged = pictures != lastPictures;
        lastPictures = pictures;

        if (Console.CurrentPage == TabDispatch) RefreshDispatch(pictures);
        else RefreshDossiers(picsChanged);
    }

    private void RefreshDispatch(bool pictures)
    {
        WarSpineService spine = WarSpineService.Active;
        WarStateAdapters adapters = spine != null ? spine.Adapters : null;
        float strength = settings != null ? settings.EffectStrength.Value : 1f;

        // Cabinet decision banner
        bool hasCabinet = false;
        if (WarState.Available && WarState.LocalSide != 0)
        {
            WarCabinetCardView card = WarState.GetCabinetCard(WarState.LocalSide);
            if (card.Valid && card.ChosenIndex < 0)
            {
                hasCabinet = true;
                cabinetAlert.Set("CABINET DECISION", card.Title,
                    EventArt.Clock(card.ExpiresAt - WarState.GameTime), AvState.Caution);
            }
        }
        cabinetAlert.SetShown(hasCabinet);

        // Live world event
        WarSnapshotView snap = WarState.Available ? WarState.Snapshot : default;
        WarWorldEventView ev = snap.ActiveWorldEvent;
        bool active = WarState.Available && ev.Active && !string.IsNullOrEmpty(ev.Id);
        liveCard.SetShown(active);
        quietCard.SetShown(!active);

        if (active)
        {
            WarEventDef def = WarEventCatalog.Find(ev.Id);
            float dur = Mathf.Max(1f, ev.EndsAt - ev.StartedAt);
            float left = Mathf.Max(0f, ev.EndsAt - WarState.GameTime);
            string badge = def != null
                ? WarEventCatalog.TierLabel(def.Tier) + " · " + WarEventCatalog.CategoryLabel(def.Category)
                : "WORLD EVENT";
            string target = spine != null ? spine.SideDisplayName(ev.TargetSide)
                : ev.TargetSide == 0 ? "ALL THEATER" : "SIDE " + ev.TargetSide;
            string briefing = def != null ? def.Briefing : ev.Summary;
            WarEventMod[] mods = def != null ? def.Modifiers : Array.Empty<WarEventMod>();
            AvState accent = def != null ? EventArt.AccentFor(def) : AvState.Info;
            AvIcon icon = def != null ? EventArt.IconFor(def.Category) : AvIcon.Broadcast;

            liveCard.Bind(
                ev.PosterId, pictures, icon, badge, EventArt.Clock(left),
                ev.Title, "TARGET · " + target, briefing, mods, strength, accent, left / dur);

            Console.Footer.Set("Live theater event · " + EventArt.Clock(left) + " remaining.", AvState.Info);
        }
        else
        {
            bool superOn = settings == null || settings.SuperEventsEnabled.Value;
            float nextIn = spine != null && spine.Model.WorldEventCooldownUntil > 0f
                ? Mathf.Max(0f, spine.Model.WorldEventCooldownUntil - WarState.GameTime)
                : -1f;
            quietTitle.Set("THEATER WIRE · QUIET");
            quietBody.Set(nextIn > 0f
                ? "No theater event is active right now. The director opens the next wire window in " + EventArt.Clock(nextIn) + "."
                : "No theater event is active right now. Dispatches rotate automatically as the front develops.");
            string posture = "STRENGTH " + Mathf.RoundToInt(strength * 100f).ToString(CultureInfo.InvariantCulture) + "% · " +
                             (superOn ? "SUPEREVENTS ON" : "SUPEREVENTS OFF");
            quietPostureRow.Set("DIRECTOR POSTURE", posture, string.Empty, AvState.Inert);
            Console.Footer.Set("Field Desk standing by. Open ENCYCLOPEDIA for unit cards & dossiers.", AvState.Inert);
        }

        // Mission History
        int hRev = adapters != null ? adapters.HistoryRevision : 0;
        if (hRev != lastHistoryRev || WarState.Revision != lastWarRev)
        {
            lastHistoryRev = hRev;
            lastWarRev = WarState.Revision;
            IReadOnlyList<WarEventHistoryEntry> history = adapters != null ? adapters.EventHistory : null;
            int count = history != null ? history.Count : 0;
            historySection.SetCaption(count.ToString(CultureInfo.InvariantCulture) + " RECORDED");
            historyEmpty.SetShown(count == 0);
            for (int i = 0; i < HistorySlots; i++)
            {
                bool show = i < count;
                historyRows[i].SetShown(show);
                if (!show) continue;
                WarEventHistoryEntry entry = history[i];
                WarEventDef def = WarEventCatalog.Find(entry.Id);
                string target = spine != null ? spine.SideDisplayName(entry.TargetSide)
                    : entry.TargetSide == 0 ? "ALL" : "SIDE " + entry.TargetSide;
                string meta = "T+" + EventArt.Clock(entry.StartedAt) + " · " + target +
                              (string.IsNullOrEmpty(entry.Summary) ? "" : " · " + entry.Summary);
                historyRows[i].Bind(
                    EventArt.IconFor(entry.Category),
                    entry.Title,
                    meta,
                    WarEventCatalog.TierLabel(entry.Tier),
                    def != null ? EventArt.AccentFor(def) : AvState.Info,
                    false);
            }
        }
    }

    private void RefreshDossiers(bool force = false)
    {
        _ = force;
        if (filteredCatalog.Count == 0) RebuildFilter();
        if (filteredCatalog.Count == 0) return;

        bool pictures = settings == null || settings.PicturesEnabled.Value;
        float strength = settings != null ? settings.EffectStrength.Value : 1f;
        WarSpineService spine = WarSpineService.Active;
        WarStateAdapters adapters = spine != null ? spine.Adapters : null;
        string activeId = WarState.Available && WarState.Snapshot.ActiveWorldEvent.Active ? WarState.Snapshot.ActiveWorldEvent.Id : string.Empty;

        int safeIdx = Mathf.Clamp(selectedCatalogIndex, 0, WarEventCatalog.All.Length - 1);
        WarEventDef sel = WarEventCatalog.All[safeIdx];
        bool isLive = string.Equals(sel.Id, activeId, StringComparison.OrdinalIgnoreCase);
        bool seen = adapters != null && adapters.HasEventOccurred(sel.Id);
        string statusTag = isLive ? "LIVE NOW" : seen ? "LOGGED" : EventArt.Clock(sel.DurationS);

        dossierCard.Bind(
            sel.PosterId,
            pictures,
            EventArt.IconFor(sel.Category),
            WarEventCatalog.TierLabel(sel.Tier) + " · " + WarEventCatalog.CategoryLabel(sel.Category),
            statusTag,
            sel.Title,
            "TARGET · " + WarEventCatalog.TargetLabel(sel.Target) + " · WINDOW " + EventArt.Clock(sel.DurationS),
            sel.Briefing,
            sel.Modifiers,
            strength,
            EventArt.AccentFor(sel));

        int totalPages = Mathf.Max(1, (filteredCatalog.Count + CatalogPageSize - 1) / CatalogPageSize);
        catalogPage = Mathf.Clamp(catalogPage, 0, totalPages - 1);
        int start = catalogPage * CatalogPageSize;

        catalogSection.SetCaption(filteredCatalog.Count.ToString(CultureInfo.InvariantCulture) + " DOSSIERS");
        for (int i = 0; i < CatalogPageSize; i++)
        {
            int idx = start + i;
            bool show = idx < filteredCatalog.Count;
            catalogRows[i].SetShown(show);
            if (!show) continue;

            int catIdx = filteredCatalog[idx];
            WarEventDef def = WarEventCatalog.All[catIdx];
            bool rowLive = string.Equals(def.Id, activeId, StringComparison.OrdinalIgnoreCase);
            bool rowSeen = adapters != null && adapters.HasEventOccurred(def.Id);
            string right = rowLive ? "LIVE" : rowSeen ? "LOGGED" : WarEventCatalog.TierLabel(def.Tier);
            catalogRows[i].Bind(
                EventArt.IconFor(def.Category),
                def.Title,
                def.BuildSummary(strength),
                right,
                rowLive ? AvState.Ready : EventArt.AccentFor(def),
                catIdx == safeIdx);
        }

        prevPageBtn.Interactable = catalogPage > 0;
        nextPageBtn.Interactable = catalogPage + 1 < totalPages;
        pageCounter.Set("Page " + (catalogPage + 1).ToString(CultureInfo.InvariantCulture) + " of " +
                        totalPages.ToString(CultureInfo.InvariantCulture) + " · " +
                        filteredCatalog.Count.ToString(CultureInfo.InvariantCulture) + " authored dispatches.");
        Console.Footer.Set("Select any dispatch to inspect its poster and modifiers.", AvState.Info);
    }

    private void RebuildFilter()
    {
        filteredCatalog.Clear();
        for (int i = 0; i < WarEventCatalog.All.Length; i++)
        {
            WarEventTier t = WarEventCatalog.All[i].Tier;
            if (tierFilter == 1 && t != WarEventTier.Super) continue;
            if (tierFilter == 2 && t != WarEventTier.Medium) continue;
            if (tierFilter == 3 && t != WarEventTier.Minor) continue;
            filteredCatalog.Add(i);
        }
    }

    private void PickCatalogSlot(int slot)
    {
        int idx = catalogPage * CatalogPageSize + slot;
        if (idx < 0 || idx >= filteredCatalog.Count) return;
        selectedCatalogIndex = filteredCatalog[idx];
        RefreshDossiers(force: true);
    }

    private void StepCatalogPage(int delta)
    {
        int totalPages = Mathf.Max(1, (filteredCatalog.Count + CatalogPageSize - 1) / CatalogPageSize);
        int next = Mathf.Clamp(catalogPage + delta, 0, totalPages - 1);
        if (next == catalogPage) return;
        catalogPage = next;
        RefreshDossiers(force: true);
    }

    private void OpenHistoryRow(int slot)
    {
        WarSpineService spine = WarSpineService.Active;
        WarStateAdapters adapters = spine != null ? spine.Adapters : null;
        if (adapters == null || slot < 0 || slot >= adapters.EventHistory.Count) return;
        string id = adapters.EventHistory[slot].Id;
        int found = FindCatalogIndex(id);
        if (found < 0) return;
        tierFilter = 0;
        RebuildFilter();
        selectedCatalogIndex = found;
        catalogPage = found / CatalogPageSize;
        tierStrip?.Refresh();
        Console?.SetPage(TabDossiers);
        RefreshDossiers(force: true);
    }

    private void OpenEncyclopediaForCurrent()
    {
        if (WarState.Available && WarState.Snapshot.ActiveWorldEvent.Active)
        {
            int idx = FindCatalogIndex(WarState.Snapshot.ActiveWorldEvent.Id);
            if (idx >= 0)
            {
                EncyclopediaWindow.OpenTo(EncyclopediaShelf.Events, idx);
                return;
            }
        }
        EncyclopediaWindow.OpenTo(EncyclopediaShelf.Aircraft, 0);
    }

    private void OpenSelectedInEncyclopedia()
    {
        int idx = Mathf.Clamp(selectedCatalogIndex, 0, WarEventCatalog.All.Length - 1);
        EncyclopediaWindow.OpenTo(EncyclopediaShelf.Events, idx);
    }

    private static int FindCatalogIndex(string id)
    {
        if (string.IsNullOrEmpty(id)) return -1;
        WarEventDef def = WarEventCatalog.Find(id);
        if (def == null) return -1;
        for (int i = 0; i < WarEventCatalog.All.Length; i++)
            if (ReferenceEquals(WarEventCatalog.All[i], def)) return i;
        return -1;
    }

    private sealed class HeaderButtonPart : AvPart
    {
        public readonly AvControl Button;

        public HeaderButtonPart(RectTransform parent, string label, AvIcon icon, Action onClick)
        {
            Rect = AvLay.Child(parent, "HeaderAction");
            Button = AvControl.Make(Rect, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, icon));
            Button.SingleLine();
            Button.Cue = AvUiCue.Navigate;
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
