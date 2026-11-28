using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Presentation.Fronts;

namespace BoscaliSummer.Features.Support.Runtime
{
    public static class OpsAutomation
    {
        public static Dictionary<string, object> Open(Dictionary<string, object> args)
        {
            CallsPanel panel = Find<CallsPanel>();
            if (panel == null) return Fail("Open", "no OPS panel in this scene");
            panel.OpenForAutomation((OpsTab)Mathf.Clamp((int)Number(args, "tab", 1f), 1, 2));
            return Readout(null);
        }

        public static Dictionary<string, object> Window(Dictionary<string, object> args)
        {
            FrontController fronts = Find<FrontController>();
            if (fronts == null) return Fail("Window", "no front controller in this scene");
            if (Number(args, "close", 0f) > 0.5f) fronts.Close();
            else fronts.Open((Front)Mathf.Clamp((int)Number(args, "front", 0f), 0, 2));
            return Readout(null);
        }

        public static Dictionary<string, object> Verb(Dictionary<string, object> args)
        {
            SupportManager m = SupportManager.Active;
            if (m == null) return Fail("Verb", "no support manager");
            string verb = Text(args, "verb") ?? "";
            if (!replyHooked) { m.SpaceReplied += r => { lastOutcome = r.Outcome; lastCharged = r.Charged; }; replyHooked = true; }
            int request = 0;
            switch (verb)
            {
                case "hop":
                    spendMark = m.LocalAllocation;
                    int hopTo = ReachableNode(m.CyberMirror.State);
                    if (hopTo != 0) request = m.CyberHop(hopTo);
                    break;
                case "recon":
                    spendMark = m.LocalAllocation;
                    request = Recon(m);
                    break;
                case "directive":
                    request = m.FrontSetDirective((Front)Mathf.Clamp((int)Number(args, "front", 0f), 0, 2), (FrontDirective)Mathf.Clamp((int)Number(args, "directive", 1f), 0, 6));
                    break;
                case "queue":
#if !PUBLIC_RELEASE
                    if (Has(args, "bearing") && Has(args, "metres") && NearHeldBase(Number(args, "bearing", 0f), Number(args, "metres", 1500f), out float px, out float pz))
                    {
                        args["x"] = px; args["z"] = pz;
                        Plugin.Logger?.LogInfo("[Support.Sim] picked " + Mathf.RoundToInt(px) + ", " + Mathf.RoundToInt(pz));
                    }
#endif
                    request = m.FrontQueue((Front)Mathf.Clamp((int)Number(args, "front", 0f), 0, 2), (ProgrammeId)Mathf.Clamp((int)Number(args, "programme", 0f), 0, FrontRules.Programmes.Length - 1),
                        (byte)Mathf.Clamp((int)Number(args, "kind", 0f), 0, 3), Has(args, "x") && Has(args, "z"), Number(args, "x", 0f), Number(args, "z", 0f));
                    break;
                case "donate":
                    spendMark = m.LocalAllocation;
                    var donateFront = (Front)Mathf.Clamp((int)Number(args, "front", 0f), 0, 2);
                    var donateId = (ProgrammeId)Mathf.Clamp((int)Number(args, "programme", 0f), 0, FrontRules.Programmes.Length - 1);
                    if (m.FrontMirror.Known)
                        foreach (FrontQueueRow q in m.FrontMirror.State.Fronts[(int)donateFront].Queue)
                            if (q.Id == donateId && (!Has(args, "picked") || q.HasPoint)) { request = m.FrontDonate(donateFront, q.Row, (int)Number(args, "amount", 25f)); break; }
                    break;
                case "sync":
                    m.FrontFeed.Want(true); m.CyberFeed.Want(true); m.SofFeed.Want(true); m.OpsFeed.Want(true);
                    request = -1;
                    break;
                case "scan": spendMark = m.LocalAllocation; request = Scan(m, Arg(args, "unitUnit") as Unit, Text(args, "aim") == "footprint") ? -1 : 0; break;
                case "strict": Strict = true; request = -1; break;
                case "grade": GradeFloor = (int)Number(args, "floor", 6f); request = -1; break;
                case "rod": request = Fire(m, Text(args, "action") == "prsm" ? SupportActionId.Prsm : SupportActionId.Artillery); break;
                case "perk": request = Perk(m, Text(args, "action") ?? ""); break;
                case "mark":
                    if (m.SpaceMirror.State.Contacts.Count > 0) request = m.SpaceMark(m.SpaceMirror.State.Contacts[0].Id);
                    break;
                case "send":
                    var marks = new List<int>();
                    foreach (var mk in m.SpaceMirror.State.Marks) if (marks.Count < 6) marks.Add(mk.Id);
                    if (marks.Count > 0) request = m.SpaceSend(marks.ToArray());
                    break;
                case "claim":
                    CallsController calls = Find<CallsController>();
                    if (calls != null && m.SpaceMirror.State.Posts.Count > 0)
                    {
                        int post = m.SpaceMirror.State.Posts[0].CallId;
                        calls.PressTasked(post); calls.PressTasked(post);
                        request = post;
                    }
                    break;
                case "cruise":
                    if (GameManager.GetLocalAircraft(out Aircraft ac) && ac != null)
                        request = m.RequestAt(SupportActionId.Cruise, (ac.transform.position + ac.transform.forward * 20000f).ToGlobalPosition());
                    break;
                case "steer": request = Steer(m) ? 1 : 0; break;
#if !PUBLIC_RELEASE
                case "asat":
                    int trackKind = Mathf.Clamp((int)Number(args, "bird", 0f), 0, SpaceRules.BirdCount - 1);
                    request = m.FrontQueueAsat(m.OpsMirror.State.EnemyTrackIds[trackKind]);
                    break;
                case "asat-fixture": request = PrepareAsatFixture(Number(args, "padOnly", 0f) > 0.5f) ? 1 : 0; break;
                case "asat-stage":
                    if (BoscaliSummer.Core.Game.GameAccess.IsServer() && OpsService.Active != null &&
                        GameManager.GetLocalPlayer(out Player asatPilot) && asatPilot != null)
                        request = (int)OpsService.Active.RunAsatProgramme(asatPilot.HQ, m.OpsMirror.State.EnemyTrackIds[0]);
                    break;
                case "team":
                    request = SofService.Active != null && GameManager.GetLocalPlayer(out Player tp) && tp != null ? (int)SofService.Active.TrainTeam(tp.HQ).Outcome : -2;
                    break;
                case "reveal":
                    request = SofService.Active != null && GameManager.GetLocalPlayer(out Player rp) && rp != null && EnemyBase(rp.HQ, out GlobalPosition rb)
                        && SofService.Active.RevealArea(rp.HQ, (float)rb.x, (float)rb.z, Number(args, "radius", 3000f), SofRules.ReconRevealSeconds) ? 1 : 0;
                    break;
                case "relocate": request = Relocate(m, Mathf.Clamp((int)Number(args, "bird", 1f), 0, 2), Number(args, "range", 0f)); break;
                case "truckmove": request = m.MoveTruck((int)Number(args, "truck", 0f), Number(args, "x", 0f), Number(args, "z", 0f)); break;
                case "downlink":
                    SpaceFeedController feed = Find<SpaceFeedController>();
                    if (feed == null) return Fail("Verb", "no SPACE feed");
                    feed.SetMode((DownlinkMode)Mathf.Clamp((int)Number(args, "mode", 0f), 0, (int)DownlinkMode.Strike));
                    if (Has(args, "zoom")) feed.SetZoom(Number(args, "zoom", 1f));
                    if (Has(args, "slow")) OrbitRoom.AcquireSlow = Number(args, "slow", 1f);
                    string pick = Text(args, "select");
                    var sm = m.SpaceMirror.State;
                    if (pick == "mark" && sm.Marks.Count > 0) feed.SelectEntry(sm.Marks[0].Id);
                    else if (pick == "contact" && sm.Contacts.Count > 0) feed.SelectEntry(sm.Contacts[0].Id);
                    request = -1;
                    break;
#endif
                default: return Fail("Verb", "unknown verb '" + verb + "'");
            }
            Dictionary<string, object> r = Readout(m);
            r["request"] = request;
            return r;
        }

