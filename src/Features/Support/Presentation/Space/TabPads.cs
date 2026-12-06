using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space;

// S1 (no live pad): price row, [AUTO PAD] [PICK PAD] with the miss reason; while building a gauge, ETA and [CHIP IN].
internal sealed class TabPad
{
    internal const string PickHint = "RIGHT-CLICK WITHIN 8 KM OF A HELD AIRBASE, 10 KM FROM YOUR PADS · ESC CANCELS";

    private readonly SpacePage s;
    private readonly AvSection head;
    private readonly AvRow info;
    private readonly AvButtons place, chip;
    private readonly AvGauge gauge;
    private ushort row;

    public TabPad(AvFlow p, SpacePage s)
    {
        this.s = s;
        head = p.Section(AvIcon.Building, "LAUNCH COMPLEX");
        info = p.Add(new AvRow(p.Content));
        place = p.Buttons(OpsKit.Spec("AUTO SITE", Auto, AvButtonStyle.Primary), OpsKit.Spec("PICK SITE", () => s.Arm(SpacePick.Pad, "LAUNCH PAD SITE", "RIGHT-CLICK: PAD SITE · ESC CANCELS")));
        foreach (AvControl button in place.Controls) button.Accent = SpacePage.SelectionInk;
        place.Controls[0].Help = "Let the host place the pad behind a held airbase.";
        place.Controls[1].Help = "Right-click the map within 8 km of a held airbase and 10 km from your pads. Press again or Esc to cancel.";
        gauge = p.Add(new AvGauge(p.Content, "BUILD"));
        chip = p.Buttons(OpsKit.Spec("CHIP IN", () => FrontPanels.Donate(s.Fronts, Front.Space, s.View, row)));
        chip.Controls[0].Help = "Donate pilot allocation to the pad programme.";
    }

    private void Auto()
    {
        s.Touch();
        s.EndPicks();
        s.PadMiss = "";
        s.Fronts.Queue(Front.Space, ProgrammeId.UplinkSite, 0);
    }

    /// <summary>Client-side placement check for a picked spot; "" when it looks legal (the host checks again).</summary>
    internal string Miss(float u, float v, float x, float z, out string near)
    {
        near = "";
        MapFrame frame = FrontController.Frame();
        float best = float.MaxValue;
        foreach (MapAirbaseView a in s.View.Airbases)
        {
            if (a.Side != AirbaseSide.Own) continue;
            float dx = (u - a.U) * frame.W, dz = (v - a.V) * frame.H, d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < best) { best = d; near = a.Name; }
        }
        int close = -1;
        if (s.Ops != null)
            foreach (OpsSiteRow site in s.Ops.Sites)
            {
                float dx = site.X - x, dz = site.Z - z;
                if (FrontViews.PadUp(site.State) && dx * dx + dz * dz < SpaceProgression.PadSpacingMetres * SpaceProgression.PadSpacingMetres) { close = site.Slot; break; }
            }
        float outside = near.Length == 0 ? 0f : Math.Max(0f, best - FrontRules.PadPickMetres) / 1000f;
        return SpaceTabText.PadMiss(near, outside, close);
    }

    public void Paint(FrontRoomView v)
    {
        bool on = s.Linked && v.Slots.LivePads == 0;
        head.SetShown(on); info.SetShown(on);
        if (!on) { place.SetShown(false); gauge.SetShown(false); chip.SetShown(false); return; }
        SpaceFleet f = v.Slots;
        int b = f.FirstPad(PadState.Building);
        bool building = b >= 0, queued = building && s.QueueOf(ProgrammeId.UplinkSite, b, out _);
        place.SetShown(!building);
        gauge.SetShown(building);
        if (building)
        {
            s.QueueOf(ProgrammeId.UplinkSite, b, out FrontQueueView q);
            row = q.Row;
            int ap = queued ? FrontPanels.ChipAp(q) : 0;
            head.SetCaption(SpaceProgression.PadName(b) + " BUILDING");
            info.Set(SpaceProgression.PadName(b) + (f.Pad(b).Placed ? " · REBUILD" : ""), queued ? (q.Building ? "READY IN " + FrontRules.Clock(q.BuildLeft) : "FUNDING · BUILD " + FrontRules.Clock(q.BuildTotal) + " AFTER") : "BUILDING", "", AvState.Caution);
            gauge.Set(queued ? q.Progress : 0f, queued ? (q.Building ? FrontRules.Clock(q.BuildLeft) : (int)(q.Progress * 100f) + " %") : "…", q.Building ? AvState.Ready : AvState.Info);
            chip.SetShown(ap > 0);
            OpsKit.Label(chip.Controls[0], "CHIP IN · " + FrontPanels.Pays(ap));
            OpsKit.Enable(chip.Controls[0], ap > 0 && v.Allocation >= ap);
            return;
        }
        chip.SetShown(false);
        int next = f.NextPadSlot();
        FrontOfferView offer = FrontPanels.OfferOf(v, ProgrammeId.UplinkSite);
        string refusal = next < 0 ? (SpaceProgression.RebuildPad(f) >= 0 ? SpaceTabText.RebuildFirst(f) : "PADS AT MAX") : offer.Refusal ?? "";
        head.SetCaption(next >= 0 ? SpaceProgression.PadName(next) : "");
        string price = next < 0 ? "" : Mathf.RoundToInt(f.PadPrice(next, v.CostScale)) + " · " + FrontRules.Clock(SpaceProgression.PadSeconds(next));
        // A refused spot re-arms the pick: show why until the next pick, Esc, AUTO PAD or leaving the tab.
        string sub = s.PadMiss.Length > 0 ? s.PadMiss : s.PickingPad ? PickHint : refusal.Length > 0 ? refusal :
            SpaceProgression.PadFacilities(next) + " · " + f.SatsPerPad + " SATELLITE SLOTS";
        info.Set(next >= 0 ? SpaceProgression.PadName(next) + " · " + price : "NO PAD SLOT", sub, "",
            s.PadMiss.Length > 0 ? AvState.Danger : s.PickingPad ? AvState.Caution : refusal.Length > 0 ? AvState.Inert : AvState.Info);
        OpsKit.Enable(place.Controls[0], refusal.Length == 0);
        OpsKit.Enable(place.Controls[1], refusal.Length == 0 || s.PickingPad);
        place.Controls[1].Latched = s.PickingPad;
    }
}

