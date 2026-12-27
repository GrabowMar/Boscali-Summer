using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NuclearOption.Networking;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Pick an aircraft. The card on top compares whatever the pointer is on with the aircraft on the apron, and says how to
// get it. Below it are the aircraft that can start from this airfield, then the ones that stand elsewhere.
internal sealed class HangarAircraftPage : HangarPage
{
    private enum Sort : byte { Price, Rank, Speed, Payload, Stealth }

    private const int Starred = 6;
    private static readonly string[] RoleNames = MfdStrings.Hangar.RoleFilterLabels;

    internal static ConfigEntry<string> Favourites;
    // Kept while the game runs, so the next visit starts from the same view.
    private static Sort sort;
    private static int role;

    private readonly HangarSearch search = new();
    private readonly List<Card> cards = new();
    private readonly List<HangarCard> here = new(), elsewhere = new();
    private readonly HashSet<string> favourites = new();
    private HangarCards hereGrid, elsewhereGrid;
    private AvSection hereTitle, elsewhereTitle;
    private AvField query;
    private AvButtons sortButton, showAll;
    private AvSegmented roles;
    private AvPopup sorts;
    private Transform sortsNode;
    private AvNote nothing;
    private Inspector inspector;
    private AircraftDefinition pointed, asked;

    // ---- one aircraft ----

    private sealed class Card : HangarCard
    {
        public readonly AircraftDefinition Type;
        public readonly HangarRole Roles;
        private readonly Image silhouette;
        private readonly TMP_Text code, status, star;
        private AvState state;

        public Card(RectTransform parent, AircraftDefinition type) : base(parent, type.code)
        {
            Type = type;
            Roles = RolesOf(type);
            silhouette = AvLay.Solid(Rect, "Silhouette", Color.white);
            silhouette.preserveAspect = true;
            HangarIcons.Show(silhouette, type.mapIcon);
            code = AvText.Make(Rect, "Code", AvTextRole.Title, type.code);
            AvText.Fit(code, false);
            code.overflowMode = TextOverflowModes.Ellipsis;
            status = AvText.Make(Rect, "Status", AvTextRole.ProseSmall);
            AvText.Fit(status, false);
            status.overflowMode = TextOverflowModes.Ellipsis;
            star = AvIcons.Make(Rect, AvIcon.Star, 14f, Color.white);
            Restyle();
        }

        public void Bind(string text, AvState next, bool starred)
        {
            AvText.Set(status, text);
            AvLay.Show(star, starred);
            if (state == next) return;
            state = next;
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(silhouette.rectTransform, 8f, 9f, 42f, 42f);
            AvLay.Place(code, 58f, 7f, slot.W - 78f, 24f);
            AvLay.Place(status, 58f, 31f, slot.W - 64f, 20f);
            AvLay.Place(star, slot.W - 20f, 8f, 14f, 14f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            code.color = ink;
            silhouette.color = Selected ? AvInk.Select : dim;
            star.color = AvInk.State(AvState.Caution);
            status.color = state is AvState.Info or AvState.Inert ? dim : AvInk.State(state);
        }
    }

    // ---- the aircraft under the pointer ----

    private sealed class Inspector : AvPart
    {
        private const float StatTop = 82f, StatPitch = 34f;
        private readonly Image picture;
        private readonly TMP_Text name, facts, stock, versus;
        private readonly TMP_Text[] keys = new TMP_Text[HangarStats.Count], values = new TMP_Text[HangarStats.Count], deltas = new TMP_Text[HangarStats.Count];
        private readonly Image[] tracks = new Image[HangarStats.Count], bars = new Image[HangarStats.Count], ticks = new Image[HangarStats.Count];
        private readonly float[] fractions = new float[HangarStats.Count], others = new float[HangarStats.Count];
        private readonly int[] better = new int[HangarStats.Count];
        public readonly AvControl Star, Go;
        private AvState stockState;
        private float column;