        internal static int GradeFloor;
        private static float spendMark;
        private static bool replyHooked;

        internal static bool Strict;
        private static int lastOutcome = -1, lastCharged;
        private static uint rodUnit;

        private static int Fire(SupportManager m, SupportActionId id)
        {
            var contacts = m.SpaceMirror.State.Contacts;
            if (contacts.Count == 0) return 0;
            FeedContact c = contacts[0];
            rodUnit = c.UnitId;
            spendMark = m.LocalAllocation;
            GlobalPosition aim = new GlobalPosition(c.X + 100f, 0f, c.Z);
            return m.RequestAt(id, aim);
        }

        private static int directSlot = -1;

        private static int Perk(SupportManager m, string name)
        {
            spendMark = m.LocalAllocation;
            switch (name)
            {
                case "overwatch":
                    return m.RequestAt(SupportActionId.Overwatch, MoverInFootprint(m, 1));
                case "starfall":
                {
                    GlobalPosition at = InFootprint(m, 2, false);
                    GlobalPosition self = GameManager.GetLocalAircraft(out Aircraft pilot) && pilot != null ? pilot.transform.position.ToGlobalPosition() : at;
                    if (Vector2.Distance(new Vector2(at.x, at.z), new Vector2(self.x, self.z)) > 28000f) at = Nadir(m, 2);
#if !PUBLIC_RELEASE
                    NoteLine(at);
#endif
                    return m.RequestAt(SupportActionId.Starfall, at);
                }
                case "siphon":
                    return m.RequestAt(SupportActionId.Siphon, GameManager.GetLocalAircraft(out Aircraft own) && own != null ? own.transform.position.ToGlobalPosition() : Nadir(m, 1));
                case "direct":
                {
                    directSlot = -1;
                    foreach (SofTeamRow t in m.SofMirror.State.Teams)
                        if (t.State == TeamState.Ready && (t.Mine || string.IsNullOrEmpty(t.Controller))) { directSlot = t.Slot; break; }
                    SofTargetRow target = default;
                    bool found = false;
                    foreach (SofTargetRow t in m.SofMirror.State.Targets)
                    {
                        if (t.Kind != TargetKind.Anchor && t.Kind != TargetKind.Ground) continue;
                        if (!found || (t.Kind == TargetKind.Anchor && target.Kind != TargetKind.Anchor)) { target = t; found = true; }
                    }
                    return found ? m.RequestAt(SupportActionId.DirectAction, new GlobalPosition(target.X, 0f, target.Z)) : 0;
                }
                default: return 0;
            }
        }

