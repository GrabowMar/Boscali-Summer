using UnityEngine;
using BoscaliSummer.Features.Wing.Configuration;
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
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcWing
    {
        private AvCard fileCard;
        private WingFileTop fileTop;
        private AvControl releaseButton;
        private readonly ConfirmGate releaseGate = new ConfirmGate();
        private readonly FileFace face = new FileFace();
        private readonly RibbonId[] rack = new RibbonId[Ribbons.Max];
        private int fileKey = int.MinValue;

        private void BuildFile(AvFlow f)
        {
            fileCard = f.Add(new AvCard(f.Content, f.Ticker, f.Inner));
            AvFlow c = fileCard.Flow;
            fileTop = c.Add(new WingFileTop(c.Content));
            BuildAssignment(c);
            BuildPerks(c);
            AvControl[] actions = c.Buttons(
                new AvControl.Spec("AIR SAR", AirSar, AvButtonStyle.Default, AvIcon.Plane),
                new AvControl.Spec("LOCAL SAR", LocalSar, AvButtonStyle.Default, AvIcon.Flag),
                new AvControl.Spec("RELEASE", Release, AvButtonStyle.Danger, AvIcon.Unlink)).Controls;
            assignAir = actions[0];
            assignLocal = actions[1];
            releaseButton = actions[2];
            releaseButton.Help = SquadronWords.ReleaseTip;
        }

        private void RefreshFile()
        {
            WingPilot p = inspected;
            int at = IndexOf(p);
            PilotStatus s = at >= 0 ? status[at] : PilotStatus.Free;
            bool asking = releaseGate.IsArmed(p.Callsign, Time.unscaledTime);
            int key;
            unchecked
            {
                key = scanVersion * 31 + at * 7 + (asking ? 5 : 0) + (at >= 0 && localLeft[at] >= 0f ? (int)localLeft[at] * 13 + 1 : 0);
            }
            if (key == fileKey) return;
            fileKey = key;
            relayout = true;
            fileTop.SetPilot(p);
            bool next = ReferenceEquals(p, upcoming);
            face.Tab = SquadronWords.FileTitle + " · " + PersonnelFile.Number(p.Callsign, p.Name);
            face.Callsign = "\"" + WmcText.Cut(p.Callsign, PilotPick.CallsignChars) + "\"";
            face.Name = WmcText.Cut(p.Name, 24).ToUpperInvariant();
            face.RankLine = PilotXp.RankLine(p.Xp);
            face.Stats = SquadronWords.Record(p.Kills, p.Sorties);
            face.Radio = SquadronWords.Persona(p.Persona.ToString());
            face.Stamp = SquadronWords.Tag(s, next, number[at], localLeft[at]);
            face.Rail = SquadronWords.Rail(s, next);
            face.Rank = p.Rank;
            face.Xp = PilotXp.Fill(p.Xp);
            face.Dim = s == PilotStatus.Kia;
            face.RibbonCount = Ribbons.For(p.Kills, p.Sorties, (int)p.Rank, rack);
            for (int i = 0; i < face.RibbonCount; i++) face.Rack[i] = rack[i];
            face.RibbonHelp = RibbonHelp(face.RibbonCount);
            fileTop.Show(face);
            SetRelease(s == PilotStatus.Flying, asking, SquadronWords.ReleaseWhy(s, false));
        }

        private string RibbonHelp(int n)
        {
            if (n == 0) return "No ribbons yet: 5 kills, 5 sorties or the first rank-up earn one.";
            var sb = new System.Text.StringBuilder("Ribbons:");
            for (int i = 0; i < n; i++) sb.Append(i == 0 ? " " : " · ").Append(Ribbons.Word(rack[i]));
            return sb.ToString();
        }

        private void SetRelease(bool on, bool asking, string why)
        {
            releaseButton.Label = SquadronWords.ReleaseLabel(asking);
            releaseButton.Latched = asking;
            releaseButton.Interactable = on;
            releaseButton.Help = on ? SquadronWords.ReleaseTip : why;
        }

        private void Release()
        {
            WingPilot p = inspected;
            if (last == null || p == null || client) return;
            WmcUi.Order(last, () =>
            {
                WingMember m = WmcPilots.MemberOf(p, wing);
                if (m == null) return;
                if (!releaseGate.Press(p.Callsign, Time.unscaledTime))
                {
                    WingToast.Show(SquadronWords.ReleaseAsk(WmcText.Cut(p.Callsign, PilotPick.CallsignChars), m.Number));
                    fileKey = int.MinValue;
                    WmcPanel.Instance?.Refresh();
                    return;
                }
                WingOrders.Run(new WingOrder { Kind = OrderKind.Release, Scope = WingScope.OfMembers(m.Aircraft.persistentID.Id) });
                fileKey = int.MinValue;
                WmcPanel.Instance?.Refresh();
            });
        }

        private AvSection perksSection;
        private readonly WingPerkCard[] perks = new WingPerkCard[PerkCards.Slots];
        private int perksKey = int.MinValue;

        private void BuildPerks(AvFlow f)
        {
            perksSection = f.Section(AvIcon.Star, SquadronWords.PerksTitle);
            AvCellGrid grid = f.Grid(2);
            for (int i = 0; i < perks.Length; i++)
            {
                perks[i] = new WingPerkCard(f.Content, i);
                grid.Add(perks[i]);
            }
        }

        private void RefreshPerks()
        {
            WingPilot p = inspected;
            bool off = !WingSettings.Instance.PilotProgression.Value || WingSettings.Instance.RankEffect.Value <= 0f;
            int key;
            unchecked
            {
                key = scanVersion * 31 + IndexOf(p) * 7 + (off ? 3 : 0);
            }
            if (key == perksKey) return;
            perksKey = key;
            perksSection.SetCaption(PerkCards.Head(p.Perks.Count, p.Rank, p.Lost, off));
            for (int i = 0; i < perks.Length; i++) perks[i].Set(PerkCards.For(i, p.Perks), off);
            relayout = true;
        }
    }
}
