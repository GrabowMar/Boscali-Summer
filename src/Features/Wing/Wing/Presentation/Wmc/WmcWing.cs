using System.Collections.Generic;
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
        public const int SubRoster = 0, SubStudio = 1;
        private static readonly string[] SubLabels = { "ROSTER", "STUDIO" };
        private static readonly AvIcon[] SubIcons = { AvIcon.UsersGroup, AvIcon.Pencil };
        private const int PerPage = 6;

        private readonly WmcStudio studioPage = new WmcStudio();
        private AvFlow flow, rosterFlow;
        private AvTicker ticker;
        private int pageIndex;
        private WmcSubPages subPages;
        private AvControl[] subTabs;
        private int sub = -1;
        private bool relayout;

        private WmcContext last;
        private WingService wing;
        private bool client;

        private readonly List<WingPilot> roster = new List<WingPilot>();
        private PilotStatus[] status = new PilotStatus[0];
        private int[] number = new int[0];
        private int scanVersion = int.MinValue, flying, sar, mia, kia, captured;
        private float[] localLeft = new float[0];
        private bool scanClient;
        private WingService scanWing;
        private WingPilot upcoming;

        private WingPilot inspected;
        private int listPage;
        private string hint, alert;
        private int rowsKey = int.MinValue, alertVersion = int.MinValue;

        public string Hint => sub == SubStudio ? studioPage.Hint : hint;

        public string Alert => alert;

        public void Build(AvFlow pageFlow, AvTicker pageTicker, int index)
        {
            flow = pageFlow;
            ticker = pageTicker;
            pageIndex = index;
            subTabs = WmcSubPages.Tabs(flow, SubLabels, SubIcons, ShowSub);
            subTabs[SubRoster].Help = "This mission's pilots and the selected pilot's personnel file: rank, record, ribbons, perks, SAR.";
            subTabs[SubStudio].Help = "The saved pilots and the pilot studio: identity, look, radio and bio.";

            subPages = flow.Add(new WmcSubPages(flow, SubLabels.Length));
            BuildRoster(subPages.Flow(SubRoster));
            BuildStudio(subPages.Flow(SubStudio));
            ShowSub(SubRoster);
        }

        private void BuildStudio(AvFlow f)
        {
            studioPage.Build(f, ticker, pageIndex);
            studioPage.UsePopup(new AvPopup(flow.Content, flow.Width), flow.Content);
        }

        public void ShowSub(int k)
        {
            if (subPages == null || k < 0 || k >= SubLabels.Length) return;
            if (sub == SubStudio && k != SubStudio) studioPage.Hide();
            sub = k;
            subPages.Show(k);
            for (int i = 0; i < subTabs.Length; i++) subTabs[i].Latched = i == k;
            AvPopup.CloseAny();
            if (last != null) Refresh(last);
        }

        private void Snapshot(WmcContext c)
        {
            last = c;
            client = c.Client;
            wing = client ? null : c.Wing;
            int v = WingPilotRoster.Version;
            if (v != scanVersion || client != scanClient || !ReferenceEquals(wing, scanWing)) Rescan(v);
            for (int i = 0; i < roster.Count; i++)
                localLeft[i] = status[i] == PilotStatus.LocalSar ? WingSearchAndRescue.LocalRecoveryRemaining(roster[i]) : -1f;
        }

        private void Rescan(int v)
        {
            scanVersion = v;
            scanClient = client;
            scanWing = wing;
            roster.Clear();
            if (!client) WingPilotRoster.Roster(roster);
            if (status.Length < roster.Count)
            {
                status = new PilotStatus[roster.Count + 8];
                number = new int[roster.Count + 8];
            }
            if (localLeft.Length < roster.Count) localLeft = new float[roster.Count + 8];
            flying = sar = mia = kia = captured = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                status[i] = StatusOf(roster[i], out number[i]);
                switch (status[i])
                {
                    case PilotStatus.Free: break;
                    case PilotStatus.Flying: flying++; break;
                    case PilotStatus.Inbound: break;
                    case PilotStatus.Kia: kia++; break;
                    case PilotStatus.Captured: captured++; break;
                    case PilotStatus.Missing: mia++; break;
                    default: sar++; break;
                }
            }
            upcoming = client ? null : WingPilotRoster.Upcoming;

            if (inspected == null || !roster.Contains(inspected))
            {
                inspected = upcoming ?? (roster.Count > 0 ? roster[0] : null);
                int at = inspected != null ? roster.IndexOf(inspected) : -1;
                listPage = at >= 0 ? Pages.Of(at, PerPage) : listPage;
            }
            listPage = Pages.Clamp(listPage, roster.Count, PerPage);
        }

        private PilotStatus StatusOf(WingPilot p, out int n) => WmcPilots.StatusOf(p, wing, out n);

        private int IndexOf(WingPilot p) => p != null ? roster.IndexOf(p) : -1;

        public bool ShowSubNamed(string name)
        {
            for (int i = 0; i < SubLabels.Length; i++)
                if (string.Equals(SubLabels[i], name, System.StringComparison.OrdinalIgnoreCase))
                {
                    ShowSub(i);
                    return true;
                }
            return false;
        }

        public void Refresh(WmcContext c)
        {
            Snapshot(c);
            if (sub == SubStudio)
            {
                RefreshAlert();
                studioPage.Refresh(c);
                return;
            }

            RefreshRoster();

            bool filed = !client && inspected != null;
            fileCard.SetShown(filed);
            if (filed)
            {
                RefreshFile();
                RefreshPerks();
                RefreshAssignment();
            }
            else fileKey = perksKey = barKey = int.MinValue;
            RefreshAlert();
            if (relayout)
            {
                relayout = false;
                rosterFlow.RequestRelayout();
            }
        }

        private void RefreshAlert()
        {
            if (alertVersion == scanVersion) return;
            alertVersion = scanVersion;
            hint = SquadronWords.Hint(client, roster.Count);
            alert = null;
            for (int i = 0; i < roster.Count && alert == null; i++)
                alert = SquadronWords.Alert(status[i], WmcText.Cut(roster[i].Callsign, PilotPick.CallsignChars));
        }

        private WingSquadronHead head;
        private WingPilotList list;
        private WingRosterFoot foot;

        private const int RowNameChars = 19;

        private void BuildRoster(AvFlow f)
        {
            rosterFlow = f;
            head = f.Add(new WingSquadronHead(f.Content));
            list = f.Add(new WingPilotList(f.Content, PerPage, PressRow));
            foot = f.Add(new WingRosterFoot(f.Content, TurnPage, Recruit, OpenStudio));
            BuildFile(f);
        }

        private void RefreshRoster()
        {
            int key;
            unchecked
            {
                key = scanVersion * 31 + listPage * 7 + (client ? 3 : 0) + IndexOf(inspected) * 131 + IndexOf(upcoming) * 1009;
                for (int i = 0; i < roster.Count; i++)
                    if (localLeft[i] >= 0f) key = key * 17 + (int)localLeft[i];
            }
            if (key == rowsKey) return;
            rowsKey = key;
            head.SetCounts(client ? WmcText.Unknown : SquadronWords.CountLine(roster.Count, flying, upcoming != null ? 1 : 0, sar, mia, captured, kia));
            bool none = client || roster.Count == 0;
            int first = Pages.First(listPage, PerPage);
            int shown = none ? 0 : Mathf.Clamp(roster.Count - first, 0, list.Count);
            list.Show(shown, none, client ? SquadronWords.ClientWhy : SquadronWords.Empty);
            for (int i = 0; i < shown; i++)
            {
                int at = first + i;
                WingPilotRow v = list[i];
                WingPilot p = roster[at];
                bool next = ReferenceEquals(p, upcoming);
                v.Pilot = p;
                v.SetIdentity(p.Rank, WmcText.Cut(p.Callsign, PilotPick.CallsignChars), WmcText.Cut(p.Name, RowNameChars), p.Kills, p.Sorties);
                v.SetState(SquadronWords.Tag(status[at], next, number[at], localLeft[at]), SquadronWords.Rail(status[at], next));
                v.SetSelected(ReferenceEquals(p, inspected));
            }
            foot.Set(listPage, Pages.Count(roster.Count, PerPage));
            foot.SetEnabled(!client, SquadronWords.ClientWhy);
            foot.Recruit.Interactable = !client;
            foot.Recruit.Help = client ? SquadronWords.ClientWhy : SquadronWords.RecruitTip;
            relayout = true;
        }

        private void PressRow(int index)
        {
            WingPilot p = index >= 0 && index < list.Count ? list[index].Pilot : null;
            if (p == null) return;
            Inspect(p);
        }

        public void Inspect(WingPilot p)
        {
            if (p == null) return;
            if (last != null) Snapshot(last);
            inspected = p;
            int at = roster.IndexOf(p);
            if (at >= 0) listPage = Pages.Of(at, PerPage);
            WmcPanel.Instance?.Refresh();
        }

        private void TurnPage(int dir)
        {
            if (client || roster.Count == 0) return;
            listPage = Pages.Turn(listPage, dir, roster.Count, PerPage);
            WmcPanel.Instance?.Refresh();
        }

        private void OpenStudio()
        {
            if (!client && inspected != null) studioPage.Focus(inspected);
            ShowSub(SubStudio);
        }

        private void Recruit()
        {
            if (client) return;
            WingPilot p = WingPilotRoster.RecruitManual();
            if (p == null) return;
            WingToast.Show(SquadronWords.Recruited(p.Callsign, p.Name));
            Inspect(p);
        }
    }
}