        private static bool Scan(SupportManager m, Unit self, bool footprint = false)
        {
            CallsController calls = Find<CallsController>();
            if (footprint && calls != null) return Pick(m, calls, Nadir(m, 1));
            if (calls == null || self == null || FactionRegistry.airbaseLookup == null) return false;
            Airbase best = null; float bestD = float.MaxValue;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            {
                if (a == null || a.center == null || a.CurrentHQ == null || a.CurrentHQ == self.NetworkHQ) continue;
                float d = (a.center.position - self.transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = a; }
            }
            if (best == null) return false;
            return Pick(m, calls, best.center.position.ToGlobalPosition());
        }

        private static bool Pick(SupportManager m, CallsController calls, GlobalPosition at)
        {
            calls.Press(SupportActionId.Recon);
            var pick = typeof(SupportManager).GetField("localPick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(m) as System.Action<GlobalPosition>;
            if (pick == null) return false;
            pick(at);
            return true;
        }

        private static GlobalPosition Nadir(SupportManager m, int k)
        {
            GeoBird g = m.OpsMirror.State.Geo[k];
            float now = SupportManager.MissionNow();
            Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
            var frame = new MapFrame(span.x, span.y);
            return new GlobalPosition(frame.X(g.U(now)), 0f, frame.Z(g.V(now)));
        }

        private static GlobalPosition MoverInFootprint(SupportManager m, int k)
        {
            GeoBird g = m.OpsMirror.State.Geo[k];
            float now = SupportManager.MissionNow();
            Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
            var frame = new MapFrame(span.x, span.y);
            GlobalPosition nadir = Nadir(m, k), best = nadir;
            FactionHQ mine = GameManager.GetLocalPlayer(out Player p) && p != null ? p.HQ : null;
            double bestD = double.MaxValue;
            var units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count; i++)
            {
                Unit u = units[i];
                if (!(u is GroundVehicle) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == mine || Mathf.Abs(u.speed) < 4f) continue;
                GlobalPosition q = u.transform.position.ToGlobalPosition();
                if (!g.Covers(now, frame.U(q.x), frame.V(q.z), GeoSpace.Footprint((BirdKind)k, g.Bus))) continue;
                double dx = q.x - nadir.x, dz = q.z - nadir.z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = q; }
            }
            return best;
        }

        private static GlobalPosition InFootprint(SupportManager m, int k, bool moving)
        {
            GeoBird g = m.OpsMirror.State.Geo[k];
            float now = SupportManager.MissionNow();
            Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
            var frame = new MapFrame(span.x, span.y);
            FeedContact best = default; bool found = false;
            foreach (FeedContact c in m.SpaceMirror.State.Contacts)
            {
                if (!g.Covers(now, frame.U(c.X), frame.V(c.Z), GeoSpace.Footprint((BirdKind)k, g.Bus))) continue;
                if (!found || (moving && c.Moving && !best.Moving)) { best = c; found = true; }
            }
            return found ? new GlobalPosition(best.X, 0f, best.Z) : Nadir(m, k);
        }

        private static int ReachableNode(CyberStateData s)
        {
            CyberIntrusionRow mine = default;
            bool have = false;
            foreach (CyberIntrusionRow x in s.Intrusions) if (x.Own) { mine = x; have = true; break; }
            var trucks = new List<EwSource>(4);
            var chain = new List<CyberNode>(4);
            int ordinal = 0;
            foreach (CyberAnchorRow a in s.Anchors)
            {
                if (a.Kind != AnchorKind.EwTruck) continue;
                if (a.Health != AnchorHealth.Down && !a.Packing) trucks.Add(new EwSource(ordinal, a.X, a.Z, AnchorRules.Reach(a.Health)));
                ordinal++;
            }
            if (have && mine.Held != null)
                foreach (int id in mine.Held)
                    foreach (CyberNodeRow r in s.Nodes) if (r.Id == id) chain.Add(new CyberNode(r.Id, r.Kind, r.X, r.Z, 0u, 0f, 0));
            foreach (CyberNodeRow r in s.Nodes)
            {
                if (r.Held || r.Hopping) continue;
                var cn = new CyberNode(r.Id, r.Kind, r.X, r.Z, 0u, 0f, 0);
                if (have ? CyberGraph.Reachable(cn, null, chain, out _, out _) : CyberGraph.Reachable(cn, trucks, null, out _, out _)) return r.Id;
            }
            return 0;
        }

        private static int Recon(SupportManager m)
        {
            if (!haveContact) return 0;
            foreach (SofTeamRow t in m.SofMirror.State.Teams)
            {
                if (t.State != TeamState.Ready || (!t.Mine && !string.IsNullOrEmpty(t.Controller))) continue;
                reconSlot = t.Slot;
                return m.SofMission(t.Slot, MissionKind.Recon, 0, contactX, contactZ);
            }
            return 0;
        }
        private static int reconSlot = -1;
        private static bool haveContact;
        private static float contactX, contactZ;