// PADS list (once a pad is live): health, phase, load, AUTO-REBUILD, [REBUILD] with cooling or [CHIP IN], and [BUILD PAD-n · price].
internal sealed class TabPads
{
    private const float PadHitMetres = 6000f;

    private readonly SpacePage s;
    private readonly AvSection head;
    private readonly SpaceContactRow[] rows = new SpaceContactRow[SpaceProgression.MaxPads];
    private readonly AvButtons[] acts = new AvButtons[SpaceProgression.MaxPads];
    private readonly ushort[] rowIds = new ushort[SpaceProgression.MaxPads];
    private readonly AvRow buildRow;
    private readonly AvButtons build;

    public TabPads(AvFlow p, SpacePage s)
    {
        this.s = s;
        head = p.Section(AvIcon.Building, "LAUNCH COMPLEXES");
        for (int i = 0; i < rows.Length; i++)
        {
            int pad = i;
            rows[i] = p.Add(new SpaceContactRow(p.Content, AvIcon.Antenna, () => s.SelectPad(pad)));
            rows[i].Help = "Select this pad: the map highlights it and its links.";
            acts[i] = p.Buttons(
                OpsKit.Spec("UPGRADE", () => UpgradePress(pad), AvButtonStyle.Primary),
                OpsKit.Spec("LAUNCH", () => s.OpenLaunchFromPad(pad)),
                OpsKit.Spec("AUTO", () => AutoRebuild(pad)),
                OpsKit.Spec("REBUILD", () => Press(pad)));
            acts[i].Controls[0].Accent = SpacePage.SelectionInk;
            acts[i].Controls[0].Help = "Upgrade this pad in-place to unlock more links, Heavy/Kinetic launches, and a 2nd bay.";
            acts[i].Controls[1].Help = "Open 2 · LAUNCH with this pad pre-selected.";
            acts[i].Controls[2].Help = "AUTO-REBUILD: queue the rebuild automatically when destroyed.";
        }
        buildRow = p.Add(new AvRow(p.Content));
        build = p.Buttons(
            OpsKit.Spec("AUTO SITE", AutoNext, AvButtonStyle.Primary, AvIcon.Building),
            OpsKit.Spec("PICK SITE", () => s.Arm(SpacePick.Pad, "LAUNCH PAD SITE", "RIGHT-CLICK: PAD SITE · ESC CANCELS"), AvButtonStyle.Default, AvIcon.MapPin));
        build.Controls[0].Accent = SpacePage.SelectionInk;
        build.Controls[0].Help = "Automatically place the next launch complex behind a held airbase.";
        build.Controls[1].Help = "Right-click the map within 8 km of a held airbase and 10 km from your pads. Press again or Esc to cancel.";
    }

    private void AutoNext()
    {
        s.Touch();
        s.EndPicks();
        s.PadMiss = "";
        s.Fronts.Queue(Front.Space, ProgrammeId.UplinkSite, 0);
    }

