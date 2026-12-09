using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// COMMAND tab: sitrep & seat, fronts table, front tasking & staged order, active operations.
internal sealed partial class StrMfdPanel
{
    private enum OrderMode : byte { None, Offensive, Move }

    private static readonly string[] PostureChoices = { "HOLD", "ATTACK", "FALL BACK" };
    private static readonly string[] TempoChoices = { "CAREFUL", "BALANCED", "RUSH" };

    private readonly Dictionary<int, float> frontSupplyById = new Dictionary<int, float>(8);

    private StrCardBanner sitrepBanner;
    private AvNote planNote;
    private AvTable<StrFrontSitrepRow> frontTable;
    private AvCard frontCard;
    private AvKeyHeader frontHeader;
    private AvRow commanderRow;
    private AvNote seatHint;
    private AvSegmented postureStrip;
    private AvSegmented tempoStrip;
    private AvButtons modeBar;
    private AvTable<WarZoneView> targetTable;
    private AvButtons airAssaultBar;
    private AvTable<WarRegimentView> moveRegimentTable;
    private AvTable<StrFrontSitrepRow> destTable;
    private AvSection stagedSection;
    private AvNote previewNote;
    private AvButtons confirmBar;
    private AvTable<WarOffensiveRow> offensiveTable;

    private OrderMode mode;
    private int selectedZoneId;
    private int selectedRegimentId;
    private int selectedDestFrontId;
    private bool airAssault;
    private bool hasStaged;
    private WarOrder stagedOrder;
    private WarOrderPreview stagedPreview;