        private static bool Steer(SupportManager m)
        {
            CallsController calls = Find<CallsController>();
            if (calls == null || !GameManager.GetLocalAircraft(out Aircraft own) || own == null) return false;
            calls.SteerCruise();
            var pick = typeof(SupportManager).GetField("localPick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(m) as System.Action<GlobalPosition>;
            if (pick == null) return false;
            pick((own.transform.position + own.transform.forward * 5000f).ToGlobalPosition());
            return true;
        }

        public static Dictionary<string, object> Read(Dictionary<string, object> args) => Readout(null);

        private static int CountMovers(SupportManager m)
        {
            int n = 0;
            foreach (FeedContact c in m.SpaceMirror.State.Contacts) if (c.Moving) n++;
            return n;
        }

        private static Dictionary<string, object> Readout(SupportManager m)
        {
            m ??= SupportManager.Active;
            CallsPanel panel = Find<CallsPanel>();
            CallsController calls = Find<CallsController>();
            var r = new Dictionary<string, object> { { "ok", true }, { "manager", m != null }, { "panel", panel != null }, { "controller", calls != null } };
            if (panel != null)
            {
                r["installed"] = panel.Installed;
                r["screenActive"] = panel.ScreenActive;
                r["tab"] = (int)panel.Tab;
                r["consoleBuilt"] = panel.ConsoleRoot != null;
                OpsPageView pv = panel.View;
                r["perksReady"] = pv.PerksReady;
                r["perksTotal"] = pv.PerksTotal;
                r["frontsAhead"] = pv.FrontsAhead;
                r["alerts"] = pv.Alerts;
                var jobs = new List<BoscaliSummer.Core.Contracts.JobRow>(8);
                if (BoscaliSummer.Core.Services.ModuleServices.TryGet(out BoscaliSummer.Core.Contracts.ISupportJobs posted)) posted.CopyJobs(jobs);
                r["taskedRows"] = jobs.Count;
                var cards = new List<object>(3);
                foreach (FrontCardView c in pv.Cards)
                    cards.Add(new Dictionary<string, object> { { "front", (int)c.Front }, { "grade", c.Grade }, { "superiority", c.Superiority }, { "directive", c.Directive }, { "building", c.Building }, { "alert", c.Alert } });
                r["cards"] = cards;
            }
            FrontController fronts = Find<FrontController>();
            if (fronts != null)
            {
                r["windowOpen"] = fronts.IsOpen;
                r["windowOpenN"] = fronts.IsOpen ? 1 : 0;
                r["windowFront"] = (int)fronts.Current;
                r["frontWords"] = fronts.LastWords;
            }
            if (calls != null) { r["words"] = calls.LastWords; r["wordsAt"] = calls.LastWordsAt; }
            SpaceFeedController feed = Find<SpaceFeedController>();
            if (feed != null)
            {
                SpaceFeedView f = feed.View;
                r["feedShown"] = feed.Shown ? 1 : 0;
                r["feedMode"] = (int)f.Mode;
                r["feedZoom"] = f.Zoom;
                r["feedImage"] = f.Image != null ? 1 : 0;
                r["feedPost"] = f.PostTexture != null ? 1 : 0;
                r["feedPostMs"] = feed.PostPassMs;
                r["feedRefusal"] = f.Refusal;
                r["feedLink"] = f.Link;
                r["feedPackets"] = f.Packets;
                r["feedLook"] = f.HasLook ? 1 : 0;
                r["feedLookU"] = f.LookU; r["feedLookV"] = f.LookV; r["feedLookKm"] = f.LookKm; r["feedLookNote"] = f.LookNote ?? "";
                Camera eye = Camera.main;
                if (eye != null && f.HasLook)
                {
                    MapFrame lf = FrontController.Frame();
                    GlobalPosition at = eye.transform.position.ToGlobalPosition();
                    r["feedLookFromEyeKm"] = Mathf.Sqrt(Mathf.Pow(lf.X(f.LookU) - at.x, 2f) + Mathf.Pow(lf.Z(f.LookV) - at.z, 2f)) / 1000f;
                }
                r["feedSelected"] = f.SelectedId; r["feedBrackets"] = f.Brackets.Count;
                r["feedStrikeEta"] = f.Strike.Has ? f.Strike.Eta : -1f; r["feedStrikeHeld"] = f.Strike.Held ? 1 : 0; r["feedStrikeOn"] = f.Strike.OnPicture ? 1 : 0;
                r["feedTelemetry"] = string.Join(" | ", f.Telemetry);
            }
            if (m == null) return r;
            r["online"] = m.Online;
            r["allocation"] = m.LocalAllocation;
            r["spaceKnown"] = m.SpaceMirror.Known;
            r["spaceActive"] = m.SpaceMirror.State.Active;
            r["cyberKnown"] = m.CyberMirror.Known;
            r["cyberActive"] = m.CyberMirror.State.Active;
            r["cyberNodes"] = m.CyberMirror.State.Nodes.Count;
            r["cyberIntrusions"] = m.CyberMirror.State.Intrusions.Count;
            r["sofKnown"] = m.SofMirror.Known;
            r["sofActive"] = m.SofMirror.State.Active;
            r["sofTeams"] = m.SofMirror.State.Teams.Count;
            int ready = 0, tasked = 0;
            foreach (SofTeamRow t in m.SofMirror.State.Teams)
            {
                if (t.State == TeamState.Ready) ready++;
                if (t.Mission != MissionKind.None) tasked++;
                if (t.Slot == reconSlot) { r["reconState"] = (int)t.State; r["reconMission"] = (int)t.Mission; r["reconMine"] = t.Mine ? 1 : 0; }
                if (t.Slot == directSlot) { r["directState"] = (int)t.State; r["directMission"] = (int)t.Mission; }
            }
            r["sofReady"] = ready;
            r["sofTasked"] = tasked;
            int myHeld = 0, hopping = 0;
            foreach (CyberIntrusionRow x in m.CyberMirror.State.Intrusions)
                if (x.Own) { myHeld = x.Held != null ? x.Held.Length : 0; hopping = x.Phase == IntrusionPhase.Hopping ? 1 : 0; }
            r["cyberMyHeld"] = myHeld;
            r["cyberHopping"] = hopping;
            float nearest = float.MaxValue;
            foreach (CyberAnchorRow a in m.CyberMirror.State.Anchors)
                if (a.Kind == AnchorKind.EwTruck && a.Health != AnchorHealth.Down)
                    foreach (CyberNodeRow n in m.CyberMirror.State.Nodes)
                        nearest = Mathf.Min(nearest, Mathf.Sqrt((a.X - n.X) * (a.X - n.X) + (a.Z - n.Z) * (a.Z - n.Z)));
            r["cyberNearestKm"] = nearest < float.MaxValue ? Mathf.RoundToInt(nearest / 1000f) : -1;
            r["cyberReachable"] = ReachableNode(m.CyberMirror.State) != 0 ? 1 : 0;
            if (m.SpaceMirror.State.Contacts.Count > 0) { haveContact = true; contactX = m.SpaceMirror.State.Contacts[0].X; contactZ = m.SpaceMirror.State.Contacts[0].Z; }
            else if (!haveContact && m.CyberMirror.State.Nodes.Count > 0) { haveContact = true; contactX = m.CyberMirror.State.Nodes[0].X; contactZ = m.CyberMirror.State.Nodes[0].Z; }
            r["sofCamps"] = m.SofMirror.State.Camps.Count;
            r["opsKnown"] = m.OpsMirror.Known;
            r["opsActive"] = m.OpsMirror.State.Active;
            r["opsRows"] = m.OpsMirror.State.Rows.Count;
            r["frontKnown"] = m.FrontMirror.Known;
            if (m.FrontMirror.Known)
                for (int f = 0; f < FrontRules.FrontCount; f++)
                {
                    FrontRow row = m.FrontMirror.State.Fronts[f];
                    r["front" + f + "Directive"] = (int)row.Directive;
                    r["front" + f + "Queue"] = row.Queue.Count;
                    r["front" + f + "Budget"] = (int)row.Budget;
                    r["front" + f + "Power"] = (int)System.Math.Round(FrontSuperiority.Power(row.Superiority) * 100f);
                }
            r["airborne"] = GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled ? 1 : 0;
            r["spentSinceVerb"] = spendMark > 0f ? spendMark - m.LocalAllocation : 0f;
            r["lastReplyAction"] = (int)m.LastReplyAction; r["lastReplyResult"] = (int)m.LastReplyResult; r["lastReplyContacts"] = m.LastReplyContacts;
            r["spaceMovers"] = CountMovers(m);
            if (rodUnit != 0u)
            {
                bool alive = UnitRegistry.TryGetUnit(new PersistentID { Id = rodUnit }, out Unit tu) && tu != null && !tu.disabled;
                r["rodTargetAlive"] = alive ? 1 : 0;
            }
            if (m.FrontMirror.Known && m.FrontMirror.State.Fronts[0].Queue.Count > 0) r["front0Pct"] = (int)m.FrontMirror.State.Fronts[0].Queue[0].Percent;
            float budgetTotal = 0f;
            if (m.FrontMirror.Known) for (int f = 0; f < FrontRules.FrontCount; f++) budgetTotal += m.FrontMirror.State.Fronts[f].Budget;
            r["budgetTotal"] = (int)budgetTotal;
            r["spaceContacts"] = m.SpaceMirror.State.Contacts.Count;
            r["spaceMarks"] = m.SpaceMirror.State.Marks.Count;
            r["spacePosts"] = m.SpaceMirror.State.Posts.Count;
            r["cruiseFlying"] = m.TryFlyingCruise(out _, out int cruiseLegs) ? 1 : 0;
            r["cruiseLegs"] = cruiseLegs;
#if !PUBLIC_RELEASE
            FollowReadout(m, r);
            if (GameManager.GetLocalPlayer(out Player me) && me != null && me.HQ != null)
            {
                BuildReadout(me.HQ, "own", r);
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs != null) foreach (FactionHQ hq in hqs) if (hq != null && hq != me.HQ) { BuildReadout(hq, "enemy", r); break; }
            }
#endif
            return r;
        }

#if !PUBLIC_RELEASE

