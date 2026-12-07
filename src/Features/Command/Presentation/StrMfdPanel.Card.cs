using System;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed partial class StrMfdPanel : MfdPage
{
    private void ComposeCardTab(AvConsole console)
    {
        AvFlow cardPage = console.Page(TabCard);
        cardStats = AvStatRow.AddTo(cardPage, "MORALE", "CABINET", "WORLD EVENT");
        cardStats.SetHelp(0, "Current faction morale rating.");
        cardStats.SetHelp(1, "Cabinet crisis card status and response timer.");
        cardStats.SetHelp(2, "Active theater world event timer and scope.");

        cardBanner = cardPage.Add(new StrCardBanner(cardPage.Content));
        for (int i = 0; i < CardChoiceCapacity; i++)
        {
            int idx = i;
            cardChoiceBars[i] = cardPage.Buttons(new AvControl.Spec("CHOICE", () => cardChoiceActions[idx]?.Invoke(), AvButtonStyle.Primary, AvIcon.Check));
            cardChoiceBars[i].MinHeight = 30f;
            cardChoiceBars[i].Controls[0].SingleLine();
        }
        cardNote = cardPage.Add(new AvNote(cardPage.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = false, MinHeight = 20f });

        cardBriefCard = cardPage.Add(new AvCard(cardPage.Content, cardPage.Ticker, cardPage.Inner, "THEATER BRIEF & MODIFIERS", brackets: true), 1f);
        AvFlow bf = cardBriefCard.Flow;
        cardBriefControlRow = bf.Add(new AvKeyValueRow(bf.Content, "TERRITORY CONTROL", withMeter: true, height: 24f));
        cardBriefControlRow.Help = "Friendly controlled zones across the theater and momentum share.";
        cardBriefDoctrineRow = bf.Add(new AvKeyValueRow(bf.Content, "ACTIVE DOCTRINE", withMeter: false, height: 24f));
        cardBriefDoctrineRow.Help = "Current theater doctrine and OPS cost modifier.";
        cardBriefContractsRow = bf.Add(new AvKeyValueRow(bf.Content, "SORTIE CONTRACTS", withMeter: false, height: 24f));
        cardBriefContractsRow.Help = "Available and active pilot sortie contracts.";
        cardEffectsTable = bf.Add(new AvTable<WarEffectView>(
            bf.Content,
            bf.Ticker,
            4,
            new[]
            {
                new AvColumn<WarEffectView>("MODIFIER", e => string.IsNullOrEmpty(e.Label) ? e.SourceId.ToUpperInvariant() : e.Label.ToUpperInvariant(), weight: 1.4f),
                new AvColumn<WarEffectView>("EFFECT", FormatEffectFactor, fixedWidth: 88f),
                new AvColumn<WarEffectView>("TTL", e => FormatEffectTtl(e, WarState.GameTime), align: TextAlignmentOptions.MidlineRight, fixedWidth: 56f),
            },
            rowState: _ => AvState.Info,
            rowHelp: e => (string.IsNullOrEmpty(e.Label) ? e.SourceId : e.Label) + " (" + e.Stat + ")"));
        cardEffectsTable.EmptyText = "No active tactical modifiers";

        console.Orders(TabCard, "Respond to cabinet crises before timeout or monitor active world events and modifiers.");
    }

    private void RenderCardPage(in WarSnapshotView snap, byte side)
    {
        int morale = Mathf.RoundToInt(WarState.GetMorale(side));
        WarCabinetCardView card = WarState.GetCabinetCard(side);
        WarWorldEventView ev = snap.ActiveWorldEvent;
        float nowGame = snap.GameTime;

        string cardClock = string.Empty;
        bool cardWaiting = false;
        if (card.Valid)
        {
            cardWaiting = card.ChosenIndex < 0;
            float left = Mathf.Max(0f, card.ExpiresAt - nowGame);
            cardClock = cardWaiting ? AvNum.Clock(Mathf.Ceil(left)) : "DONE";
        }

        string evClock = string.Empty;
        string evTargetShort = "QUIET";
        if (ev.Active)
        {
            float evLeft = Mathf.Max(0f, ev.EndsAt - nowGame);
            evClock = AvNum.Clock(Mathf.Ceil(evLeft));
            evTargetShort = ev.TargetSide == 0 ? "ALL" : (ev.TargetSide == side ? "OURS" : "HOSTILE");
        }

        cardStats.Set(
            0,
            morale.ToString(CultureInfo.InvariantCulture) + "%",
            morale >= 65 ? "HIGH" : morale >= 40 ? "STEADY" : "LOW",
            morale >= 65 ? AvState.Ready : morale >= 40 ? AvState.Info : AvState.Caution,
            morale / 100f);
        cardStats.Set(
            1,
            card.Valid ? cardClock : "CLEAR",
            card.Valid ? (cardWaiting ? "DECIDE" : "LOCKED") : "STANDBY",
            card.Valid ? (cardWaiting ? AvState.Caution : AvState.Ready) : AvState.Inert);
        cardStats.Set(
            2,
            ev.Active ? evClock : "NONE",
            evTargetShort,
            ev.Active ? AvState.Info : AvState.Inert);

        string docLabel = StrGeneralSeatModel.DoctrineLabel(WarState.GetDoctrine(side));
        int costPct = Mathf.RoundToInt(WarState.GetOpsCostFactor(side) * 100f);
        StrGeneralSeatModel.ComputeSideOverview(in snap, side, out _, out _, out _, out int ownedZones, out int totalZones);
        float zoneShare = totalZones > 0 ? (float)ownedZones / totalZones : 0f;
        cardBriefCard.SetShown(true);
        cardBriefControlRow.Set(
            "TERRITORY CONTROL",
            ownedZones.ToString(CultureInfo.InvariantCulture) + " / " + totalZones.ToString(CultureInfo.InvariantCulture) + " ZONES",
            zoneShare >= 0.5f ? AvState.Ready : AvState.Info,
            zoneShare);
        cardBriefDoctrineRow.Set(
            "DOCTRINE · " + docLabel,
            "OPS COST " + costPct.ToString(CultureInfo.InvariantCulture) + "%",
            WarState.GetDoctrine(side) != WarDoctrine.None ? AvState.Ready : AvState.Inert);

        StrGeneralSeatModel.CountActiveContracts(in snap, side, out int offeredContracts, out int activeContracts);
        cardBriefContractsRow.Set(
            "SORTIE CONTRACTS",
            activeContracts.ToString(CultureInfo.InvariantCulture) + " ACTIVE · " + offeredContracts.ToString(CultureInfo.InvariantCulture) + " OPEN",
            activeContracts > 0 ? AvState.Ready : offeredContracts > 0 ? AvState.Info : AvState.Inert);

        StrGeneralSeatModel.CollectActiveEffects(in snap, scratch.ActiveEffects, out _);
        cardEffectsTable.SetItems(scratch.ActiveEffects);

        if (card.Valid)
        {
            cardBanner.Bind(card.ArtKey, card.Title.ToUpperInvariant(), card.Prompt, cardClock, cardWaiting ? AvState.Caution : AvState.Ready, AvIcon.Flag);

            int choiceCount = card.Choices != null ? Math.Min(CardChoiceCapacity, card.Choices.Length) : 0;
            for (int i = 0; i < CardChoiceCapacity; i++)
            {
                if (i < choiceCount)
                {
                    WarCabinetChoiceView ch = card.Choices[i];
                    int idx = i;
                    cardChoiceBars[i].SetShown(true);
                    AvControl ctrl = cardChoiceBars[i].Controls[0];
                    ctrl.Label = ch.Label.ToUpperInvariant() + " · " + ch.Summary;
                    ctrl.SetStyle(cardWaiting ? AvButtonStyle.Primary : (i == card.ChosenIndex ? AvButtonStyle.Default : AvButtonStyle.Quiet));
                    ctrl.Latched = !cardWaiting && i == card.ChosenIndex;
                    ctrl.Interactable = cardWaiting;
                    ctrl.Help = ch.Summary;
                    cardChoiceActions[i] = () => OnCabinetChoiceClicked(card.Serial, idx);
                }
                else
                {
                    cardChoiceBars[i].SetShown(false);
                    cardChoiceActions[i] = null;
                }
            }

            string defaultLabel = card.Choices != null && card.DefaultChoice >= 0 && card.DefaultChoice < card.Choices.Length
                ? card.Choices[card.DefaultChoice].Label.ToUpperInvariant()
                : "DEFAULT";
            string status = cardWaiting
                ? "Auto-selects " + defaultLabel + " in " + cardClock
                : "Decided by " + (string.IsNullOrEmpty(card.ChosenBy) ? "Staff" : card.ChosenBy);
            cardNote.Set(status, cardWaiting ? AvState.Caution : AvState.Ready);
            Console.Footer.Set(
                cardWaiting ? "CABINET DECISION REQUIRED · " + cardClock : "CABINET DECIDED · " + (string.IsNullOrEmpty(card.ChosenBy) ? "STAFF" : card.ChosenBy.ToUpperInvariant()),
                cardWaiting ? AvState.Caution : AvState.Ready);
            return;
        }

        for (int i = 0; i < CardChoiceCapacity; i++)
        {
            cardChoiceBars[i].SetShown(false);
            cardChoiceActions[i] = null;
        }

        if (ev.Active)
        {
            string target = ev.TargetSide == 0 ? "ALL THEATER" : (ev.TargetSide == side ? "OUR SIDE" : "HOSTILE");
            cardBanner.Bind(ev.PosterId, ev.Title.ToUpperInvariant(), ev.Summary + " · " + target, evClock, AvState.Info, AvIcon.AlertTriangle);
            cardNote.Set("World event active · Ends in " + evClock, AvState.Info);
            Console.Footer.Set("WORLD EVENT LIVE · " + evClock, AvState.Info);
            return;
        }

        cardBanner.Bind(string.Empty, "THEATER STEADY", "No pending cabinet crisis. Morale " + morale + "% · Doctrine: " + docLabel, string.Empty, AvState.Inert, AvIcon.Shield);
        cardNote.Set("Standing by for cabinet crises and theater events", AvState.Inert);
        Console.Footer.Set("CABINET STANDBY · MORALE " + morale + "%", AvState.Inert);
    }

    private void OnCabinetChoiceClicked(int serial, int choiceIndex)
    {
        if (!WarState.Available) return;
        WarOrderResult res = WarState.PickCabinetChoice(serial, choiceIndex);
        lastOrderAccepted = res.Accepted;
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        Refresh();
    }

    private static string FormatEffectFactor(WarEffectView e)
    {
        if (e.Op == WarEffectOp.Freeze) return "FREEZE";
        if (e.Op == WarEffectOp.Add)
            return (e.Factor >= 0f ? "+" : string.Empty) + AvNum.Fixed(e.Factor, 0) + " " + e.Stat.ToUpperInvariant();
        int delta = Mathf.RoundToInt((e.Factor - 1f) * 100f);
        return (delta >= 0 ? "+" : string.Empty) + delta.ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static string FormatEffectTtl(WarEffectView e, float nowGame)
    {
        if (e.UntilGameTime <= 0f) return "PERM";
        float left = Mathf.Max(0f, e.UntilGameTime - nowGame);
        return AvNum.Clock(Mathf.Ceil(left));
    }

}