        public Inspector(RectTransform parent, Action star, Action go)
        {
            Rect = AvLay.Child(parent, "Inspector");
            picture = AvLay.Solid(Rect, "Silhouette", Color.white);
            picture.preserveAspect = true;
            name = AvText.Make(Rect, "Name", AvTextRole.Headline);
            name.overflowMode = TextOverflowModes.Ellipsis;
            facts = AvText.Make(Rect, "Facts", AvTextRole.Prose);
            facts.overflowMode = TextOverflowModes.Ellipsis;
            stock = AvText.Make(Rect, "Stock", AvTextRole.Prose);
            stock.overflowMode = TextOverflowModes.Ellipsis;
            versus = AvText.Make(Rect, "Versus", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(versus, false);
            foreach (TMP_Text text in new[] { name, facts, stock }) AvText.Fit(text, false);
            for (int i = 0; i < HangarStats.Count; i++)
            {
                keys[i] = AvText.Make(Rect, "Key", AvTextRole.ProseSmall, StatNames[i]);
                AvText.Fit(keys[i], false);
                values[i] = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(values[i], false);
                deltas[i] = AvText.Make(Rect, "Delta", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(deltas[i], false);
                tracks[i] = AvLay.Solid(Rect, "Track", Color.clear);
                bars[i] = AvLay.Solid(Rect, "Bar", Color.clear);
                ticks[i] = AvLay.Solid(Rect, "Aircraft on the apron", Color.clear);
            }
            Star = AvControl.Make(Rect, new AvControl.Spec("", star, AvButtonStyle.Quiet, AvIcon.Star));
            AvTip.Set(Star.Rect, MfdStrings.Hangar.StarTip);
            // A button made without a word keeps its icon in the middle for good, so it starts with one.
            Go = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Hangar.Go, go, AvButtonStyle.Primary, AvIcon.Runway));
            Restyle();
        }

        public override float Measure(float width) => StatTop + 2f * StatPitch + 8f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            column = (slot.W - 20f) * .5f;
            AvLay.Place(picture.rectTransform, 2f, 6f, 64f, 64f);
            AvLay.Place(name, 78f, 0f, slot.W - 118f, 28f);
            AvLay.Place(facts, 78f, 28f, slot.W - 82f, 20f);
            AvLay.Place(Star.Rect, slot.W - 34f, 0f, 32f, 28f);
            PlaceStock(slot.W);
            for (int i = 0; i < HangarStats.Count; i++)
            {
                float x = i % 2 * (column + 20f), y = StatTop + i / 2 * StatPitch;
                float keyW = Mathf.Min(78f, column * 0.40f);
                AvLay.Place(keys[i], x, y, keyW, 18f);
                AvLay.Place(tracks[i].rectTransform, x, y + 21f, column, 5f);
                PlaceStat(i);
            }
        }

        private void PlaceStock(float width)
        {
            float go = Go.gameObject.activeSelf ? Mathf.Min(210f, Go.PreferredWidth + 8f) : 0f;
            AvLay.Place(Go.Rect, width - go, 49f, go, 26f);
            AvLay.Place(versus, width - 90f, 50f, 88f, 22f);
            AvLay.Place(stock, 78f, 50f, Mathf.Max(40f, width - 84f - (go > 0f ? go : 88f)), 22f);
        }

        private void PlaceStat(int i)
        {
            float x = i % 2 * (column + 20f), y = StatTop + i / 2 * StatPitch;
            float keyW = Mathf.Min(78f, column * 0.40f);
            float delta = deltas[i].text.Length > 0 ? Mathf.Min(column * 0.34f, AvText.Width(deltas[i]) + 8f) : 0f;
            AvLay.Place(deltas[i], x + column - delta, y, delta, 18f);
            AvLay.Place(values[i], x + keyW + 2f, y, Mathf.Max(20f, column - keyW - 2f - delta), 18f);
            AvLay.Place(bars[i].rectTransform, x, y + 21f, column * fractions[i], 5f);
            AvLay.Place(ticks[i].rectTransform, x + column * others[i] - 1f, y + 18f, 2f, 11f);
        }

