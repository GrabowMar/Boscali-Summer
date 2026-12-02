using System;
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
    // SPACE tab top: ASAT INBOUND / PAD UNDER ATTACK / PAD LOST alerts, the step strip, capacity + status and the NEXT note.
    internal sealed class TabHeader
    {
        private const float AttackHoldSeconds = 20f;
        private static readonly string[] StageWords = { "PAD", "BUILDING", "LAUNCH", "LAUNCHING", "OPERATE", "PADS FULL", "AT CAP", "PAD LOST" };

        private readonly SpacePage s;
        private readonly AvAlert asat, attack, lost;
        private readonly AvButtons asatActs, lostActs;
        private readonly AvSegmented steps;
        private readonly AvMetric mBirds, mPads, mThreat;
        private readonly AvRow status;
        private readonly AvNote next;
        private readonly float[] health = new float[SpaceProgression.MaxPads], hitAt = { -1e9f, -1e9f, -1e9f }, padEta = new float[SpaceProgression.MaxPads];
        private int step, lostPad = -1;

        public TabHeader(AvFlow p, SpacePage s)
        {
            this.s = s;
            asat = p.Add(new AvAlert(p.Content));
            asat.Hide();
            asatActs = p.Buttons(OpsKit.Spec("DODGE", () => s.Dodge(s.Ops != null ? s.Ops.IncomingBird : -1), AvButtonStyle.Danger),
                OpsKit.Spec("SELECT", () => { if (s.Ops != null) s.FocusSlot(s.Ops.IncomingBird); }));
            asatActs.Controls[0].Help = "Shift the threatened satellite's pass ±24 s (200 m/s). Press twice.";
            attack = p.Add(new AvAlert(p.Content));
            attack.Hide();
            lost = p.Add(new AvAlert(p.Content));
            lost.Hide();
            lostActs = p.Buttons(OpsKit.Spec("RE-HOME", () => s.Rehome(s.Linked ? s.F.GraceSlot(s.Now) : -1)), OpsKit.Spec("REBUILD", () => s.Rebuild(lostPad)));
            lostActs.Controls[0].Help = "Move the satellite closest to going dark to a live pad with room (30 s handover, free).";
            lostActs.Controls[1].Help = "Rebuild the lost pad at its old spot: half price, 75 s, allowed 30 s after the loss.";
            steps = p.Add(AvSegmented.Strip(p.Content, SpaceTabText.Steps, () => step, null));
            foreach (AvControl c in steps.Options) c.Interactable = false;
            mBirds = new AvMetric(p.Content, "ORBITAL", AvGaugeShape.Bar);
            mPads = new AvMetric(p.Content, "PADS", AvGaugeShape.Bar);
            mThreat = new AvMetric(p.Content, "THREAT / ASAT", AvGaugeShape.Bar);
            p.Row(mBirds, mPads, mThreat);
            status = p.Add(new AvRow(p.Content));
            status.Help = "Capacity per pad (each live pad carries up to 3 satellites), satellites up, dark ones and SPACE front funds.";
            next = p.Add(new AvNote(p.Content, AvTextRole.ProseSmall, true));
        }

        public void Paint(FrontRoomView v, in SpaceAsk ask)
        {
            if (!s.Linked)
            {
                asat.Hide(); attack.Hide(); lost.Hide(); asatActs.SetShown(false); lostActs.SetShown(false); steps.SetShown(false);
                mBirds.SetShown(false); mPads.SetShown(false); mThreat.SetShown(false);
                status.Set("AWAITING HOST", "SPACE OPERATIONS ARE NOT LINKED YET", "", AvState.Inert);
                next.Set("");
                return;
            }
            SpaceFleet f = v.Slots;
            float now = v.Now;
            PaintAsat(v, f, now);
            PaintAttack(f, now);
            PaintLost(v, f, now);

            step = s.StepIndex;
            bool onboarding = s.Stage <= SpaceStage.Launching;
            steps.SetShown(onboarding);
            if (onboarding) steps.Refresh();

            mBirds.SetShown(!onboarding);
            mPads.SetShown(!onboarding);
            mThreat.SetShown(!onboarding);
            if (!onboarding)
            {
                int up = f.Occupied, cap = Math.Max(1, f.Capacity);
                int dark = 0;
                for (int i = 0; i < SpaceProgression.SlotCount; i++) if (f.Sat(i).Phase != SatPhase.None && f.Dark(i, now)) dark++;
                mBirds.Set(up + "/" + cap, dark > 0 ? dark + " DARK" : "LINKED", Mathf.Clamp01((float)up / cap), dark > 0 ? AvState.Caution : AvState.Ready);
                mPads.Set(f.LivePads + "/" + SpaceProgression.MaxPads, "UP", Mathf.Clamp01((float)f.LivePads / SpaceProgression.MaxPads), f.LivePads > 0 ? AvState.Ready : AvState.Danger);

                bool incoming = v.Ops != null && v.Ops.IncomingBird >= 0 && !v.Ops.IncomingClear;
                bool outgoing = v.OutgoingTrackId > 0;
                int tracks = 0;
                if (v.Ops != null)
                    for (int i = 0; i < SpaceProgression.SlotCount; i++) if (v.Ops.EnemyTrackIds[i] > 0) tracks++;
                string thrVal = incoming ? "INBOUND" : outgoing ? "ASAT OUT" : tracks > 0 ? tracks + " TRK" : "CLEAR";
                float thrFill = incoming ? 1f : outgoing ? 0.7f : Mathf.Clamp01(tracks / 4f);
                AvState thrSt = incoming ? AvState.Danger : outgoing ? AvState.Caution : tracks > 0 ? AvState.Info : AvState.Ready;
                mThreat.Set(thrVal, incoming ? "EVADE" : tracks > 0 ? "HOSTILE" : "NOMINAL", thrFill, thrSt);
            }

            Array.Clear(padEta, 0, padEta.Length);
            for (int p = 0; p < padEta.Length; p++) if (s.QueueOf(ProgrammeId.UplinkSite, p, out FrontQueueView q)) padEta[p] = SpacePage.Eta(q);
            string capacity = SpaceProgression.CapacityText(f, now, padEta);
            bool waiting = FrontViews.IsWaiting(v.Row);
            AvState tone = s.Stage == SpaceStage.PadLost ? AvState.Danger : s.Stage == SpaceStage.Operate ? AvState.Ready : s.Stage == SpaceStage.Pad ? AvState.Caution : AvState.Info;
            status.Set(capacity.Length > 0 ? capacity : "NO PADS", SpaceTabText.StatusText(f, now, waiting ? 0 : v.Row.Budget, v.FundsRate),
                StageWords[(int)s.Stage], tone);
            next.Set("NEXT: " + SpaceProgression.Next(f, now, ask), s.Stage == SpaceStage.PadLost ? AvState.Danger : AvState.Info);
        }

        private void PaintAsat(FrontRoomView v, SpaceFleet f, float now)
        {
            int slot = v.Ops.IncomingBird;
            bool on = slot >= 0 && slot < SpaceProgression.SlotCount && !v.Ops.IncomingClear && f.Sat(slot).Phase == SatPhase.Orbit;
            asatActs.SetShown(on);
            if (!on) { asat.Hide(); return; }
            float t = (v.Ops.IncomingLaunched ? v.Ops.IncomingConjunctionAt : v.Ops.IncomingDeadline) - now;
            string what = SpaceTabText.Name(f, slot) + (v.Ops.IncomingLaunched ? " · CONJUNCTION" : " · LAUNCH IN " + FrontRules.Clock(v.Ops.IncomingDeadline - now) + " · CONJUNCTION " + FrontRules.Clock(v.Ops.IncomingConjunctionAt - now));
            asat.Show(AvIcon.Crosshair, "ASAT INBOUND T-" + FrontRules.Clock(t), what + (f.Sat(slot).AutoEvade ? " · AUTO-EVADE AT T-0:20" : ""), AvState.Danger);
            string lockText = SpaceTabText.DodgeLock(f, slot, now);
            AvControl dodge = asatActs.Controls[0];
            OpsKit.Label(dodge, lockText.Length > 0 ? lockText : s.Confirming("DODGE" + slot) ? "CONFIRM" : "DODGE");
            OpsKit.Enable(dodge, lockText.Length == 0);
        }

        // shortcut: "under attack" = a live pad lost health in the last 20 s; the wire has no hit flag, add one if this misfires.
        private void PaintAttack(SpaceFleet f, float now)
        {
            int hit = -1;
            for (int p = 0; p < SpaceProgression.MaxPads; p++)
            {
                float h = f.Live(p) ? f.Pad(p).Health : 0f;
                if (f.Live(p) && h < health[p] - 0.005f) hitAt[p] = now;
                health[p] = h;
                if (f.Live(p) && now - hitAt[p] < AttackHoldSeconds && hit < 0) hit = p;
            }
            if (hit < 0) { attack.Hide(); return; }
            attack.Show(AvIcon.AlertTriangle, SpaceProgression.PadName(hit) + " UNDER ATTACK",
                "HEALTH " + (int)(f.Pad(hit).Health * 100f) + " % · " + f.Load(hit) + " SATELLITES HOMED THERE", AvState.Danger);
        }

        private void PaintLost(FrontRoomView v, SpaceFleet f, float now)
        {
            lostPad = SpaceTabText.LostPad(f, now);
            bool on = lostPad >= 0;
            lostActs.SetShown(on);
            if (!on) { lost.Hide(); return; }
            int grace = f.GraceSlot(now);
            lost.Show(AvIcon.Unlink, SpaceTabText.LostText(f, lostPad, now),
                grace >= 0 ? "RE-HOME " + SpaceTabText.Name(f, grace) + " OR REBUILD " + SpaceProgression.PadName(lostPad) : "REBUILD IT OR BUILD ELSEWHERE",
                grace >= 0 ? AvState.Danger : AvState.Caution);
            string why = grace >= 0 ? SpaceTabText.RehomeLock(f, grace, out _) : "NO SATELLITE IN GRACE";
            AvControl rehome = lostActs.Controls[0];
            rehome.gameObject.SetActive(grace >= 0);
            OpsKit.Enable(rehome, why.Length == 0);
            rehome.Help = why.Length > 0 ? why : "Move " + SpaceTabText.Name(f, grace) + " to a live pad with room (30 s handover, free).";
            string rebuild = SpaceTabText.RebuildText(f, lostPad, now, v.CostScale);
            AvControl rb = lostActs.Controls[1];
            rb.gameObject.SetActive(rebuild.Length > 0);
            OpsKit.Label(rb, rebuild);
            OpsKit.Enable(rb, rebuild.StartsWith("REBUILD", System.StringComparison.Ordinal));
        }
    }
}
