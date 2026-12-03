using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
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
    // HOSTILE SPACE (tracked enemy satellites, dark ones hollow on the map) and HOSTILE PADS, with [INTERCEPT] → armed CONFIRM.
    internal sealed class TabHostile
    {
        private readonly SpacePage s;
        private readonly AvSection satHead, padHead;
        private readonly SpaceContactRow[] sats = new SpaceContactRow[SpaceProgression.SlotCount];
        private readonly int[] ids = new int[SpaceProgression.SlotCount];
        private readonly SpaceContactRow[] pads = new SpaceContactRow[OpsWire.MaxEnemySites];
        private readonly SpaceContactRow intercept, corridor;
        private readonly AvButtons acts;
        private ushort chipRow;

        public TabHostile(AvFlow p, SpacePage s)
        {
            this.s = s;
            satHead = p.Section(AvIcon.Crosshair, "HOSTILE ORBITS");
            for (int i = 0; i < sats.Length; i++)
            {
                int k = i;
                sats[i] = p.Add(new SpaceContactRow(p.Content, AvIcon.Crosshair, () => s.SelectHostile(ids[k])));
                sats[i].Help = "Select this hostile track (an 8×8 sector; exact inside your radar footprint).";
            }
            intercept = p.Add(new SpaceContactRow(p.Content, AvIcon.Target));
            acts = p.Buttons(OpsKit.Spec("INTERCEPT", Intercept, AvButtonStyle.Danger),
                OpsKit.Spec("PAD ASAT ->", () => s.OpenLaunchAsat(s.Desk.Hostile)),
                OpsKit.Spec("CHIP IN", () => FrontPanels.Donate(s.Fronts, Front.Space, s.View, chipRow)),
                OpsKit.Spec("AIR INTERCEPT", AirIntercept, AvButtonStyle.Danger));
            acts.Controls[0].Help = "ASAT on the selected track: launcher at an auto-selected pad. Press twice.";
            acts.Controls[1].Help = "Choose a specific launch pad for ASAT intercept in 2 · LAUNCH.";
            corridor = p.Add(new SpaceContactRow(p.Content, AvIcon.ArrowUpRight));
            corridor.Help = "Air-launched ASAT-79 Apogee envelope on supersonic fighters (Revoker, Ifrit, Vortex, Darkreach).";
            padHead = p.Section(AvIcon.Target, "HOSTILE LAUNCH SITES");
            for (int i = 0; i < pads.Length; i++) pads[i] = p.Add(new SpaceContactRow(p.Content, AvIcon.Building));
        }

        internal bool Has(int id)
        {
            if (!s.Linked || id <= 0) return false;
            for (int i = 0; i < SpaceProgression.SlotCount; i++) if (s.Ops.EnemyTrackIds[i] == id) return true;
            return false;
        }

        internal RectTransform RectOf(int id)
        {
            for (int i = 0; i < sats.Length; i++) if (ids[i] == id && sats[i].Shown) return sats[i].Rect;
            return null;
        }

        private bool Queued(FrontRoomView v, int id, out int target, out FrontQueueView q)
        {
            for (int i = 0; i < v.Row.Queue.Count && i < v.Queue.Count; i++)
            {
                FrontQueueRow row = v.Row.Queue[i];
                if (row.Id != ProgrammeId.Asat || (id != 0 && row.TargetTrack != id)) continue;
                target = row.TargetTrack; q = v.Queue[i];
                return true;
            }
            target = 0; q = default;
            return false;
        }

        private void Intercept()
        {
            FrontRoomView v = s.View;
            int id = s.Desk.Hostile;
            s.Touch();
            if (v == null || !Has(id) || v.OutgoingTrackId > 0 || Queued(v, 0, out _, out _) || !string.IsNullOrEmpty(v.Asat.Refusal)) return;
            if (s.Confirm("ASAT" + id)) s.Fronts.QueueAsat(id);
        }

        public void Paint(FrontRoomView v)
        {
            OpsStateData ops = v.Ops;
            int n = 0;
            for (int i = 0; ops != null && i < SpaceProgression.SlotCount; i++)
            {
                int id = ops.EnemyTrackIds[i];
                if (id <= 0) continue;
                bool live = (ops.EnemyLive & (1 << i)) != 0;
                BirdKind kind = ops.Geo[OpsWire.SlotCount + i].Payload;
                ids[n] = id;
                sats[n].SetShown(true);
                sats[n].Set("T" + id + " · " + SpaceProgression.Payload(kind).Name,
                    live ? "SECTOR " + OpsKit.Grid(FrontController.Frame().X(ops.Geo[OpsWire.SlotCount + i].ToU), FrontController.Frame().Z(ops.Geo[OpsWire.SlotCount + i].ToV)) : "NO PAD LINK",
                    live ? "LIVE" : "DARK", live ? AvState.Danger : AvState.Inert, id == s.Desk.Hostile);
                n++;
            }
            for (int i = n; i < sats.Length; i++) { sats[i].SetShown(false); ids[i] = 0; }
            satHead.SetShown(ops != null);
            satHead.SetCaption(n == 0 ? "NONE TRACKED" : n + " TRACKED");
            PaintIntercept(v, ops != null);

            int m = 0;
            for (int i = 0; ops != null && i < ops.EnemySites.Count && m < pads.Length; i++)
            {
                OpsSiteRow site = ops.EnemySites[i];
                string state = site.State == SiteState.Down ? "DOWN" : site.State == SiteState.Damaged ? "DAMAGED" : FrontViews.PadBuilding(site.State) ? "BUILDING" : "UP";
                pads[m].SetShown(true);
                pads[m].Set(SpaceProgression.PadName(site.Slot),
                    (site.Exact ? "LAUNCH DETECTED · GRID " : "≈ GRID ") + OpsKit.Grid(site.X, site.Z) + (site.Exact ? "" : " · 2 KM") + " · STRIKE IT TO CUT THEIR CAPACITY",
                    state, site.Exact ? AvState.Danger : site.State == SiteState.Down ? AvState.Inert : AvState.Caution);
                m++;
            }
            for (int i = m; i < pads.Length; i++) pads[i].SetShown(false);
            padHead.SetShown(ops != null);
            padHead.SetCaption(m == 0 ? "NONE SEEN" : m + " SEEN");
        }

        private void AirIntercept()
        {
            int track = s.Desk.Hostile;
            s.Touch();
            if (Has(track) && s.Confirm("AIR" + track)) s.Fronts.AirIntercept(track);
        }

        private void PaintIntercept(FrontRoomView v, bool linked)
        {
            int id = s.Desk.Hostile;
            bool has = linked && Has(id), outgoing = v.OutgoingTrackId > 0, queued = Queued(v, 0, out int target, out FrontQueueView q);
            int ap = queued ? FrontPanels.ChipAp(q) : 0;
            chipRow = q.Row;
            bool engage = has && !outgoing && !queued && string.IsNullOrEmpty(v.Asat.Refusal);
            if (!engage) { if (s.Confirming("ASAT" + id)) s.ClearConfirm(); }
            bool confirming = engage && s.Confirming("ASAT" + id);
            bool shown = linked && (has || outgoing || queued);
            intercept.SetShown(shown);
            acts.SetShown(shown);
            corridor.SetShown(shown);
            if (!shown) return;
            string state = outgoing ? "OUR ASAT ON T" + v.OutgoingTrackId + (v.OutgoingLaunched ? " · CONJUNCTION " : " · LAUNCH ") + FrontRules.Clock(v.OutgoingSeconds)
                : queued ? "ASAT ON T" + target + " · " + (q.Building ? "BUILDING " + FrontRules.Clock(q.BuildLeft) : "FUNDED " + Mathf.RoundToInt(q.Progress * 100f) + " %")
                : confirming ? "PRESS CONFIRM: ASAT ON T" + id + " · " + Mathf.RoundToInt(v.Asat.Cost) + " FUNDS"
                : engage ? "T" + id + " · " + Mathf.RoundToInt(v.Asat.Cost) + " FUNDS · " + FrontRules.Clock(v.Asat.BuildSeconds) + " PREP · 60 S COUNTDOWN"
                : v.Asat.Refusal;
            intercept.Set("INTERCEPT", state, "", outgoing || queued ? AvState.Caution : confirming ? AvState.Danger : AvState.Info);
            AvControl go = acts.Controls[0], pickPad = acts.Controls[1], chip = acts.Controls[2];
            OpsKit.Label(go, confirming ? "CONFIRM" : "INTERCEPT");
            go.Armed = confirming;
            go.gameObject.SetActive(has && !outgoing && !queued);
            OpsKit.Enable(go, engage);
            pickPad.gameObject.SetActive(has && !outgoing && !queued);
            OpsKit.Enable(pickPad, engage);
            chip.gameObject.SetActive(ap > 0);
            OpsKit.Label(chip, "CHIP " + ap);
            OpsKit.Enable(chip, ap > 0 && v.Allocation >= ap);

            if (GameManager.GetLocalAircraft(out Aircraft ac) && ac != null && AsatAirStore.AircraftCarriesAsat(ac))
            {
                GlobalPosition gp = ac.GlobalPosition();
                float pitchDeg = Mathf.Asin(Mathf.Clamp(ac.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                MapFrame mf = FrontController.Frame();
                AsatAirCue cue = AsatAirEnvelope.Evaluate(gp.y, Mathf.Abs(ac.speed), pitchDeg, gp.x, gp.z,
                    v.Ops, v.Now, mf.W, mf.H, s.Desk.Hostile);
                corridor.Set("ASAT-79 AIR CORRIDOR", cue.FormatHudLine(), cue.InEnvelope ? "FREE" : "WAIT",
                    cue.InEnvelope ? AvState.Ready : AvState.Caution);
            }
            else
            {
                corridor.Set("ASAT-79 AIR CORRIDOR", "55 KM RADIUS · ALT >8.5 KM · >M1.0 · CLIMB 20-75 DEG · FIGHTER BORESIGHT",
                    "AIR-ASAT", AvState.Info);
            }

            AvControl air = acts.Controls[3];
            GameManager.GetLocalAircraft(out Aircraft craft);
            IOrbitalSortie sortie = craft != null && !craft.disabled ? craft.GetComponent<IOrbitalSortie>() : null;
            bool showAir = has && !outgoing && !queued && sortie != null;
            air.gameObject.SetActive(showAir);
            if (!showAir) return;
            bool fitted = sortie.BoosterFitted;
            bool high = craft.GlobalPosition().y >= AsatRules.AirLaunchFloorMetres;
            bool funded = v.Row.Budget >= v.Asat.Cost;
            bool ready = engage && fitted && high && funded;
            string airKey = "AIR" + id;
            if (!ready && s.Confirming(airKey)) s.ClearConfirm();
            bool armed = s.Confirming(airKey);
            OpsKit.Label(air, !fitted ? "FIT BOOSTER" : !high ? "CLIMB TO " + AsatRules.AirLaunchFloorMetres / 1000 + " KM" : !funded ? "NEED FUNDS" : armed ? "CONFIRM T" + id : "AIR INTERCEPT");
            air.Armed = armed;
            air.Help = "Air launch on T" + id + " · " + Mathf.RoundToInt(v.Asat.Cost) + " SPACE funds. Press twice.";
            OpsKit.Enable(air, ready);
        }
    }
}