        private static bool EnemyBase(FactionHQ viewer, out GlobalPosition p)
        {
            p = default;
            if (FactionRegistry.airbaseLookup == null) return false;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            {
                if (a == null || a.disabled || a.AttachedAirbase || a.center == null || a.CurrentHQ == null || a.CurrentHQ == viewer) continue;
                p = a.center.position.ToGlobalPosition();
                return true;
            }
            return false;
        }

        private static void BuildReadout(FactionHQ hq, string prefix, Dictionary<string, object> r)
        {
            int infra = 0;
            SpaceService space = Find<SpaceService>();
            if (space != null && space.TryGetStateCoarse(hq, out SpaceState s))
            {
                int up = ~s.DownMask & ((1 << SpaceRules.BirdCount) - 1);
                r[prefix + "Pads"] = s.LiveUplinkCount;
                r[prefix + "BirdsUp"] = up;
                r[prefix + "Optical"] = up & 1;
                r[prefix + "BirdsLaunched"] = (int)s.LaunchedMask;
                float now = SupportManager.MissionNow();
                for (int i = 0; i < SpaceRules.BirdCount; i++)
                {
                    var kind = (BirdKind)i;
                    GeoBird geo = s.Geo(kind);
                    string key = prefix + "Bird" + i;
                    r[key + "Bus"] = s.HasBird(kind) ? (int)geo.Bus : -1;
                    r[key + "U"] = geo.U(now);
                    r[key + "V"] = geo.V(now);
                }
                infra += s.LiveUplinkCount;
            }
            if (CyberService.Active != null && CyberService.Active.TryDesk(hq, out CyberDesk cd))
            {
                r[prefix + "DataCenters"] = cd.Anchors.LiveCount(AnchorKind.DataCenter);
                r[prefix + "Trucks"] = cd.Anchors.LiveCount(AnchorKind.EwTruck);
                infra += cd.Anchors.LiveCount(AnchorKind.DataCenter);
            }
            if (SofService.Active != null && SofService.Active.TryDesk(hq, out SofDesk sd))
            {
                r[prefix + "Camps"] = sd.Camps.LiveCount();
                r[prefix + "Teams"] = sd.ActiveCount;
                infra += sd.Camps.LiveCount();
            }
            r[prefix + "Infra"] = infra;
        }
#endif

#if !PUBLIC_RELEASE
        private static bool PrepareAsatFixture(bool padOnly)
        {
            if (!BoscaliSummer.Core.Game.GameAccess.IsServer() || !GameManager.GetLocalPlayer(out Player pilot) || pilot == null) return false;
            SpaceService space = Find<SpaceService>();
            if (space == null || !BuildPad(pilot.HQ)) return false;
            if (padOnly) return true;
            var factions = FactionRegistry.GetAllHQs();
            if (factions == null) return false;
            foreach (FactionHQ enemy in factions)
                if (enemy != null && enemy != pilot.HQ && BuildPad(enemy) && space.TryGetStateCoarse(enemy, out SpaceState state))
                    return state.HasBird(BirdKind.Optical) || space.TryLaunchBird(enemy, BirdKind.Optical);
            return false;

            bool BuildPad(FactionHQ owner) => space.TryGetState(owner, out SpaceState state) &&
                (state.LiveUplinkCount > 0 || space.TryBuildPad(owner, false, 0f, 0f, out _));
        }