        public void Bind(AircraftDefinition type, AircraftDefinition current, string line, AvState state, string goTo, bool starred)
        {
            bool compare = type != current;
            HangarIcons.Show(picture, type.mapIcon);
            AvText.Set(name, type.unitName);
            string rolesLabel = MfdStrings.Hangar.RoleLabel((int)RolesOf(type));
            AvText.Set(facts, MfdStrings.Hangar.AircraftFacts(rolesLabel, type.aircraftParameters.rankRequired, UnitConverter.ValueReading(type.value)));
            AvText.Set(stock, line);
            stockState = state;
            AvText.Set(versus, compare && goTo == null ? MfdStrings.Hangar.CompareVersus(current.code) : "");
            AvLay.Show(Go, goTo != null);
            if (goTo != null) Go.Label = goTo;
            Star.Latched = starred;
            for (int i = 0; i < HangarStats.Count; i++)
            {
                var stat = (HangarStat)i;
                float value = StatValue(type, stat), other = StatValue(current, stat);
                fractions[i] = HangarStats.Fraction(stat, value);
                others[i] = HangarStats.Fraction(stat, other);
                AvText.Set(values[i], StatText(stat, value));
                better[i] = 0;
                // Half the radar return reads as twice the stealth.
                if (stat == HangarStat.Stealth) (value, other) = (other, value);
                AvText.Set(deltas[i], compare ? MfdStrings.Hangar.FormatDelta(value, other, false, out better[i]) : "");
                AvLay.Show(ticks[i], compare);
            }
            Restyle();
            if (column <= 0f) return;
            PlaceStock(Rect.rect.width);
            for (int i = 0; i < HangarStats.Count; i++) PlaceStat(i);
        }