    private void UpgradePress(int pad)
    {
        if (!s.Linked) return;
        s.Touch();
        FleetPad fp = s.F.Pad(pad);
        if (fp.Upgrading)
        {
            if (rowIds[pad] > 0) FrontPanels.Donate(s.Fronts, Front.Space, s.View, rowIds[pad]);
            return;
        }
        s.UpgradePad(pad);
    }

    private void AutoRebuild(int pad)
    {
        s.Touch();
        if (s.Linked && s.F.State(pad) != PadState.None) s.Fronts.SetAutoRebuild(pad, !s.F.Pad(pad).AutoRebuild);
    }

    private void Press(int pad)
    {
        if (!s.Linked) return;
        if (s.F.State(pad) == PadState.Building) { FrontPanels.Donate(s.Fronts, Front.Space, s.View, rowIds[pad]); return; }
        s.Rebuild(pad);
    }

    internal RectTransform RectOf(int pad) => pad >= 0 && pad < rows.Length && rows[pad].Shown ? rows[pad].Rect : null;

    /// <summary>The own live pad with room nearest to (u, v) within 6 km, else -1 (RE-HOME map pick).</summary>
    internal int PadAt(float u, float v)
    {
        if (!s.Linked) return -1;
        MapFrame frame = FrontController.Frame();
        float x = frame.X(u), z = frame.Z(v), best = PadHitMetres * PadHitMetres;
        int hit = -1;
        foreach (OpsSiteRow site in s.Ops.Sites)
        {
            if (site.Slot >= SpaceProgression.MaxPads || s.F.Room(site.Slot) == 0) continue;
            float dx = site.X - x, dz = site.Z - z, d = dx * dx + dz * dz;
            if (d < best) { best = d; hit = site.Slot; }
        }
        return hit;
    }

    public void Paint(FrontRoomView v)
    {
        SpaceFleet f = v.Slots;
        float now = v.Now;
        bool on = s.Linked && f.LivePads + (f.FirstPad(PadState.Down) >= 0 ? 1 : 0) > 0;
        head.SetShown(on);
        if (on) head.SetCaption(f.LivePads + "/" + f.PadCap + " LIVE · " + f.Occupied + "/" + f.Capacity + " SATS");
        for (int p = 0; p < rows.Length; p++)
        {
            PadState st = on ? f.State(p) : PadState.None;
            bool shown = st != PadState.None;
            rows[p].SetShown(shown);
            acts[p].SetShown(shown);
            if (!shown) continue;
            FleetPad pad = f.Pad(p);
            int tier = Mathf.Clamp(f.PadTier(p), 1, SpaceProgression.MaxPadTier);
            string place = Place(v, p);
            bool queued = s.QueueOf(ProgrammeId.UplinkSite, p, out FrontQueueView q) && (st == PadState.Building || pad.Upgrading);
            string detail = SpaceProgression.TierFacilities(tier) + " · " + SpaceTabText.PadText(f, p, now);
            if (queued)
                detail += q.Building ? (pad.Upgrading ? " · UPGRADING T" + (tier + 1) + " IN " : " · READY IN ") + FrontRules.Clock(q.BuildLeft)
                    : (pad.Upgrading ? " · UPGRADE FUNDED " : " · FUNDED ") + Mathf.RoundToInt(q.Progress * 100f) + "%";
            else if (st == PadState.Live && tier < SpaceProgression.MaxPadTier)
                detail += " · " + SpaceProgression.NextTierUnlocks(tier);

            AvState tone = st == PadState.Live ? AvState.Ready : st == PadState.Damaged || st == PadState.Building ? AvState.Caution : AvState.Danger;
            string badge = pad.Upgrading ? "T" + tier + "→T" + (tier + 1)
                : st == PadState.Live ? SpaceProgression.TierName(tier)
                : st.ToString().ToUpperInvariant();
            rows[p].Set(SpaceProgression.PadName(p) + (place.Length > 0 ? " · " + place : ""), detail, badge, tone, s.Desk.Pad == p);

            AvControl upg = acts[p].Controls[0], launch = acts[p].Controls[1], auto = acts[p].Controls[2], act = acts[p].Controls[3];
            int ap = queued ? FrontPanels.ChipAp(q) : 0;
            rowIds[p] = queued ? q.Row : (ushort)0;

            bool showUpg = f.Live(p) && (pad.Upgrading || tier < SpaceProgression.MaxPadTier);
            upg.gameObject.SetActive(showUpg);
            if (showUpg)
            {
                if (pad.Upgrading)
                {
                    OpsKit.Label(upg, ap > 0 ? "CHIP " + ap : "UPGRADING…");
                    OpsKit.Enable(upg, ap > 0 && v.Allocation >= ap);
                    upg.Help = ap > 0 ? "Donate pilot allocation to speed up the tier upgrade." : "Upgrade is funded and under construction.";
                }
                else
                {
                    int nextTier = tier + 1;
                    int price = Mathf.RoundToInt(SpaceProgression.PadUpgradePrice(nextTier, v.CostScale));
                    OpsKit.Label(upg, "UPGRADE T" + nextTier + " · " + price);
                    OpsKit.Enable(upg, f.CanUpgradePad(p) && !FrontViews.IsWaiting(v.Row));
                    upg.Help = SpaceProgression.NextTierUnlocks(tier);
                }
            }

            launch.gameObject.SetActive(f.Live(p));
            OpsKit.Label(launch, "LAUNCH ->");
            OpsKit.Enable(launch, f.Live(p) && !f.Captured(p));

            auto.Latched = pad.AutoRebuild;
            OpsKit.Label(auto, pad.AutoRebuild ? "AUTO ON" : "AUTO OFF");
            string rebuild = SpaceTabText.RebuildText(f, p, now, v.CostScale);
            bool showAct = st != PadState.Live && (rebuild.Length > 0 || (st == PadState.Building && ap > 0));
            act.gameObject.SetActive(showAct);
            if (showAct)
            {
                OpsKit.Label(act, ap > 0 ? "CHIP " + ap : rebuild);
                OpsKit.Enable(act, ap > 0 ? v.Allocation >= ap : rebuild.StartsWith("REBUILD", System.StringComparison.Ordinal));
                act.Help = ap > 0 ? "Donate pilot allocation to the pad build." : "Rebuild at the old spot: half price, 75 s, allowed 30 s after the loss.";
            }
        }

        int next = on ? f.NextPadSlot() : -1;
        bool more = next >= 0 && f.LivePads > 0 && f.FirstPad(PadState.Building) < 0;
        buildRow.SetShown(more && (s.PickingPad || s.PadMiss.Length > 0));
        build.SetShown(more);
        if (!more) return;
        buildRow.Set(SpaceProgression.PadName(next), s.PadMiss.Length > 0 ? s.PadMiss : TabPad.PickHint, "", s.PadMiss.Length > 0 ? AvState.Danger : AvState.Caution);
        int padPrice = Mathf.RoundToInt(f.PadPrice(next, v.CostScale));
        OpsKit.Label(build.Controls[0], "AUTO " + SpaceProgression.PadName(next) + " · " + padPrice);
        build.Controls[0].Help = SpaceProgression.TierFacilities(1);
        OpsKit.Label(build.Controls[1], "PICK " + SpaceProgression.PadName(next) + " · " + padPrice);
        build.Controls[1].Latched = s.PickingPad;
    }

