using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    internal sealed class SpaceConsoleBand : AvPart
    {
        private static readonly Color32 Surface = new Color32(15, 23, 30, 250);
        private static readonly Color32 Dim = new Color32(165, 181, 184, 255);
        private static readonly Color32 Friendly = new Color32(97, 207, 198, 255);
        private static readonly Color32 Hostile = new Color32(235, 116, 111, 255);
        private static readonly string[] Readouts = { "LIVE PADS", "IN ORBIT", "SPACE FUNDS", "THREAT BOARD" };

        private readonly Image plate, rule;
        private readonly TMP_Text[] keys = new TMP_Text[Readouts.Length], values = new TMP_Text[Readouts.Length];
        private readonly AvSegmented tabs;
        private int selected;

        internal SpaceConsoleBand(RectTransform parent, Action<int> select)
        {
            Rect = AvLay.Child(parent, "Orbital control band");
            plate = AvLay.Solid(Rect, "Readout background", Surface);
            rule = AvLay.Solid(Rect, "Control rule", SpacePage.SelectionInk);
            for (int i = 0; i < Readouts.Length; i++)
            {
                keys[i] = AvText.Make(Rect, Readouts[i], AvTextRole.Micro, Readouts[i]);
                keys[i].color = Dim;
                values[i] = AvText.Make(Rect, Readouts[i] + " value", AvTextRole.DataStrong, "—");
                values[i].color = SpacePage.PaperInk;
                AvText.Fit(values[i], false);
            }
            tabs = AvSegmented.Strip(Rect, new[] { "1 · PADS", "2 · LAUNCH", "3 · ORBIT" }, () => selected, select);
            tabs.Options[0].Help = "Step 1: Build launch complexes and upgrade pads in-place (Tier 1 -> Tier 2 -> Tier 3).";
            tabs.Options[1].Help = "Step 2: Launch satellites or pad-staged ASAT interceptors from your launch pads.";
            tabs.Options[2].Help = "Step 3: Use native satellite abilities (0 AP), open PIP downlink, and monitor orbital tracks.";
            foreach (AvControl tab in tabs.Options)
            {
                tab.Accent = SpacePage.SelectionInk;
                tab.Bracket = 0f;
                tab.SingleLine();
            }
        }

        internal void Select(int index)
        {
            selected = index;
            tabs.Refresh();
        }

        internal void Paint(FrontRoomView v, SpaceStage stage, bool linked)
        {
            if (!linked)
            {
                for (int i = 0; i < values.Length; i++) Read(i, "—", Dim);
                return;
            }

            SpaceFleet fleet = v.Slots;
            int up = 0, dark = 0, tracks = 0;
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                if (fleet.Sat(i).Phase == SatPhase.Orbit)
                {
                    up++;
                    if (fleet.Dark(i, v.Now)) dark++;
                }
                if (v.Ops.EnemyTrackIds[i] > 0) tracks++;
            }

            Read(0, fleet.LivePads + "/" + fleet.PadCap, stage == SpaceStage.PadLost ? Hostile : SpacePage.PaperInk);
            Read(1, up + "/" + fleet.Capacity + (dark > 0 ? " · " + dark + " DARK" : ""), dark > 0 ? SpacePage.SelectionInk : SpacePage.PaperInk);
            Read(2, FrontViews.IsWaiting(v.Row) ? "—" : v.Row.Budget + " · +" + v.FundsRate + "/M", SpacePage.PaperInk);
            bool incoming = v.Ops.IncomingBird >= 0 && !v.Ops.IncomingClear;
            string threat = incoming ? "INBOUND" : v.OutgoingTrackId > 0 ? "ASAT OUT" : tracks == 0 ? "CLEAR" :
                tracks == 1 ? "1 TRACK" : tracks + " TRACKS";
            Read(3, threat,
                incoming ? Hostile : tracks > 0 || v.OutgoingTrackId > 0 ? SpacePage.SelectionInk : Friendly);
        }

        private void Read(int index, string text, Color32 color)
        {
            AvText.Set(values[index], text);
            values[index].color = color;
        }

        public override float Measure(float width) => 51f + tabs.Measure(width);

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(plate.rectTransform, 0f, 0f, slot.W, 44f);
            AvLay.Place(rule.rectTransform, 0f, 0f, slot.W, 2f);
            float w = slot.W / Readouts.Length;
            for (int i = 0; i < Readouts.Length; i++)
            {
                AvLay.Place(keys[i], w * i + 8f, 5f, w - 12f, 16f);
                AvLay.Place(values[i], w * i + 8f, 20f, w - 12f, 18f);
            }
            tabs.Place(new AvSlot(0f, 51f, slot.W, slot.H - 51f));
        }

        public override void Restyle() => tabs.Restyle();
    }
}
