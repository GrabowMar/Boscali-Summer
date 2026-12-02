using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // S2 launch wizard: DRIVE, PAYLOAD (refusals say why), PAD [AUTO] + chips, STATION [AUTO][PICK], summary, [LAUNCH · price]
    // and the queued launch rows with [CHIP IN]. Folds to "+ ADD SATELLITE" once a satellite is in orbit; greyed in S1.
    // No CANCEL on queued rows: the wire has no verb to cancel a front queue row.
    internal sealed class TabWizard
    {
        private static readonly string[] DriveNames = { "LIGHT", "STANDARD", "HEAVY" }, PayloadNames = { "RADAR", "OPTICAL", "KINETIC" };
        private static readonly string[] PadNames = { "AUTO", "PAD-1", "PAD-2", "PAD-3" };
        private static readonly string[] Roles = { "RECON PASS · OVERWATCH · NEXT PASS", "SAT CAMERA (DAY) · VIEW · NEXT PASS", "STARFALL · ORBITAL ROD" };

        private readonly SpacePage s;
        private readonly AvSection head;
        private readonly AvButtons add, launch;
        private readonly AvRow locked, driveRow, payloadRow, summary;
        private readonly AvMetric mCost, mOrbit, mDeltaV;
        private readonly AvSegmented drive, payload, pad, station;
        private readonly AvRow[] rows = new AvRow[FrontWire.MaxQueue];
        private readonly AvControl[] chips = new AvControl[FrontWire.MaxQueue];
        private readonly ushort[] rowIds = new ushort[FrontWire.MaxQueue];
        private int driveIndex, payloadIndex, padChoice;
        private bool open;

        internal bool DrivePicked { get; private set; }
        internal bool PayloadPicked { get; private set; }
        private SatelliteBus Bus => SpaceTabText.Drives[driveIndex];
        private BirdKind Kind => SpaceTabText.Payloads[payloadIndex];

        public TabWizard(AvFlow p, SpacePage s)
        {
            this.s = s;
            head = p.Section(AvIcon.Rocket, "LAUNCH");
            add = p.Buttons(OpsKit.Spec("+ ADD SATELLITE", Toggle));
            add.Controls[0].Help = "Open the launch wizard: drive, payload, pad and station.";
            locked = p.Add(new AvRow(p.Content));
            drive = p.Add(new AvSegmented(p.Content, "DRIVE", DriveNames, () => driveIndex, i => { s.Touch(); driveIndex = i; DrivePicked = true; s.Refresh(); }));
            drive.Options[0].Help = "LIGHT: +0, 600 m/s tank (3 dodges), moves ×1.4. RADAR or OPTICAL only.";
            drive.Options[1].Help = "STANDARD: +80, +20 s build, 1000 m/s (5 dodges). Any payload.";
            drive.Options[2].Help = "HEAVY: +200, +45 s build, 1500 m/s (7 dodges), moves ×0.8. Any payload.";
            driveRow = p.Add(new AvRow(p.Content));
            payload = p.Add(new AvSegmented(p.Content, "PAYLOAD", PayloadNames, () => payloadIndex, i => { s.Touch(); payloadIndex = i; PayloadPicked = true; s.Refresh(); }));
            payloadRow = p.Add(new AvRow(p.Content));
            pad = p.Add(new AvSegmented(p.Content, "PAD", PadNames, () => padChoice, i => { s.Touch(); padChoice = i; s.Refresh(); }));
            pad.Options[0].Help = "AUTO: the live, undamaged pad with most room.";
            station = p.Add(new AvSegmented(p.Content, "STATION", new[] { "AUTO", "PICK" }, () => s.Desk.HasStation || s.Armed == SpacePick.Station ? 1 : 0, PickStation));
            station.Options[1].Help = "Right-click the map where the ground track should cross the theatre. Esc cancels.";
            mCost = new AvMetric(p.Content, "LAUNCH COST", AvGaugeShape.Bar);
            mOrbit = new AvMetric(p.Content, "TO ORBIT", AvGaugeShape.Bar);
            mDeltaV = new AvMetric(p.Content, "DELTA-V TANK", AvGaugeShape.Bar);
            p.Row(mCost, mOrbit, mDeltaV);
            summary = p.Add(new AvRow(p.Content));
            launch = p.Buttons(OpsKit.Spec("LAUNCH", Launch, AvButtonStyle.Primary));
            for (int i = 0; i < rows.Length; i++)
            {
                int k = i;
                rows[i] = p.Add(new AvRow(p.Content));
                chips[i] = rows[i].AddTrailing(OpsKit.Spec("CHIP IN", () => FrontPanels.Donate(s.Fronts, Front.Space, s.View, rowIds[k])));
                chips[i].Help = "Donate pilot allocation to this launch.";
            }
        }

        private void Toggle() { s.Touch(); open = !open; s.Refresh(); }

        private void PickStation(int i)
        {
            if (i == 1) { s.Arm(SpacePick.Station, "INSERTION CROSSING", "RIGHT-CLICK: STATION FOR " + PayloadNames[payloadIndex] + " · ESC CANCELS"); return; }
            s.Touch();
            if (s.Armed == SpacePick.Station) s.EndPicks();
            s.Desk.HasStation = false;
            s.Refresh();
        }

        private void Launch()
        {
            if (!s.Linked) return;
            s.Touch();
            if (Refusal(s.View).Length > 0) return;
            if (s.Fronts.Queue(Front.Space, ProgrammeId.LaunchSatellite, GeoSpace.PackLaunch(Kind, Bus, padChoice), s.Desk.HasStation, s.Desk.StationU, s.Desk.StationV))
            {
                s.Desk.HasStation = false;
                if (s.F.FirstSat(SatPhase.Orbit) >= 0) open = false;
                s.Refresh();
            }
        }

        private string Refusal(FrontRoomView v)
        {
            if (FrontViews.IsWaiting(v.Row)) return "WAITING FOR THE HOST";
            string r = SpaceTabText.LaunchRefusal(v.Slots, Kind, Bus, padChoice, v.CostScale);
            if (r.Length > 0) return r;
            int normal = 0;
            foreach (FrontQueueRow q in v.Row.Queue) if (!q.Priority) normal++;
            return normal >= FrontRules.MaxQueue ? FrontWords.Refusal(FrontOutcome.QueueFull, Front.Space) : "";
        }

        /// <summary>What the NEXT line plans with: the wizard draft plus the pad build and launch row ETAs.</summary>
        internal SpaceAsk Ask(FrontRoomView v) => SpacePage.AskFor(v, Kind, Bus, padChoice);

        public void Paint(FrontRoomView v)
        {
            SpaceFleet f = v.Slots;
            bool linked = s.Linked, live = linked && f.LivePads > 0, orbit = linked && f.FirstSat(SatPhase.Orbit) >= 0;
            bool shown = live && (open || !orbit);
            head.SetShown(linked);
            add.SetShown(live && orbit);
            add.Controls[0].Latched = open;
            OpsKit.Label(add.Controls[0], open ? "− HIDE" : "+ ADD SATELLITE");
            locked.SetShown(linked && !live);
            if (linked && !live) locked.Set("DRIVE · PAYLOAD · LAUNCH", "UNLOCKS WITH A LIVE PAD", "", AvState.Inert);
            drive.SetShown(shown); driveRow.SetShown(shown); payload.SetShown(shown); payloadRow.SetShown(shown);
            pad.SetShown(shown); station.SetShown(shown);
            mCost.SetShown(shown); mOrbit.SetShown(shown); mDeltaV.SetShown(shown);
            summary.SetShown(shown); launch.SetShown(shown);

            // The map ghost follows the draft while the wizard is up.
            s.Desk.HasDraft = shown && s.Desk.Active;
            s.Desk.DraftKind = Kind; s.Desk.DraftBus = Bus; s.Desk.DraftPad = padChoice - 1;
            if (!shown && s.Armed == SpacePick.Station) s.EndPicks();
            if (linked) head.SetCaption(FrontViews.IsWaiting(v.Row) ? "AWAITING HOST" : "FUNDS " + v.Row.Budget + " · +" + v.FundsRate + "/MIN · YOU " + v.Allocation + " AP");
            if (shown) PaintWizard(v, f);
            PaintRows(v, f, linked);
        }

        private void PaintWizard(FrontRoomView v, SpaceFleet f)
        {
            DriveStats d = SpaceProgression.Drive(Bus);
            driveRow.Set(d.Name + " · TANK " + (int)d.Tank + " M/S · " + d.Dodges + " DODGES", "+" + (int)d.Cost + " FUNDS · +" + (int)d.BuildSeconds + " S BUILD · MOVES ×" + d.Move.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + (d.Kinetic ? " · ANY PAYLOAD" : " · RADAR OR OPTICAL"), "", AvState.Info);
            drive.Refresh();

            for (int i = 0; i < SpaceTabText.Payloads.Length; i++)
            {
                string why = SpaceTabText.LaunchRefusal(f, SpaceTabText.Payloads[i], Bus, padChoice, v.CostScale);
                payload.Options[i].Help = why.Length > 0 ? why : PayloadNames[i] + ": " + Roles[i];
            }
            PayloadStats ps = SpaceProgression.Payload(Kind);
            string kindWhy = SpaceTabText.LaunchRefusal(f, Kind, Bus, padChoice, v.CostScale);
            payloadRow.Set(ps.Name + " · " + (int)ps.Cost + " FUNDS · " + Roles[payloadIndex],
                "BUSY " + (int)ps.Busy + " S · RECHARGE " + FrontRules.Clock(ps.Recharge) + (ps.Unlimited ? "" : " · " + ps.Rounds + " ROUNDS") + " · " + SpaceProgression.KindText(f, Kind),
                kindWhy.Length > 0 ? "NO" : "OK", kindWhy.Length > 0 ? AvState.Caution : AvState.Ready);
            payload.Refresh();

            for (int p = 0; p < SpaceProgression.MaxPads; p++)
            {
                AvControl c = pad.Options[p + 1];
                PadState st = f.State(p);
                OpsKit.Label(c, st == PadState.None ? "PAD-" + (p + 1) + " —" : st == PadState.Down ? "PAD-" + (p + 1) + " DOWN"
                    : st == PadState.Building ? "PAD-" + (p + 1) + " …" : "PAD-" + (p + 1) + " " + f.Load(p) + "/" + f.SatsPerPad);
                OpsKit.Enable(c, f.Live(p) || padChoice == p + 1);
                c.Help = SpaceTabText.PadText(f, p, v.Now);
            }
            if (padChoice > 0 && !f.Live(padChoice - 1) && f.State(padChoice - 1) == PadState.None) padChoice = 0;
            pad.Refresh();

            MapFrame frame = FrontController.Frame();
            string where = s.Armed == SpacePick.Station ? "RIGHT-CLICK THE MAP · ESC CANCELS"
                : s.Desk.HasStation ? "GRID " + OpsKit.Grid(frame.X(s.Desk.StationU), frame.Z(s.Desk.StationV)) : "AUTO";
            station.Refresh();

            string why2 = Refusal(v);
            float cost = SpaceProgression.Cost(Kind, Bus, v.CostScale);
            float toOrbitSec = SpaceProgression.ToOrbitSeconds(Kind, Bus);
            float fundShare = v.Row.Budget > 0 ? Mathf.Clamp01(v.Row.Budget / Mathf.Max(1f, cost)) : 0f;
            mCost.Set(Mathf.RoundToInt(cost).ToString(), "FUNDS", fundShare, v.Row.Budget >= cost ? AvState.Ready : AvState.Caution);
            mOrbit.Set(FrontRules.Clock(toOrbitSec), "ASCENT", Mathf.Clamp01(1f - toOrbitSec / 200f), AvState.Info);
            mDeltaV.Set(((int)d.Tank).ToString(), "M/S · " + d.Dodges + " EVD", Mathf.Clamp01(d.Tank / 1500f), AvState.Ready);
            int serial = f.NextSerial(Kind);
            f.CanLaunch(Kind, Bus, padChoice, out int target);
            summary.Set(SpaceProgression.SatName(Kind, serial) + " · " + d.Name + " · " + (target >= 0 ? SpaceProgression.PadName(target) : PadNames[padChoice]),
                (why2.Length > 0 ? why2 : Mathf.RoundToInt(cost) + " FUNDS · " + FrontRules.Clock(SpaceProgression.ToOrbitSeconds(Kind, Bus)) + " TO ORBIT") + " · STATION " + where,
                why2.Length > 0 ? "HOLD" : "GO", why2.Length > 0 ? AvState.Caution : AvState.Ready);
            AvControl go = launch.Controls[0];
            OpsKit.Label(go, "LAUNCH · " + Mathf.RoundToInt(cost));
            OpsKit.Enable(go, why2.Length == 0);
            go.Help = why2.Length > 0 ? why2 : "Queue " + SpaceProgression.SatName(Kind, serial) + " on the SPACE front: front funds pay it, then it builds and launches from its pad.";
        }

        private void PaintRows(FrontRoomView v, SpaceFleet f, bool linked)
        {
            int n = 0;
            for (int i = 0; linked && i < v.Row.Queue.Count && i < v.Queue.Count && n < rows.Length; i++)
            {
                FrontQueueRow q = v.Row.Queue[i];
                if (q.Id != ProgrammeId.LaunchSatellite) continue;
                FrontQueueView qv = v.Queue[i];
                bool known = q.Slot >= 0 && q.Slot < SpaceProgression.SlotCount && f.Sat(q.Slot).Phase != SatPhase.None;
                string name = known ? SpaceTabText.Name(f, q.Slot) : qv.Name;
                string home = known ? SpaceProgression.PadName(SpaceFleet.Home(q.Slot)) : "PAD ?";
                bool padDown = known && !f.Live(SpaceFleet.Home(q.Slot));
                string state = q.Waiting || padDown ? "WAITING · " + home + (padDown ? " DOWN" : "") : qv.Building ? "BUILDING · " + FrontRules.Clock(qv.BuildLeft) : "FUNDED " + Mathf.RoundToInt(qv.Progress * 100f) + " %";
                int ap = FrontPanels.ChipAp(qv);
                rowIds[n] = qv.Row;
                rows[n].SetShown(true);
                rows[n].Set(name + " · " + home, state + " · " + Mathf.RoundToInt(qv.Cost) + " FUNDS", "", padDown ? AvState.Caution : AvState.Info);
                chips[n].gameObject.SetActive(ap > 0);
                OpsKit.Label(chips[n], "CHIP " + ap);
                OpsKit.Enable(chips[n], ap > 0 && v.Allocation >= ap);
                n++;
            }
            for (int i = n; i < rows.Length; i++) rows[i].SetShown(false);
        }
    }
}
