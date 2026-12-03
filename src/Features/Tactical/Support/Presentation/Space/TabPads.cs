using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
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
}