    private static string Place(FrontRoomView v, int pad)
    {
        if (v.Ops == null) return "";
        foreach (OpsSiteRow site in v.Ops.Sites)
        {
            if (site.Slot != pad || site.State == SiteState.Building) continue;
            MapFrame frame = FrontController.Frame();
            float u = frame.U(site.X), w = frame.V(site.Z), best = float.MaxValue;
            string name = "";
            foreach (MapAirbaseView a in v.Airbases)
            {
                float d = GeoBird.Distance(u, w, a.U, a.V);
                if (d < best) { best = d; name = a.Name; }
            }
            return name.Length > 0 ? name : "GRID " + OpsKit.Grid(site.X, site.Z);
        }
        return "";
    }
}

// Step 2: Launch configuration & pad-bay ASAT intercepts, plus unified Space queue.
internal sealed class TabWizard
{
    private static readonly string[] DriveNames = { "LIGHT", "STANDARD", "HEAVY" }, PayloadNames = { "RADAR", "OPTICAL", "KINETIC" };
    private static readonly string[] PadNames = { "AUTO", "PAD-1", "PAD-2", "PAD-3" };
    private static readonly string[] Roles = { "RECON PASS · OVERWATCH · NEXT PASS", "SAT CAMERA (DAY) · VIEW · NEXT PASS", "STARFALL · ORBITAL ROD" };

    private readonly SpacePage s;
    private readonly AvSection head, asatHead, queueHead;
    private readonly AvButtons goPads, tierUpgrade, launch;
    private readonly AvRow noPadRow, driveRow, payloadRow, summary;
    private readonly AvSegmented mode, drive, payload, pad, station;
    private readonly AvRow asatEmpty;
    private readonly SpaceContactRow[] asatTargets = new SpaceContactRow[SpaceProgression.SlotCount];
    private readonly int[] asatIds = new int[SpaceProgression.SlotCount];
    private readonly AvRow[] rows = new AvRow[FrontWire.MaxQueue];
    private readonly AvControl[] chips = new AvControl[FrontWire.MaxQueue];
    private readonly ushort[] rowIds = new ushort[FrontWire.MaxQueue];
    private int driveIndex, payloadIndex, padChoice;
    private bool asatMode;
    private SatelliteBus Bus => SpaceTabText.Drives[driveIndex];
    private BirdKind Kind => SpaceTabText.Payloads[payloadIndex];

