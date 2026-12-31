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
    private enum Sort : byte { Price, Rank, Speed, Payload, Stealth, Name }

    private const int OwnedFilter = 6, Starred = 7;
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
    private AvEmpty nothing;
    private Inspector inspector;
    private AircraftDefinition pointed, asked, graceType, lastClickType;
    private float graceUntil, lastClickTime = -10f;
    private bool inspectorHot, reveal = true;

    // ---- one aircraft ----

    private sealed class Card : HangarCard
    {
        public readonly AircraftDefinition Type;
        public readonly HangarRole Roles;
        private readonly Image silhouette;
        private readonly TMP_Text code, subtitle, roleTag, status, star;
        private readonly string subtitleRaw, firstRole;
        private string roleRaw;
        private AvState state;
        private float width, lastLayoutWidth = -1f;
        private string lastStatus = "";
        private bool near = true;

        public Card(RectTransform parent, AircraftDefinition type) : base(parent, type.code)
        {
            Type = type;
            Roles = RolesOf(type);
            subtitleRaw = HangarCardFormat.AircraftSubtitle(type.unitName, type.code);
            roleRaw = firstRole = FirstRole(Roles);
            silhouette = AvLay.Solid(Rect, "Silhouette", Color.white);
            silhouette.preserveAspect = true;
            HangarIcons.Show(silhouette, type.mapIcon);
            code = AvText.Make(Rect, "Code", AvTextRole.Head, type.code);
            AvText.Fit(code, false);
            subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.Micro);
            AvText.Fit(subtitle, false);
            roleTag = AvText.Make(Rect, "RoleTag", AvTextRole.Micro);
            AvText.Fit(roleTag, false);
            status = AvText.Make(Rect, "Status", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(status, false);
            star = AvIcons.Make(Rect, AvIcon.Star, 13f, Color.white);
            AvTip.Set(Rect, MfdStrings.Hangar.AircraftCardTip);
            Restyle();
        }

        private static string FirstRole(HangarRole roles)
        {
            string full = MfdStrings.Hangar.RoleLabel((int)roles);
            int slash = full.IndexOf(" / ", StringComparison.Ordinal);
            return slash > 0 ? full.Substring(0, slash) : full;
        }

        // filtered: the role the list is cut down to, which need not be the first one of this aircraft.
        public void Bind(string text, AvState next, bool starred, bool within, string filtered)
        {
            string shownRole = filtered ?? firstRole;
            bool textChanged = text != lastStatus || shownRole != roleRaw;
            lastStatus = text;
            roleRaw = shownRole;
            AvText.Set(status, text);
            AvLay.Show(star, starred);
            if (width > 0f && (textChanged || Mathf.Abs(width - lastLayoutWidth) > 0.5f)) LayoutContents();
            if (state == next && near == within) return;
            state = next;
            near = within;
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            LayoutContents();
        }

        private void LayoutContents()
        {
            lastLayoutWidth = width;
            bool wide = width >= 195f;
            bool compact3 = !wide && width >= 130f;
            if (wide)
            {
                HangarIcons.Place(silhouette, 8f, 10f, 44f, 44f);
                AvLay.Place(star, width - 20f, 8f, 13f, 13f);
                AvText.Set(code, Type.code);
                float codeW = Mathf.Clamp(AvText.Width(code) + 2f, 24f, Mathf.Max(24f, width - 84f));
                AvLay.Place(code, 58f, 8f, codeW, 22f);
                FitClip(code, Type.code, codeW);
                if (subtitleRaw.Length > 0)
                {
                    float subX = 58f + codeW + 6f;
                    float subW = Mathf.Max(0f, width - 24f - subX);
                    AvLay.Show(subtitle, subW >= 24f);
                    if (subW >= 24f)
                    {
                        AvLay.Place(subtitle, subX, 10f, subW, 18f);
                        FitClip(subtitle, subtitleRaw, subW);
                    }
                }
                else AvLay.Show(subtitle, false);
                status.alignment = TextAlignmentOptions.MidlineRight;
                float statusW = Mathf.Clamp(AvText.Width(status) + 4f, 36f, Mathf.Max(36f, width - 68f));
                AvLay.Place(status, width - 10f - statusW, 35f, statusW, 20f);
                if (roleRaw.Length > 0)
                {
                    float roleW = Mathf.Max(0f, width - 10f - statusW - 64f);
                    AvLay.Show(roleTag, roleW >= 28f);
                    if (roleW >= 28f)
                    {
                        AvLay.Place(roleTag, 58f, 36f, roleW, 18f);
                        FitClip(roleTag, roleRaw, roleW);
                    }
                }
                else AvLay.Show(roleTag, false);
            }
            else if (compact3)
            {
                HangarIcons.Place(silhouette, 5f, 4f, 36f, 36f);
                AvLay.Place(star, width - 16f, 6f, 12f, 12f);
                float codeW = Mathf.Max(24f, width - 62f);
                AvLay.Place(code, 44f, 3f, codeW, 20f);
                FitClip(code, Type.code, codeW);
                float subW = Mathf.Max(24f, width - 50f);
                bool hasSub = subtitleRaw.Length > 0 && subW >= 24f;
                AvLay.Show(subtitle, hasSub);
                if (hasSub)
                {
                    AvLay.Place(subtitle, 44f, 22f, subW, 16f);
                    FitClip(subtitle, subtitleRaw, subW);
                }
                status.alignment = TextAlignmentOptions.MidlineRight;
                float statusW = Mathf.Clamp(AvText.Width(status) + 4f, 34f, Mathf.Max(34f, width - 16f));
                AvLay.Place(status, width - 8f - statusW, 42f, statusW, 19f);
                float roleW = Mathf.Max(0f, width - 16f - statusW - 4f);
                bool hasRole = roleRaw.Length > 0 && roleW >= 34f;
                AvLay.Show(roleTag, hasRole);
                if (hasRole)
                {
                    AvLay.Place(roleTag, 8f, 43f, roleW, 17f);
                    FitClip(roleTag, roleRaw, roleW);
                }
            }
            else
            {
                AvLay.Show(subtitle, false);
                AvLay.Show(roleTag, false);
                HangarIcons.Place(silhouette, 6f, 11f, 36f, 36f);
                AvLay.Place(star, width - 17f, 8f, 12f, 12f);
                float codeW = Mathf.Max(24f, width - 66f);
                AvLay.Place(code, 46f, 8f, codeW, 20f);
                FitClip(code, Type.code, codeW);
                status.alignment = TextAlignmentOptions.MidlineLeft;
                AvLay.Place(status, 46f, 34f, Mathf.Max(24f, width - 52f), 19f);
            }
        }

        protected override void Ink(Color ink, Color dim)
        {
            // Bright is what the player can take now, brightest what is already theirs.
            code.color = near ? ink : dim;
            subtitle.color = AvInk.Muted;
            roleTag.color = AvInk.Muted;
            silhouette.color = Selected || near && state == AvState.Ready ? ink : near ? dim : AvInk.Muted;
            star.color = AvInk.State(AvState.Caution);
            status.color = state is AvState.Info or AvState.Inert ? dim : AvInk.State(state);
        }
    }

    // ---- the aircraft under the pointer ----

    private sealed class InspectorHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
    {
        public Action<bool> Changed;
        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) => Changed?.Invoke(true);
        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) => Changed?.Invoke(false);
    }

    private sealed class Inspector : AvPart
    {
        private const float StatTop = 92f, StatPitch = 36f, Pad = 0f;
        private readonly AvFrame backdrop;
        private readonly MfdPlateArt art;
        private readonly Image picture;
        private readonly TMP_Text name, facts, stock, versus;
        private readonly TMP_Text[] keys = new TMP_Text[HangarStats.Count], values = new TMP_Text[HangarStats.Count], deltas = new TMP_Text[HangarStats.Count];
        private readonly Image[] tracks = new Image[HangarStats.Count], bars = new Image[HangarStats.Count], ticks = new Image[HangarStats.Count], midTicks = new Image[HangarStats.Count];
        private readonly float[] fractions = new float[HangarStats.Count], others = new float[HangarStats.Count];
        private readonly int[] better = new int[HangarStats.Count];
        public readonly AvControl Star, Go;
        private AvState stockState;
        private float column;

        public Inspector(RectTransform parent, Action star, Action go, Action<bool> hovered)
        {
            Rect = AvLay.Child(parent, "Inspector");
            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            backdrop.raycastTarget = true;
            AvLay.Fill(backdrop.rectTransform);
            var hover = Rect.gameObject.AddComponent<InspectorHover>();
            hover.Changed = hovered;
            art = AvLay.Child(Rect, "PlateArt").gameObject.AddComponent<MfdPlateArt>();
            MfdPlates.Apply(art, MfdPlate.Flight);
            picture = AvLay.Solid(Rect, "Silhouette", Color.white);
            picture.raycastTarget = false;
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
                tracks[i].raycastTarget = false;
                midTicks[i] = AvLay.Solid(Rect, "Mid", Color.clear);
                midTicks[i].raycastTarget = false;
                bars[i] = AvLay.Solid(Rect, "Bar", Color.clear);
                bars[i].raycastTarget = false;
                ticks[i] = AvLay.Solid(Rect, "Aircraft on the apron", Color.clear);
                ticks[i].raycastTarget = false;
            }
            Star = AvControl.Make(Rect, new AvControl.Spec("", star, AvButtonStyle.Quiet, AvIcon.Star));
            AvTip.Set(Star.Rect, MfdStrings.Hangar.StarTip);
            // A button made without a word keeps its icon in the middle for good, so it starts with one.
            Go = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Hangar.Go, go, AvButtonStyle.Primary, AvIcon.Runway));
            Restyle();
        }

        public override float Measure(float width) => StatTop + 2f * StatPitch + 12f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float inner = slot.W - 2f * Pad;
            column = (inner - 20f) * .5f;
            float artSize = Mathf.Min(76f, slot.W * 0.24f);
            bool showArt = AvConsoleLook.Art && art.texture != null;
            art.enabled = showArt;
            if (showArt) AvLay.Place(art.rectTransform, slot.W - artSize - 42f, 4f, artSize, artSize);
            HangarIcons.Place(picture, Pad, 4f, 72f, 72f);
            AvLay.Place(name, Pad + 86f, 2f, inner - 126f, 32f);
            AvLay.Place(facts, Pad + 86f, 34f, inner - 90f, 20f);
            AvLay.Place(Star.Rect, slot.W - Pad - 32f, 4f, 32f, 28f);
            PlaceStock(slot.W);
            for (int i = 0; i < HangarStats.Count; i++)
            {
                float x = Pad + i % 2 * (column + 20f), y = StatTop + i / 2 * StatPitch;
                float keyW = Mathf.Min(78f, column * 0.40f);
                AvLay.Place(keys[i], x, y, keyW, 18f);
                AvLay.Place(tracks[i].rectTransform, x, y + 21f, column, 5f);
                AvLay.Place(midTicks[i].rectTransform, x + column * 0.5f - 0.5f, y + 20f, 1f, 7f);
                PlaceStat(i);
            }
        }

        private void PlaceStock(float width)
        {
            float inner = width - 2f * Pad;
            float go = Go.gameObject.activeSelf ? Mathf.Min(210f, Go.PreferredWidth + 8f) : 0f;
            AvLay.Place(Go.Rect, width - Pad - go, 55f, go, 28f);
            AvLay.Place(versus, width - Pad - 90f, 57f, 88f, 22f);
            AvLay.Place(stock, Pad + 86f, 57f, Mathf.Max(40f, inner - 92f - (go > 0f ? go : 88f)), 22f);
        }

        private void PlaceStat(int i)
        {
            float x = Pad + i % 2 * (column + 20f), y = StatTop + i / 2 * StatPitch;
            float keyW = Mathf.Min(78f, column * 0.40f);
            float free = column - keyW - 2f, value = Mathf.Min(free, AvText.Width(values[i]) + 2f);
            // The change stands before the value, which so keeps its place at the edge.
            AvLay.Place(values[i], x + column - value, y, value, 18f);
            AvLay.Place(deltas[i], x + keyW + 2f, y, Mathf.Max(0f, free - value - 8f), 18f);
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
            AvRowChrome.Flat(backdrop);
            art.color = MfdPlates.Tint(background: true).WithAlpha(0.15f);
            picture.color = name.color = AvInk.Ink;
            facts.color = AvInk.Dim;
            versus.color = AvInk.Muted;
            stock.color = stockState == AvState.Inert ? AvInk.Dim : AvInk.State(stockState);
            for (int i = 0; i < HangarStats.Count; i++)
            {
                keys[i].color = AvInk.Dim;
                values[i].color = ticks[i].color = AvInk.Ink;
                tracks[i].color = AvInk.Hairline.WithAlpha(0.85f);
                midTicks[i].color = AvInk.Ground.WithAlpha(0.72f);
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
        inspector = new Inspector(Console.Root, () => Star(Shown), () => Model.Act(() => Model.GoTo(Model.NearestWith(Shown), Shown)), OnInspectorHover);
        query = new AvField(Console.Root, MfdStrings.Hangar.SearchPlaceholder, 24, _ => ChooseFirst(), text => { search.Set(text); Arrange(); ToTop(); }, AvIcon.Search, true);
        SetupTextField(query);
        sortButton = new AvButtons(Console.Root, new[] { new AvControl.Spec(SortText(sort), OpenSorts, AvButtonStyle.Default, AvIcon.ChevronDown, true) });
        roles = AvSegmented.Strip(Console.Root, RoleNames, () => role, next => { role = next; Arrange(); ToTop(); });
        foreach (AvControl option in roles.Options) option.SetLabelInsets(3f, 0f, 3f, 0f);
        new HangarHead(Console, new AvPart[] { inspector }, new AvPart[] { query, sortButton }, new AvPart[] { roles });

        bool threeCol = Flow.Inner >= 400f;
        int cols = threeCol ? 3 : 2;
        const float cardH = 64f;
        hereTitle = Flow.Section(AvIcon.Runway, MfdStrings.Hangar.AtThisAirfield);
        hereGrid = Flow.Add(new HangarCards(Flow.Content, cols, cardH));
        elsewhereTitle = Flow.Section(AvIcon.MapPin, MfdStrings.Hangar.NotAtThisAirfield);
        elsewhereGrid = Flow.Add(new HangarCards(Flow.Content, cols, cardH));
        // The button that helps stands right below, so the drawing does not take the rest of the page.
        nothing = Flow.Add(new AvEmpty(Flow.Content, AvIcon.Plane, MfdPlate.Flight, MfdStrings.Hangar.NoAircraftMatch) { Grow = 0f });
        showAll = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.ShowAllAircraft, ShowAll, AvButtonStyle.Primary));
        sorts = new AvPopup(Console.Root, 200f);
        sortsNode = Console.Root.Find("AvPopup");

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
        Console.Ticker.Add(0, AvTickRate.Fast, StepHoverGrace);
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

    public override void Close()
    {
        sorts.Close();
        pointed = graceType = lastClickType = null;
        inspectorHot = false;
        reveal = true;
    }

    // The slow tick follows money, rank and stock, which change while the page is open.
    private void Update()
    {
        Bind();
        Inspect();
    }

    private AircraftDefinition Shown => pointed != null ? pointed : graceType != null ? graceType : asked != null ? asked : Model.Definition;

    private void OnInspectorHover(bool on)
    {
        inspectorHot = on;
        if (!on && graceType != null && pointed == null)
        {
            graceType = null;
            Inspect();
        }
    }

    private void StepHoverGrace()
    {
        if (reveal)
        {
            // A page opens at its top. In a long list the aircraft on the apron can be far below that.
            reveal = false;
            Card chosen = cards.Find(card => card.Selected);
            if (chosen != null && Scroller != null) Scroller.ScrollToRect(chosen.Rect, 8f);
        }
        if (graceType == null || pointed != null || inspectorHot || Time.unscaledTime < graceUntil) return;
        graceType = null;
        Inspect();
    }

    private void Point(AircraftDefinition type, bool on)
    {
        if (on)
        {
            pointed = type;
            graceType = null;
        }
        else if (pointed == type)
        {
            pointed = null;
            graceType = type;
            graceUntil = Time.unscaledTime + 0.45f;
        }
        Inspect();
    }

    private void Choose(AircraftDefinition type)
    {
        if (Menu.CanFlyAircraft(type))
        {
            float now = Time.unscaledTime;
            if (type == Model.Definition && type == lastClickType && now - lastClickTime <= 0.40f)
            {
                lastClickType = null;
                Model.OpenPage("weapons");
                return;
            }
            lastClickType = type;
            lastClickTime = now;
            asked = null;
            Model.Act(() => Menu.aircraftInventoryMenu.SetSelectedType(type));
            return;
        }
        // Keep it in the card on top, where the way to it is.
        lastClickType = null;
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
        RectTransform anchor = sortButton.Rect, root = Console.Root;
        Vector3 corner = root.InverseTransformPoint(anchor.TransformPoint(anchor.rect.xMin, anchor.rect.yMin, 0f));
        sorts.Show(new Rect(corner.x - root.rect.xMin, corner.y - root.rect.yMax - 2f, anchor.rect.width, entries.Count * 34f + 8f), entries,
            pick => { sort = (Sort)pick; Arrange(); ToTop(); });
    }

    private static string SortText(Sort by) => MfdStrings.Hangar.SortLabel((int)by);

    private bool Matches(Card card)
    {
        if (!search.Matches(card.Type.code, card.Type.unitName)) return false;
        if (role == 0) return true;
        if (role == Starred) return favourites.Contains(card.Type.jsonKey);
        if (role == OwnedFilter)
        {
            Player player = Menu.localPlayer;
            return player != null && AccessTo(player, card.Type, out _) is HangarAccess.Owned or HangarAccess.OnLoan;
        }
        return (card.Roles & HangarRoles.All[role - 1]) != 0;
    }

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
        bool typed = !string.IsNullOrEmpty(query.Text);
        if (none) nothing.Set(typed ? MfdStrings.Hangar.NoAircraftMatch : role == Starred ? MfdStrings.Hangar.NoAircraftStarred
            : role == OwnedFilter ? MfdStrings.Hangar.NoAircraftOwned : MfdStrings.Hangar.NoAircraftMatch, "");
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
        string filtered = role > 0 && role < OwnedFilter ? RoleNames[role] : null;
        foreach (Card card in cards)
        {
            HangarAccess access = AccessTo(player, card.Type, out int owned);
            card.Bind(MfdStrings.Hangar.AccessBadge((int)access, owned, UnitConverter.ValueReading(card.Type.value), card.Type.aircraftParameters.rankRequired),
                HangarConsole.StateOf(access), favourites.Contains(card.Type.jsonKey),
                Menu.CanFlyAircraft(card.Type) && access is HangarAccess.Owned or HangarAccess.OnLoan or HangarAccess.Buy, filtered);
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
        int order = sort == Sort.Name ? string.Compare(a.Type.code, b.Type.code, StringComparison.OrdinalIgnoreCase) : SortValue(a.Type).CompareTo(SortValue(b.Type));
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
