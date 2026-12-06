using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Presentation.Fronts;

internal sealed partial class NetworkRoom
{
    private const float SecX = 12f, CardX = 20f, CardH = 76f, CardStep = 80f, DcY = 50f, SecH = 224f, TrY = 282f, OrderY = 514f, OrderH = 112f, KeyY = 634f, KeyH = 108f;
    private static readonly FrontDirective[] Orders = { FrontDirective.Defend, FrontDirective.Balanced, FrontDirective.Attack };

    private FrontBox infra;
    private FrontVector infraG;
    private TMP_Text funds, alloc, dcHead, dcNote, dcHint, trHead, trNote, trHint, orderHead, orderLock, orderLine;
    private AvControl buildDc, deploy;
    private readonly AvControl[] orders = new AvControl[3];
    private readonly InfraCard[] centerCards = new InfraCard[FrontRules.DataCenterCap], truckCards = new InfraCard[FrontRules.TruckCap];
    private string dcWhy = "", trWhy = "";

    private void BuildInfra(RectTransform column, float cw, float ch)
    {
        infra = new FrontBox(column, skin, "Infrastructure", 0f, 0f, cw, ch, "INFRASTRUCTURE · NETWORK", AvIcon.Database, FrontLook.Terminal).Tagged("tty4");
        RectTransform b = infra.Rect;
        float secW = cw - 2f * SecX, cardW = cw - 2f * CardX;
        infraG = FrontVector.Add(b, "Sections");
        AvLay.Place(infraG.rectTransform, 0f, 0f, cw, ch);
        skin.Add(() =>
        {
            infraG.Clear();
            Slab(infraG, SecX, DcY, secW, SecH, Phos);
            Slab(infraG, SecX, TrY, secW, SecH, Phos);
            Slab(infraG, SecX, OrderY, secW, OrderH, Amber);
            Slab(infraG, SecX, KeyY, secW, KeyH, PhosDim);
            Key(infraG, CardX + 10f, KeyY + 38f, cardW * 0.5f);
            infraG.Flush();
        });
        funds = FrontKit.Mono(b, "Funds", SecX + 2f, 26f, secW * 0.64f, 20f, 11.5f, TextAlignmentOptions.MidlineLeft, true);
        alloc = FrontKit.Mono(b, "Alloc", SecX + secW * 0.64f, 26f, secW * 0.36f - 2f, 20f, 10.5f, TextAlignmentOptions.MidlineRight);

        dcHead = SecHead(b, "DcHead", DcY);
        dcNote = FrontKit.Mono(b, "DcNote", SecX + 190f, DcY + 5f, 170f, 18f, 10.5f, TextAlignmentOptions.MidlineLeft);
        dcNote.text = "EACH RUNS ONE TRUCK";
        buildDc = Small(b, "BUILD DATA CENTER", SecX + secW - 8f - 190f, DcY + 4f, 190f, () => Arm(PickMode.Center),
            "Arms a pick on the map: click within 8 km of an airbase you hold (they are ringed). Press again or Esc to cancel. Front funds pay, then it builds (2:00).");
        buildDc.SetStyle(AvButtonStyle.Primary);
        for (int i = 0; i < centerCards.Length; i++) centerCards[i] = new InfraCard(this, b, CardX, DcY + 32f + i * CardStep, cardW, false, i);
        dcHint = Wrapped(b, "DcHint", CardX + 2f, DcY + SecH - 32f, cardW - 4f, 30f, 10.5f);

        trHead = SecHead(b, "TrHead", TrY);
        trNote = FrontKit.Mono(b, "TrNote", SecX + 190f, TrY + 5f, 200f, 18f, 10.5f, TextAlignmentOptions.MidlineLeft);
        trNote.text = "REACH = WHERE HACKS START";
        deploy = Small(b, "DEPLOY TRUCK", SecX + secW - 8f - 190f, TrY + 4f, 190f, () => Arm(PickMode.Truck),
            "Arms a pick on the map: click within 20 km of a data center (standing or queued; they are ringed). Press again or Esc to cancel. Front funds pay, then it builds (1:30).");
        deploy.SetStyle(AvButtonStyle.Primary);
        for (int i = 0; i < truckCards.Length; i++) truckCards[i] = new InfraCard(this, b, CardX, TrY + 32f + i * CardStep, cardW, true, i);
        trHint = Wrapped(b, "TrHint", CardX + 2f, TrY + SecH - 32f, cardW - 4f, 30f, 10.5f);

        orderHead = SecHead(b, "OrderHead", OrderY);
        orderHead.text = "STANDING ORDERS";
        orderLock = FrontKit.Mono(b, "OrderLock", SecX + secW * 0.45f, OrderY + 5f, secW * 0.55f - 10f, 18f, 10.5f, TextAlignmentOptions.MidlineRight);
        float ow = (cardW - 12f) / 3f;
        string locks = ((int)FrontRules.LockSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < orders.Length; i++)
        {
            FrontDirective d = Orders[i];
            orders[i] = Small(b, FrontRules.Name(d), CardX + i * (ow + 6f), OrderY + 30f, ow, () => { actions.Touch(); actions.SetDirective(Front.Cyber, d); },
                FrontRules.Name(d) + ": " + FrontPanels.Describe(Front.Cyber, d) + " The directors follow it when nobody is driving. Free for any pilot on your side; a " + locks + " s lock follows.");
        }
        orderLine = FrontKit.Mono(b, "OrderLine", CardX + 2f, OrderY + 60f, cardW - 4f, 16f, 10.5f, TextAlignmentOptions.MidlineLeft);
        TMP_Text orderNote = FrontKit.Mono(b, "OrderNote", CardX + 2f, OrderY + 80f, cardW - 4f, 16f, 10f, TextAlignmentOptions.MidlineLeft);
        orderNote.text = "WHEN NOBODY IS DRIVING · ANY PILOT ON YOUR SIDE MAY CHANGE IT";

        TMP_Text keyHead = SecHead(b, "KeyHead", KeyY);
        keyHead.text = "ON THE MAP";
        string[] words = { "YOURS (DATA CENTER, TRUCK)", "QUEUED BUILD · ITS TIMER", "TRUCK REACH", "BREACHED · AN ENEMY INSIDE", "IN REACH · HOP IT", "HELD", "HOPPING", "OUT OF REACH" };
        var keyText = new TMP_Text[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            keyText[i] = FrontKit.Mono(b, "Key" + i, CardX + 34f + (i / 4) * cardW * 0.5f, KeyY + 30f + (i % 4) * 18f, cardW * 0.5f - 40f, 16f, 10f, TextAlignmentOptions.MidlineLeft);
            keyText[i].text = words[i];
        }
        skin.Add(() =>
        {
            alloc.color = PhosDim; dcNote.color = PhosDim; trNote.color = PhosDim; orderNote.color = PhosDim; orderHead.color = Amber; keyHead.color = PhosDim;
            foreach (TMP_Text t in keyText) t.color = PhosDim;
        });
    }

    private static void Slab(FrontVector g, float x, float y, float w, float h, Color rail)
    {
        g.Rect(x, y, w, h, Glass.WithAlpha(0.88f));
        g.Frame(x, y, w, h, 1f, Phos.WithAlpha(0.28f));
        g.Rect(x, y, 3f, h, rail.WithAlpha(0.9f));
    }

