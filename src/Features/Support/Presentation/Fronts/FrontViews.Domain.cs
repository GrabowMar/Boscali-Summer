using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Presentation.Fronts;

internal static partial class FrontViews
{
    private static readonly IFormatProvider NetFmt = System.Globalization.CultureInfo.InvariantCulture;
    private const int StaleAfterSeconds = 20;

    private static readonly string[] HostWords = { "vesper", "cobalt", "nova", "tundra", "ember", "quartz", "sable", "harbor", "falcon", "onyx", "lumen", "basalt", "cinder", "mistral", "zenith", "argon" };

    private static string NodeTag(NodeKind kind, int id) => CyberNetWords.Code(kind) + "-" + id.ToString("00", NetFmt);

    private static string NodeLabel(in CyberNodeRow n) => NodeTag(n.Kind, n.Id);

    private static string NodeHandle(NodeKind kind, int id) => NodeTag(kind, id).ToLowerInvariant() + "." + HostWords[(id & int.MaxValue) % HostWords.Length];

    private static string TruckTag(int ordinal) => "EW-" + (ordinal + 1);

    private static string Km(float metres) => (metres / 1000f).ToString("0.#", NetFmt);

    private static string NoTruck(bool dataCenter) => dataCenter ? "DEPLOY AN EW TRUCK ON INFRASTRUCTURE" : "BUILD A DATA CENTER, THEN DEPLOY AN EW TRUCK";

    public const string NoCamp = "BUILD A CAMP";

