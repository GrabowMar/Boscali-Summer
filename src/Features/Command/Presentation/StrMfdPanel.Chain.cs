using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

// CHAIN OF COMMAND tab: the theater seat (and who the host can appoint), the theater doctrine,
// the front commanders under the seat and the regiments of the selected front.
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

    private AvRow theaterRow;
    private AvSection appointSection;
    private readonly AvRow[] appointRows = new AvRow[MaxAppointRows];
    private readonly AvControl[] appointButtons = new AvControl[MaxAppointRows];
    private readonly ulong[] appointIds = new ulong[MaxAppointRows];
    private AvSection doctrineSection;
    private readonly AvRow[] doctrineRows = new AvRow[DoctrineCount];
    private readonly AvControl[] doctrineButtons = new AvControl[DoctrineCount];
    private AvSection commanderSection;
    private readonly AvRow[] commanderRows = new AvRow[MaxCommanderRows];
    private readonly int[] commanderFrontIds = new int[MaxCommanderRows];
    private AvSection regimentSection;
    private AvTable<WarRegimentView> chainRegimentTable;
    private float nextAppointCheck;
    private byte appointCheckSide;

    private void ComposeChainTab(AvConsole console)
    {
        AvFlow page = console.Page(TabChain);

        AvCard authorityCard = Live(TabChain, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "COMMAND AUTHORITY", brackets: true)));
        AvFlow cf = authorityCard.Flow;
        cf.Section(AvIcon.Crown, "THEATER COMMANDER", "COMMAND SEAT");
        theaterRow = cf.Add(new AvRow(cf.Content));
        theaterRow.Help = "Who commands the whole theater. Every front commander takes orders from this seat.";

        appointSection = cf.Section(AvIcon.UsersGroup, "APPOINT THE SEAT", "HOST");
        for (int i = 0; i < MaxAppointRows; i++)
        {
            int idx = i;
            appointRows[i] = cf.Add(new AvRow(cf.Content));
            appointButtons[i] = appointRows[i].AddTrailing(new AvControl.Spec("APPOINT", () => ExecuteAppoint(appointIds[idx]), AvButtonStyle.Default));
            appointButtons[i].SingleLine();
        }

        AvCard doctrineCard = Live(TabChain, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STRATEGIC DOCTRINE", brackets: true)));
        AvFlow df = doctrineCard.Flow;
        doctrineSection = df.Section(AvIcon.Crest, "ACTIVE DOCTRINE", "NONE");
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            doctrineRows[i] = df.Add(new AvRow(df.Content));
            doctrineRows[i].BadgeSlot = true;
            doctrineButtons[i] = doctrineRows[i].AddTrailing(new AvControl.Spec("ENACT", () => OnDoctrineClicked(d), AvButtonStyle.Primary));
            doctrineButtons[i].SingleLine();
        }

        AvCard oobCard = Live(TabChain, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ORDER OF BATTLE (REGIMENTS)", brackets: true)));
        AvFlow of = oobCard.Flow;
        commanderSection = of.Section(AvIcon.Flag, "FRONT COMMANDERS", string.Empty);
        for (int i = 0; i < MaxCommanderRows; i++)
        {
            int idx = i;
            commanderRows[i] = of.Add(new AvRow(of.Content, () => SelectFront(commanderFrontIds[idx])));
            AvControl ping = commanderRows[i].AddTrailing(new AvControl.Spec(string.Empty, () => PingFrontHq(commanderFrontIds[idx]), AvButtonStyle.Quiet, AvIcon.Focus2));
            ping.Help = "Show this front's HQ on the map.";
        }

        regimentSection = of.Section(AvIcon.Formation, "ASSIGNED REGIMENTS", string.Empty);
        chainRegimentTable = of.Add(new AvTable<WarRegimentView>(of.Content, of.Ticker, 6, RegimentColumns(withStatus: true),
            rowState: r => ReadinessState(r.Readiness),
            rowHelp: r => "Regiment " + r.Id.ToString(CultureInfo.InvariantCulture) + ": " + r.UnitCount.ToString(CultureInfo.InvariantCulture) +
                          " units at " + AvNum.PercentWhole(r.Readiness) + " readiness."));
        chainRegimentTable.EmptyText = "NO REGIMENT ON THIS FRONT";

        console.Orders(TabChain,
            "The seat commands every front. Anyone on the side can enact a doctrine; only the host appoints the seat. Pick a commander to see their regiments.");
    }

    private void ClearChainParts()
    {
        theaterRow = null;
        appointSection = null;
        doctrineSection = null;
        commanderSection = null;
        regimentSection = null;
        chainRegimentTable = null;
        for (int i = 0; i < MaxAppointRows; i++) { appointRows[i] = null; appointButtons[i] = null; appointIds[i] = 0UL; }
        for (int i = 0; i < DoctrineCount; i++) { doctrineRows[i] = null; doctrineButtons[i] = null; }
        for (int i = 0; i < MaxCommanderRows; i++) { commanderRows[i] = null; commanderFrontIds[i] = 0; }
        nextAppointCheck = 0f;
        appointCheckSide = 0;
    }

    private void RenderChainPage(in WarSnapshotView snap, WarSeatView seat, byte side)
    {
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;
        WarDoctrine activeDoc = WarState.GetDoctrine(side);
        string docLabel = StrGeneralSeatModel.DoctrineLabel(activeDoc);
        string summary = "DOCTRINE " + docLabel + " · MORALE " +
                         Mathf.RoundToInt(WarState.GetMorale(side)).ToString(CultureInfo.InvariantCulture) + " · " +
                         scratch.Fronts.Count.ToString(CultureInfo.InvariantCulture) + (scratch.Fronts.Count == 1 ? " FRONT" : " FRONTS");
        if (!seat.HasPlayerSeat) theaterRow.Set("AI GENERAL", summary, "AI", AvState.Info);
        else if (seated) theaterRow.Set("YOU", summary, "SEATED", AvState.Ready);
        else theaterRow.Set(seat.HolderName.ToUpperInvariant(), summary, "SEATED", AvState.Caution);

        BindAppointRows(seat);

        doctrineSection.SetCaption(docLabel);
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            bool isOn = d == activeDoc;
            Sprite art = NationArt.Get(StrGeneralSeatModel.DoctrineArtKey(d));
            doctrineRows[i].SetBadge(art != null ? art.texture : null);
            doctrineRows[i].Set(StrGeneralSeatModel.DoctrineLabel(d), StrGeneralSeatModel.DoctrineEffect(d), string.Empty, isOn ? AvState.Ready : AvState.Info);
            doctrineRows[i].Armed = isOn;
            doctrineButtons[i].Label = isOn ? "ACTIVE" : "ENACT";
            doctrineButtons[i].SetStyle(isOn ? AvButtonStyle.Quiet : AvButtonStyle.Primary);
            doctrineButtons[i].Latched = isOn;
            doctrineButtons[i].Interactable = !isOn;
            doctrineButtons[i].Help = isOn
                ? StrGeneralSeatModel.DoctrineLabel(d) + " is the doctrine in force."
                : "Enact " + StrGeneralSeatModel.DoctrineLabel(d) + ": " + StrGeneralSeatModel.DoctrineEffect(d) + ".";
        }

        // shortcut: shows the first 6 fronts; switch to a paged AvTable if a map ever fields more.
        int count = Mathf.Min(scratch.Fronts.Count, MaxCommanderRows);
        commanderSection.SetCaption(scratch.Fronts.Count.ToString(CultureInfo.InvariantCulture) + (scratch.Fronts.Count == 1 ? " FRONT" : " FRONTS"));
        for (int i = 0; i < MaxCommanderRows; i++)
        {
            bool show = i < count;
            commanderRows[i].SetShown(show);
            commanderFrontIds[i] = show ? scratch.Fronts[i].Id : 0;
            if (!show) continue;
            WarFrontView f = scratch.Fronts[i];
            string hq = HqStatus(in f, snap.GameTime, out AvState hqState);
            commanderRows[i].Set(StrGeneralSeatModel.FormatCommanderName(f.CommanderName),
                StrGeneralSeatModel.FrontLabel(in snap, f) + " · " + StrGeneralSeatModel.CommanderTraitText(f.CommanderTrait) + " · " +
                StrGeneralSeatModel.PostureLabel(f.Posture),
                hq, hqState);
            commanderRows[i].Armed = f.Id == selectedFrontId;
        }

        WarFrontView front = FindFront(selectedFrontId);
        regimentSection.SetCaption(front.Id != 0 ? StrGeneralSeatModel.FrontLabel(in snap, front) : "NO FRONT");
        scratch.FrontRegiments.Clear();
        for (int i = 0; i < scratch.Regiments.Count; i++)
            if (front.Id != 0 && scratch.Regiments[i].FrontId == front.Id) scratch.FrontRegiments.Add(scratch.Regiments[i]);
        chainRegimentTable.SetItems(scratch.FrontRegiments);

        string who = !seat.HasPlayerSeat ? "AI GENERAL COMMANDS" : seated ? "YOU COMMAND" : seat.HolderName.ToUpperInvariant() + " COMMANDS";
        Console.Footer.Set(who + " · DOCTRINE " + docLabel, seated ? AvState.Ready : AvState.Inert);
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
            appointRows[i].Set(i == 0 ? "AI GENERAL" : scratch.PlayerNames[i - 1].ToUpperInvariant(),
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
}