    private static void Key(FrontVector g, float x, float y, float colW)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 p = new Vector2(x + 8f + (i / 4) * colW, y + (i % 4) * 18f);
            switch (i)
            {
                case 0: g.Disc(p, 7f, Glass, 6); Hex(g, p, 7f, Phos, 1.4f); g.Disc(p, 2f, Phos, 8); break;
                case 1: DashedHex(g, p, 7f, Phos.WithAlpha(0.85f)); break;
                case 2: g.Ring(p, 7f, 1.2f, Phos.WithAlpha(0.7f), 20, 1f, 1f); break;
                case 3: Hex(g, p, 6f, Phos, 1.2f); Flag(g, p + new Vector2(3f, 7f), 12f, TraceRed); break;
                default:
                    Color k = i == 4 ? Amber : i == 5 ? Phos : i == 6 ? HopInk : OutInk;
                    g.Disc(p, 7f, Glass, 6); Hex(g, p, 7f, k.WithAlpha(0.6f), 1f); g.Disc(p, 2.4f, k, 8);
                    break;
            }
        }
    }

    private static TMP_Text SecHead(RectTransform p, string name, float y) =>
        FrontKit.Mono(p, name, SecX + 10f, y + 5f, 178f, 18f, 11.5f, TextAlignmentOptions.MidlineLeft, true, 1f);

    private AvControl Small(RectTransform p, string label, float x, float y, float w, Action click, string help)
    {
        AvControl c = AvControl.Make(p, new AvControl.Spec(label, click, AvButtonStyle.Default));
        c.Accent = Phos;
        AvLay.Place(c.Rect, x, y, w, 24f);
        c.SingleLine();
        c.Help = help;
        return c;
    }

    private void CardClick(int ownId, float u, float v)
    {
        actions.Touch();
        if (ownId != 0)
        {
            selOwn = ownId;
            handPicked = true;
            if (filter == NodeFilter.Enemy || filter == NodeFilter.Reach) filter = NodeFilter.All;
        }
        if (u >= 0f) plate.View.CenterOn(new Vector2(u, v));
        Repaint();
    }

    private void PaintInfra(FrontRoomView v)
    {
        NetworkRoomView n = v.Network;
        FrontRow r = v.Row;
        bool wait = FrontViews.IsWaiting(r);
        FrontKit.Set(funds, wait ? "FRONT FUNDS — · WAITING FOR THE HOST" : "FRONT FUNDS " + r.Budget + " · +" + v.FundsRate + " / MIN · CAP " + (int)FrontRules.BudgetCap,
            wait ? PhosDim : Bright);
        FrontKit.Set(alloc, "YOUR ALLOCATION " + v.Allocation + " AP", PhosDim);
        infra.SetMeta("DATA CENTERS " + n.CentersUp + "/" + FrontRules.DataCenterCap + " · TRUCKS " + n.TrucksUp + "/" + FrontRules.TruckCap, PhosDim);

        bool held = false;
        foreach (MapAirbaseView a in v.Airbases) held |= a.Side == AirbaseSide.Own;
        dcWhy = !string.IsNullOrEmpty(n.BuildCenter.Refusal) ? n.BuildCenter.Refusal : held ? "" : FrontWords.Refusal(FrontOutcome.NoSite, Front.Cyber);
        FrontKit.Set(dcHead, "DATA CENTERS " + n.CentersUp + " / " + FrontRules.DataCenterCap, Phos);
        buildDc.Latched = pick == PickMode.Center;
        OpsKit.Enable(buildDc, pick == PickMode.Center || dcWhy.Length == 0);
        string effect = "CUTS YOUR TRACE ×" + CyberRules.DataCenterTraceFactor.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
        Hint(dcHint, PickMode.Center, dcWhy, "BUILD DATA CENTER",
            "A DATA CENTER: " + Mathf.RoundToInt(n.BuildCenter.Cost) + " FUNDS · BUILDS " + FrontKit.Clock(n.BuildCenter.BuildSeconds) + " · AT A HELD AIRBASE · RUNS ONE EW TRUCK · " + effect);
        for (int i = 0; i < centerCards.Length; i++) centerCards[i].Paint(v);

        int trucksComing = 0, spots = Rings(v, PickMode.Truck).Count;
        foreach (InfraTruckView t in n.Trucks) if (t.State == InfraState.Building) trucksComing++;
        trWhy = !string.IsNullOrEmpty(n.DeployTruck.Refusal) ? n.DeployTruck.Refusal : spots == 0 ? "WAITS FOR A DATA CENTER WITH A SPOT"
            : n.TrucksUp + trucksComing + 1 > spots ? FrontWords.Refusal(FrontOutcome.DataCenterFull, Front.Cyber) : "";
        FrontKit.Set(trHead, "EW TRUCKS " + n.TrucksUp + " / " + FrontRules.TruckCap, Phos);
        deploy.Latched = pick == PickMode.Truck;
        OpsKit.Enable(deploy, pick == PickMode.Truck || trWhy.Length == 0);
        Hint(trHint, pick == PickMode.Relocate ? PickMode.Relocate : PickMode.Truck, trWhy, "DEPLOY TRUCK",
            "AN EW TRUCK: " + Mathf.RoundToInt(n.DeployTruck.Cost) + " FUNDS · BUILDS " + FrontKit.Clock(n.DeployTruck.BuildSeconds) + " · WITHIN 20 KM OF A DATA CENTER · ITS REACH IS WHERE HACKS START");
        for (int i = 0; i < truckCards.Length; i++) truckCards[i].Paint(v);

        float left = r.DirectiveLockUntil - v.Now;
        bool locked = !wait && left > 0f, blocked = locked && !FrontPanels.SameName(r.DirectiveBy, v.Callsign);
        for (int i = 0; i < orders.Length; i++)
        {
            orders[i].Latched = !wait && r.Directive == Orders[i];
            OpsKit.Enable(orders[i], !wait && !blocked);
        }
        FrontKit.Set(orderLock, wait ? "WAITING FOR HOST" : locked ? FrontPanels.LockWord(!blocked, r.DirectiveBy, left) : FrontRules.Name(r.Directive) + " ACTIVE", locked ? Amber : PhosDim);
        FrontKit.Set(orderLine, FrontKit.Fit(orderLine, wait ? "WAITING FOR THE HOST" : "> " + FrontPanels.Describe(Front.Cyber, r.Directive).ToUpperInvariant(), 10.5f), Bright);
    }

    private void Hint(TMP_Text t, PickMode mode, string why, string verb, string offer)
    {
        bool armed = pick == mode;
        string s = armed ? PickWords(false) : why.Length > 0 ? verb + " · " + why : offer;
        FrontKit.Set(t, s, armed && pickMiss.Length > 0 ? TraceRed : armed || why.Length > 0 ? Amber : PhosDim);
    }

    private sealed class InfraCard
    {
        private readonly NetworkRoom room;
        private readonly bool truck;
        private readonly int slot;
        private readonly AvFrame frame;
        private readonly Image rail;
        private readonly FrontVector glyph;
        private readonly TMP_Text name, state, lineA, lineB;
        private readonly FrontBar bar;
        private readonly AvControl act;
        private bool has, lit;
        private InfraCenterView center;
        private InfraTruckView unit;

        public InfraCard(NetworkRoom room, RectTransform p, float x, float y, float w, bool truck, int slot)
        {
            this.room = room; this.truck = truck; this.slot = slot;
            RectTransform root = AvLay.Child(p, (truck ? "TruckCard" : "CenterCard") + slot);
            AvLay.Place(root, x, y, w, CardH);
            frame = FrontKit.Panel(root, "Frame", 0f, 0f, w, CardH, 0f, 0f);
            rail = FrontKit.Solid(root, "Rail", 0f, 0f, 3f, CardH, Color.clear);
            glyph = FrontVector.Add(root, "Glyph");
            AvLay.Place(glyph.rectTransform, 0f, 0f, w, CardH);
            name = FrontKit.Mono(root, "Name", 32f, 2f, w - 32f - 262f, 18f, 11.5f, TextAlignmentOptions.MidlineLeft, true);
            state = FrontKit.Mono(root, "State", w - 8f - 254f, 2f, 254f, 18f, 10.5f, TextAlignmentOptions.MidlineRight, true);
            lineA = FrontKit.Mono(root, "LineA", 10f, 23f, w - 20f - 196f, 15f, 10.5f, TextAlignmentOptions.MidlineLeft);
            lineB = FrontKit.Mono(root, "LineB", 10f, 40f, w - 20f - 196f, 15f, 10.5f, TextAlignmentOptions.MidlineLeft);
            bar = new FrontBar(root, room.skin, 10f, 61f, w - 20f - 196f, 6f);
            act = room.Small(root, truck ? "RELOCATE" : "REBUILD", w - 8f - 186f, 28f, 186f, Press, "");
            AvHit hit = AvHit.On(frame);
            hit.Click = e => { if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) Click(); };
            room.skin.Add(Restyle);
        }

        private void Restyle() =>
            frame.Paint(lit ? Color.Lerp(RoomInk.CrtBar, Phos, 0.14f).WithAlpha(0.96f) : RoomInk.CrtBar, lit ? Phos : Phos.WithAlpha(0.3f));

        private float U => !has ? -1f : truck ? unit.U : center.U;
        private float V => !has ? -1f : truck ? unit.V : center.V;
        private bool Standing => has && (truck ? unit.State != InfraState.Building : center.State != InfraState.Building);
        private int OwnId => NetworkRoomView.OwnId(truck ? AnchorKind.EwTruck : AnchorKind.DataCenter, slot);

        private void Click()
        {
            if (has) room.CardClick(Standing ? OwnId : 0, U, V);
        }

        private void Press()
        {
            FrontRoomView v = room.last;
            if (!has || v == null) return;
            room.actions.Touch();
            InfraState st = truck ? unit.State : center.State;
            if (st == InfraState.Building) FrontPanels.Donate(room.actions, Front.Cyber, v, truck ? unit.Row : center.Row);
            else if (truck) room.Arm(PickMode.Relocate, slot);
            else if (st == InfraState.Lost && center.U >= 0f) room.actions.Queue(Front.Cyber, ProgrammeId.DataCenter, 0, true, center.U, center.V);
        }

        public void Paint(FrontRoomView v)
        {
            NetworkRoomView n = v.Network;
            has = false;
            if (truck) { foreach (InfraTruckView t in n.Trucks) if (t.Ordinal == slot) { unit = t; has = true; break; } }
            else foreach (InfraCenterView c in n.Centers) if (c.Slot == slot) { center = c; has = true; break; }
            bool sel = Standing && room.selOwn == OwnId;
            if (lit != sel) { lit = sel; Restyle(); }
            string nm = (truck ? "EW-" : "DC-") + (slot + 1), st, a, b = "";
            Color k, sk = PhosDim, bk = PhosDim;
            bool showBar = false, showAct = false, dashed = false, cross = false, flag = false;
            float fill = 0f;
            InfraState s = !has ? InfraState.Lost : truck ? unit.State : center.State;
            if (!has)
            {
                k = OutInk;
                st = truck ? "NOT DEPLOYED" : "NOT BUILT";
                a = truck ? "DEPLOY TRUCK, THEN CLICK WITHIN 20 KM OF A DATA CENTER" : "BUILD DATA CENTER, THEN CLICK A HELD AIRBASE";
                dashed = true;
            }
            else if (s == InfraState.Building)
            {
                ushort row = truck ? unit.Row : center.Row;
                bool building = FrontPanels.QueueRow(v, row, out FrontQueueView q) && q.Building;
                int total = Mathf.RoundToInt(q.Cost), funded = building ? total : Mathf.Min(total, Mathf.RoundToInt(q.Cost * q.Progress)), chip = FrontPanels.ChipAp(q);
                int left = truck ? unit.BuildLeft : center.BuildLeft;
                nm += " · " + (truck ? unit.Grid : center.Place);
                k = Amber; sk = building ? Amber : HopInk;
                st = building ? FrontPanels.Clocked("BUILDING ", left) : "FUNDING " + Mathf.RoundToInt(Mathf.Clamp01(truck ? unit.Progress : center.Progress) * 100f) + " %";
                a = building ? FrontPanels.Clocked(truck ? "ROLLS OUT IN " : "UP IN ", left, FrontPanels.AnyMoment) + (truck ? "" : " · THEN IT RUNS A TRUCK") : funded + " / " + total + " FUNDS";
                b = building ? "" : "FRONT FUNDS PAY IT · CHIP IN SPEEDS IT UP";
                showBar = true; fill = truck ? unit.Progress : center.Progress; bk = building ? Amber : HopInk;
                dashed = true;
                showAct = chip > 0;
                if (showAct)
                {
                    OpsKit.Label(act, "CHIP IN · " + FrontPanels.Pays(chip));
                    OpsKit.Enable(act, v.Allocation >= chip);
                    act.Latched = false;
                    act.Help = "Optional: speed it up with your allocation. Front funds pay for it anyway.";
                }
            }
            else if (s == InfraState.Lost)
            {
                nm += " · " + (truck ? unit.Grid : center.Place);
                k = TraceRed; sk = TraceRed; cross = true;
                st = truck ? "DOWN" : "LOST";
                a = truck ? "LOST · DEPLOY TRUCK BUILDS ANOTHER" : "REBUILD IT AT THE SAME SPOT · FULL PRICE";
                if (!truck)
                {
                    showAct = true;
                    OpsKit.Label(act, "REBUILD");
                    OpsKit.Enable(act, room.dcWhy.Length == 0);
                    act.Latched = false;
                    act.Help = room.dcWhy.Length == 0 ? "Queues a new DATA CENTER at the same point, full price. The host checks the airbase is still yours." : room.dcWhy;
                }
            }
            else if (truck && s == InfraState.Packing)
            {
                nm += " · " + unit.Grid;
                int left = room.PackLeft(slot, v.Now);
                k = Amber; sk = Amber; dashed = true;
                st = "PACKING · REDEPLOYS IN ~" + FrontKit.Clock(Mathf.Max(0, left));
                a = "OFFLINE · NO REACH UNTIL IT REDEPLOYS";
                MapFrame f = FrontController.Frame();
                b = room.PackDest(slot, out Vector2 to) ? "→ GRID " + OpsKit.Grid(f.X(to.x), f.Z(to.y)) : "REDEPLOYS AT THE PICKED SPOT";
            }
            else if (truck)
            {
                nm += " · " + unit.Grid;
                bool damaged = s == InfraState.Damaged;
                k = unit.LockLeft > 0 || damaged ? Amber : Phos;
                st = unit.LockLeft > 0 ? "TRACED · LOCKED " + FrontKit.Clock(unit.LockLeft) : damaged ? "DAMAGED" : "UP";
                sk = unit.LockLeft > 0 ? TraceRed : damaged ? Amber : Phos;
                a = unit.InReachWord; b = unit.TraceWord;
                showBar = true; fill = unit.Trace; bk = unit.Trace >= 0.6f ? TraceRed : unit.Trace >= 0.25f ? Amber : Phos;
                showAct = true;
                bool armed = room.pick == PickMode.Relocate && room.moveTruck == slot, ring = room.Rings(v, PickMode.Relocate).Count > 0;
                OpsKit.Label(act, "RELOCATE");
                act.Latched = armed;
                OpsKit.Enable(act, armed || ring);
                act.Help = ring ? "Pack it up and pick a new spot on the map within 20 km of a live data center: offline for 45 s, then it redeploys there. No money. Press again or Esc to cancel."
                    : "Needs a live data center: a truck redeploys within 20 km of one.";
            }
            else
            {
                nm += " · " + center.Place;
                bool damaged = s == InfraState.Damaged;
                k = damaged ? Amber : Phos; sk = center.Breached ? TraceRed : k;
                st = (damaged ? "DAMAGED" : "UP") + (center.Breached ? " · BREACHED" : "");
                a = center.Runs + " · " + center.Effect;
                flag = center.Breached;
                b = center.Breached ? "BREACHED · AN ENEMY HOLDS IT · PURGE IT ON NODES" : "";
            }
            rail.color = k;
            FrontKit.Set(name, FrontKit.Fit(name, nm, 11.5f), has ? Bright : PhosDim);
            FrontKit.Set(state, FrontKit.Fit(state, st, 10.5f), sk);
            FrontKit.Set(lineA, FrontKit.Fit(lineA, a, 10.5f), has && s != InfraState.Lost ? Bright : PhosDim);
            FrontKit.Set(lineB, FrontKit.Fit(lineB, b, 10.5f), flag ? TraceRed : PhosDim);
            bar.Show(showBar);
            if (showBar) bar.Set(fill, bk);
            if (act.Rect.gameObject.activeSelf != showAct) act.Rect.gameObject.SetActive(showAct);

            glyph.Clear();
            Vector2 c0 = new Vector2(17f, 11f);
            glyph.Disc(c0, 9f, Glass, 6);
            if (dashed) DashedHex(glyph, c0, 9f, k); else Hex(glyph, c0, 9f, k, 1.4f);
            if (truck) glyph.Disc(c0, 2.6f, k, 8); else Glyph(glyph, NodeKind.DataCenter, c0, 5f, k, 1.1f);
            if (cross) FrontKit.Cross(glyph, c0, 6f, TraceRed);
            glyph.Flush();
        }
    }
}

