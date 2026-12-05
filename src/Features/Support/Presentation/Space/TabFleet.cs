using System.Collections.Generic;
using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Presentation.Space;

// The roster selects the spacecraft displayed in the dossier. Dark spacecraft stay at the end of the roster.
internal sealed class TabFleet
{
    private sealed class Dossier
    {
        public AvCard Box;
        public SpaceContactRow Head;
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
    private readonly AvSection selectionHead, rosterHead;
    private readonly AvNote empty;
    private readonly Dossier dossier;
    private readonly SpaceContactRow[] rows = new SpaceContactRow[SpaceProgression.SlotCount];
    private readonly List<int> order = new List<int>(SpaceProgression.SlotCount);

    public TabFleet(AvFlow p, SpacePage s)
    {
        this.s = s;
        selectionHead = p.Section(AvIcon.Crosshair, "SPACECRAFT & ABILITIES");
        dossier = Build(p);
        rosterHead = p.Section(AvIcon.Satellite, "FLEET ROSTER");
        empty = p.Add(new AvNote(p.Content, "Use Launch to queue a spacecraft."));
        for (int i = 0; i < rows.Length; i++)
        {
            int row = i;
            rows[i] = p.Add(new SpaceContactRow(p.Content, AvIcon.Satellite, () =>
            {
                if (row >= order.Count) return;
                int slot = order[row];
                if (slot == s.Desk.Slot) s.ToggleSlot(slot);
                else s.FocusSlot(slot);
            }));
            rows[i].Help = "Select this spacecraft: the map shows its track, footprint, aim and link to its home pad.";
        }
    }