    public TabWizard(AvFlow p, SpacePage s)
    {
        this.s = s;
        noPadRow = p.Add(new AvRow(p.Content));
        goPads = p.Buttons(OpsKit.Spec("GO TO 1 · PADS ->", s.OpenPads, AvButtonStyle.Primary, AvIcon.Building));
        goPads.Controls[0].Accent = SpacePage.SelectionInk;

        head = p.Section(AvIcon.Rocket, "LAUNCH CONTROL");
        mode = p.Add(new AvSegmented(p.Content, "MISSION", new[] { "SATELLITE", "ASAT INTERCEPT" }, () => asatMode ? 1 : 0, i =>
        {
            s.Touch();
            asatMode = i == 1;
            if (asatMode) s.EndPicks();
            s.Refresh();
        }));
        mode.Options[0].Help = "Configure and launch an orbital satellite from a live pad bay.";
        mode.Options[1].Help = "Stage and launch a ground-based ASAT interceptor directly from a live pad bay.";

        drive = p.Add(new AvSegmented(p.Content, "DRIVE", DriveNames, () => driveIndex, i => { s.Touch(); driveIndex = i; s.Refresh(); }));
        drive.Options[0].Help = "LIGHT: +0, 600 m/s tank (3 dodges), moves ×1.4. RADAR or OPTICAL only.";
        drive.Options[1].Help = "STANDARD: +80, +20 s build, 1000 m/s (5 dodges).";
        drive.Options[2].Help = "HEAVY: +200, +45 s build, 1500 m/s (7 dodges), moves ×0.8. Requires Tier 2 Pad.";
        driveRow = p.Add(new AvRow(p.Content));
        payload = p.Add(new AvSegmented(p.Content, "PAYLOAD", PayloadNames, () => payloadIndex, i => { s.Touch(); payloadIndex = i; s.Refresh(); }));
        payloadRow = p.Add(new AvRow(p.Content));
        tierUpgrade = p.Buttons(OpsKit.Spec("UPGRADE A PAD TO TIER 2 IN 1 · PADS ->", s.OpenPads, AvButtonStyle.Primary, AvIcon.Building));
        tierUpgrade.Controls[0].Accent = SpacePage.SelectionInk;

        asatHead = p.Section(AvIcon.Crosshair, "SELECT HOSTILE ORBIT TRACK");
        asatEmpty = p.Add(new AvRow(p.Content));
        for (int i = 0; i < asatTargets.Length; i++)
        {
            int k = i;
            asatTargets[i] = p.Add(new SpaceContactRow(p.Content, AvIcon.Crosshair, () => s.SelectHostile(asatIds[k])));
            asatTargets[i].Help = "Select this tracked hostile satellite as the ground ASAT target.";
        }

        pad = p.Add(new AvSegmented(p.Content, "LAUNCH PAD", PadNames, () => padChoice, i => { s.Touch(); padChoice = i; s.Refresh(); }));
        pad.Options[0].Help = "AUTO: the live, undamaged pad with most room and highest tier.";
        station = p.Add(new AvSegmented(p.Content, "INSERTION", new[] { "AUTO", "PICK" }, () => s.Desk.HasStation || s.Armed == SpacePick.Station ? 1 : 0, PickStation));
        station.Options[1].Help = "Right-click the map where the ground track should cross the theatre. Esc cancels.";
        foreach (AvSegmented group in new[] { mode, drive, payload, pad, station })
            foreach (AvControl option in group.Options) option.Accent = SpacePage.SelectionInk;
        summary = p.Add(new AvRow(p.Content));
        launch = p.Buttons(OpsKit.Spec("QUEUE LAUNCH", Launch, AvButtonStyle.Primary, AvIcon.Rocket));
        launch.Controls[0].Accent = SpacePage.SelectionInk;

        queueHead = p.Section(AvIcon.Clock, "LAUNCH QUEUE");
        for (int i = 0; i < rows.Length; i++)
        {
            int k = i;
            rows[i] = p.Add(new AvRow(p.Content));
            chips[i] = rows[i].AddTrailing(OpsKit.Spec("CHIP IN", () => FrontPanels.Donate(s.Fronts, Front.Space, s.View, rowIds[k])));
            chips[i].Help = "Donate pilot allocation to this queue entry.";
        }
    }

    internal void OpenSatellite(int padChoiceOneBased)
    {
        asatMode = false;
        padChoice = Mathf.Clamp(padChoiceOneBased, 0, SpaceProgression.MaxPads);
    }

