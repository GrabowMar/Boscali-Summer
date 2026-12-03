using System;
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
}