    private Dossier Build(AvFlow p)
    {
        var c = new Dossier();
        c.Box = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, brackets: false));
        AvFlow f = c.Box.Flow;
        c.Head = f.Add(new SpaceContactRow(f.Content, AvIcon.Satellite, prominent: true));
        c.FuelGauge = new AvGauge(f.Content, "STATION FUEL");
        c.PayGauge = new AvGauge(f.Content, "PAYLOAD STATUS");
        f.Row(c.FuelGauge, c.PayGauge);
        c.Ephemeris = f.Add(new AvNote(f.Content, AvTextRole.Micro, true));
        c.Toggles = f.Buttons(OpsKit.Spec("AUTO-EVADE", () => Evade(c)),
            OpsKit.Spec("PIP DOWNLINK", () => View(c), AvButtonStyle.Primary, AvIcon.Camera));
        c.Toggles.Controls[0].Help = "The host dodges at T-20 s if nobody did (same fuel as DODGE).";
        c.Toggles.Controls[1].Help = "Open this satellite's compact PIP DOWNLINK over the map.";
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
        return c;
    }

    internal RectTransform RectOf(int slot)
    {
        int row = order.IndexOf(slot);
        if (row < 0) return null;
        return s.Desk.Slot == slot ? dossier.Box.Rect : rows[row].Rect;
    }

    // ---- verbs ----

    private void Perk(Dossier c, int i)
    {
        if (c.Slot < 0 || i >= MaxPerks) return;
        s.FirePerk(c.Perks[i]);
    }

    private void NextPass(Dossier c)
    {
        int slot = c.Slot;
        if (!s.Linked || slot < 0) return;
        s.Touch();
        if (s.Ops.Slots[slot].Pass.Status == OrbitCollection.Queued) { s.Fronts.CancelNextPass(slot); return; }
        if (!s.Desk.HasAim[slot]) return;
        s.Fronts.NextPass(slot, s.Desk.AimU[slot], s.Desk.AimV[slot]);
    }

    private void Move(Dossier c)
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

    private void Deorbit(Dossier c)
    {
        int slot = c.Slot;
        s.Touch();
        if (!s.Linked || slot < 0 || SpaceTabText.DeorbitLock(s.F, slot, s.Now, AsatUp()).Length > 0) return;
        if (s.Confirm("DEORBIT" + slot)) s.Fronts.Deorbit(slot);
    }

    private void Evade(Dossier c)
    {
        int slot = c.Slot;
        s.Touch();
        if (!s.Linked || slot < 0) return;
        s.Fronts.SetAutoEvade(slot, !s.F.Sat(slot).AutoEvade);
    }

    private void View(Dossier c)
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
        dossier.Slot = order.Contains(s.Desk.Slot) ? s.Desk.Slot : -1;
        bool selected = dossier.Slot >= 0;
        selectionHead.SetShown(selected);
        dossier.Box.SetShown(selected);
        if (selected) PaintDossier(v, dossier);

        rosterHead.SetShown(s.Linked);
        rosterHead.SetCaption(up + " IN ORBIT" + (dark > 0 ? " · " + dark + " DARK" : ""));
        empty.SetShown(s.Linked && order.Count == 0);
        for (int i = 0; i < rows.Length; i++)
        {
            bool shown = i < order.Count;
            rows[i].SetShown(shown);
            if (!shown) continue;
            int slot = order[i];
            FleetSat sat = f.Sat(slot);
            SatChip chip = SpaceTabText.Chip(f, slot, now, v.Ops.IncomingBird == slot && !v.Ops.IncomingClear);
            string telemetry = sat.Phase == SatPhase.Orbit
                ? " · " + Mathf.RoundToInt(sat.Geo.AltitudeKm) + " KM · FUEL " + Mathf.RoundToInt(sat.Fuel) + "%"
                : "";
            rows[i].Set(SpaceTabText.Name(f, slot), SpaceProgression.Payload(sat.Kind).Name + telemetry,
                SpaceTabText.ChipText(f, slot, now, chip), Tone(chip), slot == dossier.Slot);
        }
    }

    private static AvState Tone(SatChip chip) =>
        chip == SatChip.Ready ? AvState.Ready : chip == SatChip.Asat || chip == SatChip.Dark || chip == SatChip.DarkIn || chip == SatChip.Stranded ? AvState.Danger
        : chip == SatChip.Launching || chip == SatChip.Queued ? AvState.Info : AvState.Caution;

    private void PaintDossier(FrontRoomView v, Dossier c)
    {
        SpaceFleet f = v.Slots;
        float now = v.Now;
        int slot = c.Slot;
        FleetSat sat = f.Sat(slot);
        bool asat = v.Ops.IncomingBird == slot && !v.Ops.IncomingClear;
        SatChip chip = SpaceTabText.Chip(f, slot, now, asat);
        bool orbit = sat.Phase == SatPhase.Orbit;
        string aim = s.Desk.HasAim[slot] ? " · AIM SET" : "";
        string pass = v.Ops.Slots[slot].Pass.Status == OrbitCollection.Queued ? " · NEXT PASS BOOKED" : "";
        c.Head.Set(SpaceTabText.Name(f, slot),
            SpaceProgression.Payload(sat.Kind).Name + " · " + SpaceProgression.Drive(sat.Bus).Name + " · " +
            SpaceProgression.PadName(SpaceFleet.Home(slot)) + aim + pass,
            SpaceTabText.ChipText(f, slot, now, chip), Tone(chip));

        c.FuelGauge.SetShown(orbit); c.PayGauge.SetShown(orbit); c.Ephemeris.SetShown(orbit);
        c.Acts.SetShown(orbit); c.ActLock.SetShown(orbit); c.Verbs.SetShown(orbit); c.Toggles.SetShown(orbit);
        if (!orbit)
        {
            c.QuickTask.SetShown(false);
            c.VerbLock.SetShown(false);
            return;
        }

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

    private void TaskAtAim(Dossier c)
    {
        if (!c.QuickReady || c.Slot < 0 || !s.Desk.HasAim[c.Slot]) return;
        s.FirePerkAtAim(c.QuickPerk, s.Desk.AimU[c.Slot], s.Desk.AimV[c.Slot]);
    }

    private void PaintActions(FrontRoomView v, Dossier c, in FleetSat sat)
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
            b.Help = p.Effect + (p.Reason.Length > 0 ? " " + p.Reason : " Satellite-native ability (0 AP).");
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
            string qLabel = c.QuickReady ? "FIRE " + chosen.Name + " @ AIM"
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

    private void PaintVerbs(FrontRoomView v, Dossier c, in FleetSat sat, bool asat)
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
        c.VerbLock.SetShown(line.Length > 0);
        c.VerbLock.Set(line, moving || line.StartsWith("PRESS", StringComparison.Ordinal) ? AvState.Caution : AvState.Info);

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

internal sealed class SpaceContactRow : AvPart
{
    private static readonly Color Plate = new Color32(14, 24, 31, 255);
    private static readonly Color Divider = new Color32(43, 61, 69, 255);
    private static readonly Color Quiet = new Color32(161, 179, 183, 255);
    private static readonly Color Friendly = new Color32(97, 207, 198, 255);
    private static readonly Color Hostile = new Color32(235, 116, 111, 255);
    private const float Inset = 10f, LineGap = 2f, Vertical = 6f;

    private readonly AvFrame frame;
    private readonly TMP_Text icon, title, detail, status;
    private readonly float iconSize, textLeft;
    private AvState tone = AvState.Info;
    private bool selected, hovered;

    public SpaceContactRow(RectTransform parent, AvIcon glyph, Action click = null, bool prominent = false)
    {
        Rect = AvLay.Child(parent, "Space contact");
        frame = AvFrame.Add(Rect, "Plate", default(AvChamfer));
        AvLay.Fill(frame.rectTransform);
        iconSize = prominent ? 25f : 15f;
        textLeft = 2f * Inset + iconSize;
        icon = AvIcons.Make(Rect, glyph, iconSize, Friendly);
        title = AvText.Make(Rect, "Contact", prominent ? AvTextRole.Headline : AvTextRole.Head);
        title.overflowMode = TextOverflowModes.Ellipsis;
        detail = AvText.Make(Rect, "Details", AvTextRole.ProseSmall, align: TextAlignmentOptions.TopLeft, wrap: true);
        status = AvText.Make(Rect, "State", AvTextRole.DataSmall, align: TextAlignmentOptions.MidlineRight);
        status.overflowMode = TextOverflowModes.Ellipsis;
        if (click != null)
        {
            AvHit hit = AvHit.On(frame);
            hit.Click = _ => click();
            hit.Hover = value => { hovered = value; Restyle(); };
        }
        Restyle();
    }

    public string Help
    {
        set
        {
            frame.raycastTarget = true;
            AvHelpTip.Attach(frame.gameObject, value, title);
        }
    }

    public void Set(string name, string telemetry, string state, AvState stateTone, bool focused = false)
    {
        AvText.Set(title, name);
        if (AvText.Set(detail, telemetry)) Changed();
        AvText.Set(status, state);
        if (tone == stateTone && selected == focused) return;
        tone = stateTone;
        selected = focused;
        Restyle();
    }

    private float DetailWidth(float width) => Mathf.Max(1f, width - textLeft - Inset);
    private float HeaderHeight => Mathf.Max(iconSize, AvText.Height(title, 1000f));
    private float DetailHeight(float width) =>
        detail.text.Length == 0 ? 0f : LineGap + AvText.Height(detail, DetailWidth(width));

    public override float Measure(float width) => 2f * Vertical + HeaderHeight + DetailHeight(width);

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        float header = HeaderHeight;
        float headerWidth = DetailWidth(slot.W);
        float statusWidth = Mathf.Min(128f, 0.42f * headerWidth);
        AvLay.Place(icon.rectTransform, Inset, Vertical + (header - iconSize) * 0.5f, iconSize, iconSize);
        AvLay.Place(title.rectTransform, textLeft, Vertical, Mathf.Max(1f, headerWidth - statusWidth - Inset), header);
        AvLay.Place(status.rectTransform, slot.W - Inset - statusWidth, Vertical, statusWidth, header);
        AvLay.Place(detail.rectTransform, textLeft, Vertical + header + LineGap, headerWidth, DetailHeight(slot.W));
    }

    public override void Restyle()
    {
        Color signal = tone switch
        {
            AvState.Danger => Hostile,
            AvState.Caution => SpacePage.SelectionInk,
            AvState.Inert => Quiet,
            _ => Friendly
        };
        Color focus = SpacePage.SelectionInk;
        Color fill = selected ? Color.Lerp(Plate, focus, 0.12f) : hovered ? Color.Lerp(Plate, Friendly, 0.09f) : Plate;
        frame.Paint(fill, selected ? focus : hovered ? Quiet : Divider);
        icon.color = selected ? focus : signal;
        title.color = SpacePage.PaperInk;
        detail.color = Quiet;
        status.color = signal;
    }
}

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
        bool showAir = has && !outgoing && !queued && AircraftCapabilityState.IsOrbitalCapable(craft);
        air.gameObject.SetActive(showAir);
        if (!showAir) return;
        bool fitted = AircraftCapabilityState.IsOrbitalBoosterFitted(craft);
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
