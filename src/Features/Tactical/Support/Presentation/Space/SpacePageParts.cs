using System;
using UnityEngine;
using static BoscaliSummer.Features.Support.Presentation.Fronts.FrontPanels;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The OPS panel SPACE tab: satellites, passes, track changes, launches, pads, standing orders and hostile tracks.
    // The map layer draws what SpaceDesk holds; map picks go through SupportManager.ArmLocalPick (right-click, Esc cancels).
    internal sealed class SpacePage
    {
        private static readonly string[] PayloadRole = { "OPTICAL IMAGING", "RADAR OVERWATCH", "KINETIC SUPPORT" };
        private static readonly string[] BusNames = { "BALANCED", "AGILE", "WIDEBAND" };
        private static readonly string[] BusTradeoffs = { "Standard swath and transfer reserve.", "Higher reserve and faster transfers with a narrower swath.", "Wider sensor swath with lower reserve and longer transfers." };
        private static readonly FrontDirective[] Postures = { FrontDirective.Recon, FrontDirective.Strike, FrontDirective.Defend };

        private readonly SupportManager manager;
        private readonly IFrontActions actions;
        private readonly SpaceDesk desk;
        private readonly SpaceDownlink downlink;
        private readonly Action refresh, releaseMap;

        private readonly AvSection fleetHead, launchHead, padsHead, ordersHead, hostileHead;
        private readonly AvRow status, warning, passRow, trackRow, reportRow, launchRow, padRow, interceptRow;
        private readonly AvRow[] fleetRows = new AvRow[FrontRules.BirdCap], hostileRows = new AvRow[FrontRules.BirdCap], padRows = new AvRow[FrontRules.PadCap];
        private readonly AvControl[] padActions = new AvControl[FrontRules.PadCap];
        private readonly AvButtons tasking, manoeuvre, kinds, buses, crossingButtons, queue, directives;
        private readonly AvControl focusThreat, pickGrid, sendToMis, buildPad, intercept;

        private readonly OrbitPass[] passes = new OrbitPass[FrontRules.BirdCap];
        private readonly bool[] hasPass = new bool[FrontRules.BirdCap];
        private FrontRoomView last;
        private Vector2 aim;
        private SpacePick armed;
        private bool? retimeDraft;
        private int confirmTrackId;
        private bool padMiss;
        private int paintedBird = -1;
        private string padWhy = "";
        private BirdKind launchKind;
        private SatelliteBus launchBus;

        public SpacePage(AvFlow p, SupportManager manager, IFrontActions actions, SpaceDesk desk, SpaceDownlink downlink, Action refresh, Action releaseMap)
        {
            this.manager = manager;
            this.actions = actions;
            this.desk = desk;
            this.downlink = downlink;
            this.refresh = refresh;
            this.releaseMap = releaseMap;

            status = p.Add(new AvRow(p.Content));
            status.Help = "The SPACE front: satellites up, launch pads live and who jams whom.";
            warning = p.Add(new AvRow(p.Content));
            focusThreat = warning.AddTrailing(OpsKit.Spec("FOCUS", InspectThreat));
            focusThreat.Help = "Select the threatened satellite.";

            fleetHead = p.Section(AvIcon.Satellite, "FLEET");
            for (int i = 0; i < fleetRows.Length; i++)
            {
                int k = i;
                fleetRows[i] = p.Add(new AvRow(p.Content, () => Select(k)));
                fleetRows[i].Help = "Select this satellite: the map highlights its track and footprint.";
            }
            passRow = p.Add(new AvRow(p.Content));
            pickGrid = passRow.AddTrailing(OpsKit.Spec("PICK GRID", () => Arm(SpacePick.Aim)));
            pickGrid.Help = "Right-click the map for the grid to watch. Press again or Esc to cancel.";
            tasking = p.Buttons(OpsKit.Spec("BOOK PASS", BookCommand, AvButtonStyle.Primary), OpsKit.Spec("DOWNLINK", OpenDownlink));
            tasking.Controls[0].Help = "Schedule collection over the watch grid for its next usable pass.";
            tasking.Controls[1].Help = "Open the selected satellite's camera downlink.";
            trackRow = p.Add(new AvRow(p.Content));
            manoeuvre = p.Buttons(OpsKit.Spec("PLAN NEW TRACK", BurnCommand), OpsKit.Spec("ADVANCE", AuxiliaryCommand), OpsKit.Spec("DELAY", () => RetimeSelected(false)));
            manoeuvre.Controls[0].Help = "Right-click the map for a new ground-track crossing, review the reserve cost, then EXECUTE BURN.";
            manoeuvre.Controls[1].Help = "Preview a shift to an earlier pass; press again to confirm.";
            manoeuvre.Controls[2].Help = "Preview a shift to a later pass; press again to confirm.";
            reportRow = p.Add(new AvRow(p.Content));
            sendToMis = reportRow.AddTrailing(OpsKit.Spec("SEND TO MIS", SendReport, AvButtonStyle.Primary));

            launchHead = p.Section(AvIcon.Rocket, "LAUNCH");
            kinds = p.Buttons(OpsKit.Spec(FrontViews.BirdCallsign(0), () => PickKind(0)), OpsKit.Spec(FrontViews.BirdCallsign(1), () => PickKind(1)), OpsKit.Spec(FrontViews.BirdCallsign(2), () => PickKind(2)));
            for (int i = 0; i < 3; i++) kinds.Controls[i].Help = PayloadRole[i];
            buses = p.Buttons(OpsKit.Spec(BusNames[0], () => PickBus(0)), OpsKit.Spec(BusNames[1], () => PickBus(1)), OpsKit.Spec(BusNames[2], () => PickBus(2)));
            for (int i = 0; i < 3; i++) buses.Controls[i].Help = BusTradeoffs[i];
            launchRow = p.Add(new AvRow(p.Content));
            crossingButtons = p.Buttons(OpsKit.Spec("AUTO", UseHomeStation), OpsKit.Spec("PICK CROSSING", () => Arm(SpacePick.LaunchStation)));
            crossingButtons.Controls[0].Help = "Use the faction's automatic track crossing.";
            crossingButtons.Controls[1].Help = "Right-click the map where the payload's recurring ground track crosses the theatre.";
            queue = p.Buttons(OpsKit.Spec("QUEUE INSERTION", QueueOrChip, AvButtonStyle.Primary));

            padsHead = p.Section(AvIcon.Building, "LAUNCH PADS");
            padRow = p.Add(new AvRow(p.Content));
            buildPad = padRow.AddTrailing(OpsKit.Spec("BUILD PAD", () => Arm(SpacePick.Pad)));
            buildPad.Help = "Right-click a site within the ring around a held airbase. Press again or Esc to cancel.";
            for (int i = 0; i < padRows.Length; i++)
            {
                int slot = i;
                padRows[i] = p.Add(new AvRow(p.Content));
                padActions[i] = padRows[i].AddTrailing(OpsKit.Spec("REBUILD", () => PadPress(slot)));
            }

            ordersHead = p.Section(AvIcon.Flag, "STANDING ORDERS");
            directives = p.Buttons(OpsKit.Spec(FrontRules.Name(Postures[0]), () => Posture(0)), OpsKit.Spec(FrontRules.Name(Postures[1]), () => Posture(1)), OpsKit.Spec(FrontRules.Name(Postures[2]), () => Posture(2)));
            for (int i = 0; i < 3; i++) directives.Controls[i].Help = Describe(Front.Space, Postures[i]);

            hostileHead = p.Section(AvIcon.Crosshair, "HOSTILE TRACKS");
            for (int i = 0; i < hostileRows.Length; i++)
            {
                int slot = i;
                hostileRows[i] = p.Add(new AvRow(p.Content, () => SelectHostileSlot(slot)));
                hostileRows[i].Help = "Select this coarse hostile track.";
            }
            interceptRow = p.Add(new AvRow(p.Content));
            intercept = interceptRow.AddTrailing(OpsKit.Spec("PREVIEW INTERCEPT", InterceptCommand));
            intercept.Help = "Review the commitment for the selected track; press again to confirm.";
        }

        // ---- selection and picks ------------------------------------------------------------------------------------------------

        internal void Select(int kind)
        {
            actions.Touch();
            if (last != null && (!TryBird(kind, out OrbitTrackView bird) || !bird.Alive)) return;
            if (desk.Bird != kind) { if (desk.Pick == SpacePick.Relocate) EndPicks(); retimeDraft = null; }
            desk.Hostile = confirmTrackId = 0;
            desk.Bird = paintedBird = kind;
            refresh();
        }

        internal void SelectHostile(int id)
        {
            actions.Touch();
            if (last != null && !TryHostile(last, id, out _)) return;
            if (desk.Pick == SpacePick.Relocate) EndPicks();
            desk.Hostile = id;
            refresh();
        }

        private void SelectHostileSlot(int slot)
        {
            if (last != null && slot < last.Hostile.Count) SelectHostile(last.Hostile[slot].Id);
        }

        private void InspectThreat()
        {
            if (last != null && last.IncomingBird >= 0) Select(last.IncomingBird);
        }

        private void Arm(SpacePick kind)
        {
            actions.Touch();
            bool again = armed == kind;
            EndPicks();
            if (again) { refresh(); return; }
            releaseMap?.Invoke();
            if (manager == null || !manager.ArmLocalPick(PickLabel(kind), p => Picked(kind, p))) { refresh(); return; }
            armed = kind;
            padMiss = false;
            if (kind != SpacePick.Aim && kind != SpacePick.Pad) desk.Pick = kind;
            refresh();
        }

        private static string PickLabel(SpacePick kind) =>
            kind == SpacePick.Aim ? "WATCH GRID" : kind == SpacePick.Pad ? "LAUNCH PAD SITE" : kind == SpacePick.LaunchStation ? "INSERTION CROSSING" : "NEW TRACK CROSSING";

        private void Picked(SpacePick kind, GlobalPosition p)
        {
            armed = SpacePick.None;
            MapFrame frame = FrontController.Frame();
            float u = frame.U(p.x), v = frame.V(p.z);
            if (kind == SpacePick.Aim) { desk.HasAim = true; desk.AimU = u; desk.AimV = v; }
            else if (kind == SpacePick.Pad) PickPad(u, v);
            else if (kind == SpacePick.LaunchStation)
            {
                desk.Pick = SpacePick.None;
                desk.HasLaunch = true;
                desk.LaunchU = GeoBird.ClampStation(u);
                desk.LaunchV = GeoBird.ClampStation(v);
            }
            else
            {
                desk.Pick = kind;
                desk.HasPreview = true;
                desk.PreviewU = GeoBird.ClampStation(u);
                desk.PreviewV = GeoBird.ClampStation(v);
            }
            // The old room stayed armed here: a pad miss retries, a burn node can be moved again.
            if (((kind == SpacePick.Pad && padMiss) || kind == SpacePick.Relocate) && manager != null &&
                manager.ArmLocalPick(PickLabel(kind), q => Picked(kind, q))) armed = kind;
            refresh();
        }

        // Every frame while installed: a pick the manager dropped (Esc, or someone else took the map) ends here too.
        internal void Tick()
        {
            if (armed == SpacePick.None || manager == null || manager.LocalPickArmed) return;
            armed = SpacePick.None;
            desk.Pick = SpacePick.None;
            desk.HasPreview = false;
            refresh();
        }

        internal void Leave()
        {
            EndPicks();
            confirmTrackId = 0;
        }

        private void EndPicks()
        {
            if (armed != SpacePick.None && manager != null && manager.LocalPickArmed) manager.Disarm();
            armed = SpacePick.None;
            desk.Pick = SpacePick.None;
            desk.HasPreview = false;
            padMiss = false;
            retimeDraft = null;
        }

        private bool Relocating => desk.Pick == SpacePick.Relocate;
        private bool HasPending => Relocating && desk.HasPreview;
        private Vector2? LaunchStation => desk.HasLaunch ? new Vector2(desk.LaunchU, desk.LaunchV) : (Vector2?)null;

        // ---- verbs (ported from the ORBIT room) -----------------------------------------------------------------------------

        private void PickPad(float u, float v)
        {
            actions.Touch();
            if (last == null) return;
            MapFrame frame = FrontController.Frame();
            float radius = FrontRules.PadPickMetres * FrontRules.PadPickMetres;
            bool near = false;
            foreach (MapAirbaseView basePoint in last.Airbases)
            {
                if (basePoint.Side != AirbaseSide.Own) continue;
                float x = (u - basePoint.U) * frame.W, z = (v - basePoint.V) * frame.H;
                if (x * x + z * z <= radius) { near = true; break; }
            }
            padMiss = !near;
            if (near) actions.Queue(Front.Space, ProgrammeId.UplinkSite, 0, true, u, v);
        }

        private void PadPress(int slot)
        {
            if (last == null) return;
            PadView pad = Pad(last, slot);
            actions.Touch();
            if (pad.Building) Donate(actions, Front.Space, last, pad.Row);
            else if (pad.Lost && pad.U >= 0f && padWhy.Length == 0) actions.Queue(Front.Space, ProgrammeId.UplinkSite, (byte)(slot + 1), true, pad.U, pad.V); // rebuild names its PAD-n
        }

        private void Posture(int i)
        {
            actions.Touch();
            actions.SetDirective(Front.Space, Postures[i]);
        }

        private void PickKind(int slot) { actions.Touch(); launchKind = (BirdKind)slot; refresh(); }
        private void PickBus(int slot) { actions.Touch(); launchBus = (SatelliteBus)slot; refresh(); }

        private void UseHomeStation()
        {
            actions.Touch();
            if (desk.Pick == SpacePick.LaunchStation) EndPicks();
            desk.HasLaunch = false;
            refresh();
        }

        private void QueueOrChip()
        {
            if (last == null) return;
            int kind = (int)launchKind;
            if (LaunchRow(last, kind, out FrontQueueView q)) { Donate(actions, Front.Space, last, q.Row); return; }
            if (kind >= last.Fleet.Count || last.Fleet[kind].Up || !string.IsNullOrEmpty(last.Fleet[kind].Launch.Refusal)) return;
            actions.Touch();
            Vector2? at = LaunchStation;
            Vector2 point = at.GetValueOrDefault();
            if (actions.Queue(Front.Space, ProgrammeId.LaunchSatellite, GeoSpace.PackLaunch(launchKind, launchBus), at.HasValue, point.x, point.y))
            {
                desk.HasLaunch = false;
                refresh();
            }
        }

        private void BookCommand()
        {
            if (last == null || !TryBird(desk.Bird, out OrbitTrackView bird) || !bird.Alive) return;
            if (IsThreatened(last, bird))
            {
                if (WatchEvasion(last, bird, out bool advance))
                {
                    if (Relocating) EndPicks();
                    RetimeSelected(advance);
                }
                return;
            }
            if (!CanBook(bird)) return;
            actions.Touch();
            if (bird.Booked) actions.CancelPass(desk.Bird);
            else if (hasPass[desk.Bird])
            {
                MapFrame map = FrontController.Frame();
                actions.BookPass(desk.Bird, new Vector2(map.X(aim.x), map.Z(aim.y)));
            }
        }

        private static bool CanBook(in OrbitTrackView bird) => bird.Alive && bird.Kind != BirdKind.Kinetic;

        private void OpenDownlink()
        {
            actions.Touch();
            if (downlink != null && TryBird(desk.Bird, out OrbitTrackView bird) && bird.Alive) downlink.Open(desk.Bird);
        }

        private void SendReport()
        {
            if (last == null || !last.CollectionReport.CanSend || last.CollectionReport.ContactId <= 0) return;
            actions.Touch();
            actions.SendOrbitalTarget(last.CollectionReport.ContactId);
        }

        private void BurnCommand()
        {
            if (desk.Bird < 0) return;
            if (Relocating) Confirm();
            else if (CanRelocate(desk.Bird)) Arm(SpacePick.Relocate);
        }

        private void Confirm()
        {
            actions.Touch();
            if (!TryBird(desk.Bird, out OrbitTrackView bird) || !PreviewNode(bird, out _)) return;
            actions.RelocateBird(desk.Bird, desk.PreviewU, desk.PreviewV);
            EndPicks();
            refresh();
        }

        private void AuxiliaryCommand()
        {
            if (Relocating) { actions.Touch(); EndPicks(); refresh(); }
            else RetimeSelected(true);
        }

        private void RetimeSelected(bool advance)
        {
            if (last == null || !TryBird(desk.Bird, out OrbitTrackView bird) || !bird.Alive || !PlanRetime(last, bird, advance, out _)) return;
            actions.Touch();
            if (retimeDraft == advance)
            {
                if (actions.Retime(desk.Bird, advance)) retimeDraft = null;
            }
            else retimeDraft = advance;
            refresh();
        }

        private void InterceptCommand()
        {
            if (last == null) return;
            if (InterceptQueue(last, desk.Hostile, out _, out FrontQueueView queued)) { Donate(actions, Front.Space, last, queued.Row); return; }
            if (last.OutgoingTrackId > 0 || !TryHostile(last, desk.Hostile, out _) || !string.IsNullOrEmpty(last.Asat.Refusal)) return;
            actions.Touch();
            if (confirmTrackId == desk.Hostile)
            {
                if (actions.QueueAsat(desk.Hostile)) confirmTrackId = 0;
            }
            else confirmTrackId = desk.Hostile;
            refresh();
        }

        // ---- queries ------------------------------------------------------------------------------------------------------------

        private bool TryBird(int kind, out OrbitTrackView bird)
        {
            if (last != null)
                foreach (OrbitTrackView item in last.Birds)
                    if (item.Own && (int)item.Kind == kind) { bird = item; return true; }
            bird = default;
            return false;
        }

        private bool CanRelocate(int kind) => last != null && kind >= 0 && kind < last.Fleet.Count && last.Fleet[kind].CanRelocate;

        private bool PreviewNode(in OrbitTrackView bird, out GeoBird result)
        {
            result = default;
            return HasPending && bird.Alive && last != null &&
                GeoSpace.PlanBurn(bird.Geo, last.Now, desk.PreviewU, desk.PreviewV, out result) == GeoSpace.Refusal.None;
        }

        private static bool IsThreatened(FrontRoomView view, in OrbitTrackView bird) => view.IncomingBird == (int)bird.Kind && !view.IncomingClear;

        private static bool PlanRetime(FrontRoomView view, in OrbitTrackView bird, bool advance, out GeoBird after)
        {
            if (GeoSpace.PlanRephase(bird.Geo, view.Now, AsatRules.RetimeShift(advance), out after) != GeoSpace.Refusal.None) return false;
            if (!IsThreatened(view, bird)) return true;
            float conjunction = view.Now + view.IncomingPassSeconds;
            return after.ArrivalAt < conjunction && !AsatRules.OpportunityRemains(after, conjunction);
        }

        private bool WatchEvasion(FrontRoomView view, in OrbitTrackView bird, out bool advance)
        {
            advance = retimeDraft.GetValueOrDefault();
            if (PlanRetime(view, bird, advance, out _)) return true;
            advance = !advance;
            return PlanRetime(view, bird, advance, out _);
        }

        private static bool TryHostile(FrontRoomView view, int id, out HostileBirdView result)
        {
            if (id > 0)
                foreach (HostileBirdView track in view.Hostile)
                    if (track.Id == id) { result = track; return true; }
            result = default;
            return false;
        }

        private static bool InterceptQueue(FrontRoomView view, int trackId, out int queuedTarget, out FrontQueueView queue)
        {
            foreach (FrontQueueRow row in view.Row.Queue)
                if (row.Id == ProgrammeId.Asat && (trackId == 0 || row.TargetTrack == trackId) && QueueRow(view, row.Row, out queue))
                {
                    queuedTarget = row.TargetTrack;
                    return true;
                }
            queuedTarget = 0;
            queue = default;
            return false;
        }

        private static FleetCardView Fleet(FrontRoomView v, int kind) =>
            kind < v.Fleet.Count ? v.Fleet[kind] : new FleetCardView { Kind = kind, Callsign = FrontViews.BirdCallsign(kind), State = "AWAITING HOST", Launch = new FrontOfferView { Refusal = "WAITING FOR HOST" } };

        private static PadView Pad(FrontRoomView v, int slot)
        {
            foreach (PadView pad in v.Pads) if (pad.Slot == slot) return pad;
            return new PadView { Slot = slot, Name = FrontViews.SiteName(slot), U = -1f };
        }

        private static string QueueStatus(in FrontQueueView row) =>
            row.Waiting && row.Id == ProgrammeId.LaunchSatellite ? "WAITING FOR LIVE PAD" :
            row.Building ? Clocked("BUILDING · ", row.BuildLeft) : "FUNDED " + Mathf.RoundToInt(row.Progress * 100f) + "%";

        private static string PassClock(in OrbitPass pass, float now) => pass.StartAt <= now
            ? "LIVE · LOS " + FrontKit.Clock(pass.EndAt - now)
            : "AOS " + FrontKit.Clock(pass.StartAt - now);

        private static string AsatCountdown(FrontRoomView view) =>
            FrontViews.BirdCallsign(view.IncomingBird) + " · " +
            (view.IncomingClear ? "CONJUNCTION CLEAR" : view.IncomingLaunched
                ? "CONJUNCTION IN " + FrontKit.Clock(view.IncomingPassSeconds)
                : "LAUNCH IN " + FrontKit.Clock(view.IncomingSeconds) + " · CONJUNCTION " + FrontKit.Clock(view.IncomingPassSeconds));

        private static string Outgoing(FrontRoomView view) =>
            "OUR INTERCEPT T" + view.OutgoingTrackId + (view.OutgoingLaunched ? " · CONJUNCTION " : " · LAUNCH ") + FrontKit.Clock(view.OutgoingSeconds);

        private static string TrackWord(in HostileBirdView track) => "T" + track.Id + " · " + track.Word;

        private static void Show(AvControl c, bool on) { if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on); }

        // ---- paint --------------------------------------------------------------------------------------------------------------

        public void Paint(FrontRoomView v)
        {
            if (v == null) return;
            last = v;
            if (!TryBird(desk.Bird, out OrbitTrackView selected) || !selected.Alive)
            {
                if (Relocating) EndPicks();
                retimeDraft = null;
                desk.Bird = -1;
                foreach (OrbitTrackView bird in v.Birds)
                    if (bird.Own && bird.Alive) { desk.Bird = (int)bird.Kind; break; }
            }
            if (desk.Bird != paintedBird)
            {
                // Another writer (downlink pop-up) switched birds: drop drafts made for the old one.
                if (Relocating) EndPicks();
                retimeDraft = null;
                paintedBird = desk.Bird;
            }
            if (desk.Hostile > 0 && !TryHostile(v, desk.Hostile, out _)) desk.Hostile = 0;
            aim =desk.HasAim ? new Vector2(desk.AimU, desk.AimV) : v.HasAim ? new Vector2(v.AimU, v.AimV)
                : v.HasFocus ? new Vector2(v.FocusU, v.FocusV) : new Vector2(0.5f, 0.5f);
            Array.Clear(hasPass, 0, hasPass.Length);
            foreach (OrbitTrackView bird in v.Birds)
                if (bird.Own && bird.Alive) hasPass[(int)bird.Kind] = bird.Geo.NextPass(v.Now, aim.x, aim.y, bird.Radius, out passes[(int)bird.Kind]);

            PaintStatus(v);
            PaintFleet(v);
            bool live = TryBird(desk.Bird, out OrbitTrackView sel) && sel.Alive;
            passRow.SetShown(live); tasking.SetShown(live); trackRow.SetShown(live); manoeuvre.SetShown(live);
            if (live) { PaintTasking(v, sel); PaintManoeuvre(v, sel); }
            PaintReport(v);
            PaintLaunch(v);
            PaintPads(v);
            PaintOrders(v);
            PaintHostiles(v);
        }

        private void PaintStatus(FrontRoomView v)
        {
            status.Set(v.Terms[0] + " · " + v.Terms[1], v.Terms[2], "", FrontViews.IsWaiting(v.Row) ? AvState.Inert : v.BirdsUp > 0 ? AvState.Ready : AvState.Caution);
            bool incoming = v.IncomingBird >= 0, outgoing = v.OutgoingTrackId > 0;
            warning.SetShown(incoming || outgoing);
            Show(focusThreat, incoming);
            if (incoming) warning.Set("ASAT · " + AsatCountdown(v), outgoing ? Outgoing(v) : "", "", v.IncomingClear ? AvState.Ready : AvState.Danger);
            else if (outgoing) warning.Set(Outgoing(v), "", "", AvState.Caution);
        }

        private void PaintFleet(FrontRoomView v)
        {
            fleetHead.SetCaption(v.BirdsUp + " UP · " + v.Hostile.Count + " TRACK" + (v.Hostile.Count == 1 ? "" : "S"));
            for (int i = 0; i < fleetRows.Length; i++)
            {
                FleetCardView card = Fleet(v, i);
                bool has = TryBird(i, out OrbitTrackView bird) && bird.Alive;
                bool threat = has && IsThreatened(v, bird);
                string detail = !card.Up ? card.State : card.State + " · " + (hasPass[i] ? PassClock(passes[i], v.Now) : "NO ACCESS TO WATCH GRID");
                fleetRows[i].Set(card.Callsign + (i == desk.Bird ? "  ◆" : ""), detail, has ? Mathf.RoundToInt(bird.Geo.DeltaV) + " M/S" : "", threat ? AvState.Danger : card.Tone);
                fleetRows[i].Armed = i == desk.Bird;
                fleetRows[i].Interactable = card.Up;
            }
        }

        private void PaintTasking(FrontRoomView v, in OrbitTrackView bird)
        {
            int k = desk.Bird;
            bool passKnown = hasPass[k];
            OrbitPass pass = passKnown ? passes[k] : default;
            bool inPass = passKnown && pass.Contains(v.Now);
            bool threatened = IsThreatened(v, bird);
            MapFrame frame = FrontController.Frame();
            string grid = OpsKit.Grid(frame.X(aim.x), frame.Z(aim.y));
            string clock = threatened ? (v.IncomingLaunched ? "CONJUNCTION IN " : "INTERCEPTOR LAUNCH IN ") + FrontKit.Clock(v.IncomingLaunched ? v.IncomingPassSeconds : v.IncomingSeconds)
                : passKnown ? (inPass ? "LOS IN " : "AOS IN ") + FrontKit.Clock((inPass ? pass.EndAt : pass.StartAt) - v.Now) : "NO PASS";
            string window = passKnown ? inPass ? "LIVE OVER OBJECTIVE" : "WINDOW " + FrontKit.Clock(pass.EndAt - pass.StartAt) : "NO ACCESS · PICK A GRID OR PLAN A NEW TRACK";
            if (threatened) window = v.IncomingLaunched ? "RETIME THIS PAYLOAD TO BREAK CONJUNCTION" : "ACT BEFORE LAUNCH";
            string booked = "";
            if (bird.Booked) booked = "BOOKED " + OpsKit.Grid(frame.X(bird.BookedU), frame.Z(bird.BookedV)) + (bird.BookedAt < 0f ? " · AWAITING ACCESS" : " · COLLECTION " + FrontKit.Clock(bird.BookedAt - v.Now));
            else if (bird.CollectionStatus == OrbitCollection.Collected) booked = "COLLECTION RETURN RECEIVED";
            else if (bird.CollectionStatus == OrbitCollection.Missed) booked = "COLLECTION MISSED · BOOK AGAIN";
            else if (bird.Kind == BirdKind.Kinetic) booked = "STRIKE AVAILABILITY FOLLOWS THE LIVE PASS";
            string sub = armed == SpacePick.Aim ? "RIGHT-CLICK THE MAP FOR THE GRID TO WATCH · ESC CANCELS" : window + (booked.Length > 0 ? "\n" + booked : "");
            passRow.Set("GRID " + grid + " · " + clock, sub, "", threatened ? AvState.Danger : inPass ? AvState.Ready : bird.Booked ? AvState.Caution : AvState.Info);
            pickGrid.Latched = armed == SpacePick.Aim;

            AvControl book = tasking.Controls[0], feed = tasking.Controls[1];
            bool evasiveShift = false;
            bool canEvade = threatened && WatchEvasion(v, bird, out evasiveShift);
            OpsKit.Label(book, threatened ? !canEvade ? "NO CLEAR SHIFT" : retimeDraft == evasiveShift ? "CONFIRM EVASION" : "PREVIEW EVASION"
                : bird.Booked ? "CANCEL BOOKING" : "BOOK PASS");
            book.SetStyle(threatened ? AvButtonStyle.Danger : AvButtonStyle.Primary);
            OpsKit.Enable(book, threatened ? canEvade : CanBook(bird) && (bird.Booked || passKnown && v.PadsUp > 0));
            feed.Latched = downlink != null && downlink.IsOpen;
            OpsKit.Enable(feed, downlink != null);
        }

        private void PaintManoeuvre(FrontRoomView v, in OrbitTrackView bird)
        {
            bool proposes = Relocating;
            bool haveNode = PreviewNode(bird, out GeoBird proposed);
            string node = "RESERVE " + Mathf.RoundToInt(bird.Geo.DeltaV) + " M/S" + (bird.Relocating ? " · TRACK TRANSFER " + FrontKit.Clock(bird.EtaSeconds) : "");
            if (proposes) node = haveNode ? "TRANSFER " + FrontKit.Clock(proposed.ArrivalAt - v.Now) + " · " + Mathf.RoundToInt(bird.Geo.DeltaV - proposed.DeltaV) + " M/S"
                : HasPending ? "TRANSFER UNAVAILABLE AT THIS GRID" : "RIGHT-CLICK THE MAP FOR THE NEW CROSSING · ESC CANCELS";
            bool threatened = IsThreatened(v, bird);
            bool advance = PlanRetime(v, bird, true, out GeoBird advanced), delay = PlanRetime(v, bird, false, out GeoBird delayed);
            if (retimeDraft.HasValue && (retimeDraft.Value ? !advance : !delay)) retimeDraft = null;
            string timing = "SHIFT WINDOW · " + Mathf.RoundToInt(GeoOrbit.PhaseDeltaV(bird.Kind, AsatRules.RetimeShift(false))) + " M/S";
            if (threatened && !advance && !delay) timing = "NO TIMING SHIFT CAN CLEAR IN TIME";
            if (retimeDraft.HasValue)
            {
                GeoBird shifted = retimeDraft.Value ? advanced : delayed;
                timing = "TRANSFER " + FrontKit.Clock(shifted.ArrivalAt - v.Now) + " · " + Mathf.RoundToInt(bird.Geo.DeltaV - shifted.DeltaV) + " M/S";
                if (threatened) timing += " · CLEARS CONJUNCTION";
                else if (shifted.NextPass(shifted.ArrivalAt, aim.x, aim.y, bird.Radius, out OrbitPass pass)) timing += " · " + PassClock(pass, v.Now);
            }
            trackRow.Set(node, timing, "", haveNode || retimeDraft.HasValue ? AvState.Caution : threatened && !advance && !delay ? AvState.Danger : AvState.Info);

            AvControl plan = manoeuvre.Controls[0], aux = manoeuvre.Controls[1], later = manoeuvre.Controls[2];
            string step = FrontKit.Clock(AsatRules.RetimeShift(false));
            OpsKit.Label(plan, proposes ? "EXECUTE BURN" : "PLAN NEW TRACK");
            plan.SetStyle(proposes && haveNode ? AvButtonStyle.Primary : AvButtonStyle.Default);
            OpsKit.Enable(plan, proposes ? haveNode : CanRelocate(desk.Bird));
            OpsKit.Label(aux, proposes ? "CANCEL BURN" : retimeDraft == true ? "CONFIRM ADVANCE" : "ADVANCE " + step);
            OpsKit.Label(later, retimeDraft == false ? "CONFIRM DELAY" : "DELAY " + step);
            OpsKit.Enable(aux, proposes || advance);
            OpsKit.Enable(later, !proposes && delay);
        }

        private void PaintReport(FrontRoomView v)
        {
            CollectionReportView report = v.CollectionReport;
            bool identified = report.ContactId > 0, fresh = report.FreshUntil > v.Now;
            reportRow.SetShown(identified || fresh);
            if (!identified && !fresh) return;
            string grid = string.IsNullOrEmpty(report.Grid) ? "" : "GRID " + report.Grid + " · ";
            string brief = report.CanSend || string.IsNullOrEmpty(report.SendRefusal) ? report.Summary : report.SendRefusal;
            string expires = fresh ? " · FIX " + FrontKit.Clock(report.FreshUntil - v.Now) : "";
            reportRow.Set(string.IsNullOrEmpty(report.Title) ? "COLLECTION RETURN" : report.Title, grid + brief + expires, "", report.CanSend ? AvState.Caution : identified ? AvState.Info : AvState.Inert);
            OpsKit.Enable(sendToMis, report.CanSend && identified);
            sendToMis.Armed = report.CanSend && identified;
            sendToMis.Help = report.CanSend ? "Send this confirmed target into MIS JOBS for allied pilots to claim." : report.SendRefusal ?? "A confirmed enemy ground target is required.";
        }

        private void PaintLaunch(FrontRoomView v)
        {
            int kind = (int)launchKind;
            bool waiting = FrontViews.IsWaiting(v.Row);
            launchHead.SetCaption(waiting ? "AWAITING HOST" : "FUNDS " + v.Row.Budget + " · +" + v.FundsRate + "/MIN · YOU " + v.Allocation + " AP");
            FleetCardView selected = Fleet(v, kind);
            bool queued = LaunchRow(v, kind, out FrontQueueView row);
            SatelliteBus bus = selected.Up ? selected.Bus : launchBus;
            string station = "CROSSING · AUTO";
            if (selected.Up) station = "TRACK ACTIVE";
            foreach (FrontQueueRow programme in v.Row.Queue)
            {
                if (!queued || programme.Row != row.Row) continue;
                if (GeoSpace.TryUnpackLaunch(programme.Kind, out _, out SatelliteBus queuedBus)) bus = queuedBus;
                if (programme.HasPoint) station = "CROSSING · GRID " + OpsKit.Grid(programme.X, programme.Z);
                break;
            }
            for (int i = 0; i < 3; i++)
            {
                kinds.Controls[i].Latched = i == kind;
                buses.Controls[i].Latched = i == (int)bus;
                OpsKit.Enable(buses.Controls[i], !selected.Up && !queued);
            }

            Vector2? at = LaunchStation;
            bool draft = !selected.Up && !queued;
            if (draft && at.HasValue)
            {
                MapFrame map = FrontController.Frame();
                station = "CROSSING · GRID " + OpsKit.Grid(map.X(at.Value.x), map.Z(at.Value.y));
                GeoBird preview = GeoOrbit.Launch(launchKind, launchBus, at.Value.x, at.Value.y, v.Now);
                station += preview.NextPass(v.Now, aim.x, aim.y, GeoSpace.Footprint(launchKind, launchBus), out OrbitPass first)
                    ? " · FIRST ACCESS " + FrontKit.Clock(first.StartAt - v.Now) + " AFTER INSERTION" : " · CANNOT REACH WATCH GRID";
            }
            if (armed == SpacePick.LaunchStation) station = "RIGHT-CLICK THE MAP FOR THE CROSSING · ESC CANCELS";

            FrontOfferView offer = selected.Launch;
            offer.Cost = SpaceProgression.Cost(launchKind, bus, v.CostScale);
            offer.BuildSeconds = (int)SpaceProgression.BuildSeconds(launchKind, bus);
            int chip = queued ? ChipAp(row) : 0;
            bool canQueue = !waiting && draft && string.IsNullOrEmpty(offer.Refusal);
            bool go = canQueue && v.PadsUp > 0 && v.Row.Budget >= offer.Cost;
            string decision = selected.Up ? "IN ORBIT" : queued ? row.Building ? "T−" + FrontKit.Clock(row.BuildLeft) : "WAIT" : waiting ? "SYNC" : go ? "GO" : "HOLD";
            string receipt = queued ? row.Name + " · " + QueueStatus(row)
                : selected.Up ? "IN ORBIT · SELECT IT UNDER FLEET"
                : !canQueue ? offer.Refusal ?? "WAITING FOR HOST"
                : Mathf.RoundToInt(offer.Cost) + " FRONT FUNDS · " + FrontKit.Clock(offer.BuildSeconds) + " BUILD · LIVE PAD REQUIRED";
            float swath = GeoSpace.Footprint(launchKind, bus) * v.TheatreKm * 2f;
            string payload = PayloadRole[kind] + " · " + GeoOrbit.AltitudeKm(launchKind) + " KM" + (v.TheatreKm > 0f ? " · " + Mathf.RoundToInt(swath) + " KM SWATH" : "")
                + " · " + Mathf.RoundToInt(GeoOrbit.DeltaVCapacity(bus)) + " M/S";
            launchRow.Set(selected.Callsign + " · " + BusNames[(int)bus], payload + "\n" + station + "\n" + receipt, decision,
                selected.Up || go ? AvState.Ready : queued || canQueue ? AvState.Caution : AvState.Inert);

            crossingButtons.Controls[0].Interactable = draft && (armed == SpacePick.LaunchStation || at.HasValue);
            crossingButtons.Controls[1].Latched = armed == SpacePick.LaunchStation;
            OpsKit.Enable(crossingButtons.Controls[1], armed == SpacePick.LaunchStation || draft);
            AvControl q = queue.Controls[0];
            OpsKit.Label(q, chip > 0 ? "CHIP IN · " + Pays(chip) : selected.Up ? "PAYLOAD IN SERVICE" : queued ? QueueStatus(row) : "QUEUE " + selected.Callsign + " · " + BusNames[(int)launchBus]);
            OpsKit.Enable(q, chip > 0 ? v.Allocation >= chip : canQueue);
            q.Help = chip > 0 ? "Donate pilot allocation to the insertion order." : canQueue ? "Submit the selected manifest for host approval. The programme uses front funds, then builds at a live pad." : receipt;
        }

        private void PaintPads(FrontRoomView v)
        {
            FrontOfferView pad = OfferOf(v, ProgrammeId.UplinkSite);
            bool held = v.Airbases.Exists(a => a.Side == AirbaseSide.Own);
            padWhy = !string.IsNullOrEmpty(pad.Refusal) ? pad.Refusal : held ? "" : FrontWords.Refusal(FrontOutcome.NoSite, Front.Space);
            bool picking = armed == SpacePick.Pad;
            padsHead.SetCaption(v.PadsUp + " / " + FrontRules.PadCap + " LIVE");
            string text = picking ? "RIGHT-CLICK NEAR A HELD AIRBASE · ESC CANCELS"
                : padMiss ? "OUTSIDE THE RING · PICK NEAR A HELD AIRBASE"
                : padWhy.Length > 0 ? padWhy : Mathf.RoundToInt(pad.Cost) + " FRONT FUNDS · " + FrontKit.Clock(pad.BuildSeconds) + " BUILD · " + FrontRules.BirdsPerPad + " BIRDS PER PAD";
            padRow.Set("NEW PAD", text, "", picking || padMiss ? AvState.Caution : padWhy.Length > 0 ? AvState.Inert : AvState.Info);
            buildPad.Latched = picking;
            OpsKit.Enable(buildPad, picking || padWhy.Length == 0);

            for (int i = 0; i < padRows.Length; i++)
            {
                PadView current = Pad(v, i);
                bool hasQueue = current.Building && QueueRow(v, current.Row, out FrontQueueView q);
                string state = current.Up ? "LINK UP" : current.Lost ? "OFFLINE" : "NO PAD";
                string note = current.Up ? current.Links : current.Lost ? "REBUILD AT THE SAME SITE" : "BUILD A PAD TO ADD CAPACITY";
                AvState tone = current.Up ? AvState.Ready : current.Lost ? AvState.Danger : AvState.Inert;
                int chip = 0;
                if (hasQueue)
                {
                    QueueRow(v, current.Row, out q);
                    state = QueueStatus(q);
                    note = Mathf.RoundToInt(q.Cost) + " FRONT FUNDS · " + FrontKit.Clock(q.BuildTotal) + " BUILD";
                    tone = AvState.Caution;
                    chip = ChipAp(q);
                }
                padRows[i].Set(current.Name + (string.IsNullOrEmpty(current.Place) ? "" : " · " + current.Place), note, state, tone);
                AvControl action = padActions[i];
                Show(action, current.Lost || chip > 0);
                OpsKit.Label(action, current.Lost ? "REBUILD" : "CHIP IN · " + Pays(chip));
                OpsKit.Enable(action, current.Lost ? current.U >= 0f && padWhy.Length == 0 : chip > 0 && v.Allocation >= chip);
                action.Help = current.Lost ? "Queue this pad at its previous position." : "Donate pilot allocation to the pad programme.";
            }
        }

        private void PaintOrders(FrontRoomView v)
        {
            bool waiting = FrontViews.IsWaiting(v.Row);
            float left = v.Row.DirectiveLockUntil - v.Now;
            bool locked = !waiting && left > 0f, mine = SameName(v.Row.DirectiveBy, v.Callsign);
            ordersHead.SetCaption(waiting ? "AWAITING HOST" : locked ? LockWord(mine, v.Row.DirectiveBy, left) : FrontRules.Name(v.Row.Directive) + " ACTIVE");
            for (int i = 0; i < directives.Controls.Length; i++)
            {
                directives.Controls[i].Latched = !waiting && v.Row.Directive == Postures[i];
                OpsKit.Enable(directives.Controls[i], !waiting && (!locked || mine));
            }
        }

        private void PaintHostiles(FrontRoomView v)
        {
            hostileHead.SetCaption(v.Hostile.Count == 0 ? "NONE" : v.Hostile.Count + " COARSE");
            for (int i = 0; i < hostileRows.Length; i++)
            {
                bool shown = i < v.Hostile.Count;
                hostileRows[i].SetShown(shown);
                if (!shown) continue;
                HostileBirdView track = v.Hostile[i];
                hostileRows[i].Set(TrackWord(track) + (track.Id == desk.Hostile ? "  ◆" : ""), "COARSE TRACK", "", AvState.Danger);
                hostileRows[i].Armed = track.Id == desk.Hostile;
            }
            bool hasTarget = TryHostile(v, desk.Hostile, out HostileBirdView target);
            bool queued = InterceptQueue(v, desk.Hostile, out int queuedTarget, out FrontQueueView q);
            int chip = queued ? ChipAp(q) : 0;
            bool outgoing = v.OutgoingTrackId > 0;
            bool engage = !queued && !outgoing && hasTarget && string.IsNullOrEmpty(v.Asat.Refusal);
            if (!engage || confirmTrackId != desk.Hostile) confirmTrackId = 0;
            bool confirming = confirmTrackId > 0;
            string state = outgoing ? Outgoing(v)
                : queued ? "T" + queuedTarget + " · " + QueueStatus(q)
                : engage ? TrackWord(target) + " · " + Mathf.RoundToInt(v.Asat.Cost) + " FUNDS · " + FrontKit.Clock(v.Asat.BuildSeconds) + " PREP"
                : hasTarget ? v.Asat.Refusal : v.Hostile.Count == 0 ? "NO HOSTILE TRACKS" : "SELECT A TRACK TO REVIEW AN INTERCEPT";
            interceptRow.Set("INTERCEPT", state, "", outgoing || queued ? AvState.Caution : confirming ? AvState.Danger : AvState.Info);
            OpsKit.Label(intercept, queued && chip > 0 ? "CHIP IN · " + Pays(chip) : confirming ? "CONFIRM · T" + desk.Hostile : "PREVIEW INTERCEPT");
            intercept.SetStyle(confirming ? AvButtonStyle.Danger : AvButtonStyle.Default);
            Show(intercept, hasTarget || chip > 0);
            OpsKit.Enable(intercept, engage || chip > 0 && v.Allocation >= chip);
        }
    }
}
