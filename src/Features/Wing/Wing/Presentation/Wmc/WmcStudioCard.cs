using TMPro;
using UnityEngine;
using UnityEngine.UI;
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
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class IdCardFace
    {
        public string Callsign = "", Name = "", RankWord = "", Radio = "", Number = "", Bio = "";
        public WingRank Rank;
        public Sprite Portrait;
    }

    internal sealed class WingIdCard : AvPart
    {
        private const float PadX = 10f, PortraitW = 72f, PortraitH = 96f, HeadH = 40f, FieldsX = 96f, KeyW = 62f, RowH = 16f, Pitch = 20f;
        private const float InsigniaW = 28f, InsigniaH = 32f;
        private static readonly string[] Keys = { "CALLSIGN", "NAME", "RANK", "RADIO" };
        private readonly AvFrame frame, portraitBox;
        private readonly Image portrait;
        private readonly AvVector art;
        private readonly WingInsigniaImage mark;
        private readonly TMP_Text title, subtitle, number, bio;
        private readonly TMP_Text[] key = new TMP_Text[4], value = new TMP_Text[4];
        private readonly IdCardFace face = new IdCardFace();
        private readonly int[] bars = new int[PersonnelFile.Bars];
        private float width = 300f;

        public WingIdCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "IdCard");
            frame = WmcDraw.FillFrame(Rect, AvChamfer.Diagonal(8f));
            art = AvVector.Create(Rect, "Art", 200);
            mark = new WingInsigniaImage(Rect);
            title = WmcSheet.Text(Rect, "Title", AvTextRole.Label, text: SquadronWords.SquadronTitle);
            subtitle = WmcSheet.Text(Rect, "Subtitle", AvTextRole.Micro, text: "AIRCREW IDENTIFICATION · NOT TRANSFERABLE");
            number = WmcSheet.Text(Rect, "Number", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            portraitBox = AvFrame.Add(Rect, "PortraitBox", default(AvChamfer));
            portrait = AvLay.Solid(Rect, "Portrait", Color.white);
            portrait.preserveAspect = true;
            for (int i = 0; i < 4; i++)
            {
                key[i] = WmcSheet.Text(Rect, "Key" + Keys[i], AvTextRole.Micro, text: Keys[i]);
                value[i] = WmcSheet.Text(Rect, "Value" + Keys[i], AvTextRole.Label);
            }
            bio = AvText.Make(Rect, "Bio", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public void Show(IdCardFace f)
        {
            bool bioMoved = bio.text != f.Bio;
            face.Callsign = f.Callsign;
            face.Name = f.Name;
            face.Rank = f.Rank;
            face.RankWord = f.RankWord;
            face.Radio = f.Radio;
            face.Number = f.Number;
            face.Bio = f.Bio;
            face.Portrait = f.Portrait;
            AvText.Set(number, f.Number);
            AvText.Set(value[0], f.Callsign.Length > 0 ? "\"" + f.Callsign + "\"" : WmcText.Unknown);
            AvText.Set(value[1], f.Name.Length > 0 ? f.Name.ToUpperInvariant() : WmcText.Unknown);
            AvText.Set(value[2], f.RankWord);
            AvText.Set(value[3], f.Radio);
            AvText.Set(bio, f.Bio);
            portrait.sprite = f.Portrait;
            portrait.enabled = f.Portrait != null;
            PersonnelFile.Pattern(f.Callsign, f.Name, bars);
            Draw();
            if (bioMoved) Changed();
        }

        private float BioW(float w) => w - 2f * PadX;

        private float BioHeight(float w) => bio.text.Length == 0 ? 0f : AvText.Height(bio, BioW(w)) + 4f;

        public override float Measure(float w) => HeadH + PortraitH + 16f + BioHeight(w) + 6f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            width = s.W;
            AvLay.Place(title.rectTransform, PadX + 40f, 6f, s.W - PadX - 40f - 96f, 16f);
            AvLay.Place(subtitle.rectTransform, PadX + 40f, 22f, s.W - PadX - 40f - 10f, 16f);
            AvLay.Place(number.rectTransform, s.W - PadX - 90f, 6f, 90f, 16f);
            mark.Place(PadX, 4f, InsigniaW, InsigniaH);
            float py = HeadH + 4f;
            AvLay.Place(portraitBox.rectTransform, PadX, py, PortraitW, PortraitH);
            AvLay.Place(portrait.rectTransform, PadX + 1f, py + 1f, PortraitW - 2f, PortraitH - 2f);
            float vw = s.W - FieldsX - PadX - KeyW;
            for (int i = 0; i < 4; i++)
            {
                float y = py + i * Pitch;
                AvLay.Place(key[i].rectTransform, FieldsX, y, KeyW, RowH);

                float dx = i == 2 ? 22f : 0f;
                AvLay.Place(value[i].rectTransform, FieldsX + KeyW + dx, y, vw - dx, RowH);
            }
            float by = py + PortraitH + 6f;
            AvLay.Place(bio.rectTransform, PadX, by, BioW(s.W), BioHeight(s.W) > 0f ? BioHeight(s.W) - 4f : 0f);
            Draw();
        }

        private void Draw()
        {
            AvQuadBuffer b = art.Buffer;
            b.Clear();
            float h = Measure(width);
            var ink = new WingInk(b, h);
            if (!mark.Show()) ink.Insignia(PadX, 4f, InsigniaW, InsigniaH, AvStyleHost.FuiColor("frame", AvTheme.Frame), WmcState.Color("warn"));
            ink.Rect(PadX, HeadH - 2f, width - 2f * PadX, 1f, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
            float py = HeadH + 4f;
            ink.Rank(FieldsX + KeyW + 8f, py + 2 * Pitch + RowH * 0.5f, 14f, face.Rank, WingRankColor.Of(face.Rank));
            ink.Barcode(FieldsX, py + 4 * Pitch + 2f, 12f, bars, bars.Length, 1.6f, AvInk.Dim);
            art.Commit();
        }

        public override void Restyle()
        {
            WmcDraw.PaintCard(frame, "card", AvTheme.Surface);
            portraitBox.Paint(AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert), AvStyleHost.FuiColor("frame", AvTheme.Frame));
            title.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            subtitle.color = AvInk.Dim;
            number.color = AvInk.Dim;
            bio.color = AvInk.Dim;
            for (int i = 0; i < 4; i++)
            {
                key[i].color = AvInk.Dim;
                value[i].color = AvInk.Ink;
            }
            Draw();
        }
    }
}