    private static float Dist(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static string Who(string owner) => owner == "ALLY" ? "AN ALLY" : owner + " (ALLY)";

    private static string HoldWords(NodeKind kind)
    {
        CyberEffect e = CyberPackages.Hold(new CyberNode(0, kind, 0f, 0f, 0u, 0f, 0), 0);
        switch (e.Kind)
        {
            case EffectKind.RadarJam: return "JAMS THAT RADAR · ITS RANGE -" + Mathf.RoundToInt((1f - e.Factor) * 100f) + " % WHILE HELD";
            case EffectKind.SamBlock: return "SAMS WITHIN " + Km(e.Radius) + " KM CANNOT LAUNCH WHILE HELD";
            case EffectKind.RelaySilence: return "SIGHTINGS WITHIN " + Km(e.Radius) + " KM ARE NOT SHARED WHILE HELD";
            case EffectKind.BirdJam: return "ENEMY SPACE COOLDOWN +" + Mathf.RoundToInt((e.Factor - 1f) * 100f) + " %, OPTICAL -" + Mathf.RoundToInt((1f - CyberEffectBook.BirdOpticalFactor) * 100f) + " % WHILE HELD";
            default: return "ENEMY INTRUSIONS TRACE +" + Mathf.RoundToInt((e.Factor - 1f) * 100f) + " % FASTER WHILE HELD";
        }
    }

    private static string BurnWords(NodeKind kind, bool exploit, bool lastNode)
    {
        if (!CyberPackages.TryOf(kind, out PackageDef def)) return "NO STRIKE PACKAGE FOR THIS NODE";
        return "POSTS " + def.Label + " · " + def.Payoff(exploit) + " · " + (lastNode ? "ENDS YOUR SESSION" : "RELEASES THE NODE");
    }

    private static string HopWords(NodeKind kind, bool starts, bool exploit, int heldNow, bool dataCenterUp, out int cost)
    {
        cost = starts ? CyberRules.StartCostOf(exploit) : 0;
        float rate = (CyberRules.HopTraceRate + CyberRules.HeldTraceRate * heldNow) * (dataCenterUp ? CyberRules.DataCenterTraceFactor : 1f);
        return (starts ? "START " + cost + " AP" : "DEEPER · FREE") + " · " + CyberRules.HopSeconds(kind, exploit).ToString("0.#", NetFmt) + " S HOP · TRACE ~+" + rate.ToString("0.#", NetFmt) + " %/S" + (exploit ? " · EXPLOIT" : "");
    }

    private static bool Nearest(List<EwSource> trucks, List<CyberNode> mineNodes, bool have, float x, float z, int skipId, out string src, out float dist, out float range)
    {
        src = ""; dist = float.MaxValue; range = 0f;
        if (have)
        {
            for (int i = 0; i < mineNodes.Count; i++)
            {
                if (mineNodes[i].Id == skipId) continue;
                float d = Dist(mineNodes[i].X, mineNodes[i].Z, x, z);
                if (d < dist) { dist = d; src = NodeTag(mineNodes[i].Kind, mineNodes[i].Id); range = CyberGraph.ChainReach; }
            }
        }
        else
        {
            for (int i = 0; i < trucks.Count; i++)
            {
                float d = Dist(trucks[i].X, trucks[i].Z, x, z);
                if (d < dist) { dist = d; src = TruckTag(trucks[i].Index); range = trucks[i].Reach; }
            }
        }
        return src.Length > 0;
    }

    private static bool Chain(CyberStateData s, int nodeId, out CyberIntrusionRow row, out int fromNode, out int truck)
    {
        row = default; fromNode = -1; truck = -1;
        foreach (CyberIntrusionRow x in s.Intrusions)
        {
            int at = x.Held == null ? -1 : Array.IndexOf(x.Held, nodeId);
            if (at < 0 && !(x.Phase == IntrusionPhase.Hopping && x.HopTarget == nodeId)) continue;
            int count = x.Held == null ? 0 : x.Held.Length, prev = at >= 0 ? at - 1 : count - 1;
            if (prev >= 0) fromNode = x.Held[prev]; else truck = x.Truck;
            row = x;
            return true;
        }
        return false;
    }

    private static string PathOf(CyberStateData s, in CyberIntrusionRow x, int nodeId)
    {
        string p = TruckTag(x.Truck);
        if (x.Held != null)
            for (int i = 0; i < x.Held.Length; i++)
            {
                p += " > " + (TryNode(s, x.Held[i], out CyberNodeRow hn) ? NodeTag(hn.Kind, hn.Id) : "#" + x.Held[i]);
                if (x.Held[i] == nodeId) return p;
            }
        return p + " > " + (TryNode(s, nodeId, out CyberNodeRow tn) ? NodeTag(tn.Kind, tn.Id) : "#" + nodeId);
    }

    private static byte HopPercent(CyberStateData s, int nodeId, float now)
    {
        foreach (CyberIntrusionRow x in s.Intrusions)
            if (x.Phase == IntrusionPhase.Hopping && x.HopTarget == nodeId) return (byte)Mathf.RoundToInt(CyberNetWords.HopProgress(x, now) * 100f);
        return 0;
    }

    private static string HopperOf(CyberStateData s, int nodeId)
    {
        foreach (CyberIntrusionRow x in s.Intrusions)
            if (x.Phase == IntrusionPhase.Hopping && x.HopTarget == nodeId) return x.Own ? "YOU" : (x.Operator ?? "").ToUpperInvariant();
        return "";
    }

    private static readonly List<EwSource> netTrucks = new List<EwSource>(4);
    private static readonly List<float> netLockUntil = new List<float>(4);
    private static readonly List<CyberNode> netMineNodes = new List<CyberNode>(4);
    private static readonly List<CyberNode> netGraph = new List<CyberNode>(CyberWire.MaxNodes);
    private static bool[] netBusy = new bool[CyberWire.MaxNodes];
    private static int[] netHops = new int[CyberWire.MaxNodes];

    private static bool HasNode(List<CyberNodeRow> nodes, int id)
    {
        for (int i = 0; i < nodes.Count; i++) if (nodes[i].Id == id) return true;
        return false;
    }

    private static NetNodeView FindNodeView(List<NetNodeView> nodes, int id)
    {
        for (int i = 0; i < nodes.Count; i++) if (nodes[i].Id == id) return nodes[i];
        return default;
    }

    public static void Network(FrontRoomView v, in FrontInputs c, CyberStateData s, bool known, int selected)
    {
        NetworkRoomView n = v.Network;
        MapFrame frame = c.Frame;
        float now = c.Now;
        n.Nodes.Clear(); n.Anchors.Clear();
        Infrastructure(v, c, known ? s : null);
        n.MapKmW = frame.W / 1000f; n.MapKmH = frame.H / 1000f;
        bool active = known && s != null && s.Active;
        n.Active = active;
        n.Dossier = default;
        n.HasIntrusion = false; n.Trace = 0; n.CanHop = n.CanBurn = n.CanDrop = false;
        n.HeldTotal = 0; n.IntrusionCap = 0; n.Sessions = 0; n.YourHeld = 0; n.Hopping = false; n.HopLeft = 0;
        n.EstTraceSeconds = -1; n.Stale = false; n.AgeSeconds = 0; n.Operator = "";
        n.ThreatWord = known ? "CALM" : "NO LINK"; n.ThreatNote = "";
        n.Breaches = 0; n.CanPurge = false; n.PurgeLabel = "PURGE";
        n.Next = ""; n.NextTone = AvState.Caution;
        n.SelectedId = -1;
        if (!active)
        {
            n.Meta = known ? "NO EW ASSET STANDING" : "WAITING FOR THE HOST";
            n.Next = known ? NoTruck(false) : "WAITING FOR THE HOST CYBER STATE · NOTHING TO SHOW YET";
            n.NextTone = known ? AvState.Caution : AvState.Inert;
            n.Dossier.Next = n.Next; n.Dossier.NextTone = n.NextTone;
            return;
        }
        n.AgeSeconds = Math.Max(0, (int)(now - s.Now));
        netTrucks.Clear();
        netLockUntil.Clear();
        int truckOrdinal = 0, centers = 0;
        bool locked = false, anyDown = false, anyTruck = false, packing = false;
        foreach (CyberAnchorRow a in s.Anchors)
        {
            bool truck = a.Kind == AnchorKind.EwTruck;
            int ordinal = truck ? truckOrdinal++ : centers++;
            float reach = truck ? AnchorRules.Reach(a.Health) : 0f;
            if (truck && a.Health != AnchorHealth.Down && !a.Packing) netTrucks.Add(new EwSource(ordinal, a.X, a.Z, reach));
            if (truck) { netLockUntil.Add(a.LockUntil); anyTruck = true; packing |= a.Packing; }
            bool lockedNow = a.LockUntil > now;
            locked |= lockedNow; anyDown |= a.Health == AnchorHealth.Down;
            n.Anchors.Add(new NetAnchorView
            {
                Kind = a.Kind, Health = a.Health, Packing = a.Packing, X = frame.U(a.X), Y = frame.V(a.Z), Reach = a.Packing ? 0f : reach / frame.W,
                LockLeft = truck && lockedNow ? (int)Math.Ceiling(a.LockUntil - now) : 0,
                Label = (truck ? "EW-" : "DC-") + (ordinal + 1), Slot = ordinal, Breached = !truck && a.Health != AnchorHealth.Down && Breached(s, a.X, a.Z)
            });
        }

        CyberIntrusionRow mine = default;
        bool have = false;
        foreach (CyberIntrusionRow x in s.Intrusions) if (x.Own) { mine = x; have = true; break; }
        n.HasIntrusion = have;
        n.HeldTotal = s.HeldTotal; n.IntrusionCap = s.IntrusionCap; n.Sessions = s.Intrusions.Count;
        int others = s.Intrusions.Count - (have ? 1 : 0);
        int myHeld = have && mine.Held != null ? mine.Held.Length : 0;
        n.YourHeld = myHeld;
        n.Hopping = have && mine.Phase == IntrusionPhase.Hopping;
        if (have) n.Operator = string.IsNullOrEmpty(mine.Operator) ? "" : mine.Operator.ToUpperInvariant();
        netMineNodes.Clear();
        for (int i = 0; i < myHeld; i++)
            if (TryNode(s, mine.Held[i], out CyberNodeRow chainRow)) netMineNodes.Add(new CyberNode(chainRow.Id, chainRow.Kind, chainRow.X, chainRow.Z, 0u, 0f, 0));

        int nodeCount = s.Nodes.Count;
        netGraph.Clear();
        if (netBusy.Length < nodeCount) { netBusy = new bool[nodeCount]; netHops = new int[nodeCount]; }
        for (int i = 0; i < nodeCount; i++) { CyberNodeRow r = s.Nodes[i]; netGraph.Add(new CyberNode(r.Id, r.Kind, r.X, r.Z, 0u, 0f, 0)); netBusy[i] = r.Held || r.Hopping; }
        CyberGraph.Hops(netGraph, have ? null : netTrucks, have ? netMineNodes : null, netBusy, Math.Max(1, CyberRules.MaxHeldPerIntrusion - myHeld), netHops);

        int inReachCount = 0;
        for (int ni = 0; ni < nodeCount; ni++)
        {
            CyberNodeRow r = s.Nodes[ni];
            CyberNode cn = netGraph[ni];
            int viaTruck = -1, viaNode = 0;

            bool reach = have ? CyberGraph.Reachable(cn, null, netMineNodes, out viaTruck, out viaNode) : CyberGraph.Reachable(cn, netTrucks, null, out viaTruck, out viaNode);
            NetNodeState st = r.Held ? NetNodeState.Held : r.Hopping ? NetNodeState.Hopping : reach ? NetNodeState.InReach : NetNodeState.OutOfReach;
            if (st == NetNodeState.InReach) inReachCount++;
            int fromNode = -1, fromAnchor = -1;
            if ((r.Held || r.Hopping) && Chain(s, r.Id, out CyberIntrusionRow _, out int chainFrom, out int chainTruck)) { fromNode = chainFrom; fromAnchor = chainTruck >= 0 ? TruckAnchor(n.Anchors, chainTruck) : -1; }
            else if (reach) { fromNode = viaNode != 0 ? viaNode : -1; fromAnchor = viaTruck >= 0 ? TruckAnchor(n.Anchors, viaTruck) : -1; }
            string owner = r.Held ? (have && mine.Held != null && Array.IndexOf(mine.Held, r.Id) >= 0 ? "YOU" : HolderOf(s, r.Id)) : r.Hopping ? HopperOf(s, r.Id) : "";
            if (owner.Length == 0 && (r.Held || r.Hopping)) owner = "ALLY";
            bool src = Nearest(netTrucks, netMineNodes, have, r.X, r.Z, r.Id, out string srcTag, out float srcDist, out float _);
            n.Nodes.Add(new NetNodeView
            {
                Id = r.Id, Kind = r.Kind, X = frame.U(r.X), Y = frame.V(r.Z), State = st, HopPct = r.Hopping ? HopPercent(s, r.Id, now) : (byte)0,
                FromNode = fromNode, FromAnchor = fromAnchor, Label = NodeLabel(r), Handle = NodeHandle(r.Kind, r.Id), Owner = owner,
                Reach = src ? srcTag + " · " + Km(srcDist) + " KM" : "", SourceKm = src ? srcDist / 1000f : -1f, Place = PlaceOf(r.X, r.Z, c), Hops = netHops[ni]
            });
        }

        for (int i = 0; i < n.Anchors.Count; i++)
        {
            NetAnchorView a = n.Anchors[i];
            n.Nodes.Add(new NetNodeView
            {
                Id = NetworkRoomView.OwnId(a.Kind, a.Slot), Kind = a.Kind == AnchorKind.EwTruck ? NodeKind.Relay : NodeKind.DataCenter, X = a.X, Y = a.Y, State = NetNodeState.OutOfReach, FromNode = -1, FromAnchor = -1,
                Label = a.Label, Handle = a.Label.ToLowerInvariant() + ".local", Owner = "YOU", Reach = a.Reach > 0f ? "REACH " + Mathf.RoundToInt(a.Reach * n.MapKmW) + " KM" : "",
                SourceKm = -1f, Place = a.Kind == AnchorKind.EwTruck ? "GRID " + OpsKit.Grid(frame.X(a.X), frame.Z(a.Y)) : PlaceOf(frame.X(a.X), frame.Z(a.Y), c),
                Own = true, AnchorAt = i, Breached = a.Breached
            });
        }

        if (selected > 0 && !HasNode(s.Nodes, selected)) selected = Gone;
        n.SelectedId = selected;

        float maxRange = 0f;
        int freeTrucks = 0, lockedTrucks = 0, lockedLeft = 0;
        string lockedTag = "";
        for (int i = 0; i < netTrucks.Count; i++)
        {
            maxRange = Math.Max(maxRange, netTrucks[i].Reach);
            float lu = netTrucks[i].Index < netLockUntil.Count ? netLockUntil[netTrucks[i].Index] : 0f;
            if (lu > now) { lockedTrucks++; if (lockedTag.Length == 0) { lockedTag = TruckTag(netTrucks[i].Index); lockedLeft = (int)Math.Ceiling(lu - now); } }
            else freeTrucks++;
        }
        if (have)
        {
            n.Trace = mine.Trace;
            n.HopLeft = n.Hopping ? (int)Math.Ceiling(Math.Max(0f, mine.HopEndsAt - now)) : 0;
            NodeKind hopKind = n.Hopping && TryNode(s, mine.HopTarget, out CyberNodeRow hopRow) ? hopRow.Kind : NodeKind.Radar;
            float rate = ((n.Hopping ? CyberRules.HopTraceRate : 0f) + CyberRules.HeldTraceRate * myHeld) * (s.DataCenterUp ? CyberRules.DataCenterTraceFactor : 1f);
            n.EstTraceSeconds = rate > 0f ? (int)Math.Ceiling((CyberRules.TraceMax - mine.Trace) / rate) : -1;
            n.Stale = (n.Hopping || myHeld > 0) && n.AgeSeconds > StaleAfterSeconds;
        }
        n.ThreatWord = locked ? "TRACED" : anyDown ? "DEGRADED" : "CALM";
        n.ThreatNote = locked ? "AN EW TRUCK WAS TRACED AND IS LOCKED OUT" : anyDown ? "AN EW ASSET IS DOWN · BUILD ANOTHER ON INFRASTRUCTURE" : "NO LOSS ON OUR EW NET";

        int breached = s.Breaches.Count;
        bool purging = s.PurgeEndsAt > now, cooling = !purging && s.PurgeReadyAt > now;
        int purgeLeft = purging ? (int)Math.Ceiling(s.PurgeEndsAt - now) : 0;
        n.Breaches = breached;
        n.CanPurge = breached > 0 && !purging && !cooling;
        n.PurgeLabel = purging ? "CUT IN " + purgeLeft + " S" : cooling ? "PURGE " + FrontRules.Clock(s.PurgeReadyAt - now) : "PURGE";
        if (breached > 0 || purging)
        {
            n.ThreatWord = purging ? "PURGING" : "BREACHED";

            n.ThreatNote = breached == 0 ? "PURGE UNDER WAY" : breached + " ENEMY HOLD" + (breached == 1 ? "" : "S") + " ON OUR NET";
        }
        n.Meta = s.Nodes.Count + " NODES MAPPED · " + s.HeldTotal + " HELD";

        if (n.Stale) { n.Next = "STALE · NO HOST UPDATE FOR " + n.AgeSeconds + " S · HOP IS BLOCKED UNTIL ONE ARRIVES"; n.NextTone = AvState.Danger; }
        else if (have && mine.Trace >= 85) { n.Next = "TRACE " + mine.Trace + " % · BURN OR DROP NOW"; n.NextTone = AvState.Danger; }
        else if (n.Hopping) { n.Next = "HOP UNDER WAY · LANDS IN " + n.HopLeft + " S, THEN HOP DEEPER OR BURN"; n.NextTone = AvState.Info; }
        else if (have) { n.Next = "HOLDING " + myHeld + " · BURN FOR A STRIKE PACKAGE OR DROP BEFORE THE TRACE FILLS"; n.NextTone = mine.Trace >= 50 ? AvState.Caution : AvState.Ready; }
        else if (netTrucks.Count == 0)
        {
            n.Next = packing ? "EW TRUCK PACKING UP · NO REACH UNTIL IT REDEPLOYS" : anyTruck ? "ALL EW TRUCKS DOWN · NO REACH · " + NoTruck(s.DataCenterUp) : NoTruck(s.DataCenterUp);
            n.NextTone = anyTruck && !packing ? AvState.Danger : AvState.Caution;
        }
        else if (freeTrucks == 0 && lockedTrucks > 0) { n.Next = lockedTag + " TRACED · LOCKED " + FrontRules.Clock(lockedLeft) + " · NO HOP UNTIL IT IS FREE"; n.NextTone = AvState.Danger; }
        else if (s.Intrusions.Count >= s.IntrusionCap) { n.Next = s.Intrusions.Count + " SESSIONS RUNNING (CAP " + s.IntrusionCap + ") · WAIT FOR ONE TO END"; n.NextTone = AvState.Caution; }
        else if (s.HeldTotal >= CyberRules.MaxHeldPerFaction) { n.Next = "FACTION HOLDS " + s.HeldTotal + " / " + CyberRules.MaxHeldPerFaction + " NODES · A BURN OR DROP FREES ONE"; n.NextTone = AvState.Caution; }
        else if (inReachCount == 0) { n.Next = "NO NODE WITHIN " + Km(maxRange) + " KM OF A TRUCK · MORE NODES SHOW AS THEY ARE FOUND"; n.NextTone = AvState.Caution; }
        else { n.Next = (others > 0 ? others + " ALLY SESSION · " : "") + "SELECT AN IN-REACH NODE AND HOP TO OPEN YOUR SESSION"; n.NextTone = AvState.Ready; }

        if (selected > 0 && TryNode(s, selected, out CyberNodeRow sel))
        {
            NetNodeView view = FindNodeView(n.Nodes, selected);
            bool isHeld = sel.Held, exploit = CyberRules.Exploit(sel.Kind);

            bool mineSel = have && mine.Held != null && Array.IndexOf(mine.Held, selected) >= 0;
            bool last = mineSel && myHeld == 1 && !n.Hopping;
            string quote = HopWords(sel.Kind, !have, exploit, myHeld, s.DataCenterUp, out int cost);
            string who = view.Owner;
            string ownerLine = isHeld ? (mineSel ? "HELD BY YOU" + (n.Operator.Length > 0 ? " · " + n.Operator : "") : "HELD BY " + Who(who))
                : sel.Hopping ? (who == "YOU" ? "HOP BY YOU · LANDS IN " + n.HopLeft + " S" : "HOP BY " + Who(who)) : "UNHELD · ENEMY NETWORK NODE";
            bool engagedSel = isHeld || sel.Hopping;
            string reachLine = engagedSel && Chain(s, selected, out CyberIntrusionRow chainOf, out int _, out int _) ? "PATH " + PathOf(s, chainOf, selected)
                : Nearest(netTrucks, netMineNodes, have, sel.X, sel.Z, selected, out string nearTag, out float nearDist, out float nearRange)
                    ? (view.State == NetNodeState.InReach ? "IN REACH · " : "OUT OF REACH · NEAREST ") + nearTag + " · " + Km(nearDist) + " / " + Km(nearRange) + " KM"
                    : "NO REACH SOURCE STANDING";

            int viaT = -1;
            if (!have && view.State == NetNodeState.InReach) CyberGraph.Reachable(new CyberNode(sel.Id, sel.Kind, sel.X, sel.Z, 0u, 0f, 0), netTrucks, null, out viaT, out int _);
            float lockLeft = !have && viaT >= 0 && viaT < netLockUntil.Count && netLockUntil[viaT] > now ? netLockUntil[viaT] - now : 0f;
            bool canHop = false;
            string next; AvState nextTone;
            if (mineSel && sel.Purging) { next = "PURGE INCOMING · THE OWNER IS CUTTING THIS NODE · BURN IT NOW OR LOSE IT"; nextTone = AvState.Danger; }
            else if (mineSel)
            {
                bool hot = mine.Trace >= 85;
                next = hot ? "WARNING · TRACE " + mine.Trace + " % · BURN OR DROP NOW" : "NEXT · BURN FOR ITS PACKAGE, DROP TO RELEASE, OR HOLD AND WATCH THE TRACE";
                nextTone = hot ? AvState.Danger : AvState.Ready;
            }
            else if (isHeld) { next = "HELD BY " + Who(who) + " · ONLY THEIR SESSION CAN BURN OR DROP IT · PICK ANOTHER NODE"; nextTone = AvState.Caution; }
            else if (sel.Hopping)
            {
                next = who == "YOU" ? "HOP LANDS IN " + n.HopLeft + " S · THEN HOP DEEPER OR BURN IT" : Who(who) + " IS HOPPING IT · PICK ANOTHER NODE";
                nextTone = who == "YOU" ? AvState.Info : AvState.Caution;
            }
            else if (n.Stale) { next = "BLOCKED · STALE HOST DATA (" + n.AgeSeconds + " S) · WAIT FOR AN UPDATE"; nextTone = AvState.Danger; }
            else if (n.Hopping) { next = "BLOCKED · YOUR HOP LANDS IN " + n.HopLeft + " S · ONE HOP AT A TIME"; nextTone = AvState.Caution; }
            else if (view.State != NetNodeState.InReach)
            {
                next = have ? "BLOCKED · OUT OF REACH OF YOUR HELD NODES (" + Km(CyberGraph.ChainReach) + " KM CHAIN) · HOP A NODE CLOSER FIRST"
                    : netTrucks.Count == 0 ? "BLOCKED · NO LIVE EW TRUCK · " + NoTruck(s.DataCenterUp) : "BLOCKED · BEYOND EVERY LIVE EW TRUCK'S " + Km(maxRange) + " KM · PICK A NODE IN REACH";
                nextTone = AvState.Caution;
            }
            else if (have && myHeld >= CyberRules.MaxHeldPerIntrusion) { next = "BLOCKED · YOUR SESSION HOLDS " + myHeld + " / " + CyberRules.MaxHeldPerIntrusion + " · BURN OR DROP ONE FIRST"; nextTone = AvState.Caution; }
            else if (s.HeldTotal >= CyberRules.MaxHeldPerFaction) { next = "BLOCKED · FACTION HOLDS " + s.HeldTotal + " / " + CyberRules.MaxHeldPerFaction + " NODES · A BURN OR DROP FREES ONE"; nextTone = AvState.Caution; }
            else if (lockLeft > 0f) { next = "BLOCKED · " + TruckTag(viaT) + " TRACED · LOCKED " + FrontRules.Clock(lockLeft); nextTone = AvState.Danger; }
            else if (!have && s.Intrusions.Count >= s.IntrusionCap) { next = "BLOCKED · " + s.Intrusions.Count + " SESSIONS RUNNING (CAP " + s.IntrusionCap + ") · WAIT FOR ONE TO END"; nextTone = AvState.Caution; }
            else
            {
                canHop = true;
                next = "NEXT · HOP IT · " + (have ? "FREE, DEEPER" : cost + " AP TO START") + ", LANDS IN " + CyberRules.HopSeconds(sel.Kind, exploit).ToString("0.#", NetFmt) + " S";
                nextTone = AvState.Ready;
            }

            n.Dossier = new NetDossierView
            {
                Has = true, Title = CyberNetWords.Node(sel.Kind, sel.Id), Handle = view.Handle + " · GRID " + OpsKit.Grid(sel.X, sel.Z),
                Stamp = mineSel ? "HELD · YOU" : isHeld ? "HELD · ALLY" : sel.Hopping ? (who == "YOU" ? "HOPPING " + view.HopPct + " %" : "ALLY HOP") : view.State == NetNodeState.InReach ? "IN REACH" : "OUT OF REACH",
                StampTone = mineSel ? AvState.Ready : isHeld ? AvState.Caution : sel.Hopping ? AvState.Info : view.State == NetNodeState.InReach ? AvState.Caution : AvState.Inert,
                Owner = ownerLine, Reach = reachLine, Hold = HoldWords(sel.Kind),
                Hop = engagedSel ? "NOT AVAILABLE · NODE IS " + (isHeld ? "HELD" : "BEING HOPPED") : quote,
                Burn = mineSel ? BurnWords(sel.Kind, exploit, last) : "ONLY ON A NODE YOUR SESSION HOLDS",
                Drop = mineSel ? "RELEASES THE NODE, NO PACKAGE · " + (last ? "ENDS YOUR SESSION, TRACE CLEARS" : "YOUR OTHER NODES STAY") : "ONLY ON A NODE YOUR SESSION HOLDS",
                Next = next, NextTone = nextTone, HopCost = engagedSel ? 0 : cost
            };
            n.CanHop = canHop;
            n.CanBurn = mineSel;
            n.CanDrop = mineSel;
        }
        else
        {
            n.Dossier.Next = "NO NODE PICKED · PICK ONE ON THE MAP OR IN THE LIST TO SEE ITS QUOTE";
            n.Dossier.NextTone = AvState.Inert;
        }
    }
}

internal static partial class FrontViews
{
    private static readonly MissionKind[] Missions = { MissionKind.Recon, MissionKind.Lase, MissionKind.Sabotage, MissionKind.Seize, MissionKind.Tap };

