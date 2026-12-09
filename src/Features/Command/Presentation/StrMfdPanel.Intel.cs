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

// INTEL tab: a read-only dashboard of the war. Balance of forces, enemy fronts, live modifiers, war assets.
internal sealed partial class StrMfdPanel
{
    private static readonly string[] BalanceKeys =
    {
        "TERRITORY", "AIRBASES", "REGIMENTS", "UNITS", "READINESS", "SUPPLY", "MORALE", "OFFENSIVES",
    };

    private static readonly string[] BalanceHelp =
    {
        "Zones each side holds.",
        "Airbases each side holds.",
        "Regiments in the field.",
        "Ground units across all regiments.",
        "Average readiness of each side's regiments.",
        "Average supply across each side's zones.",
        "Home-front morale of each side.",
        "Offensives staging or under way.",
    };

    private AvCard cabinetCard;
    private AvRow cabinetAlert;
    private StrCardBanner eventBanner;
    private readonly AvKeyValueRow[] balanceRows = new AvKeyValueRow[8];
    private AvKeyValueRow enemyEstimateRow;
    private AvTable<StrFrontSitrepRow> enemyFrontTable;
    private AvSection modifierSection;
    private AvTable<WarModifierRow> modifierTable;
    private AvKeyValueRow opsSitesRow;
    private AvKeyValueRow contractsRow;
    private AvKeyValueRow doctrineRow;

