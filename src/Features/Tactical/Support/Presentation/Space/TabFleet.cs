using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // S4 FLEET: one card per satellite (orbit or launching), grouped by home pad, dark ones last. Collapsed: chip + name row.
    // Expanded (the selected slot): payload actions, [NEXT PASS][AIM] with their lock, [MOVE][DODGE][RE-HOME][DEORBIT], AUTO-EVADE, NEXT PASS, [VIEW].
    internal sealed class TabFleet
    {
        private sealed class Card
        {
            public AvCard Box;
            public AvChip Chip;
            public AvRow Head;
            public AvGauge FuelGauge, PayGauge;
            public AvNote Ephemeris, ActLock, VerbLock;
            public AvButtons Acts, QuickTask, Verbs, Toggles;
            public int Slot = -1;
            public readonly SupportActionId[] Perks = new SupportActionId[2];
            public SupportActionId QuickPerk;
            public bool QuickReady;
        }

        private const int MaxPerks = 2;
        private readonly SpacePage s;
        private readonly AvSection head;
        private readonly Card[] cards = new Card[SpaceProgression.SlotCount];
        private readonly List<int> order = new List<int>(SpaceProgression.SlotCount);

        public TabFleet(AvFlow p, SpacePage s)
        {
            this.s = s;
            head = p.Section(AvIcon.Satellite, "CONSTELLATION");
            for (int i = 0; i < cards.Length; i++) cards[i] = Build(p);
        }

        private Card Build(AvFlow p)
        {
            var c = new Card();
            c.Box = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, null, true, "raised"));
            AvFlow f = c.Box.Flow;
            c.Chip = f.Add(new AvChip(f.Content));
            c.Head = f.Add(new AvRow(f.Content, () => { if (c.Slot >= 0) s.ToggleSlot(c.Slot); }));
            c.Head.Help = "Select this satellite: the map shows its track, footprint, aim and link to its home pad.";
            c.FuelGauge = new AvGauge(f.Content, "STATION FUEL");
            c.PayGauge = new AvGauge(f.Content, "PAYLOAD / BUS");
            f.Row(c.FuelGauge, c.PayGauge);
            c.Ephemeris = f.Add(new AvNote(f.Content, AvTextRole.Micro, true));
            c.Acts = f.Buttons(OpsKit.Spec("ACTION", () => Perk(c, 0), AvButtonStyle.Primary), OpsKit.Spec("ACTION", () => Perk(c, 1), AvButtonStyle.Primary),
                OpsKit.Spec("NEXT PASS", () => NextPass(c)), OpsKit.Spec("AIM", () => s.Aim(c.Slot)));
            c.Acts.Controls[2].Help = "Collect automatically at the next pass peak over this satellite's aim (costs its recharge).";
            c.Acts.Controls[3].Help = "Arm one right-click on the map: it sets this satellite's aim. Press again or Esc to cancel.";
            c.QuickTask = f.Buttons(OpsKit.Spec("TASK @ AIM", () => TaskAtAim(c), AvButtonStyle.Primary));
            c.QuickTask.Controls[0].Help = "Execute the ready payload action immediately at this satellite's set map aim.";
            c.ActLock = f.Add(new AvNote(f.Content));
            c.Verbs = f.Buttons(OpsKit.Spec("MOVE", () => Move(c)), OpsKit.Spec("DODGE", () => s.Dodge(c.Slot)),
                OpsKit.Spec("RE-HOME", () => s.Rehome(c.Slot)), OpsKit.Spec("DEORBIT", () => Deorbit(c), AvButtonStyle.Danger));
            c.Verbs.Controls[0].Help = "Right-click the map for a new ground-track crossing, check the fuel cost, then CONFIRM.";
            c.Verbs.Controls[1].Help = "Shift the pass ±24 s for a flat 200 m/s: the only ASAT defence. Press twice.";
            c.Verbs.Controls[2].Help = "Move the satellite's home to a live pad with room: 30 s handover, free.";
            c.Verbs.Controls[3].Help = "Burn up in 10 s and free the place. Press twice. Locked while dark or an enemy ASAT is up.";
            c.VerbLock = f.Add(new AvNote(f.Content));
            c.Toggles = f.Buttons(OpsKit.Spec("AUTO-EVADE", () => Evade(c)), OpsKit.Spec("VIEW", () => View(c)));
            c.Toggles.Controls[0].Help = "The host dodges at T-20 s if nobody did (same fuel as DODGE).";
            c.Toggles.Controls[1].Help = "Open this satellite's DOWNLINK over the map.";
            return c;
        }

        internal RectTransform RectOf(int slot)
        {
            foreach (Card c in cards) if (c.Slot == slot && c.Box.Shown) return c.Box.Rect;
            return null;
        }

        // ---- verbs ----

        private void Perk(Card c, int i)
        {
            if (c.Slot < 0 || i >= MaxPerks) return;
            s.FirePerk(c.Perks[i]);
        }

        private void NextPass(Card c)
        {
            int slot = c.Slot;
            if (!s.Linked || slot < 0) return;
            s.Touch();
            if (s.Ops.Slots[slot].Pass.Status == OrbitCollection.Queued) { s.Fronts.CancelNextPass(slot); return; }
            if (!s.Desk.HasAim[slot]) return;
            s.Fronts.NextPass(slot, s.Desk.AimU[slot], s.Desk.AimV[slot]);
        }

        private void Move(Card c)
        {
            int slot = c.Slot;
            if (!s.Linked || slot < 0 || SpaceTabText.MoveLock(s.F, slot, s.Now).Length > 0) return;
            if (s.Desk.Slot != slot) s.SelectSlot(slot);
            if (s.Desk.HasMove && PlanMove(slot, out _) == GeoSpace.Refusal.None)
            {
                if (s.Fronts.Move(slot, s.Desk.MoveU, s.Desk.MoveV)) s.EndPicks();
                s.Refresh();
                return;
            }
            s.Arm(SpacePick.Move, "NEW TRACK CROSSING", s.MoveBanner());
        }

        private GeoSpace.Refusal PlanMove(int slot, out GeoBird after) =>
            GeoSpace.PlanBurn(s.F.Sat(slot).Geo, s.Now, s.Desk.MoveU, s.Desk.MoveV, out after);

        private void Deorbit(Card c)
        {
            int slot = c.Slot;
            s.Touch();
            if (!s.Linked || slot < 0 || SpaceTabText.DeorbitLock(s.F, slot, s.Now, AsatUp()).Length > 0) return;
            if (s.Confirm("DEORBIT" + slot)) s.Fronts.Deorbit(slot);
        }

        private void Evade(Card c)
        {
            int slot = c.Slot;
            s.Touch();
            if (!s.Linked || slot < 0) return;
            s.Fronts.SetAutoEvade(slot, !s.F.Sat(slot).AutoEvade);
        }

        private void View(Card c)
        {
            s.Touch();
            if (c.Slot >= 0 && s.Downlink != null) s.Downlink.Open(c.Slot);
        }

        // An ASAT counts from its launcher spawn to the conjunction: the host refuses DEORBIT while it is up.
        private bool AsatUp() => s.Ops != null && s.Ops.IncomingBird >= 0 && !s.Ops.IncomingClear;

        // ---- paint ----

        public void Paint(FrontRoomView v)
        {
            SpaceFleet f = v.Slots;
            float now = v.Now;
            order.Clear();
            int up = 0, dark = 0;
            for (int pass = 0; s.Linked && pass < 2; pass++)
                for (int i = 0; i < SpaceProgression.SlotCount; i++)
                {
                    SatPhase ph = f.Sat(i).Phase;
                    if (ph != SatPhase.Orbit && ph != SatPhase.Launching) continue;
                    bool isDark = f.Dark(i, now);
                    if (isDark != (pass == 1)) continue;
                    order.Add(i);
                    if (ph == SatPhase.Orbit) { up++; if (isDark) dark++; }
                }
            head.SetShown(order.Count > 0);
            head.SetCaption(up + " UP" + (dark > 0 ? " · " + dark + " DARK" : "") + " · " + SpaceProgression.CapacityText(f, now));
            for (int i = 0; i < cards.Length; i++)
            {
                Card c = cards[i];
                bool shown = i < order.Count;
                c.Box.SetShown(shown);
                c.Slot = shown ? order[i] : -1;
                if (shown) PaintCard(v, c);
            }
        }

        private static AvState Tone(SatChip chip) =>
            chip == SatChip.Ready ? AvState.Ready : chip == SatChip.Asat || chip == SatChip.Dark || chip == SatChip.DarkIn || chip == SatChip.Stranded ? AvState.Danger
            : chip == SatChip.Launching || chip == SatChip.Queued ? AvState.Info : AvState.Caution;

        private void PaintCard(FrontRoomView v, Card c)
        {
            SpaceFleet f = v.Slots;
            float now = v.Now;
            int slot = c.Slot;
            FleetSat sat = f.Sat(slot);
            bool asat = v.Ops.IncomingBird == slot && !v.Ops.IncomingClear;
            SatChip chip = SpaceTabText.Chip(f, slot, now, asat);
            c.Chip.Set(SpaceTabText.ChipText(f, slot, now, chip), Tone(chip));
            bool selected = s.Desk.Slot == slot, orbit = sat.Phase == SatPhase.Orbit;
            string aim = s.Desk.HasAim[slot] ? " · AIM SET" : "";
            string pass = v.Ops.Slots[slot].Pass.Status == OrbitCollection.Queued ? " · NEXT PASS BOOKED" : "";
            c.Head.Set(SpaceTabText.Name(f, slot) + " · " + SpaceProgression.Drive(sat.Bus).Name + (selected ? " [SEL]" : ""),
                SpaceProgression.PadName(SpaceFleet.Home(slot)) + (orbit ? " · FUEL " + Mathf.RoundToInt(sat.Fuel) + " %" : "") + aim + pass,
                orbit && !SpaceProgression.Payload(sat.Kind).Unlimited ? sat.Rounds + " RND" : "", Tone(chip));
            c.Head.Armed = selected;

            bool open = selected && orbit;
            c.FuelGauge.SetShown(open); c.PayGauge.SetShown(open); c.Ephemeris.SetShown(open);
            c.Acts.SetShown(open); c.ActLock.SetShown(open); c.Verbs.SetShown(open); c.VerbLock.SetShown(open); c.Toggles.SetShown(open);
            if (!open) { c.QuickTask.SetShown(false); return; }

            PayloadStats ps = SpaceProgression.Payload(sat.Kind);
            DriveStats ds = SpaceProgression.Drive(sat.Bus);
            float fuel01 = Mathf.Clamp01(sat.Fuel / 100f);
            float dvRem = sat.Geo.Orbital ? sat.Geo.DeltaV : ds.Tank * fuel01;
            c.FuelGauge.Set(fuel01, Mathf.RoundToInt(sat.Fuel) + "% · " + Mathf.RoundToInt(dvRem) + " M/S",
                sat.Fuel < 20f ? AvState.Danger : sat.Fuel < 45f ? AvState.Caution : AvState.Ready);
            float pay01 = !ps.Unlimited ? Mathf.Clamp01((float)sat.Rounds / System.Math.Max(1, ps.Rounds))
                : v.Ops.Slots[slot].RechargeEnd <= now ? 1f : Mathf.Clamp01(1f - (v.Ops.Slots[slot].RechargeEnd - now) / Mathf.Max(1f, ps.Recharge));
            string payText = !ps.Unlimited ? sat.Rounds + "/" + ps.Rounds + " RND"
                : v.Ops.Slots[slot].BusyUntil > now ? "BUSY " + FrontRules.Clock(v.Ops.Slots[slot].BusyUntil - now)
                : v.Ops.Slots[slot].RechargeEnd > now ? "CHG " + FrontRules.Clock(v.Ops.Slots[slot].RechargeEnd - now)
                : "READY";
            c.PayGauge.Set(pay01, payText, f.Dark(slot, now) ? AvState.Danger : pay01 >= 0.99f ? AvState.Ready : AvState.Caution);
            int footKm = Mathf.RoundToInt(GeoSpace.Footprint(sat.Kind, sat.Bus) * 90f);
            c.Ephemeris.Set("ORBIT " + Mathf.RoundToInt(sat.Geo.AltitudeKm) + " KM · FOOTPRINT ~" + footKm + " KM · " +
                (sat.AutoEvade ? "AUTO-EVADE ON" : "MANUAL EVADE"), AvState.Info);

            PaintActions(v, c, sat);
            PaintVerbs(v, c, sat, asat);
        }

        private void TaskAtAim(Card c)
        {
            if (!c.QuickReady || c.Slot < 0 || !s.Desk.HasAim[c.Slot]) return;
            s.FirePerkAtAim(c.QuickPerk, s.Desk.AimU[c.Slot], s.Desk.AimV[c.Slot]);
        }

        private void PaintActions(FrontRoomView v, Card c, in FleetSat sat)
        {
            int slot = c.Slot, n = 0;
            string lockText = SpaceTabText.ActionLock(v.Slots, slot, v.Now), perkWhy = "";
            FrontPerkView firstPerk = default;
            bool hasFirst = false, hasReadyPerk = false;
            FrontPerkView readyPerk = default;
            foreach (FrontPerkView p in v.Perks)
            {
                if (FrontViews.PerkBird(p.Id) != (int)sat.Kind || n >= MaxPerks) continue;
                if (!hasFirst) { firstPerk = p; hasFirst = true; }
                if (!hasReadyPerk && p.Reason.Length == 0) { readyPerk = p; hasReadyPerk = true; }
                AvControl b = c.Acts.Controls[n];
                c.Perks[n] = p.Id;
                b.gameObject.SetActive(true);
                OpsKit.Label(b, p.Name);
                OpsKit.Enable(b, lockText.Length == 0 && p.Reason.Length == 0);
                b.Help = p.Effect + " " + p.Price + " AP." + (p.Reason.Length > 0 ? " " + p.Reason : "");
                if (perkWhy.Length == 0 && p.Reason.Length > 0) perkWhy = p.Name + ": " + p.Reason;
                n++;
            }
            for (int i = n; i < MaxPerks; i++) c.Acts.Controls[i].gameObject.SetActive(false);

            bool hasAim = s.Desk.HasAim[slot] && hasFirst;
            c.QuickTask.SetShown(hasAim);
            if (hasAim)
            {
                bool inFootprint = sat.Geo.Covers(v.Now, s.Desk.AimU[slot], s.Desk.AimV[slot], GeoSpace.Footprint(sat.Kind, sat.Bus));
                FrontPerkView chosen = hasReadyPerk ? readyPerk : firstPerk;
                c.QuickPerk = chosen.Id;
                c.QuickReady = lockText.Length == 0 && hasReadyPerk && inFootprint;
                AvControl qt = c.QuickTask.Controls[0];
                string qLabel = c.QuickReady ? "TASK " + chosen.Name + " @ AIM · " + chosen.Price + " AP"
                    : !inFootprint ? "AIM OUT OF FOOTPRINT"
                    : lockText.Length > 0 ? lockText
                    : chosen.Name + ": " + chosen.Reason;
                OpsKit.Label(qt, qLabel);
                OpsKit.Enable(qt, c.QuickReady);
            }
            else c.QuickReady = false;

            bool sensor = SpaceProgression.Sensor(sat.Kind), booked = v.Ops.Slots[slot].Pass.Status == OrbitCollection.Queued;
            AvControl next = c.Acts.Controls[2];
            next.gameObject.SetActive(sensor);
            OpsKit.Label(next, booked ? "CANCEL PASS" : "NEXT PASS");
            OpsKit.Enable(next, booked || (s.Desk.HasAim[slot] && lockText.Length == 0));
            bool aiming = s.Armed == SpacePick.Aim && s.Desk.Slot == slot;
            c.Acts.Controls[3].Latched = aiming;

            string hint = aiming ? "RIGHT-CLICK THE MAP TO AIM " + SpaceTabText.Name(v.Slots, slot) + " · ESC CANCELS"
                : s.Desk.HasAim[slot] ? "AIM SET · CLICK TASK @ AIM OR PRESS AN ACTION" : "PRESS AIM, THEN RIGHT-CLICK THE MAP";
            c.ActLock.Set(lockText.Length > 0 ? lockText : perkWhy.Length > 0 ? perkWhy : hint, lockText.Length > 0 || perkWhy.Length > 0 ? AvState.Caution : AvState.Info);
        }

        private void PaintVerbs(FrontRoomView v, Card c, in FleetSat sat, bool asat)
        {
            SpaceFleet f = v.Slots;
            float now = v.Now;
            int slot = c.Slot;
            string move = SpaceTabText.MoveLock(f, slot, now), dodge = SpaceTabText.DodgeLock(f, slot, now),
                rehome = SpaceTabText.RehomeLock(f, slot, out int only), deorbit = SpaceTabText.DeorbitLock(f, slot, now, AsatUp());

            AvControl mv = c.Verbs.Controls[0], dg = c.Verbs.Controls[1], rh = c.Verbs.Controls[2], de = c.Verbs.Controls[3];
            bool moving = s.Desk.Slot == slot && (s.Armed == SpacePick.Move || s.Desk.HasMove);
            GeoBird after = default;
            GeoSpace.Refusal plan = s.Desk.HasMove ? PlanMove(slot, out after) : GeoSpace.Refusal.NoMove;
            OpsKit.Label(mv, moving && plan == GeoSpace.Refusal.None ? "CONFIRM" : "MOVE");
            mv.Latched = s.Armed == SpacePick.Move && s.Desk.Slot == slot;
            OpsKit.Enable(mv, move.Length == 0);
            OpsKit.Label(dg, s.Confirming("DODGE" + slot) ? "CONFIRM" : "DODGE");
            dg.SetStyle(asat ? AvButtonStyle.Danger : AvButtonStyle.Default);
            OpsKit.Enable(dg, dodge.Length == 0);
            OpsKit.Label(rh, only >= 0 ? "→ " + SpaceProgression.PadName(only) : "RE-HOME");
            rh.Latched = s.Armed == SpacePick.Rehome;
            OpsKit.Enable(rh, rehome.Length == 0);
            OpsKit.Label(de, s.Confirming("DEORBIT" + slot) ? "CONFIRM" : "DEORBIT");
            OpsKit.Enable(de, deorbit.Length == 0);

            string line;
            if (moving)
                line = !s.Desk.HasMove ? "RIGHT-CLICK THE MAP FOR THE NEW CROSSING · ESC CANCELS"
                    : plan == GeoSpace.Refusal.None ? "MOVE " + Mathf.RoundToInt(sat.Fuel - after.Fuel) + " % · " + FrontRules.Clock(after.ArrivalAt - now) + " · PRESS CONFIRM"
                    : plan == GeoSpace.Refusal.NoFuel ? "NOT ENOUGH FUEL FOR THAT CROSSING" : "NO MOVE TO THAT CROSSING · PICK ANOTHER";
            else if (s.Confirming("DEORBIT" + slot)) line = "PRESS DEORBIT AGAIN: " + SpaceTabText.Name(f, slot) + " BURNS UP IN 10 S";
            else if (s.Confirming("DODGE" + slot)) line = "PRESS DODGE AGAIN: 200 M/S, PASS ±24 S";
            else if (s.Armed == SpacePick.Rehome && s.Desk.Slot == slot) line = "RIGHT-CLICK A LIVE PAD WITH ROOM · ESC CANCELS";
            else line = First("MOVE", move, "DODGE", dodge, "RE-HOME", rehome, "DEORBIT", deorbit);
            c.VerbLock.Set(line, line.Length == 0 ? AvState.Inert : moving || line.StartsWith("PRESS") ? AvState.Caution : AvState.Info);

            AvControl ev = c.Toggles.Controls[0], view = c.Toggles.Controls[1];
            ev.Latched = sat.AutoEvade;
            OpsKit.Label(ev, sat.AutoEvade ? "AUTO-EVADE" : "EVADE OFF");
            OpsKit.Enable(ev, !f.Dark(slot, now));
            view.gameObject.SetActive(SpaceProgression.Sensor(sat.Kind));
            view.Latched = s.Downlink != null && s.Downlink.IsOpen && s.Desk.Slot == slot;
            OpsKit.Enable(view, s.Downlink != null);
        }

        private static string First(string a, string aw, string b, string bw, string c, string cw, string d, string dw) =>
            aw.Length > 0 ? a + ": " + aw : bw.Length > 0 ? b + ": " + bw : cw.Length > 0 ? c + ": " + cw : dw.Length > 0 ? d + ": " + dw : "";
    }
}