    public static MissionKind BestMission(in SofTargetRow t) =>
        t.Kind == TargetKind.Ground ? MissionKind.Lase : t.Kind == TargetKind.Building ? MissionKind.Seize : t.Kind == TargetKind.Relay ? MissionKind.Tap : MissionKind.Sabotage;

    private static string TargetName(in SofTargetRow t) => "T-" + t.Id + " " + SofWords.Target(t.Kind, t.Sub, t.Id).Replace(" #" + t.Id, "");

    private static string TeamEta(in SofTeamRow t, float now)
    {
        switch (t.State)
        {
            case TeamState.Raising: case TeamState.Recovering: return FrontRules.Clock(t.EndsAt - now);
            case TeamState.OnSite: return t.Mission == MissionKind.Lase ? "HOLDING" : "ON SITE " + FrontRules.Clock(t.EndsAt - now);
            case TeamState.Pinned: return "LOST IN " + FrontRules.Clock(t.EndsAt - now);
            case TeamState.Moving: case TeamState.Returning:
                if (t.Carried) return "IN HELO";
                float speed = SofRules.SpeedMetresPerSecond * (t.Push ? SofRules.PushSpeedFactor : 1f);
                return "ETA " + FrontRules.Clock(SofRules.Distance(t.X, t.Z, t.DestX, t.DestZ) / speed);
            case TeamState.Ready: return t.LiftWaiting ? "LIFT ASKED" : "AT CAMP";
            default: return "";
        }
    }

