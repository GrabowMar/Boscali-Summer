using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// CHAIN OF COMMAND tab: borderless A · Glass hierarchy cards for theater seat, doctrine, front commanders, and regiments.
internal sealed partial class StrMfdPanel
{
    private const int MaxCommanderRows = 6;
    private const int MaxAppointRows = 4;
    private const int DoctrineCount = 3;

    private static readonly WarDoctrine[] DoctrineOrder =
    {
        WarDoctrine.TotalWar,
        WarDoctrine.Fortress,
        WarDoctrine.ShadowWar,
    };

    private StrChainSeatCard theaterCard;
    private StrSectionBar appointSection;
    private readonly AvRow[] appointRows = new AvRow[MaxAppointRows];
    private readonly AvControl[] appointButtons = new AvControl[MaxAppointRows];
    private readonly ulong[] appointIds = new ulong[MaxAppointRows];
    private StrSectionBar doctrineSection;
    private readonly StrDoctrineRow[] doctrineRows = new StrDoctrineRow[DoctrineCount];
    private StrSectionBar commanderSection;
    private readonly StrCommanderRow[] commanderRows = new StrCommanderRow[MaxCommanderRows];
    private readonly int[] commanderFrontIds = new int[MaxCommanderRows];
    private StrSectionBar regimentSection;
    private AvTable<WarRegimentView> chainRegimentTable;
    private float nextAppointCheck;
    private byte appointCheckSide;