        private static float burnSeconds;
        private static GlobalPosition lineAim, lineFrom;
        private static bool haveLine;
        private static readonly List<Unit> followed = new List<Unit>(24);
        private static readonly Dictionary<uint, Vector2> firstLive = new Dictionary<uint, Vector2>(), firstContact = new Dictionary<uint, Vector2>();

        private static bool NearHeldBase(float bearing, float metres, out float x, out float z)
        {
            x = z = 0f;
            FactionHQ hq = SceneSingleton<DynamicMap>.i != null ? SceneSingleton<DynamicMap>.i.HQ : null;
            if (hq == null || FactionRegistry.airbaseLookup == null) return false;
            Vector3 me = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            Airbase best = null;
            float bestD = float.MaxValue;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            {
                if (a == null || a.disabled || a.AttachedAirbase || a.CurrentHQ != hq || a.center == null) continue;
                float d = (a.center.position - me).sqrMagnitude;
                if (d < bestD) { bestD = d; best = a; }
            }
            if (best == null) return false;
            GlobalPosition c = best.center.position.ToGlobalPosition();
            float r = bearing * Mathf.Deg2Rad;
            x = (float)c.x + Mathf.Sin(r) * metres; z = (float)c.z + Mathf.Cos(r) * metres;
            Plugin.Logger?.LogInfo("[Support.Sim] base " + best.name + " at " + Mathf.RoundToInt((float)c.x) + ", " + Mathf.RoundToInt((float)c.z));
            return true;
        }

        private static MapFrame Theatre()
        {
            Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
            return new MapFrame(span.x, span.y);
        }

        private static bool EnemyMover(Unit u, FactionHQ mine) =>
            u is GroundVehicle && !u.disabled && u.NetworkHQ != null && u.NetworkHQ != mine && Mathf.Abs(u.speed) >= 4f &&
            u.LineOfSight(u.transform.position + Vector3.up * 20000f, 1000f);