internal sealed partial class NetworkRoom
{
    private const float NodeTop = 28f, NodeRowH = 26f, ChipH = 18f, ChipStep = 24f, ChipGap = 18f, KeyW = 52f, LineH = 15f, OpsH = 88f, GuideH = 92f;
    private const int MaxChips = 8, BodyLines = 4;

    private enum NodeFilter : byte { All, Mine, Enemy, Reach }
    private static readonly string[] FilterWord = { "ALL", "MINE", "ENEMY", "IN REACH" };

    private static readonly string Unsighted = "NO ENEMY NODE SIGHTED · A RADAR, SAM C2, RELAY, UPLINK OR DATA CENTER SHOWS HERE FOR " + (int)NodeReveal.VisibleSeconds +
        " S AFTER YOUR SIDE SEES IT";

    private FrontBox nodesBox;
    private FrontVector nodesG;
    private float nodesW, nodesH;
    private NodeFilter filter;

    private TMP_Text sessHead, sessRight, sessLine, traceWord, traceEta;
    private readonly TMP_Text[] chipText = new TMP_Text[MaxChips];
    private readonly string[] chipWord = new string[MaxChips];
    private readonly byte[] chipKind = new byte[MaxChips];
    private readonly float[] chipX = new float[MaxChips], chipY = new float[MaxChips], chipW = new float[MaxChips];
    private readonly int[] walk = new int[MaxChips], chipAt = new int[MaxChips];
    private int chipCount, chainAnchor;
    private AvControl dropAll, purgeAll;
    private TMP_Text breachLine;
    private int breachRow, breachHelpFor = int.MinValue;
    private string purgeHelp;

    private readonly AvControl[] filterChips = new AvControl[4];
    private readonly int[] filterCount = new int[4];
    private readonly Image[] rowHits = new Image[MaxNodes];
    private readonly TMP_Text[] rowName = new TMP_Text[MaxNodes], rowReach = new TMP_Text[MaxNodes];
    private readonly int[] rowIds = new int[MaxNodes], order = new int[MaxNodes], rankOf = new int[MaxNodes], vis = new int[MaxNodes];
    private TMP_Text listMore, listEmpty;
    private int scroll, listCount, lastOpen;
    private bool listMoreBelow, handPicked;

    private int autoSent, autoFrom = int.MinValue;

    private readonly TMP_Text[] bodyKey = new TMP_Text[BodyLines], bodyVal = new TMP_Text[BodyLines];
    private readonly string[] bodyK = new string[BodyLines], bodyV = new string[BodyLines];
    private int bodyN, bodyButtons;
    private string bodyNext = "";
    private Color bodyInk;
    private TMP_Text bodyNextText;
    private AvControl hop, burn, drop, purge;
    private string hopHelpShown, poorNote;
    private int poorCost = -1, poorHave = -1;

    private TMP_Text opsHead, opsFunds, zdLine, zdFoot, guideHead, guideText;
    private AvControl zdQueue;