    private void ComposeCommandTab(AvConsole console)
    {
        AvFlow page = console.Page(TabCommand);

        AvCard sitrepCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER SITREP & SEAT", brackets: true)));
        AvFlow sf = sitrepCard.Flow;
        sitrepBanner = sf.Add(new StrCardBanner(sf.Content, plateHeight: 46f));
        seatRow = sf.Add(new AvRow(sf.Content));
        seatRow.Help = "Theater command seat. The AI general commands until a player takes the seat.";
        seatButton = seatRow.AddTrailing(new AvControl.Spec("TAKE SEAT", OnSeatToggleClicked, AvButtonStyle.Primary));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;
        planNote = sf.Add(new AvNote(sf.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = false, MinHeight = 20f });

        AvCard frontsCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ACTIVE FRONTS", brackets: true)));
        AvFlow af = frontsCard.Flow;
        frontTable = af.Add(new AvTable<StrFrontSitrepRow>(af.Content, af.Ticker, 4, ActiveFrontColumns(),
            rowState: r => r.State,
            rowHelp: r => "Give orders to front " + r.Name + "."));
        frontTable.EmptyText = "NO ACTIVE FRONTS";
        frontTable.RowClicked += (_, row) => SelectFront(row.FrontId);

        frontCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FRONT TASKING & STAGED ORDER", brackets: true)));
        AvFlow f = frontCard.Flow;
        frontHeader = f.Add(new AvKeyHeader(f.Content, AvIcon.Flag, "FRONT"));
        commanderRow = f.Add(new AvRow(f.Content));
        commanderRow.Help = "The front commander, the bonus their trait gives, and whether the front HQ still stands.";
        seatHint = f.Add(new AvNote(f.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });

        postureStrip = f.Add(new AvSegmented(f.Content, "POSTURE", PostureChoices, PostureIndex, i => StagePosture((WarPosture)i)));
        postureStrip.Options[0].Help = "Hold: dig in and build trenches on the line.";
        postureStrip.Options[1].Help = "Attack: the front pushes into the enemy line.";
        postureStrip.Options[2].Help = "Fall back: give ground to save the regiments.";
        tempoStrip = f.Add(new AvSegmented(f.Content, "TEMPO", TempoChoices, TempoIndex, i => StageTempo((WarAggressiveness)i)));
        tempoStrip.Options[0].Help = "Careful: slower launches, fewer losses.";
        tempoStrip.Options[1].Help = "Balanced: standard launches and losses.";
        tempoStrip.Options[2].Help = "Rush: fastest launches, heavier losses.";

        modeBar = f.Buttons(
            new AvControl.Spec("LAUNCH OFFENSIVE", () => ToggleMode(OrderMode.Offensive), AvButtonStyle.Default, AvIcon.Target),
            new AvControl.Spec("MOVE REGIMENT", () => ToggleMode(OrderMode.Move), AvButtonStyle.Default, AvIcon.ChartArrows));
        modeBar.Controls[0].SingleLine();
        modeBar.Controls[0].Help = "Pick an enemy zone up to three zones past this front and preview the offensive.";
        modeBar.Controls[1].SingleLine();
        modeBar.Controls[1].Help = "Send one of this front's regiments to another front.";

        targetTable = f.Add(new AvTable<WarZoneView>(f.Content, f.Ticker, 5, new[]
        {
            new AvColumn<WarZoneView>("TARGET", ZoneTitle, weight: 1.5f),
            new AvColumn<WarZoneView>("TYPE", z => StrGeneralSeatModel.ZoneKindLabel(z.Kind), fixedWidth: 68f),
            new AvColumn<WarZoneView>("HELD BY", z => z.Owner == 0 ? "NEUTRAL" : "ENEMY", fixedWidth: 62f,
                state: z => z.Owner == 0 ? AvState.Info : AvState.Danger),
            new AvColumn<WarZoneView>("STR", z => AvNum.PercentWhole(z.Strength), align: TextAlignmentOptions.MidlineRight, fixedWidth: 42f),
        }, rowHelp: z => "Preview an offensive on " + ZoneTitle(z) + "."));
        targetTable.EmptyText = "NO ENEMY ZONE IN REACH OF THIS FRONT";
        targetTable.RowClicked += (_, z) => StageOffensive(z.Id);

        airAssaultBar = f.Buttons(new AvControl.Spec("AIR ASSAULT", OnAirAssaultToggled, AvButtonStyle.Toggle, AvIcon.Helicopter));
        airAssaultBar.Controls[0].SingleLine();
        airAssaultBar.Controls[0].Help = "Open the offensive with a helicopter assault wave.";

        moveRegimentTable = f.Add(new AvTable<WarRegimentView>(f.Content, f.Ticker, 4, RegimentColumns(withStatus: false),
            rowState: r => ReadinessState(r.Readiness),
            rowHelp: r => "Move regiment " + r.Id.ToString(CultureInfo.InvariantCulture) + "."));
        moveRegimentTable.EmptyText = "NO REGIMENT ON THIS FRONT";
        moveRegimentTable.RowClicked += (_, r) =>
        {
            ClearStaged();
            selectedRegimentId = r.Id;
            Refresh();
        };

        destTable = f.Add(new AvTable<StrFrontSitrepRow>(f.Content, f.Ticker, 4, FrontColumns(),
            rowState: r => r.State,
            rowHelp: r => "Preview the move to front " + r.Name + "."));
        destTable.EmptyText = "NO OTHER FRONT TO MOVE TO";
        destTable.RowClicked += (_, r) => StageMove(r.FrontId);

        stagedSection = f.Section(AvIcon.Check, "STAGED ORDER", "PENDING");
        previewNote = f.Add(new AvNote(f.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });
        confirmBar = f.Buttons(
            new AvControl.Spec("CONFIRM ORDER", OnConfirmClicked, AvButtonStyle.Primary, AvIcon.Check),
            new AvControl.Spec("CANCEL", CancelOrder, AvButtonStyle.Quiet, AvIcon.X));
        confirmBar.Controls[0].SingleLine();
        confirmBar.Controls[0].Help = "Send the previewed order to the front.";
        confirmBar.Controls[1].SingleLine();
        confirmBar.Controls[1].Help = "Drop this order.";

        AvCard offensiveCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ACTIVE OPERATIONS", brackets: true)));
        AvFlow of = offensiveCard.Flow;
        offensiveTable = of.Add(new AvTable<WarOffensiveRow>(of.Content, of.Ticker, 4, new[]
        {
            new AvColumn<WarOffensiveRow>("OBJECTIVE", r => r.Objective, weight: 1.6f),
            new AvColumn<WarOffensiveRow>("SIDE", r => r.Ours ? "OURS" : "ENEMY", fixedWidth: 56f,
                state: r => r.Ours ? AvState.Ready : AvState.Danger),
            new AvColumn<WarOffensiveRow>("PHASE", r => r.Phase, fixedWidth: 68f),
            new AvColumn<WarOffensiveRow>("PROG", r => r.Progress, align: TextAlignmentOptions.MidlineRight, fixedWidth: 50f),
        },
            rowState: r => r.Ours ? AvState.Ready : AvState.Danger,
            rowHelp: r => (r.Ours ? "Our offensive on " : "Enemy offensive on ") + r.Objective + ". Click to show it on the map."));
        offensiveTable.EmptyText = "NO ACTIVE OPERATION UNDER WAY";
        offensiveTable.RowClicked += (_, r) => FocusZone(r.TargetZoneId);

        console.Orders(TabCommand,
            "Pick a front in the table or on the map. With the command seat you set its posture and tempo, launch an offensive or move a regiment, then confirm.");
    }