        private static int Relocate(SupportManager m, int k, float range)
        {
            burnSeconds = 0f;
            if (!m.OpsMirror.Known) return 0;
            GeoBird g = m.OpsMirror.State.Geo[k];
            float now = SupportManager.MissionNow(), bu = g.U(now), bv = g.V(now), best = float.MaxValue, tu = 0f, tv = 0f;
            MapFrame frame = Theatre();
            FactionHQ mine = GameManager.GetLocalPlayer(out Player p) && p != null ? p.HQ : null;
            var units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count; i++)
            {
                if (!EnemyMover(units[i], mine)) continue;
                GlobalPosition q = units[i].transform.position.ToGlobalPosition();
                float u = frame.U(q.x), v = frame.V(q.z), d = GeoBird.Distance(bu, bv, u, v);
                if (d < best) { best = d; tu = u; tv = v; }
            }
            if (best == float.MaxValue) return 0;
            if (range > 0f && GameManager.GetLocalAircraft(out Aircraft own) && own != null)
            {
                GlobalPosition o = own.transform.position.ToGlobalPosition();
                var toward = new Vector2(frame.X(tu) - o.x, frame.Z(tv) - o.z);
                if (toward.magnitude > range) toward = toward.normalized * range;
                tu = frame.U(o.x + toward.x); tv = frame.V(o.z + toward.y);
                best = GeoBird.Distance(bu, bv, tu, tv);
            }
            m.FrontSetFocus(Front.Space, frame.X(tu), frame.Z(tv));
            if (best <= GeoSpace.Footprint((BirdKind)k, g.Bus) * 0.6f) return -1;
            burnSeconds = best / g.Speed;
            return m.RelocateBird(k, tu, tv);
        }

        private static void NoteLine(GlobalPosition aim)
        {
            lineAim = aim;
            lineFrom = GameManager.GetLocalAircraft(out Aircraft own) && own != null ? own.transform.position.ToGlobalPosition() : new GlobalPosition(aim.x, 0f, aim.z - 1000f);
            haveLine = true;
        }

        public static Dictionary<string, object> Frame(Dictionary<string, object> args)
        {
            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            if (!haveLine || camera == null) return Fail("Frame", haveLine ? "no camera" : "no STARFALL line yet");
            Find<FrontController>()?.Close();
            if (!SupportTargeting.TryMapPoint(lineAim, out Vector3 ground)) ground = lineAim.ToLocalPosition();
            Vector3 along = lineAim.ToLocalPosition() - lineFrom.ToLocalPosition();
            along.y = 0f;
            along = along.sqrMagnitude > 1f ? along.normalized : Vector3.forward;
            Vector3 eye = ground + Vector3.Cross(Vector3.up, along) * Number(args, "distance", 4000f) - along * Number(args, "back", 0f) + Vector3.up * Number(args, "height", 600f);
            if (SupportTargeting.TryMapPoint(eye.ToGlobalPosition(), out Vector3 under) && eye.y < under.y + 150f) eye.y = under.y + 150f;
            Vector3 look = ground + Vector3.up * Number(args, "look", 0f);
            float fov = Number(args, "fov", 60f);
            camera.SetCameraPosition(eye.ToGlobalPosition(), Quaternion.LookRotation(look - eye));
            camera.cameraVelocity = Vector3.zero;
            camera.allowInputs = false;
            camera.SetDesiredFoV(fov, fov);
            SceneSingleton<DynamicMap>.i?.Minimize();
            Dictionary<string, object> r = Readout(null);
            r["eyeAgl"] = Mathf.RoundToInt(eye.y - ground.y);
            return r;
        }

        private static void FollowReadout(SupportManager m, Dictionary<string, object> r)
        {
            FactionHQ mine = GameManager.GetLocalPlayer(out Player p) && p != null ? p.HQ : null;
            int movers = 0;
            var units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count; i++) if (EnemyMover(units[i], mine)) movers++;
            r["enemyMovers"] = movers;
            r["burnSeconds"] = Mathf.RoundToInt(burnSeconds);
            float now = SupportManager.MissionNow();
            for (int k = 0; k < 3; k++) r["bird" + k + "Burning"] = m.OpsMirror.State.Geo[k].Moving(now) ? 1 : 0;
            followed.Clear();
            if (mine != null) m.CopyFollowed(mine, followed);
            int alive = 0, seen = 0, moving = 0;
            float lag = 0f, moved = 0f, trail = 0f;
            foreach (Unit u in followed)
            {
                if (u == null || u.disabled) continue;
                alive++;
                uint id = u.persistentID.Id;
                GlobalPosition q = u.transform.position.ToGlobalPosition();
                var live = new Vector2(q.x, q.z);
                if (!firstLive.TryGetValue(id, out Vector2 start)) firstLive[id] = start = live;
                moved = Mathf.Max(moved, Vector2.Distance(start, live));
                foreach (FeedContact c in m.SpaceMirror.State.Contacts)
                {
                    if (c.UnitId != id) continue;
                    seen++;
                    if (c.Moving) moving++;
                    var at = new Vector2(c.X, c.Z);
                    lag = Mathf.Max(lag, Vector2.Distance(at, live));
                    if (!firstContact.TryGetValue(id, out Vector2 c0)) firstContact[id] = c0 = at;
                    trail = Mathf.Max(trail, Vector2.Distance(c0, at));
                    break;
                }
            }
            r["followed"] = followed.Count;
            r["followedAlive"] = alive;
            r["followedSeen"] = seen;
            r["followedMoving"] = moving;
            r["followedLagM"] = Mathf.RoundToInt(lag);
            r["followedMovedM"] = Mathf.RoundToInt(moved);
            r["followedTrailM"] = Mathf.RoundToInt(trail);
        }