    private static readonly string[] TeamWords = { "SABRE", "VIPER", "HALBERD", "KESTREL" };
    private static readonly string[] OpAdjectives = { "IRON", "PALE", "HOLLOW", "SILENT", "COLD", "AMBER", "BLIND", "CINDER" };
    private static readonly string[] OpNouns = { "HERON", "LANTERN", "ANVIL", "MARTEN", "SPINDLE", "WARDEN", "FALCONER", "THRESHOLD" };

    internal static string TeamCodename(int slot) => TeamWords[Math.Max(0, slot) % TeamWords.Length];

    internal static string OpName(int slot, MissionKind kind, int targetId)
    {
        int h = ((slot + 1) * 31 + (int)kind * 17 + Math.Max(0, targetId) * 7) & int.MaxValue;
        return OpAdjectives[h % OpAdjectives.Length] + " " + OpNouns[h / OpAdjectives.Length % OpNouns.Length];
    }

    private static string StampWord(in SofTeamRow t) =>
        t.State == TeamState.Ready ? (t.LiftWaiting ? "LIFT ASKED" : "STANDBY") : t.State == TeamState.Moving && t.Mission != MissionKind.None ? "TASKED" : SofWords.State(t.State);

    private static string NeedWord(MissionKind k) =>
        k == MissionKind.Lase ? "A GROUND CONTACT" : k == MissionKind.Sabotage ? "AN ENEMY ANCHOR" : k == MissionKind.Seize ? "A BUILDING" : k == MissionKind.Tap ? "A RELAY OR DATA CENTER" : "A TARGET";