    private void BuildNodes(RectTransform column, float cw, float ch)
    {
        nodesBox = new FrontBox(column, skin, "Nodes", 0f, 0f, cw, ch, "NODES · NETWORK", AvIcon.Link, FrontLook.Terminal).Tagged("tty3");
        RectTransform b = nodesBox.Rect;
        nodesW = cw; nodesH = ch;
        float secW = cw - 2f * SecX, opsY = ch - 8f - OpsH, guideY = opsY - 8f - GuideH;
        nodesG = FrontVector.Add(b, "Glyphs");
        AvLay.Place(nodesG.rectTransform, 0f, 0f, cw, ch);

        float fw = (secW - 18f) / 4f;
        string[] filterHelp =
        {
            "Every node the network map carries, ours and theirs.", "Only ours: the data centers and EW trucks.", "Only the enemy's nodes.",
            "The enemy nodes a hop reaches now, and the ones your session holds or is hopping.",
        };
        for (int i = 0; i < filterChips.Length; i++)
        {
            NodeFilter f = (NodeFilter)i;
            filterChips[i] = Small(b, FilterWord[i], SecX + i * (fw + 6f), 0f, fw, () => { actions.Touch(); SetFilter(f); }, filterHelp[i]);
        }
        dropAll = Small(b, "DROP ALL", SecX + 10f, 0f, 130f, () => Do(() => actions.DropAll()),
            "Ends your whole session at once: every node you hold is let go without a package and your trace clears. To cash a node in first, BURN it.");
        dropAll.SetStyle(AvButtonStyle.Danger);
        string purgeHelp = "Cut every enemy hold on our own network: lands " + (int)CyberRules.PurgeSeconds + " s after the press, costs " + CyberRules.PurgeCost + " AP, then " +
            (int)CyberRules.PurgeCooldownSeconds + " s to recharge. Each cut intrusion's trace jumps " + (int)CyberRules.PurgeTraceKick + " %.";

        purgeAll = Small(b, "PURGE", SecX + secW - 10f - 140f, 0f, 140f, () => Do(() => { if (breachRow != 0) Pick(breachRow, false); else actions.Purge(); }), purgeHelp);
        purgeAll.SetStyle(AvButtonStyle.Danger);
        this.purgeHelp = purgeHelp;
        float bw = (secW - 28f - 12f) / 3f;
        hop = Small(b, "HOP", SecX + 14f, 0f, bw, () => Do(() => actions.Hop(selected)), "Pick a node first.");
        hop.SetStyle(AvButtonStyle.Primary);
        burn = Small(b, "BURN", SecX + 20f + bw, 0f, bw, () => Do(() => actions.Burn(selected)),
            "Burn this node: post its strike package once and release the node. Your other held nodes stay. Only a node your own session holds.");
        burn.SetStyle(AvButtonStyle.Danger);
        drop = Small(b, "DROP", SecX + 26f + 2f * bw, 0f, bw, () => Do(() => actions.Drop(selected)),
            "Let go of this node without a package. Your other held nodes stay; with none left the session ends. Only a node your own session holds.");
        purge = Small(b, "PURGE", SecX + 14f, 0f, bw, () => Do(() => actions.Purge()), purgeHelp);
        purge.SetStyle(AvButtonStyle.Danger);
        int zdSeconds = (int)OpsRules.ZeroDaySeconds, zdHalved = (int)OpsRules.ZeroDayHalvedSeconds;
        zdQueue = Small(b, "QUEUE", SecX + secW - 8f - 160f, opsY + 4f, 160f,() => { actions.Touch(); actions.Queue(Front.Cyber, ProgrammeId.ZeroDay, 0); },
            "Queues a ZERO-DAY like a build: front funds pay for it, then it runs. Their SAM C2 node nearest the front goes dark: no SAM within 3 km of it launches for " +
            FrontKit.Clock(zdSeconds) + " (" + FrontKit.Clock(zdHalved) + " when one of their EW trucks stands within " + (int)(OpsRules.EwHalveMetres / 1000f) +
            " km). Needs a SAM C2 node of theirs on the map.");
        zdQueue.SetStyle(AvButtonStyle.Primary);

        for (int i = 0; i < MaxNodes; i++)
        {
            int slot = i;
            Image hit = FrontKit.Solid(b, "RowHit" + i, SecX, 0f, secW, NodeRowH, Color.clear);
            AvHit av = AvHit.On(hit);
            av.Click = e => { if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) Do(() => Pick(rowIds[slot], true)); };
            av.Hover = on => hit.color = on ? Phos.WithAlpha(0.1f) : Color.clear;
            hit.gameObject.SetActive(false);
            rowHits[i] = hit;
        }

        sessHead = FrontKit.Mono(b, "SessHead", SecX + 10f, 0f, secW * 0.5f, 18f, 11.5f, TextAlignmentOptions.MidlineLeft, true, 1f);
        sessRight = FrontKit.Mono(b, "SessRight", SecX + secW * 0.4f, 0f, secW * 0.6f - 10f, 18f, 10.5f, TextAlignmentOptions.MidlineRight);
        sessLine = Wrapped(b, "SessLine", SecX + 10f, 0f, secW - 20f, 30f, 10.5f);
        for (int i = 0; i < MaxChips; i++)
        {
            chipText[i] = FrontKit.Mono(b, "Chip" + i, 0f, 0f, 80f, ChipH, 10.5f, TextAlignmentOptions.Midline, true);
            chipText[i].gameObject.SetActive(false);
        }
        traceWord = FrontKit.Mono(b, "TraceWord", SecX + 10f, 0f, 220f, 16f, 11.5f, TextAlignmentOptions.MidlineLeft, true);
        traceEta = FrontKit.Mono(b, "TraceEta", SecX + secW - 10f - 300f, 0f, 300f, 16f, 10.5f, TextAlignmentOptions.MidlineRight, true);
        breachLine = Wrapped(b, "BreachLine", SecX + 30f, 0f, secW - 30f - 160f, 30f, 10.5f, true);

        for (int i = 0; i < MaxNodes; i++)
        {
            rowName[i] = FrontKit.Mono(b, "RowName" + i, SecX + 32f, 0f, 290f, NodeRowH, 11f, TextAlignmentOptions.MidlineLeft, true);
            rowReach[i] = FrontKit.Mono(b, "RowReach" + i, SecX + secW - 8f - 262f, 0f, 262f, NodeRowH, 10.5f, TextAlignmentOptions.MidlineRight);
            rowName[i].gameObject.SetActive(false);
            rowReach[i].gameObject.SetActive(false);
        }
        for (int i = 0; i < BodyLines; i++)
        {
            bodyKey[i] = FrontKit.Mono(b, "BodyKey" + i, SecX + 14f, 0f, KeyW, 14f, 10f, TextAlignmentOptions.TopLeft, false, 1f);
            bodyVal[i] = Wrapped(b, "BodyVal" + i, SecX + 14f + KeyW, 0f, secW - 28f - KeyW, LineH, 10.5f);
        }
        bodyNextText = Wrapped(b, "BodyNext", SecX + 22f, 0f, secW - 36f, 30f, 10.5f, true);
        listMore = FrontKit.Mono(b, "ListMore", SecX + 10f, 0f, secW - 20f, 14f, 10f, TextAlignmentOptions.MidlineLeft);
        listEmpty = Wrapped(b, "ListEmpty", SecX + 10f, 0f, secW - 20f, 30f, 10.5f);

        guideHead = SecHead(b, "GuideHead", guideY);
        guideHead.text = "HOW A SESSION RUNS";
        guideText = Wrapped(b, "Guide", SecX + 10f, guideY + 24f, secW - 20f, GuideH - 28f, 10.5f);
        guideText.text = "1 · HOP A NODE IN REACH OF AN EW TRUCK: " + CyberRules.StartCost + " AP OPENS YOUR SESSION\n"
            + "2 · WHILE YOU HOLD IT, ITS EFFECT RUNS AND YOUR TRACE CLIMBS\n"
            + "3 · HOP ON FROM IT (" + (int)(CyberGraph.ChainReach / 1000f) + " KM) FOR FREE, UP TO " + CyberRules.MaxHeldPerIntrusion + " HELD\n"
            + "4 · BURN A NODE FOR ITS STRIKE PACKAGE · DROP ALL BEFORE THE TRACE FILLS";