    private void ClearCommandParts()
    {
        frontSupplyById.Clear();
        sitrepBanner = null;
        planNote = null;
        frontTable = null;
        frontCard = null;
        frontHeader = null;
        commanderRow = null;
        seatHint = null;
        postureStrip = null;
        tempoStrip = null;
        modeBar = null;
        targetTable = null;
        airAssaultBar = null;
        moveRegimentTable = null;
        destTable = null;
        stagedSection = null;
        previewNote = null;
        confirmBar = null;
        offensiveTable = null;
    }

    private void RenderCommandPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool seated)
    {
        WarIntel.CollectOffensives(in snap, side, scratch.Offensives);
        BindSitrepBanner(in snap, side);
        BindPlanStrip(planNote, in snap, side, "The AI general is holding the line");

        UpdateFrontSupplyLookup(in snap);
        StrGeneralSeatModel.CollectFrontSitrep(in snap, side, scratch.Fronts, scratch.FrontRows);
        frontTable.SetItems(scratch.FrontRows);
        frontTable.SelectedIndex = RowIndex(scratch.FrontRows, selectedFrontId);

        WarFrontView front = FindFront(selectedFrontId);
        bool hasFront = front.Id != 0;
        bool canOrder = seated && hasFront;
        if (!canOrder && (mode != OrderMode.None || hasStaged)) ClearDraft();

        frontCard.SetShown(hasFront);
        if (hasFront)
        {
            frontHeader.SetTitle(StrGeneralSeatModel.FrontLabel(in snap, front));
            frontHeader.SetCaption(StrGeneralSeatModel.PostureLabel(front.Posture) + " · " + StrGeneralSeatModel.AggressivenessLabel(front.Aggressiveness));
            string hq = HqStatus(in front, snap.GameTime, out AvState hqState);
            commanderRow.Set(StrGeneralSeatModel.FormatCommanderName(front.CommanderName),
                StrGeneralSeatModel.CommanderTraitText(front.CommanderTrait) + " · " +
                front.RegimentCount.ToString(CultureInfo.InvariantCulture) + " REGIMENTS",
                hq, hqState);
            seatHint.Set(canOrder ? string.Empty
                : !seat.HasPlayerSeat ? "AI GENERAL IN COMMAND · TAKE THE SEAT TO GIVE ORDERS"
                : "SEAT HELD BY " + seat.HolderName.ToUpperInvariant() + " · ORDERS LOCKED",
                AvState.Caution);
        }

        postureStrip.SetShown(canOrder);
        tempoStrip.SetShown(canOrder);
        modeBar.SetShown(canOrder);
        if (canOrder)
        {
            postureStrip.Refresh();
            tempoStrip.Refresh();
            modeBar.Controls[0].Latched = mode == OrderMode.Offensive;
            modeBar.Controls[1].Latched = mode == OrderMode.Move;
        }

        bool offensive = canOrder && mode == OrderMode.Offensive;
        targetTable.SetShown(offensive);
        airAssaultBar.SetShown(offensive);
        if (offensive)
        {
            StrGeneralSeatModel.CollectReachableEnemyZones(in snap, side, front.Id, scratch, scratch.Zones);
            targetTable.SetItems(scratch.Zones);
            int sel = -1;
            for (int i = 0; i < scratch.Zones.Count; i++) if (scratch.Zones[i].Id == selectedZoneId) { sel = i; break; }
            targetTable.SelectedIndex = sel;
            airAssaultBar.Controls[0].Latched = airAssault;
            EnsureTargetPicker();
        }
        else DisarmTargetPicker();

        bool move = canOrder && mode == OrderMode.Move;
        moveRegimentTable.SetShown(move);
        if (move)
        {
            scratch.FrontRegiments.Clear();
            int sel = -1;
            for (int i = 0; i < scratch.Regiments.Count; i++)
            {
                if (scratch.Regiments[i].FrontId != front.Id) continue;
                if (scratch.Regiments[i].Id == selectedRegimentId) sel = scratch.FrontRegiments.Count;
                scratch.FrontRegiments.Add(scratch.Regiments[i]);
            }
            if (sel < 0 && selectedRegimentId != 0) { ClearStaged(); selectedRegimentId = 0; }
            moveRegimentTable.SetItems(scratch.FrontRegiments);
            moveRegimentTable.SelectedIndex = sel;

            scratch.DestRows.Clear();
            for (int i = 0; i < scratch.FrontRows.Count; i++)
                if (scratch.FrontRows[i].FrontId != front.Id) scratch.DestRows.Add(scratch.FrontRows[i]);
            destTable.SetItems(scratch.DestRows);
            destTable.SelectedIndex = RowIndex(scratch.DestRows, selectedDestFrontId);
        }
        destTable.SetShown(move && selectedRegimentId != 0);

        bool showStaged = canOrder && (hasStaged || mode != OrderMode.None);
        stagedSection.SetShown(showStaged);
        if (showStaged)
            stagedSection.SetCaption(hasStaged ? (stagedPreview.Valid ? "READY" : "BLOCKED") : "DRAFTING");

        AvState previewState = AvState.Inert;
        previewNote.Set(canOrder ? PreviewText(out previewState) : string.Empty, previewState);
        confirmBar.SetShown(canOrder && hasStaged);
        confirmBar.Controls[0].Interactable = hasStaged && stagedPreview.Valid;

        offensiveTable.SetItems(scratch.Offensives);

        UpdateCommandFooter(seat, seated);
    }

    private void BindSitrepBanner(in WarSnapshotView snap, byte side)
    {
        WarWorldEventView ev = snap.ActiveWorldEvent;
        if (ev.Active)
        {
            string target = ev.TargetSide == 0 ? "WHOLE THEATER" : ev.TargetSide == side ? "OUR SIDE" : "ENEMY SIDE";
            sitrepBanner.Bind(ev.PosterId, ev.Title.ToUpperInvariant(), ev.Summary + " · " + target,
                AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, ev.EndsAt - snap.GameTime))), AvState.Info, AvIcon.AlertTriangle);
            return;
        }
        int pct = Mathf.RoundToInt(StrGeneralSeatModel.ComputeMomentumShare(in snap, side) * 100f);
        int fronts = scratch.Fronts.Count;
        int regs = scratch.Regiments.Count;
        int ops = scratch.Offensives.Count;
        AvState st = pct >= 55 ? AvState.Ready : pct <= 45 ? AvState.Caution : AvState.Info;
        sitrepBanner.Bind(null,
            "THEATER SITUATION · " + pct.ToString(CultureInfo.InvariantCulture) + "% MOMENTUM",
            fronts.ToString(CultureInfo.InvariantCulture) + (fronts == 1 ? " FRONT · " : " FRONTS · ") +
            regs.ToString(CultureInfo.InvariantCulture) + " REGIMENTS · " +
            ops.ToString(CultureInfo.InvariantCulture) + (ops == 1 ? " OPERATION" : " OPERATIONS"),
            AvNum.Clock(snap.GameTime), st, AvIcon.Territory);
    }

    private void UpdateFrontSupplyLookup(in WarSnapshotView snap)
    {
        frontSupplyById.Clear();
        for (int i = 0; i < scratch.Fronts.Count; i++)
        {
            WarFrontView f = scratch.Fronts[i];
            float sup = 0.5f;
            if (f.HqZoneId != 0 && snap.Zones != null)
            {
                for (int z = 0; z < snap.Zones.Count; z++)
                {
                    if (snap.Zones[z].Id == f.HqZoneId) { sup = Mathf.Clamp01(snap.Zones[z].Supply); break; }
                }
            }
            frontSupplyById[f.Id] = sup;
        }
    }

    private string FrontSupplyText(int frontId) =>
        frontSupplyById.TryGetValue(frontId, out float s) ? AvNum.PercentWhole(s) : "--";

    private AvState FrontSupplyState(int frontId)
    {
        if (!frontSupplyById.TryGetValue(frontId, out float s)) return AvState.Inert;
        return s >= 0.65f ? AvState.Ready : s >= 0.35f ? AvState.Info : AvState.Caution;
    }

    private AvColumn<StrFrontSitrepRow>[] ActiveFrontColumns() => new[]
    {
        new AvColumn<StrFrontSitrepRow>("FRONT", r => r.Name, weight: 1.35f),
        new AvColumn<StrFrontSitrepRow>("POSTURE", r => r.PostureText, fixedWidth: 78f, state: r => r.State),
        new AvColumn<StrFrontSitrepRow>("TEMPO", r => r.TempoText, fixedWidth: 66f),
        new AvColumn<StrFrontSitrepRow>("SUP", r => FrontSupplyText(r.FrontId), align: TextAlignmentOptions.MidlineRight, fixedWidth: 40f,
            state: r => FrontSupplyState(r.FrontId)),
        new AvColumn<StrFrontSitrepRow>("FORCE", r => r.ForceText, align: TextAlignmentOptions.MidlineRight, fixedWidth: 52f),
    };

    private string PreviewText(out AvState state)
    {
        state = AvState.Info;
        if (hasStaged)
        {
            state = !stagedPreview.Valid || stagedPreview.HasGapWarning ? AvState.Caution : AvState.Ready;
            string line = stagedPreview.SummaryLine;
            if (stagedPreview.Valid && stagedPreview.Verb == WarVerbKind.Posture && stagedPreview.OddsRatio > 0f)
                line += " · " + AvNum.Fixed(stagedPreview.OddsRatio, 1) + "x ODDS";
            return line;
        }
        if (mode == OrderMode.Offensive) return "Pick the target in the list, or click it on the map";
        if (mode == OrderMode.Move) return selectedRegimentId == 0 ? "Pick the regiment to move" : "Pick the front it moves to";
        return string.Empty;
    }

    private void UpdateCommandFooter(WarSeatView seat, bool seated)
    {
        if (mode == OrderMode.Offensive && MapPicker.IsBusy)
            Console.Footer.Set(MapPicker.Prompt, AvState.Caution);
        else if (!seat.HasPlayerSeat)
            Console.Footer.Set("AI GENERAL IN COMMAND", AvState.Inert);
        else if (!seated)
            Console.Footer.Set("SEAT HELD BY " + seat.HolderName.ToUpperInvariant(), AvState.Caution);
        else if (hasStaged)
            Console.Footer.Set(stagedPreview.Valid ? "ORDER READY · CONFIRM TO SEND IT" : "ORDER NOT POSSIBLE · CHANGE IT",
                stagedPreview.Valid ? AvState.Ready : AvState.Caution);
        else
            Console.Footer.Set("YOU HAVE COMMAND · PICK A FRONT AND AN ORDER", AvState.Ready);
    }

    private bool StagedFor(WarVerbKind verb, int frontId) =>
        hasStaged && stagedOrder.Verb == verb && stagedOrder.FrontId == frontId;

    private int PostureIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return -1;
        return (int)(StagedFor(WarVerbKind.Posture, f.Id) ? stagedOrder.Posture : f.Posture);
    }

    private int TempoIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return -1;
        return (int)(StagedFor(WarVerbKind.Aggressiveness, f.Id) ? stagedOrder.Aggressiveness : f.Aggressiveness);
    }

    private void StagePosture(WarPosture posture)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        ClearStaged();
        mode = OrderMode.None;
        if (posture == f.Posture) { Refresh(); return; }
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Posture, FrontId = f.Id, Posture = posture });
    }

    private void StageTempo(WarAggressiveness tempo)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        ClearStaged();
        mode = OrderMode.None;
        if (tempo == f.Aggressiveness) { Refresh(); return; }
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Aggressiveness, FrontId = f.Id, Aggressiveness = tempo });
    }

    private void StageOffensive(int zoneId)
    {
        if (zoneId == 0 || selectedFrontId == 0) return;
        mode = OrderMode.Offensive;
        selectedZoneId = zoneId;
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Offensive, FrontId = selectedFrontId, ZoneId = zoneId, IsAirAssault = airAssault });
    }

    private void StageMove(int destFrontId)
    {
        if (selectedRegimentId == 0 || destFrontId == 0) return;
        selectedDestFrontId = destFrontId;
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Reassign, RegimentId = selectedRegimentId, TargetFrontId = destFrontId });
    }

    private void Stage(WarOrder order)
    {
        stagedOrder = order;
        hasStaged = true;
        RecomputeStagedPreview();
        Refresh();
    }

    private void RecomputeStagedPreview()
    {
        stagedPreview = WarState.PreviewOrder(stagedOrder);
        WarState.SetActivePreview(stagedPreview);
    }

    private void ToggleMode(OrderMode next)
    {
        ClearStaged();
        selectedRegimentId = 0;
        mode = mode == next ? OrderMode.None : next;
        Refresh();
    }

    private void OnAirAssaultToggled()
    {
        airAssault = !airAssault;
        if (selectedZoneId != 0) StageOffensive(selectedZoneId);
        else Refresh();
    }

    private void OnConfirmClicked()
    {
        if (!hasStaged || !stagedPreview.Valid) return;
        WarOrderResult result = WarState.SubmitOrder(stagedOrder);
        Feedback(result, AvUiCue.Confirm);
        if (result.Accepted)
        {
            DisarmTargetPicker();
            ClearDraft();
        }
        Refresh();
    }

    private void CancelOrder()
    {
        DisarmTargetPicker();
        ClearDraft();
        Refresh();
    }

    private void ClearStaged()
    {
        hasStaged = false;
        stagedOrder = default;
        stagedPreview = default;
        selectedZoneId = 0;
        selectedDestFrontId = 0;
        WarState.ClearActivePreview();
    }

    private void ClearDraft()
    {
        ClearStaged();
        mode = OrderMode.None;
        selectedRegimentId = 0;
        airAssault = false;
    }

    private static AvColumn<StrFrontSitrepRow>[] FrontColumns() => new[]
    {
        new AvColumn<StrFrontSitrepRow>("FRONT", r => r.Name, weight: 1.4f),
        new AvColumn<StrFrontSitrepRow>("STATUS", r => r.PostureText, fixedWidth: 82f, state: r => r.State),
        new AvColumn<StrFrontSitrepRow>("TEMPO", r => r.TempoText, fixedWidth: 74f),
        new AvColumn<StrFrontSitrepRow>("FORCE", r => r.ForceText, align: TextAlignmentOptions.MidlineRight, fixedWidth: 56f),
    };

    private static AvColumn<WarRegimentView>[] RegimentColumns(bool withStatus)
    {
        var name = new AvColumn<WarRegimentView>("REGIMENT", r => "REG " + r.Id.ToString(CultureInfo.InvariantCulture), weight: 1f);
        var role = new AvColumn<WarRegimentView>("ROLE", r => StrGeneralSeatModel.RoleLabel(r.Role), fixedWidth: 52f);
        var ready = new AvColumn<WarRegimentView>("READY", r => AvNum.PercentWhole(r.Readiness), align: TextAlignmentOptions.MidlineRight,
            fixedWidth: 52f, state: r => ReadinessState(r.Readiness));
        var units = new AvColumn<WarRegimentView>("UNITS", r => r.UnitCount.ToString(CultureInfo.InvariantCulture),
            align: TextAlignmentOptions.MidlineRight, fixedWidth: 46f);
        if (!withStatus) return new[] { name, role, ready, units };
        var status = new AvColumn<WarRegimentView>("STATUS", r => r.EtaSeconds > 0.5f
            ? "EN ROUTE " + AvNum.Clock(Mathf.Ceil(r.EtaSeconds))
            : r.Role == WarRegimentRole.Reserve ? "IN RESERVE" : "ON THE LINE", fixedWidth: 104f,
            state: r => r.EtaSeconds > 0.5f ? AvState.Caution : AvState.Info);
        return new[] { name, role, ready, units, status };
    }

    private static string ZoneTitle(WarZoneView z) =>
        string.IsNullOrEmpty(z.Name) ? "ZONE " + z.Id.ToString(CultureInfo.InvariantCulture) : z.Name.ToUpperInvariant();

    private static AvState ReadinessState(float readiness) =>
        readiness >= 0.65f ? AvState.Ready : readiness >= 0.35f ? AvState.Info : AvState.Caution;

    private static int RowIndex(List<StrFrontSitrepRow> rows, int frontId)
    {
        for (int i = 0; i < rows.Count; i++) if (rows[i].FrontId == frontId) return i;
        return -1;
    }
}