    private static string TaskedOn(SofStateData s, int targetId)
    {
        string who = "";
        foreach (SofTeamRow t in s.Teams)
            if (t.TargetId == targetId && t.Mission != MissionKind.None && t.State != TeamState.Lost) who += (who.Length > 0 ? ", " : "") + SofRules.Callsign(t.Slot) + " " + SofWords.Kind(t.Mission);
        return who.Length > 0 ? "TASKED · " + who : "NO TEAM TASKED";
    }

    internal static string CampName(int slot) => "CAMP-" + (slot + 1);

    private static readonly int[] homes = new int[SofRules.MaxTeams];

    public static void Shadow(FrontRoomView v, in FrontInputs c, SofStateData s, bool known, CyberStateData cyber, int selectedSlot, int selectedTarget)
    {
        ShadowRoomView r = v.Shadow;
        MapFrame frame = c.Frame;
        float now = c.Now;
        r.Teams.Clear(); r.Targets.Clear(); r.Held.Clear(); r.Enemies.Clear(); r.EnemyMark.Clear(); r.Missions.Clear(); r.Crew.Clear(); r.Field.Clear();
        r.CanSweep = false; r.SweepLabel = "SWEEP"; r.QrfLine = ""; r.QrfTone = AvState.Inert; r.Near = 0;
        bool active = known && s != null && s.Active;
        r.Active = active;
        r.SelectedSlot = -1; r.SelectedTargetId = 0;
        r.TeamCap = active ? s.TeamCap : 0; r.TeamsUp = r.Afield = 0;
        r.FieldNote = ""; r.SendWhy = ""; r.GoIn = ""; r.Helo = "";
        r.FileTab = r.FileA = r.FileB = r.FileC = r.FileD = "";
        if (active) CampRules.Homes(s.Camps, s.Teams, homes);
        else for (int i = 0; i < homes.Length; i++) homes[i] = -1;
        Bases(v, c, active ? s : null);
        if (!active)
        {
            r.Meta = known ? NoCamp : "WAITING FOR THE HOST";
            r.Reason = ""; r.HasPoint = false; r.AimSeen = 0; r.PickedId = 0;
            r.FieldNote = known ? "NO TEAM YET · BUILD A CAMP, THEN TRAIN ONE ON TEAMS & BASES" : "WAITING FOR THE HOST";
            return;
        }
        foreach (SofHeldRow h in s.Held)
            r.Held.Add(new SofHeldView { Id = h.Id, X = frame.U(h.X), Y = frame.V(h.Z), SecondsLeft = Math.Max(0f, h.Until - now), Name = "BUILDING #" + h.Id });
        int near = 0, hunting = 0;
        foreach (SofEnemyRow e in s.Enemies)
        {
            r.Enemies.Add(new NetPoint { X = frame.U(e.X), Y = frame.V(e.Z) });
            r.EnemyMark.Add(e.Hunted ? "Q" : e.Near ? "!" : "?");
            if (e.Near) near++;
            if (e.Hunted) hunting++;
        }

        bool rolling = s.SweepEndsAt > now, refit = !rolling && s.SweepReadyAt > now;
        r.Near = near;
        r.CanSweep = near > 0 && !rolling && !refit;
        r.SweepLabel = rolling ? "QRF " + (int)Math.Ceiling(s.SweepEndsAt - now) + " S" : refit ? "SWEEP " + FrontKit.Clock(s.SweepReadyAt - now) : "SWEEP · " + SofRules.SweepCost + " AP";
        r.QrfLine = rolling ? "QRF ROLLING · IT REACHES THEM IN " + (int)Math.Ceiling(s.SweepEndsAt - now) + " S"
            : hunting > 0 ? "QRF HUNTING " + hunting + " TEAM" + (hunting == 1 ? "" : "S") + " · THEIR EXPOSURE CLIMBS"
            : near > 0 ? "DETECTED WITHIN " + (int)(SofRules.DetectMetres / 1000f) + " KM OF OUR SITES" + (refit ? " · QRF REFITS " + FrontKit.Clock(s.SweepReadyAt - now) : " · SWEEP SENDS THE QRF")
            : refit ? "QUIET · QRF REFITS " + FrontKit.Clock(s.SweepReadyAt - now) : "QUIET · SWEEP HUNTS ENEMY TEAMS NEAR YOUR CAMPS";
        r.QrfTone = near > 0 || hunting > 0 ? AvState.Danger : AvState.Inert;

        string gone = "";
        bool hasSelectedTeam = false;
        if (selectedSlot >= 0)
            for (int i = 0; i < s.Teams.Count; i++) if (s.Teams[i].Slot == selectedSlot) { hasSelectedTeam = true; break; }
        if (selectedSlot >= 0 && !hasSelectedTeam) { gone = SofRules.Callsign(selectedSlot) + " LEFT THE ROSTER"; selectedSlot = Gone; }
        else if (selectedSlot == -1 && s.Teams.Count > 0) selectedSlot = s.Teams[0].Slot;
        SofTargetRow tgt = default;
        bool haveTarget = false;
        if (selectedTarget != 0)
        {
            foreach (SofTargetRow t in s.Targets) if (t.Id == selectedTarget) { tgt = t; haveTarget = true; break; }
            if (!haveTarget) gone += (gone.Length > 0 ? " · " : "") + "T-" + selectedTarget + " IS NO LONGER REVEALED";
            else if (r.PickedId == tgt.Id && (tgt.Kind != r.PickedKind || tgt.Sub != r.PickedSub
                || SofRules.Distance(tgt.X, tgt.Z, r.PickedX, r.PickedZ) > (tgt.Kind == TargetKind.Ground ? ReusedGroundMetres : ReusedSiteMetres)))
            {
                gone += (gone.Length > 0 ? " · " : "") + "T-" + tgt.Id + " IS ANOTHER TARGET NOW";
                haveTarget = false;
            }
            if (!haveTarget) selectedTarget = 0;
        }
        if (haveTarget) { r.PickedId = tgt.Id; r.PickedKind = tgt.Kind; r.PickedSub = tgt.Sub; r.PickedX = tgt.X; r.PickedZ = tgt.Z; r.HasPoint = false; }
        else r.PickedId = 0;
        if (gone.Length > 0) r.Reason = gone;
        bool point = !haveTarget && r.HasPoint;
        int aim = haveTarget ? tgt.Id : point ? r.PointId : 0;
        float ax = haveTarget ? tgt.X : frame.X(r.PointU), az = haveTarget ? tgt.Z : frame.Z(r.PointV);
        if (aim != r.AimSeen)
        {
            r.AimSeen = aim;
            int pre = aim != 0 ? SofAim.Nearest(s.Teams, ax, az) : -1;
            if (pre >= 0) selectedSlot = pre;
        }
        r.SelectedSlot = selectedSlot; r.SelectedTargetId = selectedTarget;

        SofTeamRow cur = default;
        bool haveTeam = false, curLocked = false;
        string readyList = "";
        int qi = 0;
        for (int slot = 0; slot < SofRules.MaxTeams; slot++)
        {
            SofTeamRow t = default;
            bool present = false;
            foreach (SofTeamRow x in s.Teams) if (x.Slot == slot) { t = x; present = true; break; }
            if (!present)
            {
                while (qi < v.Queue.Count && v.Row.Queue[qi].Id != ProgrammeId.TrainTeam) qi++;
                if (qi >= v.Queue.Count) continue;
                FrontQueueView q = v.Queue[qi++];
                r.Teams.Add(new SofTeamView
                {
                    Slot = slot, Training = true, Building = q.Building, Row = q.Row, Progress = q.Progress, BuildLeft = q.BuildLeft, Callsign = SofRules.Callsign(slot), Codename = TeamCodename(slot),
                    State = q.Building ? FrontPanels.Clocked("TRAINING ", q.BuildLeft) : "FUNDING " + Pct(q.Progress), Mission = "", Flags = "", Eta = "", Control = "", Stamp = "", Home = "", VerbNote = ""
                });
                continue;
            }
            bool locked = !t.Mine && !string.IsNullOrEmpty(t.Controller);
            AvState tone = t.State == TeamState.Pinned || t.State == TeamState.Lost ? AvState.Danger : t.Exposure >= 70 || (t.State != TeamState.Raising && t.Ammo < SofDesk.AmmoPerMission) || t.Hunted ? AvState.Caution
                : t.State == TeamState.OnSite ? AvState.Info : AvState.Ready;
            bool afield = t.State == TeamState.Moving || t.State == TeamState.OnSite;
            string mission = t.Mission == MissionKind.None ? (t.State == TeamState.Ready ? "NO MISSION · SEND IT FROM TARGETS" : "NO MISSION")
                : SofWords.Kind(t.Mission) + (t.TargetId > 0 ? " T-" + t.TargetId : "") + " · " + OpName(slot, t.Mission, t.TargetId) + (afield ? " · ODDS " + t.Odds + " %" : "");
            bool helo = t.Carried || t.Insert == Insertion.Helicopter;
            if (t.State != TeamState.Lost) r.TeamsUp++;
            if (afield || t.State == TeamState.Returning || t.State == TeamState.Pinned) r.Afield++;
            r.Teams.Add(new SofTeamView
            {
                Slot = slot, Present = true, Selected = slot == selectedSlot, Callsign = SofRules.Callsign(slot), State = SofWords.State(t.State), Tone = tone,
                Codename = TeamCodename(slot), Control = SofPageWords.Control(t), Stamp = StampWord(t), Locked = locked, Home = HomeWord(s, t, c),
                Mission = mission, Flags = (helo ? "HELO" : "GROUND") + (t.Push ? " · PUSH" : "") + (t.Hold ? " · HOLD" : "") + (t.Exploit ? " · EXPLOIT" : "") + (t.Wounded ? " · WIA" : "") + (t.Hunted ? " · QRF ON US" : ""),
                Eta = TeamEta(t, now), X = frame.U(t.X), Y = frame.V(t.Z), DestX = frame.U(t.DestX), DestY = frame.V(t.DestZ), TargetX = frame.U(t.TargetX), TargetY = frame.V(t.TargetZ),
                HasDest = t.HasDest, Lasing = t.Lasing, Wounded = t.Wounded, Helicopter = helo, Exposure = t.Exposure, Ammo = t.Ammo, Odds = t.Odds,
                VerbOn = locked ? (byte)0 : Verbs(s, t), VerbOnLatched = (byte)((t.Push ? 1 : 0) | (t.Hold ? 2 : 0) | (t.LiftWaiting ? 8 : 0)),
                VerbNote = locked ? "VIEW ONLY · " + SofPageWords.Control(t) : VerbNote(t, now),
            });
            if (slot == selectedSlot) { cur = t; haveTeam = true; curLocked = locked; }
            string call = SofRules.Callsign(slot);
            if (t.State == TeamState.Moving || t.State == TeamState.OnSite || t.State == TeamState.Returning || t.State == TeamState.Pinned)
                r.Field.Add(new SofFieldView
                {
                    Slot = slot, Tone = tone,
                    Left = call + " " + TeamCodename(slot) + " › " + (t.Mission == MissionKind.None ? "HOME" : (t.TargetId > 0 ? "T-" + t.TargetId + " " : "") + SofWords.Kind(t.Mission)),
                    Right = (t.State == TeamState.Returning ? "EXFIL · " : t.State == TeamState.Pinned ? "PINNED · " : "") + TeamEta(t, now) + " · EXP " + t.Exposure + " %",
                });
            bool go = SofAim.CanGo(t);
            if (go) readyList += (readyList.Length > 0 ? ", " : "") + call;
            if (t.State == TeamState.Lost || aim == 0) continue;
            float d = SofRules.Distance(t.X, t.Z, ax, az);
            string why = locked ? "CTRL " + t.Controller : t.State != TeamState.Ready ? SofWords.State(t.State) : "LOW AMMO";
            r.Crew.Add(new SofCrewView
            {
                Slot = slot, Word = call + " · " + (go ? KmWord(d) : why),
                Help = go ? call + " can go now: " + KmWord(d) + " from the aim, about " + FrontKit.Clock(d / SofRules.SpeedMetresPerSecond) + " on foot." + (t.Carried ? " It rides a helicopter: +20 odds." : "")
                    : call + " cannot go now: " + why.ToLowerInvariant() + ". Picking it shows why on SEND.",
            });
        }
        r.FieldNote = r.Field.Count > 0 ? "" : s.Teams.Count == 0 ? (r.CampsUp > 0 ? "NO TEAM YET · TRAIN ONE ON TEAMS & BASES" : "NO TEAM YET · BUILD A CAMP, THEN TRAIN ONE ON TEAMS & BASES")
            : "NO TEAM OUT · " + (readyList.Length > 0 ? readyList + " READY TO GO" : "NONE READY NOW");

        foreach (SofTargetRow t in s.Targets)
        {
            if (r.Targets.Count >= SofWire.MaxTargets) break;
            string on = OnIt(s, t.Id);
            r.Targets.Add(new SofTargetView
            {
                Id = t.Id, Kind = t.Kind, Sub = t.Sub, Filter = SofAim.Filter(t.Kind, t.Sub), X = frame.U(t.X), Y = frame.V(t.Z), Exploit = t.Exploit, Resisted = t.Resisted,
                Selected = t.Id == selectedTarget, Name = TargetName(t), Grid = OpsKit.Grid(t.X, t.Z),
                Tag = on.Length > 0 ? on : t.Resisted ? "RESISTED" : (t.Exploit ? "EXPLOIT · " : "") + SofWords.Kind(BestMission(t)),
                TagTone = on.Length > 0 ? AvState.Ready : t.Resisted ? AvState.Inert : t.Exploit ? AvState.Caution : AvState.Info,
            });
        }

        if (aim != 0)
        {
            bool ring = false;
            if (cyber != null)
                for (int i = 0; i < cyber.Nodes.Count; i++)
                {
                    CyberNodeRow nd = cyber.Nodes[i];
                    if (nd.Held && SofRules.Distance(nd.X, nd.Z, ax, az) <= SofRules.RingBoostMetres) { ring = true; break; }
                }
            foreach (MissionKind kind in Missions)
            {
                bool recon = kind == MissionKind.Recon, valid = recon || (haveTarget && SofRules.Valid(kind, tgt.Kind, tgt.Sub)), exploit = !recon && haveTarget && tgt.Exploit;
                r.Missions.Add(new SofMissionView
                {
                    Kind = kind, Name = kind == MissionKind.Tap ? "TAP" : SofWords.Kind(kind), Ap = SofRules.CostOf(kind, exploit), Valid = valid, Exploit = exploit,
                    Best = haveTarget ? kind == BestMission(tgt) : recon,
                    Odds = !valid ? "" : kind == MissionKind.Lase ? "NO ROLL" : "EST ~" + SofRules.Odds(haveTeam ? cur.Exposure : 0f, 0, haveTeam && cur.Carried, exploit, ring) + " %",
                    Note = valid ? Does(kind) : point ? "A MAP POINT TAKES ONLY RECON" : "NEEDS " + NeedWord(kind),
                });
            }
            string call = haveTeam ? SofRules.Callsign(cur.Slot) : "";
            int alt = SofAim.Nearest(s.Teams, ax, az);
            string other = alt >= 0 && alt != selectedSlot ? " · " + SofRules.Callsign(alt) + " CAN GO: PICK IT ABOVE" : "";
            bool ready = haveTeam && cur.State == TeamState.Ready;
            r.SendWhy = !haveTeam ? (s.Teams.Count == 0 ? (r.CampsUp > 0 ? "NO TEAM YET · TRAIN ONE ON TEAMS & BASES" : "NO TEAM YET · BUILD A CAMP, THEN TRAIN ONE")
                    : alt >= 0 ? "PICK A TEAM ABOVE" : "NO TEAM CAN GO NOW")
                : curLocked ? "VIEW ONLY · " + call + " IS COMMANDED BY " + cur.Controller + other
                : !ready ? call + " IS " + SofWords.State(cur.State) + (other.Length > 0 ? other : " · NO TEAM IS READY")
                : cur.Ammo + 0.01f < SofDesk.AmmoPerMission ? call + " NEEDS " + (int)SofDesk.AmmoPerMission + " % AMMO · IT REARMS AT CAMP" + other
                : "";
            if (haveTeam)
            {
                float d = SofRules.Distance(cur.X, cur.Z, ax, az), sp = SofRules.SpeedMetresPerSecond;
                r.GoIn = cur.Carried ? "HELO · " + call + " RIDES A PILOT'S HELICOPTER · +20 ODDS"
                    : "GROUND · " + KmWord(d) + " · ETA " + FrontKit.Clock(d / sp) + " · " + FrontKit.Clock(d / (sp * SofRules.PushSpeedFactor)) + " WITH PUSH";
                r.Helo = cur.Carried ? "THE PILOT FLIES IT IN" : cur.LiftWaiting ? "HELO ASKED · A PILOT LANDING BESIDE " + call + " CARRIES IT: +20 ODDS"
                    : "HELO · LIFT ON TEAMS & BASES: A PILOT CARRIES IT, +20 ODDS";
            }
        }

        if (haveTarget)
        {
            r.FileTab = "FILE T-" + tgt.Id;
            r.FileA = SofWords.Target(tgt.Kind, tgt.Sub, tgt.Id).Replace(" #" + tgt.Id, "") + (tgt.Exploit ? " · EXPLOIT" : tgt.Resisted ? " · RESISTED" : "");
            r.FileB = "GRID " + OpsKit.Grid(tgt.X, tgt.Z) + " · BEST " + SofWords.Kind(BestMission(tgt));
            r.FileC = TaskedOn(s, tgt.Id);
            r.FileD = tgt.Exploit ? "EXPLOIT · CUTS A TARGET MISSION'S COST" : tgt.Resisted ? "RESISTED · SPACE BEATS SOF" : "";
        }
        else if (point)
        {
            r.FileTab = "RECON POINT";
            r.FileA = "OPEN GROUND";
            r.FileB = "GRID " + OpsKit.Grid(ax, az);
            r.FileC = "ONLY RECON TAKES A POINT";
            r.FileD = Does(MissionKind.Recon);
        }

        r.Meta = r.TeamsUp + " TEAMS OUT · " + s.Enemies.Count + " ENEMY TEAMS SEEN";
    }