#endif

        public static Dictionary<string, object> SoloRead(Dictionary<string, object> args)
        {
            SupportManager m = SupportManager.Active;
            Dictionary<string, object> r = Readout(m);
            if (m == null) return r;
            if (m.FrontMirror.Known)
            {
                int sup = 0;
                for (int f = 0; f < FrontRules.FrontCount; f++)
                {
                    FrontRow row = m.FrontMirror.State.Fronts[f];
                    r["front" + f + "Sup"] = (int)row.Superiority;
                    r["front" + f + "Pct"] = row.Queue.Count > 0 ? (int)row.Queue[0].Percent : -1;
                    sup += row.Superiority;
                }
                r["supSum"] = sup;
            }
            r["lastOutcome"] = lastOutcome; r["lastCharged"] = lastCharged;
            r["enemyBirdsDown"] = (int)m.OpsMirror.State.EnemyBirdsDown;
#if !PUBLIC_RELEASE
            r["asatFlights"] = m.OpsMirror.State.Flights.Count;
            r["asatIncomingBird"] = m.OpsMirror.State.IncomingBird;
            r["asatIncomingLaunched"] = m.OpsMirror.State.IncomingLaunched;
            for (int i = 0; i < SpaceRules.BirdCount; i++) r["asatTrack" + i] = m.OpsMirror.State.EnemyTrackIds[i];
            if (m.FrontMirror.Known)
                foreach (FrontQueueRow row in m.FrontMirror.State.Fronts[(int)Front.Space].Queue)
                    if (row.Id == ProgrammeId.Asat) { r["asatQueuedTrack"] = row.TargetTrack; break; }
#endif
            int gradeLocks = 0;
            foreach (Domain.Calls.CallRow row in Domain.Calls.CallSheet.Rows)
                if (m.LockReason(row.Id).StartsWith("NEEDS ", System.StringComparison.Ordinal)) gradeLocks++;
            r["gradeLocks"] = gradeLocks;
            if (FrontService.Active != null && GameManager.GetLocalPlayer(out Player p) && p != null &&
                FrontService.Active.EnemyReadout(p.HQ, out int q, out int es, out float hb))
            { r["enemyQueued"] = q; r["enemySup"] = es; r["hostBudget"] = (int)hb; }
            return r;
        }

        private static T Find<T>() where T : Object
        {
            T[] all = Resources.FindObjectsOfTypeAll<T>();
            return all.Length > 0 ? all[0] : null;
        }

        private static Dictionary<string, object> Fail(string hook, string error) => Failure("OpsAutomation", hook, error);

#if !PUBLIC_RELEASE

        public static Dictionary<string, object> Mfd(Dictionary<string, object> args)
        {
            CallsPanel panel = Find<CallsPanel>();
            CallsController calls = Find<CallsController>();
            SupportManager m = SupportManager.Active;
            if (panel == null || calls == null || m == null) return Fail("Mfd", "no OPS page in this scene");
            BoscaliSummer.Core.Services.ModuleServices.TryGet(out BoscaliSummer.Core.Contracts.ISupportJobs jobs);
            string what = Text(args, "do") ?? "";
            var r = new Dictionary<string, object>();
            switch (what)
            {
                case "perk":
                    if (!System.Enum.TryParse(Text(args, "action") ?? "", out SupportActionId id)) return Fail("Mfd", "unknown perk '" + Text(args, "action") + "'");
                    panel.SelectTab(OpsTab.Perks);
                    panel.ClickPerk(id);
                    break;
                case "post":
                    var posts = m.SpaceMirror.State.Posts;
                    if (posts.Count == 0 || jobs == null) { r["found"] = 0; break; }
                    r["found"] = 1; r["post"] = posts[0].CallId;
                    jobs.Act(posts[0].CallId);
                    break;
                case "fire": if (calls.TaskedArmedId != 0) jobs?.Act(calls.TaskedArmedId); break;
                case "strip": panel.PressStrip(); break;
                case "disarm": panel.PressDisarm(); break;
            }
            r["ok"] = true;
            r["tab"] = (int)panel.Tab;
            r["armed"] = calls.Armed.HasValue ? (int)calls.Armed.Value : 0;
            r["armedName"] = calls.Armed.HasValue ? calls.Armed.Value.ToString() : "";
            r["taskedArmed"] = calls.TaskedArmedId;
            r["claimPending"] = calls.TaskedClaimPending ? 1 : 0;
            r["pending"] = calls.Pending ? 1 : 0;
            r["words"] = calls.LastWords ?? "";
            r["allocation"] = (int)m.LocalAllocation;
            r["posts"] = m.SpaceMirror.State.Posts.Count;
            OpsPageView v = panel.View;
            StripView sv = v.PerkStrip;
            r["stripHas"] = sv.Has ? 1 : 0;
            r["stripPrimary"] = sv.Primary ?? "";
            r["stripFire"] = sv.PrimaryFire ? 1 : 0;
            r["stripId"] = sv.Id;
            var rows = new List<BoscaliSummer.Core.Contracts.JobRow>(8);
            jobs?.CopyJobs(rows);
            r["postFire"] = rows.Exists(j => j.Mine && j.Act == "FIRE") ? 1 : 0;
            SupportHudLine hud = Find<SupportHudLine>();
            r["frontNotices"] = hud != null ? hud.FrontNoticeCount : -1;
            r["frontNotice"] = hud != null ? hud.LastFrontNotice : "";
            return r;
        }
#endif
    }
}