    private void ComposeChainTab(AvConsole console)
    {
        AvFlow page = console.Page(TabChain);

        theaterCard = Live(TabChain, page.Add(new StrChainSeatCard(page.Content)));
        theaterCard.Help = "Who commands the whole theater. Every front commander takes orders from this seat.";

        appointSection = Live(TabChain, page.Add(new StrSectionBar(page.Content, "Appoint the seat", "Host", AvIcon.UsersGroup)));
        for (int i = 0; i < MaxAppointRows; i++)
        {
            int idx = i;
            appointRows[i] = Live(TabChain, page.Add(new AvRow(page.Content)));
            appointButtons[i] = appointRows[i].AddTrailing(new AvControl.Spec("APPOINT", () => ExecuteAppoint(appointIds[idx]), AvButtonStyle.Default));
            appointButtons[i].SingleLine();
        }

        doctrineSection = Live(TabChain, page.Add(new StrSectionBar(page.Content, "Theater doctrine", "None", AvIcon.Crest)));
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            doctrineRows[i] = Live(TabChain, page.Add(new StrDoctrineRow(page.Content,
                StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(d)),
                StrGeneralSeatModel.DoctrineEffect(d),
                DoctrineFallbackIcon(d),
                () => OnDoctrineClicked(d))));
        }

        commanderSection = Live(TabChain, page.Add(new StrSectionBar(page.Content, "Front commanders", string.Empty, AvIcon.Pilot)));
        for (int i = 0; i < MaxCommanderRows; i++)
        {
            int idx = i;
            commanderRows[i] = Live(TabChain, page.Add(new StrCommanderRow(page.Content,
                () => SelectFront(commanderFrontIds[idx]),
                () => PingFrontHq(commanderFrontIds[idx]))));
        }

        regimentSection = Live(TabChain, page.Add(new StrSectionBar(page.Content, "Regiments", string.Empty, AvIcon.Tank)));
        chainRegimentTable = Live(TabChain, page.Add(new AvTable<WarRegimentView>(page.Content, page.Ticker, 6, RegimentColumns(withStatus: true),
            rowState: r => ReadinessState(r.Readiness),
            rowHelp: r => "Regiment " + r.Id.ToString(CultureInfo.InvariantCulture) + ": " + r.UnitCount.ToString(CultureInfo.InvariantCulture) +
                          " units at " + AvNum.PercentWhole(r.Readiness) + " readiness.")));
        chainRegimentTable.EmptyText = "NO REGIMENT ON THIS FRONT";

        console.Orders(TabChain,
            "The seat commands every front. Anyone on the side can enact a doctrine; only the host appoints the seat. Pick a commander to inspect regiments.");
    }

    private void ClearChainParts()
    {
        theaterCard = null;
        appointSection = null;
        doctrineSection = null;
        commanderSection = null;
        regimentSection = null;
        chainRegimentTable = null;
        for (int i = 0; i < MaxAppointRows; i++) { appointRows[i] = null; appointButtons[i] = null; appointIds[i] = 0UL; }
        for (int i = 0; i < DoctrineCount; i++) doctrineRows[i] = null;
        for (int i = 0; i < MaxCommanderRows; i++) { commanderRows[i] = null; commanderFrontIds[i] = 0; }
        nextAppointCheck = 0f;
        appointCheckSide = 0;
    }

    private void RenderChainPage(in WarSnapshotView snap, WarSeatView seat, byte side)
    {
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;
        WarDoctrine activeDoc = WarState.GetDoctrine(side);
        string docLabel = activeDoc == WarDoctrine.None ? "None" : StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(activeDoc));
        string summary = "Doctrine " + docLabel + " · Morale " +
                         Mathf.RoundToInt(WarState.GetMorale(side)).ToString(CultureInfo.InvariantCulture) + "% · " +
                         scratch.Fronts.Count.ToString(CultureInfo.InvariantCulture) + (scratch.Fronts.Count == 1 ? " front" : " fronts");

        if (!seat.HasPlayerSeat) theaterCard.Bind("AI", "AI general", summary, "AI", AvState.Inert);
        else if (seated) theaterCard.Bind("YO", "You", summary, "Seated", AvState.Ready);
        else
        {
            string holder = StrUiKit.MixedTitle(seat.HolderName);
            theaterCard.Bind(StrUiKit.InitialsOf(holder), holder, summary, "Seated", AvState.Caution);
        }

        BindAppointRows(seat);

        doctrineSection.SetSummary(docLabel);
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            bool isOn = d == activeDoc;
            Sprite art = NationArt.Get(StrGeneralSeatModel.DoctrineArtKey(d));
            doctrineRows[i].Bind(art != null ? art.texture : null, isOn,
                isOn ? StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(d)) + " is the doctrine in force."
                     : "Enact " + StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(d)) + ": " + StrGeneralSeatModel.DoctrineEffect(d) + ".");
        }

        // shortcut: shows the first 6 fronts; switch to a paged AvTable if a map ever fields more.
        int count = Mathf.Min(scratch.Fronts.Count, MaxCommanderRows);
        commanderSection.SetSummary(scratch.Fronts.Count.ToString(CultureInfo.InvariantCulture) + (scratch.Fronts.Count == 1 ? " front" : " fronts"));
        for (int i = 0; i < MaxCommanderRows; i++)
        {
            bool show = i < count;
            commanderRows[i].SetShown(show);
            commanderFrontIds[i] = show ? scratch.Fronts[i].Id : 0;
            if (!show) continue;
            WarFrontView f = scratch.Fronts[i];
            string hq = HqStatus(in f, snap.GameTime, out AvState hqState);
            string cmdName = StrUiKit.MixedTitle(StrGeneralSeatModel.FormatCommanderName(f.CommanderName));
            string frontZone = StrUiKit.MixedTitle(StrGeneralSeatModel.ZoneName(in snap, f.HqZoneId));
            string frontText = string.IsNullOrEmpty(frontZone) ? "Front " + f.Id.ToString(CultureInfo.InvariantCulture)
                : f.Id.ToString(CultureInfo.InvariantCulture) + " · " + frontZone;
            string sub = frontText + " · " + StrUiKit.MixedTitle(StrGeneralSeatModel.CommanderTraitText(f.CommanderTrait)) +
                         " · " + StrUiKit.MixedTitle(StrGeneralSeatModel.PostureLabel(f.Posture));
            commanderRows[i].Bind(StrUiKit.InitialsOf(f.CommanderName), cmdName, sub, hq, hqState, f.Id == selectedFrontId);
        }

        WarFrontView front = FindFront(selectedFrontId);
        string regCap = "No front";
        if (front.Id != 0)
        {
            string fZone = StrUiKit.MixedTitle(StrGeneralSeatModel.ZoneName(in snap, front.HqZoneId));
            regCap = string.IsNullOrEmpty(fZone) ? "Front " + front.Id.ToString(CultureInfo.InvariantCulture)
                : "Front " + front.Id.ToString(CultureInfo.InvariantCulture) + " · " + fZone;
        }
        regimentSection.SetSummary(regCap);
        scratch.FrontRegiments.Clear();
        for (int i = 0; i < scratch.Regiments.Count; i++)
            if (front.Id != 0 && scratch.Regiments[i].FrontId == front.Id) scratch.FrontRegiments.Add(scratch.Regiments[i]);
        chainRegimentTable.SetItems(scratch.FrontRegiments);

        string who = !seat.HasPlayerSeat ? "AI general commands" : seated ? "You have command" : StrUiKit.MixedTitle(seat.HolderName) + " commands";
        Console.Footer.Set(who + " · Doctrine " + docLabel + ".", seated ? AvState.Ready : AvState.Inert);
    }

    private void BindAppointRows(WarSeatView seat)
    {
        bool show = seat.CanAppointSeat && HasAppointCandidates(seat);
        appointSection.SetShown(show);
        int players = show ? Mathf.Min(scratch.PlayerIds.Count, MaxAppointRows - 1) : 0;
        for (int i = 0; i < MaxAppointRows; i++)
        {
            bool rowShown = show && i <= players;
            appointRows[i].SetShown(rowShown);
            if (!rowShown) continue;
            ulong id = i == 0 ? 0UL : scratch.PlayerIds[i - 1];
            appointIds[i] = id;
            bool current = i == 0 ? !seat.HasPlayerSeat : seat.HasPlayerSeat && seat.HolderPlayerId == id;
            appointRows[i].Set(i == 0 ? "AI general" : StrUiKit.MixedTitle(scratch.PlayerNames[i - 1]),
                i == 0 ? "Hand the theater back to the AI" : "Give this player the command seat",
                string.Empty, current ? AvState.Ready : AvState.Info);
            appointButtons[i].Label = current ? "IN COMMAND" : "APPOINT";
            appointButtons[i].SetStyle(current ? AvButtonStyle.Quiet : AvButtonStyle.Default);
            appointButtons[i].Interactable = !current;
        }
    }

    // The faction roster walks every player, so it is re-read at most every 1.5 s.
    private bool HasAppointCandidates(WarSeatView seat)
    {
        float now = Time.unscaledTime;
        byte side = WarState.LocalSide;
        if (side != appointCheckSide || now >= nextAppointCheck)
        {
            appointCheckSide = side;
            nextAppointCheck = now + 1.5f;
            CollectFactionPlayers();
        }
        return scratch.PlayerIds.Count > 1 || (seat.HasPlayerSeat && !seat.LocalCanTake);
    }

    private void ExecuteAppoint(ulong playerId)
    {
        Feedback(WarState.AppointSeat(playerId), AvUiCue.Confirm);
        DisarmTargetPicker();
        ClearDraft();
        Refresh();
    }

    private void OnDoctrineClicked(WarDoctrine doctrine)
    {
        if (!WarState.Available) return;
        Feedback(WarState.SetDoctrine(doctrine), AvUiCue.Confirm);
        Refresh();
    }

    private void PingFrontHq(int frontId)
    {
        WarFrontView f = FindFront(frontId);
        if (f.Id != 0) FocusZone(f.HqZoneId);
    }

    private static AvIcon DoctrineFallbackIcon(WarDoctrine d) => d switch
    {
        WarDoctrine.TotalWar => AvIcon.Swords,
        WarDoctrine.Fortress => AvIcon.ShieldLock,
        WarDoctrine.ShadowWar => AvIcon.Eye,
        _ => AvIcon.Crest,
    };

    // Borderless s2 card for Theater commander seat.
    private sealed class StrChainSeatCard : AvPart
    {
        private readonly AvFrame frame;
        private readonly StrAvatar avatar;
        private readonly TMP_Text eyebrow, name, summary;
        private readonly StrPill pill;
        private AvState seatState = AvState.Inert;
        private float placedW = -1f;

        public StrChainSeatCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "TheaterSeatCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);
            avatar = new StrAvatar(Rect, "SeatAvatar", tacticalBadge: true);
            eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Label, "THEATER COMMANDER");
            eyebrow.fontStyle = FontStyles.UpperCase;
            name = AvText.Make(Rect, "Name", AvTextRole.Title, "AI general");
            summary = AvText.Make(Rect, "Summary", AvTextRole.ProseSmall, string.Empty);
            pill = new StrPill(Rect, "SeatPill");
            AvText.Fit(eyebrow, false); AvText.Fit(name, false); AvText.Fit(summary, false);
            Restyle();
        }

        public string Help
        {
            set
            {
                frame.raycastTarget = !string.IsNullOrEmpty(value);
                AvHelpTip.Attach(frame.gameObject, value, name);
            }
        }

        public void Bind(string initials, string holderName, string subText, string pillText, AvState pillState)
        {
            seatState = pillState;
            Color rim = pillState == AvState.Ready ? AvInk.State(AvState.Ready)
                : pillState == AvState.Caution ? AvInk.State(AvState.Caution) : AvInk.Select;
            avatar.SetBadge(initials, pillState == AvState.Inert ? AvIcon.Star : AvIcon.Crown, rim, rim);
            AvText.Set(name, holderName);
            AvText.Set(summary, subText);
            pill.Set(pillText, pillState);
            Restyle();
            if (placedW > 0f) Arrange(placedW);
        }

        public override float Measure(float width) => 66f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            Arrange(s.W);
        }

        private void Arrange(float w)
        {
            avatar.Place(12f, 15f, 36f);
            float pw = Mathf.Min(w * 0.30f, Mathf.Max(56f, pill.PreferredWidth));
            float tx = 58f, tw = Mathf.Max(0f, w - tx - pw - 20f);
            AvLay.Place(eyebrow.rectTransform, tx, 8f, tw, 13f);
            AvLay.Place(name.rectTransform, tx, 21f, tw, 22f);
            AvLay.Place(summary.rectTransform, tx, 43f, Mathf.Max(0f, w - tx - 12f), 16f);
            pill.Place(Mathf.Max(0f, w - pw - 12f), 12f, pw, 22f);
        }

        public override void Restyle()
        {
            Color picked = StrUiKit.PickedColor();
            Color accent = seatState == AvState.Ready ? picked
                : seatState == AvState.Caution ? AvInk.State(AvState.Caution)
                : AvStyleHost.FuiColor("select", AvTheme.Accent);
            frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
            frame.SetBracket(4f, accent.WithAlpha(0.45f));
            frame.SetLeftBar(seatState == AvState.Inert ? 0f : 3f, accent);
            frame.Paint(AvInk.Surface, seatState == AvState.Ready ? picked.WithAlpha(0.28f) : Color.clear);
            avatar.Restyle();
            eyebrow.color = seatState == AvState.Ready ? picked : AvInk.Muted;
            name.color = AvInk.Ink;
            summary.color = AvInk.Dim;
            pill.Restyle();
        }
    }

    // Borderless s2 doctrine card with 3px Magenta left bar + corner reticles when active and ENACT/ACTIVE button.
    private sealed class StrDoctrineRow : AvPart
    {
        private readonly AvFrame frame, badgePlate;
        private readonly Image leftBar;
        private readonly RawImage badge;
        private readonly TMP_Text badgeIcon, title, effect;
        private bool active;

        public readonly AvControl Button;

        public StrDoctrineRow(RectTransform parent, string titleText, string effectText, AvIcon fallbackIcon, Action onEnact)
        {
            Rect = AvLay.Child(parent, "Doctrine " + titleText);
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);
            leftBar = AvLay.Solid(Rect, "LeftBar", Color.clear);

            badgePlate = AvFrame.Add(Rect, "BadgePlate", default);
            badgePlate.Radius = 3f;
            badgePlate.Stroke = 1f;
            badgePlate.Bracket = 3f;
            badgePlate.raycastTarget = false;
            badgeIcon = AvIcons.Make(Rect, fallbackIcon, 15f, Color.white);

            var bGo = new GameObject("Badge", typeof(RectTransform), typeof(CanvasRenderer));
            bGo.transform.SetParent(Rect, false);
            badge = bGo.AddComponent<RawImage>();
            badge.raycastTarget = false;
            badge.enabled = false;

            title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
            effect = AvText.Make(Rect, "Effect", AvTextRole.ProseSmall, effectText);
            AvText.Fit(title, false); AvText.Fit(effect, false);

            Button = AvControl.Make(Rect, new AvControl.Spec("ENACT", onEnact, AvButtonStyle.Primary, AvIcon.Bolt));
            Button.SingleLine();
            Restyle();
        }

        public void Bind(Texture tex, bool isOn, string help)
        {
            active = isOn;
            bool hasTex = tex != null;
            badge.texture = tex;
            badge.enabled = hasTex;
            badgeIcon.gameObject.SetActive(!hasTex);
            Button.Label = isOn ? "ACTIVE" : "ENACT";
            Button.SetIcon(isOn ? AvIcon.Check : AvIcon.Bolt);
            Button.SetStyle(isOn ? AvButtonStyle.Quiet : AvButtonStyle.Primary);
            Button.Latched = isOn;
            Button.Interactable = !isOn;
            Button.Help = help;
            Restyle();
        }

        public override float Measure(float width) => 50f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(leftBar.rectTransform, 0f, 0f, 3f, s.H);
            float btnW = 84f;
            float left = 12f;
            AvLay.Place(badgePlate.rectTransform, left, (s.H - 26f) * 0.5f, 26f, 26f);
            AvLay.Place(badgeIcon.rectTransform, left, (s.H - 26f) * 0.5f, 26f, 26f);
            AvLay.Place(badge.rectTransform, left + 2f, (s.H - 22f) * 0.5f, 22f, 22f);
            left += 34f;
            float tw = Mathf.Max(0f, s.W - left - btnW - 20f);
            AvLay.Place(title.rectTransform, left, 8f, tw, 18f);
            AvLay.Place(effect.rectTransform, left, 27f, tw, 16f);
            AvLay.Place(Button.Rect, s.W - btnW - 10f, (s.H - 28f) * 0.5f, btnW, 28f);
        }

        public override void Restyle()
        {
            Color picked = StrUiKit.PickedColor();
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
            frame.SetBracket(active ? 4f : 0f, picked.WithAlpha(0.55f));
            frame.Paint(active ? AvInk.Raised : AvInk.Surface, active ? picked.WithAlpha(0.32f) : Color.clear);
            leftBar.color = active ? picked : Color.clear;
            Color plateEdge = (active ? picked : select).WithAlpha(0.35f);
            badgePlate.SetBracket(3f, plateEdge);
            badgePlate.Paint(StrUiKit.SunkenSurface(), plateEdge);
            badgeIcon.color = active ? picked : select.WithAlpha(0.8f);
            title.color = AvInk.Ink;
            effect.color = AvInk.Dim;
            Button.Restyle();
        }
    }

    // Hairline front commander row with circular initials, trait/front sub, HQ chip, focus icon button, and 3px Magenta selection bar.
    private sealed class StrCommanderRow : AvPart
    {
        private readonly AvFrame frame;
        private readonly Image leftBar, hairline;
        private readonly StrAvatar avatar;
        private readonly TMP_Text name, sub;
        private readonly StrPill hqPill;
        private readonly AvControl focusBtn;
        private readonly AvHit hit;
        private bool selected, hover;
        private float placedW = -1f;

        public StrCommanderRow(RectTransform parent, Action onSelect, Action onFocus)
        {
            Rect = AvLay.Child(parent, "CommanderRow");
            frame = AvFrame.Add(Rect, "Frame", default);
            AvLay.Fill(frame.rectTransform);
            leftBar = AvLay.Solid(Rect, "SelBar", Color.clear);
            hairline = AvLay.Solid(Rect, "Line", Color.clear);

            avatar = new StrAvatar(Rect, "Avatar");
            name = AvText.Make(Rect, "Name", AvTextRole.Head, string.Empty);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, string.Empty);
            AvText.Fit(name, false); AvText.Fit(sub, false);

            hqPill = new StrPill(Rect, "HqPill");
            focusBtn = AvControl.Make(Rect, new AvControl.Spec(string.Empty, onFocus, AvButtonStyle.Quiet, AvIcon.Focus2));
            focusBtn.Help = "Show this front's HQ on the map.";

            hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onSelect?.Invoke(); };
            Restyle();
        }

        public void Bind(string initials, string cmdName, string subText, string hqText, AvState hqState, bool isSelected)
        {
            avatar.Set(initials);
            AvText.Set(name, cmdName);
            AvText.Set(sub, subText);
            hqPill.Set(hqText, hqState);
            selected = isSelected;
            Restyle();
            if (placedW > 0f) Arrange(placedW, 48f);
        }

        public override float Measure(float width) => 48f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            Arrange(s.W, s.H);
        }

        private void Arrange(float w, float h)
        {
            AvLay.Place(leftBar.rectTransform, 0f, 0f, 3f, h);
            AvLay.Place(hairline.rectTransform, 0f, h - 1f, w, 1f);
            avatar.Place(10f, (h - 32f) * 0.5f, 32f);
            float btnW = 28f;
            float pillW = Mathf.Min(92f, Mathf.Max(64f, hqPill.PreferredWidth));
            float tx = 50f;
            float tw = Mathf.Max(0f, w - tx - pillW - btnW - 22f);
            AvLay.Place(name.rectTransform, tx, 7f, tw, 18f);
            AvLay.Place(sub.rectTransform, tx, 26f, tw, 16f);
            hqPill.Place(w - btnW - 14f - pillW, (h - 22f) * 0.5f, pillW, 22f);
            AvLay.Place(focusBtn.Rect, w - btnW - 8f, (h - 26f) * 0.5f, btnW, 26f);
        }

        public override void Restyle()
        {
            Color picked = StrUiKit.PickedColor();
            frame.SetBracket(selected ? 4f : 0f, picked.WithAlpha(0.55f));
            frame.Paint(selected ? AvInk.Raised : hover ? AvInk.Surface : Color.clear, Color.clear);
            leftBar.color = selected ? picked : Color.clear;
            hairline.color = AvInk.Hairline;
            avatar.Restyle();
            name.color = AvInk.Ink;
            sub.color = AvInk.Dim;
            hqPill.Restyle();
            focusBtn.Restyle();
        }
    }
}