        public override void Restyle()
        {
            picture.color = name.color = AvInk.Ink;
            facts.color = AvInk.Dim;
            versus.color = AvInk.Muted;
            stock.color = stockState == AvState.Inert ? AvInk.Dim : AvInk.State(stockState);
            for (int i = 0; i < HangarStats.Count; i++)
            {
                keys[i].color = AvInk.Dim;
                values[i].color = ticks[i].color = AvInk.Ink;
                tracks[i].color = AvInk.Hairline.WithAlpha(0.85f);
                bars[i].color = AvInk.Select;
                deltas[i].color = better[i] > 0 ? AvInk.State(AvState.Ready) : better[i] < 0 ? AvInk.State(AvState.Danger) : AvInk.Muted;
            }
            Star.Restyle();
            Star.Glyph.color = Star.Latched ? AvInk.State(AvState.Caution) : AvInk.Muted;
            Go.Restyle();
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        foreach (string key in Favourites.Value.Split(',', StringSplitOptions.RemoveEmptyEntries)) favourites.Add(key);
        inspector = new Inspector(Console.Root, () => Star(Shown), () => Model.Act(() => Model.GoTo(Model.NearestWith(Shown), Shown)));
        Console.HeaderBand(inspector);

        query = new AvField(Flow.Content, MfdStrings.Hangar.SearchPlaceholder, 24, _ => ChooseFirst(), text => { search.Set(text); Arrange(); });
        SetupTextField(query);
        sortButton = new AvButtons(Flow.Content, new[] { new AvControl.Spec(SortText(sort), OpenSorts, AvButtonStyle.Default, AvIcon.ChevronDown, true) });
        Flow.Row(query, sortButton);
        roles = AvSegmented.Strip(Flow.Content, RoleNames, () => role, next => { role = next; Arrange(); });
        foreach (AvControl option in roles.Options) option.SetLabelInsets(3f, 0f, 3f, 0f);
        Flow.Add(roles);

        hereTitle = Flow.Section(AvIcon.Runway, MfdStrings.Hangar.AtThisAirfield);
        hereGrid = Flow.Add(new HangarCards(Flow.Content, 3, 60f));
        elsewhereTitle = Flow.Section(AvIcon.MapPin, MfdStrings.Hangar.NotAtThisAirfield);
        elsewhereGrid = Flow.Add(new HangarCards(Flow.Content, 3, 60f));
        nothing = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));
        nothing.Set(MfdStrings.Hangar.NoAircraftMatch);
        showAll = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.ShowAllAircraft, ShowAll, AvButtonStyle.Primary));
        sorts = new AvPopup(Flow.Content, 200f);
        sortsNode = Flow.Content.Find("AvPopup");

        // The native list already leaves out what this mission does not allow, and holds what other mods add.
        foreach (AircraftSelectionButton button in Menu.aircraftInventoryMenu.listAircraftButtons)
        {
            if (button == null || button.definition == null || button.definition.aircraftInfo == null || button.definition.aircraftParameters == null) continue;
            var card = new Card(hereGrid.Rect, button.definition);
            card.Clicked = () => Choose(card.Type);
            card.RightClicked = () => Star(card.Type);
            card.Pointed = on => Point(card.Type, on);
            Console.Ticker.Register(card);
            cards.Add(card);
        }
        Console.Ticker.Add(0, AvTickRate.Slow, Update);
    }

    internal static void SetupTextField(AvField field)
    {
        var input = field.Rect.GetComponent<TMP_InputField>();
        input.richText = false;
        input.restoreOriginalTextOnEscape = true;
        // Escape ends the typing. The same key press must not close the whole screen.
        input.onEndEdit.AddListener(_ => MapTool.TypingUntilFrame = Time.frameCount + 1);
    }

    public override void Refresh()
    {
        asked = null;
        Arrange();
    }

    public override bool HandleEscape()
    {
        if (sortsNode != null && sortsNode.gameObject.activeSelf)
        {
            sorts.Close();
            return true;
        }
        if (!string.IsNullOrEmpty(query.Text))
        {
            query.Text = "";
            search.Set("");
            Arrange();
            return true;
        }
        if (asked != null)
        {
            asked = null;
            Arrange();
            return true;
        }
        return false;
    }

    public override void Close() => sorts.Close();

    // The slow tick follows money, rank and stock, which change while the page is open.
    private void Update()
    {
        Bind();
        Inspect();
    }

    private AircraftDefinition Shown => pointed != null ? pointed : asked != null ? asked : Model.Definition;

    private void Point(AircraftDefinition type, bool on)
    {
        if (on) pointed = type;
        else if (pointed == type) pointed = null;
        Inspect();
    }

    private void Choose(AircraftDefinition type)
    {
        if (Menu.CanFlyAircraft(type))
        {
            asked = null;
            Model.Act(() => Menu.aircraftInventoryMenu.SetSelectedType(type));
            return;
        }
        // Keep it in the card on top, where the way to it is.
        asked = asked == type ? null : type;
        Arrange();
    }

    private void ChooseFirst()
    {
        if (here.Count > 0) Choose(((Card)here[0]).Type);
        else if (elsewhere.Count > 0) Choose(((Card)elsewhere[0]).Type);
    }

    private void Star(AircraftDefinition type)
    {
        if (type == null) return;
        if (!favourites.Remove(type.jsonKey)) favourites.Add(type.jsonKey);
        Favourites.Value = string.Join(",", favourites);
        Arrange();
    }

    private void ShowAll()
    {
        role = 0;
        query.Text = "";
        search.Set("");
        roles.Refresh();
        Arrange();
    }

    private void OpenSorts()
    {
        var entries = new List<AvPopupEntry>();
        foreach (Sort by in Enum.GetValues(typeof(Sort))) entries.Add(new AvPopupEntry(SortText(by), selected: by == sort));
        RectTransform anchor = sortButton.Rect;
        sorts.Show(new Rect(anchor.anchoredPosition.x, anchor.anchoredPosition.y - 34f, anchor.rect.width, entries.Count * 34f + 8f), entries,
            pick => { sort = (Sort)pick; Arrange(); });
    }

    private static string SortText(Sort by) => MfdStrings.Hangar.SortLabel((int)by);

    private bool Matches(Card card) => search.Matches(card.Type.code, card.Type.unitName) &&
        (role == 0 || (role == Starred ? favourites.Contains(card.Type.jsonKey) : (card.Roles & HangarRoles.All[role - 1]) != 0));

    private void Arrange()
    {
        cards.Sort(Compare);
        here.Clear();
        elsewhere.Clear();
        foreach (Card card in cards)
        {
            if (Matches(card)) (Menu.CanFlyAircraft(card.Type) ? here : elsewhere).Add(card);
            else card.SetShown(false);
        }
        hereGrid.Set(here);
        elsewhereGrid.Set(elsewhere);
        hereTitle.SetShown(here.Count > 0);
        elsewhereTitle.SetShown(elsewhere.Count > 0);
        hereTitle.SetCaption(here.Count.ToString());
        elsewhereTitle.SetCaption(elsewhere.Count.ToString());
        bool none = here.Count + elsewhere.Count == 0;
        nothing.SetShown(none);
        showAll.SetShown(none);
        sortButton.Controls[0].Label = SortText(sort);
        Update();
    }

    private void Bind()
    {
        Player player = Menu.localPlayer;
        if (player == null) return;
        AircraftDefinition current = Model.Definition;
        foreach (Card card in cards)
        {
            HangarAccess access = AccessTo(player, card.Type, out int owned);
            card.Bind(MfdStrings.Hangar.AccessBadge((int)access, owned, UnitConverter.ValueReading(card.Type.value), card.Type.aircraftParameters.rankRequired),
                HangarConsole.StateOf(access), favourites.Contains(card.Type.jsonKey));
            card.Selected = asked != null ? card.Type == asked : card.Type == current;
        }
    }

    private static HangarAccess AccessTo(Player player, AircraftDefinition type, out int owned)
    {
        owned = player.OwnedAirframeTypeCount(type, true);
        return HangarAccessRules.Of(owned, player.PossessesReservedAirframe(type), type.value, player.Allocation, player.PlayerRank,
            type.aircraftParameters.rankRequired);
    }

    private void Inspect()
    {
        AircraftDefinition type = Shown, current = Model.Definition;
        Player player = Menu.localPlayer;
        if (type == null || current == null || player == null) return;
        string line, goTo = null;
        AvState state = AvState.Inert;
        if (Menu.CanFlyAircraft(type))
        {
            HangarAccess access = AccessTo(player, type, out int owned);
            int supply = player.HQ != null ? player.HQ.GetUnitSupply(type) : 0;
            line = access switch
            {
                HangarAccess.OnLoan => MfdStrings.Hangar.AccessOnLoan,
                HangarAccess.Owned => MfdStrings.Hangar.AccessOwned(owned),
                HangarAccess.Buy => MfdStrings.Hangar.AccessBuy,
                HangarAccess.Request => MfdStrings.Hangar.AccessRequest,
                _ => MfdStrings.Hangar.AccessNeedsRank(type.aircraftParameters.rankRequired)
            };
            if (supply > 0) line = MfdStrings.Hangar.AccessWithSupply(line, supply);
            if (access == HangarAccess.Rank) state = AvState.Caution;
        }
        else
        {
            Airbase nearest = Model.NearestWith(type);
            line = nearest != null ? MfdStrings.Hangar.NotAtThisAirfield : MfdStrings.Hangar.NoneOfAirfieldsHasIt;
            state = AvState.Caution;
            if (nearest != null) goTo = MfdStrings.Hangar.GoToAirfield(nearest.SavedAirbase.DisplayName);
        }
        inspector.Bind(type, current, line, state, goTo, favourites.Contains(type.jsonKey));
    }

    // ---- figures ----

    private static readonly string[] StatNames = MfdStrings.Hangar.StatNames;

    internal static HangarRole RolesOf(AircraftDefinition type) => HangarRoles.Of(type.jsonKey, type.aircraftInfo.maxSpeed,
        type.aircraftInfo.maneuverability, type.aircraftInfo.maxWeight, type.aircraftParameters.verticalLanding);

    private static float Payload(AircraftDefinition type) => Mathf.Max(0f, type.aircraftInfo.maxWeight - type.mass);

    // The fastest, largest and stealthiest come first. Price and rank count up, like the game's own order.
    private static float SortValue(AircraftDefinition type) => sort switch
    {
        Sort.Rank => type.aircraftParameters.rankRequired,
        Sort.Speed => -type.aircraftInfo.maxSpeed,
        Sort.Payload => -Payload(type),
        Sort.Stealth => type.radarSize,
        _ => type.value,
    };

    private static int Compare(Card a, Card b)
    {
        int order = SortValue(a.Type).CompareTo(SortValue(b.Type));
        if (order == 0) order = a.Type.value.CompareTo(b.Type.value);
        return order != 0 ? order : string.CompareOrdinal(a.Type.code, b.Type.code);
    }

    private static float StatValue(AircraftDefinition type, HangarStat stat) => stat switch
    {
        HangarStat.Speed => type.aircraftInfo.maxSpeed,
        HangarStat.Agility => type.aircraftInfo.maneuverability,
        HangarStat.Load => Payload(type),
        _ => type.radarSize,
    };

    private static string StatText(HangarStat stat, float value) => stat switch
    {
        HangarStat.Speed => UnitConverter.SpeedReading(value / 3.6f),
        HangarStat.Agility => MfdStrings.Hangar.AgilityValue(value),
        HangarStat.Load => UnitConverter.WeightReading(value),
        _ => MfdStrings.Hangar.RcsValue(value),
    };
}