    private const float ReusedGroundMetres = 5000f, ReusedSiteMetres = 300f;

    private static string KmWord(float metres) =>
        (metres < 10000f ? (metres / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : Mathf.RoundToInt(metres / 1000f).ToString(System.Globalization.CultureInfo.InvariantCulture)) + " KM";

    private static string Does(MissionKind k) =>
        k == MissionKind.Recon ? "REVEALS " + (SofRules.ReconRadius / 1000f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " KM ROUND IT FOR " + FrontKit.Clock(SofRules.ReconRevealSeconds)
        : k == MissionKind.Lase ? "MARKS IT FOR YOUR STRIKES UNTIL STOPPED"
        : k == MissionKind.Sabotage ? "KNOCKS THE SITE OUT"
        : k == MissionKind.Seize ? "HOLDS IT " + FrontKit.Clock(SofRules.HeldSeconds) + " · A FOB SPOT"
        : "FEEDS CYBER THEIR NETWORK FOR " + FrontKit.Clock(SofRules.TapSeconds);

    private static string OnIt(SofStateData s, int targetId)
    {
        string first = "";
        int n = 0;
        foreach (SofTeamRow t in s.Teams)
            if (t.TargetId == targetId && t.Mission != MissionKind.None && t.State != TeamState.Lost) { if (n++ == 0) first = SofRules.Callsign(t.Slot); }
        return n == 0 ? "" : first + (n > 1 ? " +" + (n - 1) : "") + " ON IT";
    }

    private static void Bases(FrontRoomView v, in FrontInputs c, SofStateData s)
    {
        ShadowRoomView r = v.Shadow;
        MapFrame f = c.Frame;
        r.Camps.Clear(); r.CampsUp = 0;
        int n = s != null ? Math.Min(s.Camps.Count, CampRules.MaxCamps) : 0, present = 0, down = 0, taken = 0;
        for (int i = 0; i < n; i++) { present |= 1 << i; if (s.Camps[i].Health == AnchorHealth.Down) down |= 1 << i; }
        var fob = new SofFobView();
        for (int i = 0; i < v.Queue.Count; i++)
        {
            FrontQueueRow q = v.Row.Queue[i];
            FrontQueueView qv = v.Queue[i];
            string clock = qv.Building ? FrontPanels.Clocked("", qv.BuildLeft) : Pct(qv.Progress);
            if (q.Id == ProgrammeId.Fob)
            {
                fob = new SofFobView { Queued = true, Row = qv.Row, Progress = qv.Progress, State = qv.Building ? FrontPanels.Clocked("BUILDING ", qv.BuildLeft) : "FUNDING " + clock, Tone = qv.Building ? AvState.Caution : AvState.Info,
                    Note = qv.Building ? FrontPanels.Clocked("UP IN ", qv.BuildLeft, FrontPanels.AnyMoment) + " · REARM + REFUEL BY THE BUILDING" : "FRONT FUNDS PAY IT · CHIP IN SPEEDS IT UP" };
                continue;
            }
            if (q.Id != ProgrammeId.Camp) continue;
            int slot = FrontLadder.AnchorSlot(present, down, ref taken, CampRules.MaxCamps);
            if (slot < 0) continue;
            r.Camps.Add(new SofCampView
            {
                Slot = slot, Name = CampName(slot), State = InfraState.Building, X = q.HasPoint ? f.U(q.X) : -1f, Y = q.HasPoint ? f.V(q.Z) : -1f,
                Place = q.HasPoint ? PlaceOf(q.X, q.Z, c) : "AUTO PLACE", Holds = "", Row = qv.Row, Progress = qv.Progress, BuildLeft = qv.BuildLeft
            });
        }
        for (int i = 0; i < n; i++)
        {
            if ((taken & (1 << i)) != 0) continue;
            SofCampRow cr = s.Camps[i];
            bool lost = cr.Health == AnchorHealth.Down;
            if (!lost) r.CampsUp++;
            r.Camps.Add(new SofCampView
            {
                Slot = i, Name = CampName(i), Health = cr.Health, State = lost ? InfraState.Lost : cr.Health == AnchorHealth.Damaged ? InfraState.Damaged : InfraState.Up,
                X = f.U(cr.X), Y = f.V(cr.Z), Place = PlaceOf(cr.X, cr.Z, c), Holds = lost ? "" : Holds(i)
            });
        }
        r.Camps.Sort((a, b) => a.Slot.CompareTo(b.Slot));

        if (!fob.Queued)
        {
            bool up = c.WorldKnown && c.World.FobUp, held = s != null && s.Held.Count > 0;
            fob = up ? new SofFobView { Up = true, Tone = AvState.Ready, State = c.FobUntil > c.Now ? "UP · " + FrontRules.Clock(c.FobUntil - c.Now) + " LEFT" : "UP",
                    Note = "REARM + REFUEL BY THE HELD BUILDING · ROOM FOR " + FrontRules.TeamsPerBase + " MORE TEAMS" }
                : held ? new SofFobView { Tone = AvState.Inert, State = "NOT BUILT", Note = "PLACE IT ON A BUILDING YOUR TEAMS HOLD" }
                : new SofFobView { Tone = AvState.Caution, State = "NEEDS A SEIZED BUILDING", Note = "SEIZE A BUILDING FROM TARGETS, THEN PLACE IT THERE" };
        }
        r.Fob = fob;
    }

    private static string Holds(int camp)
    {
        string who = "";
        int k = 0;
        for (int slot = 0; slot < homes.Length; slot++)
            if (homes[slot] == camp) { who += (who.Length > 0 ? ", " : "") + SofRules.Callsign(slot); k++; }
        int room = FrontRules.TeamsPerBase - k;
        return k == 0 ? "ROOM FOR " + room + " TEAMS" : "HOLDS " + who + (room <= 0 ? " · FULL" : " · ROOM FOR " + room);
    }

    private static string HomeWord(SofStateData s, in SofTeamRow t, in FrontInputs c)
    {
        if (t.State == TeamState.Lost) return "NO CONTACT";
        int h = t.Slot < homes.Length ? homes[t.Slot] : -1;
        if (h < 0 || h >= s.Camps.Count) return c.WorldKnown && c.World.FobUp ? "HOME FOB" : "NO CAMP";
        bool at = t.State == TeamState.Ready && SofRules.Distance(t.X, t.Z, s.Camps[h].X, s.Camps[h].Z) <= SofDesk.BaseRadius;
        return (at ? "AT " : "HOME ") + CampName(h);
    }

    private static byte Verbs(SofStateData s, in SofTeamRow t)
    {
        bool moving = t.State == TeamState.Moving || t.State == TeamState.Returning;
        int on = (moving ? 1 : 0) | (moving || t.State == TeamState.OnSite ? 2 : 0) | (t.State == TeamState.Ready && !t.Carried ? 8 : 0);
        if (!t.Carried && (moving || t.State == TeamState.OnSite || (t.State == TeamState.Ready && Away(s, t)))) on |= 4;
        return (byte)on;
    }

    private static bool Away(SofStateData s, in SofTeamRow t)
    {
        foreach (SofCampRow cr in s.Camps) if (cr.Health != AnchorHealth.Down && SofRules.Distance(t.X, t.Z, cr.X, cr.Z) <= 50f) return false;
        foreach (SofHeldRow h in s.Held) if (SofRules.Distance(t.X, t.Z, h.X, h.Z) <= 50f) return false;
        return true;
    }

    private static string VerbNote(in SofTeamRow t, float now)
    {
        if (t.Carried) return "IN A HELO · +20 ODDS";
        switch (t.State)
        {
            case TeamState.Raising: return "TRAINING · READY IN " + FrontRules.Clock(t.EndsAt - now);
            case TeamState.Recovering: return "WIA · RECOVERS IN " + FrontRules.Clock(t.EndsAt - now);
            case TeamState.Pinned: return "PINNED · TAKES NO ORDERS";
            case TeamState.Lost: return "LOST · NO CONTACT";
            case TeamState.OnSite: return "HOLD HIDES · EXFIL ABANDONS";
            case TeamState.Moving: return "PUSH 1.5x FASTER · HOLD HIDES";
            case TeamState.Returning: return "HEADING HOME · PUSH SPEEDS";
            default: return t.LiftWaiting ? "HELO ASKED · LAND BESIDE IT" : "LIFT = HELO PICKUP · +20 ODDS";
        }
    }
}
