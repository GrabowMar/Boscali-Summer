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

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed partial class StrMfdPanel : MfdPage
{
    private void ComposeCommandTab(AvConsole console)
    {
        AvFlow cmdPage = console.Page(TabCommand);
        cmdStats = AvStatRow.AddTo(cmdPage, "MORALE", "OPS COST", "DOCTRINE");
        cmdStats.SetHelp(0, "Faction war morale affecting combat endurance.");
        cmdStats.SetHelp(1, "Current OPS pool cost multiplier from active doctrine.");
        cmdStats.SetHelp(2, "Active theater-wide strategic doctrine.");

        cmdCard = cmdPage.Add(new AvCard(cmdPage.Content, cmdPage.Ticker, cmdPage.Inner, null, brackets: true));
        AvFlow cf = cmdCard.Flow;
        cmdHeader = cf.Add(new AvKeyHeader(
            cf.Content, AvIcon.Crown, "FRONT COMMANDER",
            new AvControl.Spec(string.Empty, OnNextFrontClicked, AvButtonStyle.Quiet, AvIcon.ChevronRight)));
        cmdHeader[0].Help = "Cycle friendly front commanders.";

        cmdCardRow = cf.Add(new AvRow(cf.Content, OnNextFrontClicked));
        cmdCardRow.Help = "Front commander, trait bonus, and HQ status.";

        cmdActionBar = cf.Buttons(
            new AvControl.Spec("NEXT FRONT", OnNextFrontClicked, AvButtonStyle.Default, AvIcon.ChevronRight),
            new AvControl.Spec("PING FRONT HQ", OnPingFrontHqClicked, AvButtonStyle.Default, AvIcon.Focus2));
        cmdActionBar.MinHeight = 30f;
        cmdActionBar.Controls[0].SingleLine();
        cmdActionBar.Controls[0].Help = "Select the next friendly front commander.";
        cmdActionBar.Controls[1].SingleLine();
        cmdActionBar.Controls[1].Help = "Focus the tactical map on this front's HQ.";

        docCard = cmdPage.Add(new AvCard(cmdPage.Content, cmdPage.Ticker, cmdPage.Inner, null, brackets: true));
        AvFlow df = docCard.Flow;
        docSection = df.Section(AvIcon.Crest, "THEATER DOCTRINE", "THEATER-WIDE");
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            docRows[i] = df.Add(new AvRow(df.Content));
            docRows[i].BadgeSlot = true;
            docButtons[i] = docRows[i].AddTrailing(new AvControl.Spec("ENACT", () => OnDoctrineClicked(d), AvButtonStyle.Primary));
            docButtons[i].SingleLine();
        }
        cmdNote = df.Add(new AvNote(df.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });

        console.Orders(TabCommand, "Inspect front commanders, ping front HQs, or enact a theater-wide doctrine.");
    }

    private void RenderCommandPage(in WarSnapshotView snap, byte side)
    {
        int morale = Mathf.RoundToInt(WarState.GetMorale(side));
        float costFactor = WarState.GetOpsCostFactor(side);
        int costPct = Mathf.RoundToInt(costFactor * 100f);
        WarDoctrine activeDoc = WarState.GetDoctrine(side);

        cmdStats.Set(
            0,
            morale.ToString(CultureInfo.InvariantCulture) + "%",
            morale >= 65 ? "HIGH" : morale >= 40 ? "STEADY" : "LOW",
            morale >= 65 ? AvState.Ready : morale >= 40 ? AvState.Info : AvState.Caution,
            morale / 100f);
        cmdStats.Set(
            1,
            costPct.ToString(CultureInfo.InvariantCulture) + "%",
            costFactor < 0.99f ? "DISCOUNT" : "STANDARD",
            costFactor < 0.99f ? AvState.Ready : AvState.Info);
        cmdStats.Set(
            2,
            StrGeneralSeatModel.DoctrineLabel(activeDoc),
            activeDoc != WarDoctrine.None ? "ENACTED" : "UNSET",
            activeDoc != WarDoctrine.None ? AvState.Ready : AvState.Inert);

        int frontCount = scratch.Fronts.Count;
        int frontPos = 0;
        WarFrontView front = default;
        for (int i = 0; i < frontCount; i++)
        {
            if (scratch.Fronts[i].Id == selectedFrontId) { front = scratch.Fronts[i]; frontPos = i + 1; break; }
        }

        cmdHeader.SetTitle("FRONT COMMANDER");
        cmdHeader.SetCaption(frontCount > 0 ? frontPos + "/" + frontCount + " FRONTS" : "NO FRONT");
        cmdHeader[0].Interactable = frontCount > 1;

        bool hqFrozen = false;
        string frontName = "NO FRONT";
        if (front.Id != 0)
        {
            string cmdName = StrGeneralSeatModel.FormatCommanderName(front.CommanderName);
            frontName = StrGeneralSeatModel.FrontLabel(in snap, front);
            string trait = StrGeneralSeatModel.CommanderTraitText(front.CommanderTrait);
            float freezeLeft = Mathf.Max(0f, front.FrozenUntilGameTime - snap.GameTime);
            hqFrozen = !front.HqAlive || freezeLeft > 0.5f;
            string hqState = hqFrozen
                ? "HQ LOST · " + Mathf.CeilToInt(freezeLeft).ToString(CultureInfo.InvariantCulture) + "s"
                : "HQ ACTIVE";
            cmdCardRow.Set(cmdName, frontName + " · " + trait, hqState, hqFrozen ? AvState.Danger : AvState.Ready);
            cmdCardRow.Interactable = frontCount > 1;
            cmdActionBar.Controls[0].Interactable = frontCount > 1;
            cmdActionBar.Controls[1].Interactable = front.HqZoneId > 0;
        }
        else
        {
            cmdCardRow.Set("NO ACTIVE FRONT", "Awaiting theater graph", string.Empty, AvState.Inert);
            cmdCardRow.Interactable = false;
            cmdActionBar.Controls[0].Interactable = false;
            cmdActionBar.Controls[1].Interactable = false;
        }

        string docLabel = StrGeneralSeatModel.DoctrineLabel(activeDoc);
        docSection.SetCaption(docLabel);
        for (int i = 0; i < DoctrineCount; i++)
        {
            WarDoctrine d = DoctrineOrder[i];
            bool isOn = d == activeDoc;
            Sprite art = NationArt.Get(StrGeneralSeatModel.DoctrineArtKey(d));
            docRows[i].SetBadge(art != null ? art.texture : null);
            docRows[i].Set(StrGeneralSeatModel.DoctrineLabel(d), DoctrineEffects[i], string.Empty, isOn ? AvState.Ready : AvState.Info);
            docRows[i].Armed = isOn;
            docButtons[i].Label = isOn ? "ACTIVE" : "ENACT";
            docButtons[i].SetStyle(isOn ? AvButtonStyle.Quiet : AvButtonStyle.Primary);
            docButtons[i].Latched = isOn;
            docButtons[i].Interactable = !isOn;
            docButtons[i].Help = isOn
                ? StrGeneralSeatModel.DoctrineLabel(d) + " is currently active."
                : "Enact " + StrGeneralSeatModel.DoctrineLabel(d) + " (" + DoctrineEffects[i] + ").";
        }

        BindPlanStrip(cmdNote, in snap, side, "Select doctrine or ping front HQ");

        if (hqFrozen)
            Console.Footer.Set("FRONT " + frontName + " HQ LOST · DOCTRINE: " + docLabel, AvState.Caution);
        else
            Console.Footer.Set("FRONT " + frontName + " · DOCTRINE: " + docLabel, AvState.Ready);
    }

    private void OnNextFrontClicked()
    {
        if (scratch.Fronts.Count <= 1) return;
        int cur = 0;
        for (int i = 0; i < scratch.Fronts.Count; i++)
            if (scratch.Fronts[i].Id == selectedFrontId) { cur = i; break; }
        selectedFrontId = scratch.Fronts[(cur + 1) % scratch.Fronts.Count].Id;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnPingFrontHqClicked()
    {
        WarFrontView front = FindFront(selectedFrontId);
        if (front.Id == 0 || front.HqZoneId == 0) return;
        if (!WarState.TryGetZone(front.HqZoneId, out WarZoneView hz)) return;
        CommandOverlayState.MapProjection.Focus(hz.X, hz.Z);
        AvUiSound.Play(AvUiCue.Press);
    }

    private void OnDoctrineClicked(WarDoctrine doctrine)
    {
        if (!WarState.Available) return;
        WarOrderResult res = WarState.SetDoctrine(doctrine);
        lastOrderAccepted = res.Accepted;
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        Refresh();
    }

}
