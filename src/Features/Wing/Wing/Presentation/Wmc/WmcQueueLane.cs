using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcQueueLane : AvPart
    {
        public const int Lines = ElementRoster.MaxElements;
        private const float Pad = 6f, HeadH = 24f, LineH = 17f;
        private readonly AvFrame frame;
        private readonly TMP_Text title, hint;
        private readonly TMP_Text[] lines = new TMP_Text[Lines];
        public readonly AvControl Run, Clear;
        private int shownLines;

        public WmcQueueLane(RectTransform parent, Action run, Action clear)
        {
            Rect = AvLay.Child(parent, "QueueLane");
            frame = WmcDraw.FillFrame(Rect, AvChamfer.Diagonal(6f));
            title = WmcSheet.Text(Rect, "Title", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "QUEUE");
            hint = WmcSheet.Text(Rect, "Hint", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft);
            Run = AvControl.Make(Rect, new AvControl.Spec("RUN", run, AvButtonStyle.Quiet));
            Clear = AvControl.Make(Rect, new AvControl.Spec("CLEAR", clear, AvButtonStyle.Quiet));
            foreach (AvControl b in new[] { Run, Clear }) b.SingleLine();
            for (int i = 0; i < Lines; i++)
            {
                lines[i] = AvText.Make(Rect, "Lane" + i, AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
                lines[i].richText = true;
                AvText.Fit(lines[i], false);
                lines[i].gameObject.SetActive(false);
            }
            Restyle();
        }

        public override float Measure(float width) => Pad + HeadH + shownLines * LineH + Pad;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = Pad, bw = 50f;
            AvLay.Place(title.rectTransform, Pad + 2f, y, 52f, HeadH);
            AvLay.Place(Clear.Rect, s.W - Pad - 56f, y + 2f, 56f, HeadH - 4f);
            AvLay.Place(Run.Rect, s.W - Pad - 56f - 3f - bw, y + 2f, bw, HeadH - 4f);
            AvLay.Place(hint.rectTransform, Pad + 58f, y, s.W - Pad - 56f - 3f - (bw + 3f) - Pad - 58f, HeadH);
            y += HeadH;
            for (int i = 0; i < Lines; i++)
            {
                AvLay.Place(lines[i].rectTransform, Pad + 2f, y, s.W - 2f * Pad - 4f, LineH);
                y += LineH;
            }
        }

        public void SetHint(string text) => AvText.Set(hint, text);

        public void SetLine(int i, string text)
        {
            bool on = text != null;
            if (lines[i].gameObject.activeSelf != on) lines[i].gameObject.SetActive(on);
            if (on) AvText.Set(lines[i], text);
        }

        public void SetCount(int n)
        {
            if (n == shownLines) return;
            shownLines = n;
            Changed();
        }

        public override void Restyle()
        {
            WmcDraw.PaintCard(frame, "row", AvTheme.SurfaceInert);
            title.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            hint.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            foreach (TMP_Text t in lines) t.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            Run.Restyle();
            Clear.Restyle();
        }
    }
}