        opsHead = SecHead(b, "OpsHead", opsY);
        opsHead.text = "OPERATIONS";
        opsFunds = FrontKit.Mono(b, "OpsFunds", SecX + 190f, opsY + 5f, secW - 190f - 176f, 18f, 10.5f, TextAlignmentOptions.MidlineLeft);
        zdLine = Wrapped(b, "ZeroDay", SecX + 10f, opsY + 31f, secW - 20f, 32f, 10.5f);
        zdLine.text = "<b>ZERO-DAY</b> · THEIR SAM C2 NEAREST THE FRONT GOES DARK: NO SAM WITHIN 3 KM LAUNCHES FOR " + FrontKit.Clock(zdSeconds)
            + " (" + FrontKit.Clock(zdHalved) + " NEAR ONE OF THEIR EW TRUCKS)";
        zdFoot = FrontKit.Mono(b, "ZeroDayFoot", SecX + 10f, opsY + 66f, secW - 20f, 16f, 10.5f, TextAlignmentOptions.MidlineLeft);
        skin.Add(() =>
        {
            guideHead.color = PhosDim; guideText.color = PhosDim; opsHead.color = Amber; opsFunds.color = PhosDim; listMore.color = PhosDim;
            foreach (TMP_Text t in bodyKey) t.color = PhosDim;
        });
    }

    private static bool Passes(NodeFilter f, in NetNodeView nd) =>
        f == NodeFilter.All || (f == NodeFilter.Mine ? nd.Own
            : !nd.Own && (f == NodeFilter.Enemy || nd.State == NetNodeState.InReach || nd.Owner == "YOU" && (nd.State == NetNodeState.Held || nd.State == NetNodeState.Hopping)));

    private bool Shows(NetworkRoomView n, int id)
    {
        int i = IndexOf(n.Nodes, id);
        return i >= 0 && Passes(filter, n.Nodes[i]);
    }

    private void Pick(int id, bool toggle)
    {
        if (last == null) return;
        NetworkRoomView n = last.Network;
        handPicked = true;
        int at = IndexOf(n.Nodes, id);
        if (at >= 0 && !Passes(filter, n.Nodes[at])) filter = NodeFilter.All;
        if (id < 0)
        {
            selOwn = toggle && selOwn == id ? 0 : id;
            if (selOwn != 0) locateId = id;
            Repaint();
            return;
        }
        if (id == selected)
        {
            if (selOwn != 0) { selOwn = 0; Repaint(); }
            else if (toggle) actions.SelectNode(id);
            return;
        }
        selOwn = 0;
        locateId = id;
        actions.SelectNode(id);
    }

    private void SetFilter(NodeFilter f)
    {
        filter = f;
        scroll = 0;
        if (last == null) return;
        NetworkRoomView n = last.Network;
        if (selOwn != 0 && !Shows(n, selOwn)) selOwn = 0;
        if (selOwn == 0 && !(n.SelectedId > 0 && Shows(n, n.SelectedId))) AutoPick(n);
        Repaint();
    }

    private bool AutoPick(NetworkRoomView n)
    {
        int count = Order(n);
        for (int k = 0; k < count; k++)
        {
            NetNodeView nd = n.Nodes[order[k]];
            if (!Passes(filter, nd)) continue;
            if (nd.Own) selOwn = nd.Id;
            else if (nd.Id != n.SelectedId && !(nd.Id == autoSent && n.SelectedId == autoFrom))
            {
                autoSent = nd.Id; autoFrom = n.SelectedId;
                actions.SelectNode(nd.Id);
            }
            return true;
        }
        return false;
    }

    private void AutoPickOnce(NetworkRoomView n)
    {
        if (!handPicked && n.Active && selOwn == 0 && (n.SelectedId == 0 || n.SelectedId == FrontViews.Gone)) AutoPick(n);
    }

    private static int Rank(in NetNodeView nd) =>
        nd.Own ? (nd.Breached ? 80 : 90)
        : nd.State == NetNodeState.Held ? (nd.Owner == "YOU" ? 0 : 40)
        : nd.State == NetNodeState.Hopping ? (nd.Owner == "YOU" ? 1 : 41)
        : nd.State == NetNodeState.InReach ? 10
        : nd.Hops >= 2 ? 10 + nd.Hops
        : 50;

    private int Order(NetworkRoomView n)
    {
        int count = Math.Min(n.Nodes.Count, MaxNodes);
        for (int i = 0; i < count; i++)
        {
            int r = Rank(n.Nodes[i]), k = i;
            while (k > 0 && rankOf[k - 1] > r) { order[k] = order[k - 1]; rankOf[k] = rankOf[k - 1]; k--; }
            order[k] = i; rankOf[k] = r;
        }
        return count;
    }

    private static void Put(RectTransform t, float x, float y, float w, float h)
    {
        Vector2 p = t.anchoredPosition, s = t.sizeDelta;
        if (p.x != x || p.y != -y || s.x != w || s.y != h) AvLay.Place(t, x, y, w, h);
    }

    private static void Show(GameObject go, bool on) { if (go.activeSelf != on) go.SetActive(on); }

    private static int Lines(string s, float w) => string.IsNullOrEmpty(s) ? 1 : Math.Max(1, Mathf.CeilToInt(s.Length * Adv / (w - 24f)));

    private void PaintNodes(FrontRoomView v)
    {
        NetworkRoomView n = v.Network;
        FrontVector g = nodesG;
        g.Clear();
        float secW = nodesW - 2f * SecX;
        nodesBox.SetMeta(n.Active ? n.HasIntrusion ? "SESSION LIVE · TRACE " + n.Trace + " %" : "NO SESSION" : n.Meta, n.HasIntrusion ? HopInk : PhosDim);

        float y = PaintStrip(n, g, NodeTop, secW) + 6f;
        y = PaintBreach(n, g, y, secW);

        int count = Order(n);
        for (int f = 0; f < filterCount.Length; f++) filterCount[f] = 0;
        for (int i = 0; i < count; i++) for (int f = 0; f < filterCount.Length; f++) if (Passes((NodeFilter)f, n.Nodes[i])) filterCount[f]++;
        float fw = (secW - 18f) / 4f;
        for (int f = 0; f < filterChips.Length; f++)
        {
            AvControl c = filterChips[f];
            OpsKit.Label(c, FilterWord[f] + " " + filterCount[f]);
            c.Latched = (int)filter == f;
            Put(c.Rect, SecX + f * (fw + 6f), y, fw, 24f);
        }
        y += 32f;

        listCount = 0;
        for (int k = 0; k < count; k++) if (Passes(filter, n.Nodes[order[k]])) vis[listCount++] = order[k];
        int open = selOwn != 0 ? selOwn : n.SelectedId > 0 && Shows(n, n.SelectedId) ? n.SelectedId : 0;
        float bodyH = open != 0 ? Body(v, n, open, secW) : 0f;
        bool follow = open != lastOpen;
        lastOpen = open;
        scroll = Mathf.Clamp(scroll, 0, Math.Max(0, listCount - 1));

        float bottom = nodesH - 8f - OpsH - 8f, ry;
        int shown = Measure(n, scroll, open, bodyH, y + 4f, bottom, out listMoreBelow, out ry);
        int oi = -1;
        for (int k = 0; k < listCount && follow; k++) if (n.Nodes[vis[k]].Id == open) oi = k;
        if (oi >= 0 && (oi < scroll || oi >= scroll + shown))
        {
            scroll = oi;
            while (scroll > 0 && oi < scroll - 1 + Measure(n, scroll - 1, open, bodyH, y + 4f, bottom, out _, out _)) scroll--;
            shown = Measure(n, scroll, open, bodyH, y + 4f, bottom, out listMoreBelow, out ry);
        }
        bool more = scroll > 0 || listMoreBelow;
        string note = count == 0 && !n.Active ? n.Next
            : filter != NodeFilter.Mine && filterCount[(int)NodeFilter.Enemy] == 0 ? Unsighted
            : listCount > 0 ? ""
            : filter == NodeFilter.Mine ? "NONE OF OURS STANDS · BUILD A DATA CENTER ON INFRASTRUCTURE"
            : "NO NODE MATCHES " + FilterWord[(int)filter] + " · ALL SHOWS EVERY ONE";
        int noteLines = note.Length > 0 ? Math.Min(3, Lines(note, secW - 20f)) : 0;

        float wellEnd = Math.Min(bottom, ry + (more ? 18f : 0f) + (noteLines > 0 ? noteLines * LineH + 12f : 0f) + 2f);
        float guideY = wellEnd + 8f;
        bool guide = guideY + GuideH + 8f + OpsH + 8f <= nodesH;
        float opsY = Math.Min(nodesH - 8f - OpsH, (guide ? guideY + GuideH : wellEnd) + 8f);
        Slab(g, SecX, y, secW, wellEnd - y, Phos);

        ry = y + 4f;
        bool bodyShown = false;
        for (int k = scroll, slot = 0; slot < shown; k++, slot++)
        {
            NetNodeView nd = n.Nodes[vis[k]];
            bool isOpen = nd.Id == open;
            float h = NodeRowH + (isOpen ? bodyH : 0f);
            Row(n, nd, slot, ry, h, isOpen, secW, g);
            if (isOpen) { PlaceBody(ry + NodeRowH, secW, g); bodyShown = true; }
            ry += h + 2f;
        }
        for (int i = shown; i < MaxNodes; i++) { Show(rowHits[i].gameObject, false); Show(rowName[i].gameObject, false); Show(rowReach[i].gameObject, false); }
        if (!bodyShown) HideBody();

        Show(listMore.gameObject, more);
        if (more)
        {
            Put(listMore.rectTransform, SecX + 10f, ry, secW - 20f, 14f);
            FrontKit.Set(listMore, "ROWS " + (scroll + 1) + "-" + (scroll + shown) + " OF " + listCount + " · WHEEL SCROLLS", PhosDim);
            ry += 18f;
        }
        Show(listEmpty.gameObject, noteLines > 0);
        if (noteLines > 0)
        {
            Put(listEmpty.rectTransform, SecX + 10f, ry + 6f, secW - 20f, noteLines * LineH + 2f);
            FrontKit.Set(listEmpty, note, PhosDim);
        }

        Show(guideText.gameObject, guide);
        Show(guideHead.gameObject, guide);
        if (guide)
        {
            Slab(g, SecX, guideY, secW, GuideH, PhosDim);
            Put(guideHead.rectTransform, SecX + 10f, guideY + 5f, 178f, 18f);
            Put(guideText.rectTransform, SecX + 10f, guideY + 24f, secW - 20f, GuideH - 28f);
        }
        PaintOps(v, n, g, opsY, secW);
        g.Flush();
    }

    private int Measure(NetworkRoomView n, int from, int open, float bodyH, float top, float bottom, out bool below, out float end)
    {
        float ry = top;
        int shown = 0;
        below = false;
        for (int k = from; k < listCount; k++)
        {
            float h = NodeRowH + (n.Nodes[vis[k]].Id == open ? bodyH : 0f), reserve = k + 1 < listCount || from > 0 ? 18f : 0f;
            if (shown > 0 && ry + h > bottom - reserve) { below = true; break; }
            ry += h + 2f;
            shown++;
        }
        end = ry;
        return shown;
    }

    private void Row(NetworkRoomView n, in NetNodeView nd, int slot, float y, float h, bool isOpen, float secW, FrontVector g)
    {
        Image hit = rowHits[slot];
        Show(hit.gameObject, true);
        Put(hit.rectTransform, SecX, y, secW, NodeRowH);
        rowIds[slot] = nd.Id;
        if (isOpen)
        {
            g.Rect(SecX, y, secW, h, Phos.WithAlpha(0.07f));
            g.Frame(SecX, y, secW, h, 1.2f, Phos.WithAlpha(0.85f));
            g.Rect(SecX, y, 3f, h, Phos);
            g.Rect(SecX + 3f, y + NodeRowH - 1f, secW - 3f, 1f, Phos.WithAlpha(0.35f));
        }
        else
        {
            g.Rect(SecX, y, secW, NodeRowH, Glass.WithAlpha(0.8f));
            g.Rect(SecX, y + NodeRowH - 1f, secW, 1f, Phos.WithAlpha(0.14f));
        }
        Vector2 c0 = new Vector2(SecX + 17f, y + NodeRowH * 0.5f);
        Color k;
        g.Disc(c0, 9f, Glass, 6);
        if (nd.Own)
        {
            NetAnchorView a = n.Anchors[nd.AnchorAt];
            k = OwnInk(a);
            if (a.Packing) DashedHex(g, c0, 9f, k); else Hex(g, c0, 9f, k, 1.6f);
            if (a.Kind == AnchorKind.EwTruck) g.Disc(c0, 2.6f, k, 8); else Glyph(g, NodeKind.DataCenter, c0, 5f, k, 1.1f);
            if (a.Health == AnchorHealth.Down) FrontKit.Cross(g, c0, 6f, TraceRed);
            if (nd.Breached) Flag(g, c0 + new Vector2(7f, -3f), 10f, TraceRed);
        }
        else
        {
            k = NodeInk(nd);
            Hex(g, c0, 9f, k.WithAlpha(0.5f), 1f);
            Glyph(g, nd.Kind, c0, 5.5f, k, 1.3f);
            if (AllyHeld(nd)) g.Ring(c0, 12f, 1f, k, 20, 1f, 1f);
        }
        TMP_Text name = rowName[slot], reach = rowReach[slot];
        Show(name.gameObject, true);
        Show(reach.gameObject, true);
        Put(name.rectTransform, SecX + 32f, y, 290f, NodeRowH);
        Put(reach.rectTransform, SecX + secW - 8f - 262f, y, 262f, NodeRowH);
        string nm = nd.Label + (nd.Own ? " · MINE" : "") + (string.IsNullOrEmpty(nd.Place) ? "" : " · " + nd.Place);
        bool dim = !nd.Own && nd.State == NetNodeState.OutOfReach && nd.Hops == 0 && !isOpen;
        FrontKit.Set(name, Fit(name, nm, 290f), dim ? OutInk : Bright);
        string word = ReachWord(n, nd, last.Now, out Color rk);
        FrontKit.Set(reach, Fit(reach, word, 262f), rk);
    }

    private string ReachWord(NetworkRoomView n, in NetNodeView nd, float now, out Color k)
    {
        if (nd.Own)
        {
            NetAnchorView a = n.Anchors[nd.AnchorAt];
            if (nd.Breached) { k = TraceRed; return "BREACHED · AN ENEMY INSIDE"; }
            if (a.Health == AnchorHealth.Down) { k = TraceRed; return a.Kind == AnchorKind.EwTruck ? "DOWN" : "LOST"; }
            if (a.Kind == AnchorKind.DataCenter)
            {
                k = a.Health == AnchorHealth.Damaged ? Amber : Phos;
                string runs = CenterOf(n, a.Slot, out InfraCenterView c) && c.Runs.Length > 0 ? " · " + c.Runs : "";
                return (a.Health == AnchorHealth.Damaged ? "DAMAGED" : "CLEAN") + runs;
            }
            if (a.Packing) { k = Amber; int left = PackLeft(a.Slot, now); return "PACKING UP" + (left >= 0 ? " · ~" + FrontKit.Clock(left) : ""); }
            if (a.LockLeft > 0) { k = TraceRed; return "TRACED · LOCKED " + FrontKit.Clock(a.LockLeft); }
            k = a.Health == AnchorHealth.Damaged ? Amber : Phos;
            return (a.Health == AnchorHealth.Damaged ? "DAMAGED" : "LIVE") + (TruckOf(n, a.Slot, out InfraTruckView t) ? " · " + t.InReach + " IN REACH" : "");
        }
        bool you = nd.Owner == "YOU" || nd.Owner.Length == 0;
        switch (nd.State)
        {
            case NetNodeState.Held: k = you ? Phos : Ally; return you ? "HELD" : "HELD · " + nd.Owner;
            case NetNodeState.Hopping: k = you ? HopInk : Ally; return "HOPPING " + nd.HopPct + " %" + (you ? "" : " · " + nd.Owner);
            case NetNodeState.InReach: { k = Amber; string via = Via(n, nd); return via.Length > 0 ? "IN REACH VIA " + via : "IN REACH"; }
            case NetNodeState.Traced: k = TraceRed; return "TRACED";
        }
        if (nd.Hops >= 2) { k = PhosDim; return nd.Hops + " HOPS"; }
        k = OutInk;
        return nd.SourceKm >= 0f ? "OUT OF REACH · " + Mathf.RoundToInt(nd.SourceKm) + " KM" : "OUT OF REACH";
    }

    private static string Via(NetworkRoomView n, in NetNodeView nd)
    {
        if (nd.FromAnchor >= 0 && nd.FromAnchor < n.Anchors.Count) return n.Anchors[nd.FromAnchor].Label;
        int at = nd.FromNode >= 0 ? IndexOf(n.Nodes, nd.FromNode) : -1;
        return at >= 0 ? n.Nodes[at].Label : "";
    }

    private static bool TruckOf(NetworkRoomView n, int slot, out InfraTruckView t)
    {
        foreach (InfraTruckView x in n.Trucks) if (x.Ordinal == slot && x.State != InfraState.Building) { t = x; return true; }
        t = default;
        return false;
    }

    private static bool CenterOf(NetworkRoomView n, int slot, out InfraCenterView c)
    {
        foreach (InfraCenterView x in n.Centers) if (x.Slot == slot && x.State != InfraState.Building) { c = x; return true; }
        c = default;
        return false;
    }

    private void Line(string key, string val)
    {
        if (bodyN >= BodyLines) return;
        bodyK[bodyN] = key; bodyV[bodyN++] = val ?? "";
    }

    private float Body(FrontRoomView v, NetworkRoomView n, int open, float secW)
    {
        bodyN = 0; bodyButtons = 0;
        int at = IndexOf(n.Nodes, open);
        if (at < 0) return 0f;
        NetNodeView nd = n.Nodes[at];
        if (!nd.Own)
        {
            NetDossierView d = n.Dossier;
            Line("HOLD", d.Hold);
            Line("HOP", d.Hop);
            Line("BURN", d.Burn);
            if (n.CanDrop) Line("DROP", d.Drop);
            bool poor = d.Has && n.CanHop && d.HopCost > v.Allocation;
            if (poor && (d.HopCost != poorCost || v.Allocation != poorHave)) { poorCost = d.HopCost; poorHave = v.Allocation; poorNote = "BLOCKED · NEEDS " + d.HopCost + " AP · YOU HAVE " + v.Allocation; }
            bodyNext = poor ? poorNote : d.Next ?? "";
            bodyInk = Tone(poor ? AvState.Caution : d.NextTone);
            bodyButtons = 1;
            hop.Interactable = n.CanHop && !poor;
            burn.Interactable = n.CanBurn;
            drop.Interactable = n.CanDrop;
            string help = d.Has ? "Hop to this node. " + d.Hop + ". The host charges exactly this quote. Going deeper from a node your session holds is free." : "Pick a node first.";
            if (help != hopHelpShown) { hopHelpShown = help; hop.Help = help; }
        }
        else
        {
            NetAnchorView a = n.Anchors[nd.AnchorAt];
            if (a.Kind == AnchorKind.EwTruck)
            {
                TruckOf(n, a.Slot, out InfraTruckView t);
                Line("REACH", t.InReachWord);
                Line("TRACE", t.TraceWord);
                Line("WHERE", t.Grid);
                bodyNext = a.Health == AnchorHealth.Down ? "DOWN · DEPLOY TRUCK ON INFRASTRUCTURE BUILDS ANOTHER"
                    : a.Packing ? "OFFLINE WHILE IT PACKS UP · NO REACH UNTIL IT REDEPLOYS"
                    : a.LockLeft > 0 ? "TRACED · NO NEW SESSION STARTS FROM IT FOR " + FrontKit.Clock(a.LockLeft)
                    : "HACKS START INSIDE ITS RING · RELOCATE ON INFRASTRUCTURE MOVES IT";
                bodyInk = a.Health == AnchorHealth.Down || a.LockLeft > 0 ? TraceRed : a.Packing ? Amber : PhosDim;
            }
            else
            {
                CenterOf(n, a.Slot, out InfraCenterView c);
                Line("DOES", (c.Runs ?? "") + (string.IsNullOrEmpty(c.Effect) ? "" : " · " + c.Effect) + " · EACH DATA CENTER RUNS ONE TRUCK");
                Line("WHERE", c.Place);
                if (nd.Breached)
                {
                    Line("BREACH", "AN ENEMY SESSION HOLDS IT RIGHT NOW");
                    bodyNext = "PURGE CUTS EVERY ENEMY HOLD ON OUR NET: " + CyberRules.PurgeCost + " AP, LANDS " + (int)CyberRules.PurgeSeconds + " S AFTER THE PRESS";
                    bodyInk = TraceRed;
                    bodyButtons = 2;
                }
                else
                {
                    bodyNext = a.Health == AnchorHealth.Down ? "LOST · REBUILD IT ON INFRASTRUCTURE" : "CLEAN · NO ENEMY INSIDE";
                    bodyInk = a.Health == AnchorHealth.Down ? TraceRed : PhosDim;
                }
            }
        }
        float valW = secW - 28f - KeyW, h = 4f;
        for (int i = 0; i < bodyN; i++) h += Lines(bodyV[i], valW) * LineH + 3f;
        h += Lines(bodyNext, secW - 36f) * LineH + 6f;
        if (bodyButtons != 0) h += 30f;
        return h + 4f;
    }

    private void PlaceBody(float top, float secW, FrontVector g)
    {
        float valW = secW - 28f - KeyW, by = top + 4f;
        for (int i = 0; i < BodyLines; i++)
        {
            bool on = i < bodyN;
            Show(bodyKey[i].gameObject, on);
            Show(bodyVal[i].gameObject, on);
            if (!on) continue;
            int ln = Lines(bodyV[i], valW);
            Put(bodyKey[i].rectTransform, SecX + 14f, by + 1f, KeyW, 14f);
            Put(bodyVal[i].rectTransform, SecX + 14f + KeyW, by, valW, ln * LineH + 2f);
            FrontKit.Set(bodyKey[i], bodyK[i], PhosDim);
            FrontKit.Set(bodyVal[i], bodyV[i], Bright);
            by += ln * LineH + 3f;
        }
        int nl = Lines(bodyNext, secW - 36f);
        Show(bodyNextText.gameObject, true);
        Put(bodyNextText.rectTransform, SecX + 22f, by + 1f, secW - 36f, nl * LineH + 2f);
        FrontKit.Set(bodyNextText, bodyNext, bodyInk);
        g.Rect(SecX + 14f, by + 2f, 3f, nl * LineH - 1f, bodyInk);
        by += nl * LineH + 6f;
        float bw = (secW - 28f - 12f) / 3f;
        Show(hop.Rect.gameObject, bodyButtons == 1);
        Show(burn.Rect.gameObject, bodyButtons == 1);
        Show(drop.Rect.gameObject, bodyButtons == 1);
        Show(purge.Rect.gameObject, bodyButtons == 2);
        if (bodyButtons == 1)
        {
            Put(hop.Rect, SecX + 14f, by, bw, 24f);
            Put(burn.Rect, SecX + 20f + bw, by, bw, 24f);
            Put(drop.Rect, SecX + 26f + 2f * bw, by, bw, 24f);
        }
        else if (bodyButtons == 2)
        {
            Put(purge.Rect, SecX + 14f, by, bw, 24f);
            OpsKit.Label(purge, last.Network.PurgeLabel);
            OpsKit.Enable(purge, last.Network.CanPurge);
        }
    }

    private void HideBody()
    {
        for (int i = 0; i < BodyLines; i++) { Show(bodyKey[i].gameObject, false); Show(bodyVal[i].gameObject, false); }
        Show(bodyNextText.gameObject, false);
        Show(hop.Rect.gameObject, false); Show(burn.Rect.gameObject, false); Show(drop.Rect.gameObject, false); Show(purge.Rect.gameObject, false);
    }

    private static int Depth(NetworkRoomView n, int i)
    {
        int d = 1;
        for (; d < MaxChips; d++)
        {
            int f = n.Nodes[i].FromNode >= 0 ? IndexOf(n.Nodes, n.Nodes[i].FromNode) : -1;
            if (f < 0) break;
            i = f;
        }
        return d;
    }

    private void ChainOf(NetworkRoomView n)
    {
        chipCount = 0; chainAnchor = -1;
        if (!n.HasIntrusion) return;
        int target = -1, best = -1;
        for (int i = 0; i < n.Nodes.Count; i++)
        {
            NetNodeView nd = n.Nodes[i];
            if (nd.Own || nd.Owner != "YOU" || nd.State != NetNodeState.Held && nd.State != NetNodeState.Hopping) continue;
            int depth = Depth(n, i) + (nd.State == NetNodeState.Hopping ? 100 : 0);
            if (depth > best) { best = depth; target = i; }
        }
        if (target < 0) return;
        int len = 0, cur = target;
        while (len < MaxChips - 1)
        {
            walk[len++] = cur;
            NetNodeView nd = n.Nodes[cur];
            int from = nd.FromNode >= 0 ? IndexOf(n.Nodes, nd.FromNode) : -1;
            if (from < 0 || Array.IndexOf(walk, from, 0, len) >= 0)
            {
                if (nd.FromAnchor >= 0 && nd.FromAnchor < n.Anchors.Count) chainAnchor = nd.FromAnchor;
                break;
            }
            cur = from;
        }
        if (chainAnchor >= 0) { chipWord[chipCount] = n.Anchors[chainAnchor].Label; chipAt[chipCount] = -1; chipKind[chipCount++] = 1; }
        for (int k = len - 1; k >= 0 && chipCount < MaxChips; k--)
        {
            NetNodeView nd = n.Nodes[walk[k]];
            bool hopping = nd.State == NetNodeState.Hopping;
            chipWord[chipCount] = nd.Label + (hopping ? " " + nd.HopPct + " %" : " HELD");
            chipAt[chipCount] = walk[k];
            chipKind[chipCount++] = (byte)(hopping ? 3 : 2);
        }
    }

    private static void Chip(FrontVector g, float x, float y, float w, Color k, bool dashed, float fill)
    {
        g.Rect(x, y, w, ChipH, k.WithAlpha(0.13f));
        if (fill >= 0f) g.Rect(x, y, w * fill, ChipH, k.WithAlpha(0.2f));
        g.Rect(x, y, 3f, ChipH, k);
        if (!dashed) { g.Frame(x, y, w, ChipH, 1.2f, k); return; }
        g.Dashed(new Vector2(x, y + 0.6f), new Vector2(x + w, y + 0.6f), 1.2f, k, 4f, 3f);
        g.Dashed(new Vector2(x, y + ChipH - 0.6f), new Vector2(x + w, y + ChipH - 0.6f), 1.2f, k, 4f, 3f);
        g.Rect(x + w - 1.2f, y, 1.2f, ChipH, k);
    }

    private static Color TraceInk(float pct) => pct >= 60f ? TraceRed : pct >= 25f ? Amber : Phos;

    private float PaintStrip(NetworkRoomView n, FrontVector g, float y, float secW)
    {
        float x = SecX, x0 = x + 10f, x1 = x + secW - 10f;
        bool live = n.HasIntrusion;
        Put(sessHead.rectTransform, x0, y + 4f, secW * 0.5f, 18f);
        Put(sessRight.rectTransform, x + secW * 0.4f, y + 4f, secW * 0.6f - 10f, 18f);
        Show(traceWord.gameObject, live); Show(traceEta.gameObject, live); Show(dropAll.Rect.gameObject, live);
        if (!live)
        {
            for (int i = 0; i < MaxChips; i++) Show(chipText[i].gameObject, false);
            string line = n.Next ?? "";
            int ln = Math.Min(2, Lines(line, secW - 20f));
            float h = 30f + ln * LineH;
            Slab(g, x, y, secW, h, PhosDim);
            FrontKit.Set(sessHead, "SESSION · IDLE", PhosDim);
            FrontKit.Set(sessRight, n.Sessions > 0 ? n.Sessions + " ALLY SESSION" + (n.Sessions == 1 ? "" : "S") + " RUNNING" : n.Active ? "NO SESSION RUNNING" : "OFFLINE", PhosDim);
            Put(sessLine.rectTransform, x0, y + 24f, secW - 20f, ln * LineH + 2f);
            FrontKit.Set(sessLine, line, Tone(n.NextTone));
            return y + h;
        }

        ChainOf(n);
        float cx = x0, cy = y + 26f;
        int rows = 1;
        for (int i = 0; i < chipCount; i++)
        {
            chipW[i] = chipWord[i].Length * Adv + 18f;
            if (i > 0 && cx + chipW[i] > x1) { rows++; cy += ChipStep; cx = x0 + ChipGap; }
            chipX[i] = cx; chipY[i] = cy;
            cx += chipW[i] + ChipGap;
        }
        float traceY = y + 26f + rows * ChipStep, barY = traceY + 19f, actY = barY + 16f;
        string next = n.Next ?? "";
        int nl = Math.Min(2, Lines(next, secW - 160f));
        float h2 = actY - y + Math.Max(24f, nl * LineH + 2f) + 8f;
        Slab(g, x, y, secW, h2, HopInk);
        FrontKit.Set(sessHead, "SESSION · LIVE" + (n.Operator.Length > 0 ? " · " + n.Operator : ""), Bright);
        int up = CyberRules.Upkeep(n.YourHeld, n.CentersUp > 0);
        FrontKit.Set(sessRight, n.YourHeld + " / " + CyberRules.MaxHeldPerIntrusion + " HELD · " + (up > 0 ? "UPKEEP " + up + " AP / " + CyberRules.UpkeepSeconds + " S" : "NO UPKEEP"), PhosDim);

        NetAnchorView anc = chainAnchor >= 0 ? n.Anchors[chainAnchor] : default;
        for (int i = 0; i < MaxChips; i++)
        {
            TMP_Text t = chipText[i];
            if (i >= chipCount) { Show(t.gameObject, false); continue; }
            byte kind = chipKind[i];
            Color k = kind == 3 ? HopInk : kind == 1 ? (anc.LockLeft > 0 || anc.Health == AnchorHealth.Down ? TraceRed : anc.Health == AnchorHealth.Damaged ? Amber : Phos) : Phos;
            float fill = kind == 3 ? Mathf.Clamp01(n.Nodes[chipAt[i]].HopPct / 100f) : -1f;
            Chip(g, chipX[i], chipY[i], chipW[i], k, kind == 3, fill);
            if (i > 0)
            {
                bool wrapped = chipY[i] > chipY[i - 1];
                float my = chipY[i] + ChipH * 0.5f;
                Vector2 a = wrapped ? new Vector2(x0 + 2f, my) : new Vector2(chipX[i - 1] + chipW[i - 1] + 2f, my), b = new Vector2(chipX[i] - 2f, my);
                if (kind == 3) g.Dashed(a, b - new Vector2(5f, 0f), 1.6f, k, 4f, 3f); else g.Line(a, b - new Vector2(4f, 0f), 1.6f, k);
                g.Tri(b, b + new Vector2(-6f, -4f), b + new Vector2(-6f, 4f), k);
                if (kind != 3) { float f = (last.Now * 0.5f + i * 0.31f) % 1f; g.Disc(Vector2.Lerp(a, b - new Vector2(6f, 0f), f), 1.8f, Bright, 8); }
            }
            Show(t.gameObject, true);
            Put(t.rectTransform, chipX[i], chipY[i], chipW[i], ChipH);
            FrontKit.Set(t, chipWord[i], k);
        }

        float trace = n.Trace, bw = x1 - x0;
        Color tk = TraceInk(trace);
        Put(traceWord.rectTransform, x0, traceY, 220f, 16f);
        Put(traceEta.rectTransform, x1 - 300f, traceY, 300f, 16f);
        FrontKit.Set(traceWord, "TRACE " + n.Trace + " %", tk);
        FrontKit.Set(traceEta, n.Stale ? "STALE · HOST DATA " + n.AgeSeconds + " S" : n.EstTraceSeconds >= 0 ? "TRACED IN ~" + FrontKit.Clock(n.EstTraceSeconds) : "TRACE HOLDING",
            n.Stale ? TraceRed : n.EstTraceSeconds >= 0 ? tk : PhosDim);
        g.Rect(x0, barY, bw, 8f, TraceRed.WithAlpha(0.12f));
        g.Frame(x0, barY, bw, 8f, 1f, PhosDim.WithAlpha(0.4f));
        g.Rect(x0, barY, bw * Mathf.Clamp01(trace / 100f), 8f, tk);
        g.Rect(x0 + bw * 0.25f, barY - 3f, 1f, 14f, PhosDim.WithAlpha(0.8f));
        g.Rect(x0 + bw * 0.6f, barY - 3f, 1f, 14f, PhosDim.WithAlpha(0.8f));

        Put(dropAll.Rect, x0, actY, 130f, 24f);
        OpsKit.Enable(dropAll, true);
        Put(sessLine.rectTransform, x0 + 140f, actY + (nl == 1 ? 4f : 0f), secW - 160f, nl * LineH + 2f);
        FrontKit.Set(sessLine, next, Tone(n.NextTone));
        return y + h2;
    }

    private float PaintBreach(NetworkRoomView n, FrontVector g, float y, float secW)
    {
        bool on = n.Breaches > 0 || n.ThreatWord == "PURGING";
        Show(breachLine.gameObject, on);
        Show(purgeAll.Rect.gameObject, on);
        breachRow = 0;
        if (!on) return y;
        string where = "";
        foreach (NetNodeView nd in n.Nodes) if (nd.Own && nd.Breached) { breachRow = nd.Id; where = nd.Label; break; }
        string cost = CyberRules.PurgeCost + " AP, LANDS " + (int)CyberRules.PurgeSeconds + " S AFTER THE PRESS";
        string s = n.Breaches == 0 ? "PURGE UNDER WAY · EVERY ENEMY HOLD ON OUR NET IS CUT WHEN IT LANDS"
            : breachRow != 0 ? n.ThreatNote + " · PURGE IT ON " + where + " BELOW: " + cost
            : n.ThreatNote + " · PURGE CUTS EVERY ONE: " + cost;
        float tw = secW - 30f - 160f;
        int ln = Math.Min(2, Lines(s, tw));
        float h = Math.Max(24f, ln * LineH + 2f) + 12f;
        Slab(g, SecX, y, secW, h, TraceRed);
        Flag(g, new Vector2(SecX + 14f, y + h - 8f), 14f, TraceRed);
        Put(breachLine.rectTransform, SecX + 30f, y + (ln == 1 ? 10f : 6f), tw, ln * LineH + 2f);
        FrontKit.Set(breachLine, s, TraceRed);
        Put(purgeAll.Rect, SecX + secW - 10f - 140f, y + (h - 24f) * 0.5f, 140f, 24f);
        OpsKit.Label(purgeAll, breachRow != 0 ? "OPEN " + where : n.PurgeLabel);
        OpsKit.Enable(purgeAll, breachRow != 0 || n.CanPurge);
        if (breachHelpFor != breachRow)
        {
            breachHelpFor = breachRow;
            purgeAll.Help = breachRow != 0 ? "Opens " + where + " in the list below: its row carries PURGE." : purgeHelp;
        }
        return y + h + 6f;
    }

    private void PaintOps(FrontRoomView v, NetworkRoomView n, FrontVector g, float opsY, float secW)
    {
        Slab(g, SecX, opsY, secW, OpsH, Amber);
        Put(opsHead.rectTransform, SecX + 10f, opsY + 5f, 178f, 18f);
        Put(opsFunds.rectTransform, SecX + 190f, opsY + 5f, secW - 190f - 176f, 18f);
        Put(zdQueue.Rect, SecX + secW - 8f - 160f, opsY + 4f, 160f, 24f);
        Put(zdLine.rectTransform, SecX + 10f, opsY + 31f, secW - 20f, 32f);
        Put(zdFoot.rectTransform, SecX + 10f, opsY + 66f, secW - 20f, 16f);
        bool wait = FrontViews.IsWaiting(v.Row);
        FrontKit.Set(opsFunds, wait ? "FRONT FUNDS —" : "FRONT FUNDS " + v.Row.Budget, PhosDim);
        FrontOfferView zd = n.ZeroDay;
        OpsKit.Label(zdQueue, "QUEUE · " + Mathf.RoundToInt(zd.Cost));
        OpsKit.Enable(zdQueue, string.IsNullOrEmpty(zd.Refusal));
        int queued = 0;
        FrontQueueView first = default;
        for (int i = 0; i < v.Queue.Count && i < v.Row.Queue.Count; i++)
            if (v.Row.Queue[i].Id == ProgrammeId.ZeroDay) { if (queued++ == 0) first = v.Queue[i]; }
        string foot;
        Color ink;
        if (queued > 0)
        {
            foot = (first.Building ? FrontPanels.Clocked("ZERO-DAY RUNS IN ", first.BuildLeft, "ZERO-DAY ROLLING OUT") : "ZERO-DAY QUEUED · FUNDING " + Mathf.RoundToInt(Mathf.Clamp01(first.Progress) * 100f) + " % · FRONT FUNDS PAY IT")
                + (queued > 1 ? " · " + (queued - 1) + " MORE QUEUED" : "");
            ink = first.Building ? Amber : HopInk;
        }
        else if (!string.IsNullOrEmpty(zd.Refusal)) { foot = "ZERO-DAY · " + zd.Refusal; ink = Amber; }
        else { foot = "FRONT FUNDS PAY " + Mathf.RoundToInt(zd.Cost) + ", THEN IT RUNS · THE HOST PICKS THE SAM C2"; ink = PhosDim; }
        FrontKit.Set(zdFoot, FrontKit.Fit(zdFoot, foot, 10.5f), ink);
    }
}