    internal void OpenAsat()
    {
        asatMode = true;
        s.EndPicks();
    }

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
        if (asatMode)
        {
            int track = s.Desk.Hostile;
            if (AsatRefusal(s.View, track).Length > 0) return;
            if (s.Fronts.QueueAsat(track, padChoice)) s.Refresh();
            return;
        }
        if (Refusal(s.View).Length > 0) return;
        if (s.Fronts.Queue(Front.Space, ProgrammeId.LaunchSatellite, GeoSpace.PackLaunch(Kind, Bus, padChoice), s.Desk.HasStation, s.Desk.StationU, s.Desk.StationV))
        {
            s.Desk.HasStation = false;
            s.Refresh();
        }
    }

    private string Refusal(FrontRoomView v)
    {
        if (FrontViews.IsWaiting(v.Row)) return "WAITING FOR THE HOST";
        string r = SpaceTabText.LaunchRefusal(v.Slots, Kind, Bus, padChoice, v.CostScale);
        if (r.Length > 0) return r;
        return QueueFull(v) ? FrontWords.Refusal(FrontOutcome.QueueFull, Front.Space) : "";
    }

    private static bool QueueFull(FrontRoomView v)
    {
        int normal = 0;
        foreach (FrontQueueRow q in v.Row.Queue) if (!q.Priority) normal++;
        return normal >= FrontRules.MaxQueue;
    }

    private static bool AsatQueued(FrontRoomView v, out int target, out FrontQueueView q)
    {
        for (int i = 0; i < v.Row.Queue.Count && i < v.Queue.Count; i++)
        {
            FrontQueueRow row = v.Row.Queue[i];
            if (row.Id != ProgrammeId.Asat) continue;
            target = row.TargetTrack; q = v.Queue[i];
            return true;
        }
        target = 0; q = default;
        return false;
    }

    private static string AsatRefusal(FrontRoomView v, int trackId)
    {
        if (FrontViews.IsWaiting(v.Row)) return "WAITING FOR THE HOST";
        if (trackId <= 0) return "SELECT A TRACKED HOSTILE SATELLITE";
        if (v.OutgoingTrackId > 0) return "ASAT ALREADY ACTIVE ON T" + v.OutgoingTrackId;
        if (AsatQueued(v, out int target, out _)) return "ASAT ALREADY QUEUED FOR T" + target;
        if (!string.IsNullOrEmpty(v.Asat.Refusal)) return v.Asat.Refusal;
        return QueueFull(v) ? FrontWords.Refusal(FrontOutcome.QueueFull, Front.Space) : "";
    }

    /// <summary>What the NEXT line plans with: the wizard draft plus the pad build and launch row ETAs.</summary>
    internal SpaceAsk Ask(FrontRoomView v) => SpacePage.AskFor(v, Kind, Bus, padChoice);

    public void Paint(FrontRoomView v)
    {
        SpaceFleet f = v.Slots;
        bool linked = s.Linked, pageVisible = linked && s.LaunchVisible;
        bool hasLivePad = pageVisible && f.LivePads > 0;
        bool needPadBanner = pageVisible && !hasLivePad;

        noPadRow.SetShown(needPadBanner);
        goPads.SetShown(needPadBanner);
        if (needPadBanner)
            noPadRow.Set("NO LIVE LAUNCH PAD", "BUILD PAD-1 IN 1 · PADS TO LAUNCH SATELLITES OR ASAT INTERCEPTORS", "HOLD", AvState.Caution);

        head.SetShown(hasLivePad);
        mode.SetShown(hasLivePad);
        pad.SetShown(hasLivePad);
        summary.SetShown(hasLivePad);
        launch.SetShown(hasLivePad);

        bool satView = hasLivePad && !asatMode;
        bool asatView = hasLivePad && asatMode;
        drive.SetShown(satView); driveRow.SetShown(satView);
        payload.SetShown(satView); payloadRow.SetShown(satView);
        station.SetShown(satView);

        s.Desk.HasDraft = satView && s.Desk.Active;
        s.Desk.DraftKind = Kind; s.Desk.DraftBus = Bus; s.Desk.DraftPad = padChoice - 1;
        if (!satView && s.Armed == SpacePick.Station) s.EndPicks();

        if (hasLivePad) head.SetCaption("SPACE FUNDS " + v.Row.Budget + " · +" + v.FundsRate + "/M");
        if (satView) PaintSatellite(v, f);
        else tierUpgrade.SetShown(false);

        if (asatView) PaintAsat(v, f);
        else
        {
            asatHead.SetShown(false);
            asatEmpty.SetShown(false);
            for (int i = 0; i < asatTargets.Length; i++) asatTargets[i].SetShown(false);
        }

        PaintRows(v, f, linked);
    }

    private void PaintSatellite(FrontRoomView v, SpaceFleet f)
    {
        mode.Refresh();
        DriveStats d = SpaceProgression.Drive(Bus);
        driveRow.Set(d.Name + " · TANK " + (int)d.Tank + " M/S · " + d.Dodges + " DODGES",
            "+" + (int)d.Cost + " FUNDS · +" + (int)d.BuildSeconds + " S BUILD · MOVES ×" + d.Move.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) +
            (d.Kinetic ? " · REQUIRES TIER 2 PAD" : " · RADAR OR OPTICAL"), "", AvState.Info);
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

        bool needsT2 = SpaceProgression.RequiresComplexTier2(Kind, Bus) && f.HighestLiveTier < 2;
        tierUpgrade.SetShown(needsT2);

        PaintPads(f, false);
        station.Refresh();

        MapFrame frame = FrontController.Frame();
        string where = s.Armed == SpacePick.Station ? "RIGHT-CLICK THE MAP · ESC CANCELS"
            : s.Desk.HasStation ? "GRID " + OpsKit.Grid(frame.X(s.Desk.StationU), frame.Z(s.Desk.StationV)) : "AUTO";
        string why2 = Refusal(v);
        float cost = SpaceProgression.Cost(Kind, Bus, v.CostScale);
        int serial = f.NextSerial(Kind);
        f.CanLaunch(Kind, Bus, padChoice, out int target);
        summary.Set(SpaceProgression.SatName(Kind, serial) + " · " + d.Name + " · " + (target >= 0 ? SpaceProgression.PadName(target) : PadNames[padChoice]),
            (why2.Length > 0 ? why2 : Mathf.RoundToInt(cost) + " FUNDS · " + FrontRules.Clock(SpaceProgression.ToOrbitSeconds(Kind, Bus)) + " TO ORBIT") + " · STATION " + where,
            why2.Length > 0 ? "HOLD" : "GO", why2.Length > 0 ? AvState.Caution : AvState.Ready);
        AvControl go = launch.Controls[0];
        go.SetStyle(AvButtonStyle.Primary);
        OpsKit.Label(go, "QUEUE LAUNCH · " + Mathf.RoundToInt(cost) + " FUNDS");
        OpsKit.Enable(go, why2.Length == 0);
        go.Help = why2.Length > 0 ? why2 : "Queue " + SpaceProgression.SatName(Kind, serial) + " on the SPACE front: front funds pay it, then it launches from its pad.";
    }

    private void PaintAsat(FrontRoomView v, SpaceFleet f)
    {
        mode.Refresh();
        OpsStateData ops = v.Ops;
        int n = 0, firstLive = 0;
        bool selectedStillTracked = false;
        for (int i = 0; ops != null && i < SpaceProgression.SlotCount; i++)
        {
            int id = ops.EnemyTrackIds[i];
            if (id <= 0) continue;
            bool live = (ops.EnemyLive & (1 << i)) != 0;
            if (firstLive == 0) firstLive = id;
            if (id == s.Desk.Hostile) selectedStillTracked = true;
            BirdKind kind = ops.Geo[OpsWire.SlotCount + i].Payload;
            asatIds[n] = id;
            asatTargets[n].SetShown(true);
            asatTargets[n].Set("T" + id + " · " + SpaceProgression.Payload(kind).Name,
                live ? "SECTOR " + OpsKit.Grid(FrontController.Frame().X(ops.Geo[OpsWire.SlotCount + i].ToU), FrontController.Frame().Z(ops.Geo[OpsWire.SlotCount + i].ToV)) : "DARK",
                live ? "TRACKED" : "DARK", live ? AvState.Danger : AvState.Inert, id == s.Desk.Hostile);
            n++;
        }
        for (int i = n; i < asatTargets.Length; i++) { asatTargets[i].SetShown(false); asatIds[i] = 0; }
        if (!selectedStillTracked && firstLive > 0) s.Desk.Hostile = firstLive;
        asatHead.SetShown(true);
        asatHead.SetCaption(n == 0 ? "NO TRACKS" : n + " TRACKED");
        asatEmpty.SetShown(n == 0);
        if (n == 0) asatEmpty.Set("NO HOSTILE ORBIT TRACKED", "LAUNCH A RADAR SATELLITE TO DETECT ENEMY ORBITS", "WAIT", AvState.Inert);

        PaintPads(f, true);

        int trackId = s.Desk.Hostile;
        string why = AsatRefusal(v, trackId);
        int padIdx = padChoice > 0 ? padChoice - 1 : f.FirstPad(PadState.Live);
        int tier = padIdx >= 0 ? Mathf.Max(1, f.PadTier(padIdx)) : 1;
        bool dmg = padIdx >= 0 && f.State(padIdx) == PadState.Damaged;
        int cd = Mathf.RoundToInt(SpaceProgression.AsatCountdownForTier(tier, dmg));
        float cost = v.Asat.Cost;
        summary.Set(trackId > 0 ? "ASAT INTERCEPT · T" + trackId : "NO TARGET SELECTED",
            why.Length > 0 ? why : Mathf.RoundToInt(cost) + " FUNDS · " + FrontRules.Clock(v.Asat.BuildSeconds) + " PREP · " + cd + "S COUNTDOWN FROM " + PadNames[padChoice],
            why.Length > 0 ? "HOLD" : "GO", why.Length > 0 ? AvState.Caution : AvState.Danger);
        AvControl go = launch.Controls[0];
        go.SetStyle(AvButtonStyle.Danger);
        OpsKit.Label(go, "QUEUE ASAT INTERCEPT · " + Mathf.RoundToInt(cost) + " FUNDS");
        OpsKit.Enable(go, why.Length == 0);
        go.Help = why.Length > 0 ? why : "Build and stage a ground ASAT interceptor in a live pad bay.";
    }

    private void PaintPads(SpaceFleet f, bool forAsat)
    {
        for (int p = 0; p < SpaceProgression.MaxPads; p++)
        {
            AvControl c = pad.Options[p + 1];
            PadState st = f.State(p);
            int tier = Mathf.Max(1, f.PadTier(p));
            string label;
            if (st == PadState.None) label = "PAD-" + (p + 1) + " —";
            else if (st == PadState.Down) label = "PAD-" + (p + 1) + " DOWN";
            else if (st == PadState.Building) label = "PAD-" + (p + 1) + " …";
            else if (forAsat) label = "PAD-" + (p + 1) + " T" + tier + " · " + Mathf.RoundToInt(SpaceProgression.AsatCountdownForTier(tier, st == PadState.Damaged)) + "S";
            else label = "PAD-" + (p + 1) + " " + f.Load(p) + "/" + f.PadSatsCap(p) + " T" + tier;
            OpsKit.Label(c, label);
            OpsKit.Enable(c, f.Live(p) || padChoice == p + 1);
            c.Help = SpaceTabText.PadText(f, p, s.Now);
        }
        if (padChoice > 0 && !f.Live(padChoice - 1) && f.State(padChoice - 1) == PadState.None) padChoice = 0;
        pad.Refresh();
    }

    private void PaintRows(FrontRoomView v, SpaceFleet f, bool linked)
    {
        int n = 0;
        for (int i = 0; linked && i < v.Row.Queue.Count && i < v.Queue.Count && n < rows.Length; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            FrontQueueView qv = v.Queue[i];
            string title, home = "SPACE", state;
            bool warn = false;
            if (q.Id == ProgrammeId.LaunchSatellite)
            {
                bool known = q.Slot >= 0 && q.Slot < SpaceProgression.SlotCount && f.Sat(q.Slot).Phase != SatPhase.None;
                title = known ? SpaceTabText.Name(f, q.Slot) : qv.Name;
                home = known ? SpaceProgression.PadName(SpaceFleet.Home(q.Slot)) : "PAD ?";
                bool padDown = known && !f.Live(SpaceFleet.Home(q.Slot));
                warn = padDown;
                state = q.Waiting || padDown ? "WAITING · " + home + (padDown ? " DOWN" : "") : qv.Building ? "BUILDING · " + FrontRules.Clock(qv.BuildLeft) : "FUNDED " + Mathf.RoundToInt(qv.Progress * 100f) + " %";
            }
            else
            {
                title = qv.Name;
                home = q.Id == ProgrammeId.UplinkSite && q.Slot >= 0 ? SpaceProgression.PadName(q.Slot) : q.Id == ProgrammeId.Asat ? "ASAT BAY" : "OPS";
                state = q.Waiting ? "WAITING FOR BAY" : qv.Building ? "BUILDING · " + FrontRules.Clock(qv.BuildLeft) : "FUNDED " + Mathf.RoundToInt(qv.Progress * 100f) + " %";
            }
            int ap = FrontPanels.ChipAp(qv);
            rowIds[n] = qv.Row;
            rows[n].SetShown(true);
            rows[n].Set(title + " · " + home, state + " · " + Mathf.RoundToInt(qv.Cost) + " FUNDS", "", warn ? AvState.Caution : AvState.Info);
            chips[n].gameObject.SetActive(ap > 0);
            OpsKit.Label(chips[n], "CHIP " + ap);
            OpsKit.Enable(chips[n], ap > 0 && v.Allocation >= ap);
            n++;
        }
        for (int i = n; i < rows.Length; i++) rows[i].SetShown(false);
        queueHead.SetShown(n > 0);
        if (n > 0) queueHead.SetCaption(n + " QUEUED");
    }
}