    private void ComposeIntelTab(AvConsole console)
    {
        AvFlow page = console.Page(TabIntel);

        cabinetCard = Live(TabIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "CABINET DECISION", brackets: true)));
        AvFlow cf = cabinetCard.Flow;
        cabinetAlert = cf.Add(new AvRow(cf.Content));
        cabinetAlert.Help = "The cabinet is waiting on a decision. Answer it on FACTION › POLITICS.";
        AvControl decide = cabinetAlert.AddTrailing(new AvControl.Spec("DECIDE", () => AvConsole.Open("FAC", "POLITICS"), AvButtonStyle.Primary, AvIcon.ArrowRight, iconRight: true));
        decide.SingleLine();
        decide.Help = "Open FACTION › POLITICS to answer the cabinet.";

        eventBanner = Live(TabIntel, page.Add(new StrCardBanner(page.Content)));

        AvCard balance = Live(TabIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER FORCE BALANCE", brackets: true)));
        AvFlow bf = balance.Flow;
        bf.Section(AvIcon.Scale, "US vs ENEMY", "OUR SHARE BAR");
        for (int i = 0; i < BalanceKeys.Length; i++)
        {
            balanceRows[i] = bf.Add(new AvKeyValueRow(bf.Content, BalanceKeys[i], withMeter: true, height: 24f));
            balanceRows[i].Help = BalanceHelp[i] + " The bar is our share.";
        }

        AvCard fronts = Live(TabIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ENEMY FRONTS & ESTIMATES", brackets: true)));
        AvFlow ff = fronts.Flow;
        enemyEstimateRow = ff.Add(new AvKeyValueRow(ff.Content, "HOSTILE ORDER OF BATTLE", height: 24f));
        enemyEstimateRow.Help = "Estimated hostile fronts, regiments, and active enemy offensives.";
        enemyFrontTable = ff.Add(new AvTable<StrFrontSitrepRow>(ff.Content, ff.Ticker, 4, FrontColumns(),
            rowState: r => r.State,
            rowHelp: r => "Enemy front " + r.Name + ". Click to show its HQ on the map."));
        enemyFrontTable.EmptyText = "NO ENEMY FRONT IN CONTACT";
        enemyFrontTable.RowClicked += (_, r) => FocusEnemyFront(r.FrontId);

        AvCard modsAndAssets = Live(TabIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "LIVE THEATER MODIFIERS & WAR ASSETS", brackets: true)));
        AvFlow mf = modsAndAssets.Flow;
        modifierSection = mf.Section(AvIcon.Activity, "LIVE MODIFIERS", "0 ACTIVE");
        modifierTable = mf.Add(new AvTable<WarModifierRow>(mf.Content, mf.Ticker, 5, new[]
        {
            new AvColumn<WarModifierRow>("MODIFIER", r => r.Copies > 1 ? r.Label + " x" + r.Copies.ToString(CultureInfo.InvariantCulture) : r.Label, weight: 1.5f),
            new AvColumn<WarModifierRow>("ON", r => r.OnEnemy ? "THEM" : "US", fixedWidth: 44f,
                state: r => r.OnEnemy ? AvState.Danger : AvState.Ready),
            new AvColumn<WarModifierRow>("EFFECT", r => r.Effect, fixedWidth: 114f),
            new AvColumn<WarModifierRow>("LEFT", r => WarIntel.TtlText(r.Until, WarState.GameTime), align: TextAlignmentOptions.MidlineRight, fixedWidth: 46f),
        },
            rowHelp: r => r.Label + ": " + r.Effect + (r.OnEnemy ? " on the enemy." : " on our side.")));
        modifierTable.EmptyText = "NO ACTIVE MODIFIER";

        mf.Section(AvIcon.Shield, "WAR ASSETS", "FORCE READOUT");
        opsSitesRow = mf.Add(new AvKeyValueRow(mf.Content, "OPS SITES", height: 24f));
        opsSitesRow.Help = "Our OPS sites (artillery, launch pads, EW, cyber, SOF) still standing.";
        contractsRow = mf.Add(new AvKeyValueRow(mf.Content, "SORTIE CONTRACTS", height: 24f));
        contractsRow.Help = "Pilot sortie contracts flying now and waiting for a taker.";
        doctrineRow = mf.Add(new AvKeyValueRow(mf.Content, "DOCTRINE", height: 24f));
        doctrineRow.Help = "The doctrine in force and what OPS actions cost under it. Change it on CHAIN OF COMMAND.";

        console.Orders(TabIntel,
            "The war at a glance: who holds more, who is pushing, which modifiers are live. Click an enemy front to find it on the map.");
    }

    private void ClearIntelParts()
    {
        cabinetCard = null;
        cabinetAlert = null;
        eventBanner = null;
        for (int i = 0; i < balanceRows.Length; i++) balanceRows[i] = null;
        enemyEstimateRow = null;
        enemyFrontTable = null;
        modifierSection = null;
        modifierTable = null;
        opsSitesRow = null;
        contractsRow = null;
        doctrineRow = null;
    }

    private void RenderIntelPage(in WarSnapshotView snap, byte side)
    {
        float now = snap.GameTime;

        WarCabinetCardView card = WarState.GetCabinetCard(side);
        bool pending = card.Valid && card.ChosenIndex < 0;
        cabinetCard.SetShown(pending);
        if (pending)
            cabinetAlert.Set("CABINET DECISION", card.Title.ToUpperInvariant(), AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, card.ExpiresAt - now))), AvState.Caution);

        WarWorldEventView ev = snap.ActiveWorldEvent;
        eventBanner.SetShown(ev.Active);
        if (ev.Active)
        {
            string target = ev.TargetSide == 0 ? "WHOLE THEATER" : ev.TargetSide == side ? "OUR SIDE" : "ENEMY SIDE";
            eventBanner.Bind(ev.PosterId, ev.Title.ToUpperInvariant(), ev.Summary + " · " + target,
                AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, ev.EndsAt - now))), AvState.Info, AvIcon.AlertTriangle);
        }

        byte enemy = WarIntel.EnemyOf(in snap, side);
        bool known = enemy != 0;
        WarSideTally us = WarIntel.Tally(in snap, side);
        WarSideTally them = known ? WarIntel.Tally(in snap, enemy) : default;
        float moraleUs = WarState.GetMorale(side);
        float moraleThem = known ? WarState.GetMorale(enemy) : 0f;
        BindBalance(0, us.Zones, them.Zones, Whole(us.Zones), Whole(them.Zones), known);
        BindBalance(1, us.Airbases, them.Airbases, Whole(us.Airbases), Whole(them.Airbases), known);
        BindBalance(2, us.Regiments, them.Regiments, Whole(us.Regiments), Whole(them.Regiments), known);
        BindBalance(3, us.Units, them.Units, Whole(us.Units), Whole(them.Units), known);
        BindBalance(4, us.Readiness01, them.Readiness01, AvNum.PercentWhole(us.Readiness01), AvNum.PercentWhole(them.Readiness01), known);
        BindBalance(5, us.Supply01, them.Supply01, AvNum.PercentWhole(us.Supply01), AvNum.PercentWhole(them.Supply01), known);
        BindBalance(6, moraleUs, moraleThem, AvNum.PercentWhole(moraleUs / 100f), AvNum.PercentWhole(moraleThem / 100f), known);
        BindBalance(7, us.Offensives, them.Offensives, Whole(us.Offensives), Whole(them.Offensives), known);

        StrGeneralSeatModel.CollectSideFronts(in snap, enemy, scratch.EnemyFronts);
        StrGeneralSeatModel.CollectFrontSitrep(in snap, enemy, scratch.EnemyFronts, scratch.EnemyFrontRows);
        for (int i = 0; i < scratch.EnemyFrontRows.Count; i++)
        {
            StrFrontSitrepRow r = scratch.EnemyFrontRows[i];
            scratch.EnemyFrontRows[i] = new StrFrontSitrepRow(r.FrontId, r.Name, r.PostureText, r.TempoText, r.ForceText, ThreatState(r.State));
        }
        enemyEstimateRow.Set("HOSTILE ESTIMATE",
            known
                ? Whole(them.Fronts) + " FRONTS · " + Whole(them.Regiments) + " REG · " + Whole(them.Offensives) + " PUSHING"
                : "NO HOSTILE CONTACT",
            !known ? AvState.Inert : them.Offensives > 0 ? AvState.Caution : AvState.Info);
        enemyFrontTable.SetItems(scratch.EnemyFrontRows);

        WarIntel.CollectModifiers(in snap, side, enemy, scratch.Modifiers);
        modifierSection.SetCaption(Whole(scratch.Modifiers.Count) + " ACTIVE");
        modifierTable.SetItems(scratch.Modifiers);

        int sitesUp = 0, sitesAll = 0;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        if (sites != null)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].Side != side) continue;
                sitesAll++;
                if (sites[i].Alive) sitesUp++;
            }
        }
        opsSitesRow.Set("OPS SITES", sitesAll == 0 ? "NONE" : Whole(sitesUp) + " / " + Whole(sitesAll) + " STANDING",
            sitesAll == 0 ? AvState.Inert : sitesUp == sitesAll ? AvState.Ready : sitesUp == 0 ? AvState.Danger : AvState.Caution);

        StrGeneralSeatModel.CountActiveContracts(in snap, side, out int offered, out int active);
        contractsRow.Set("SORTIE CONTRACTS", Whole(active) + " FLYING · " + Whole(offered) + " OPEN",
            active > 0 ? AvState.Ready : offered > 0 ? AvState.Info : AvState.Inert);

        WarDoctrine doc = WarState.GetDoctrine(side);
        doctrineRow.Set("DOCTRINE · " + StrGeneralSeatModel.DoctrineLabel(doc),
            "OPS COST " + AvNum.PercentWhole(WarState.GetOpsCostFactor(side)),
            doc != WarDoctrine.None ? AvState.Ready : AvState.Inert);

        int total = snap.Zones != null ? snap.Zones.Count : 0;
        Console.Footer.Set(Whole(us.Zones) + " OF " + Whole(total) + " ZONES HELD" + (them.Offensives > 0 ? " · ENEMY OFFENSIVE UNDER WAY" : string.Empty),
            them.Offensives > 0 ? AvState.Caution : AvState.Info);
    }

    // The bar shows our share of the pair, so an even fight sits mid-scale.
    private void BindBalance(int row, float ours, float theirs, string oursText, string theirsText, bool known)
    {
        float sum = ours + theirs;
        float share = sum > 0f ? ours / sum : 0.5f;
        AvState state = !known ? AvState.Info : share >= 0.55f ? AvState.Ready : share <= 0.45f ? AvState.Caution : AvState.Info;
        balanceRows[row].Set(BalanceKeys[row], known ? oursText + "  vs  " + theirsText : oursText, state, known ? share : -1f);
    }

    // Enemy rows read from our side: their push is our danger, their lost HQ or retreat is good news.
    private static AvState ThreatState(AvState theirs) => theirs switch
    {
        AvState.Ready => AvState.Danger,
        AvState.Danger => AvState.Ready,
        AvState.Caution => AvState.Ready,
        _ => AvState.Info,
    };

    private void FocusEnemyFront(int frontId)
    {
        for (int i = 0; i < scratch.EnemyFronts.Count; i++)
        {
            if (scratch.EnemyFronts[i].Id != frontId) continue;
            FocusZone(scratch.EnemyFronts[i].HqZoneId);
            return;
        }
    }

    private static string Whole(int v) => v.ToString(CultureInfo.InvariantCulture);
}
