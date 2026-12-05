using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal sealed class FrontController : MonoBehaviour, ISceneService, IFrontActions
    {
        private const float Refresh = 0.2f, PressGap = 0.12f, WordsHold = 8f;

        private static readonly string[] Resting =
        {
            "",
            "BUILD DATA CENTER > click a held airbase. DEPLOY TRUCK > click near it. On NODES: a node in reach > HOP, then hold it or BURN it. Esc closes.",
            "BUILD CAMP > click ground you hold. TRAIN a team. Pick a target on TARGETS (or click open ground for RECON): the nearest ready team is picked, SEND sends it. SWEEP hunts intruders. Esc closes.",
        };

        private SupportManager manager;
        private CallsController calls;
        private SpaceFeedController feed;
        private SpaceDesk desk;

        private OpsFrontWindow window;
        private readonly FrontRoomView view = new FrontRoomView(), spaceView = new FrontRoomView();
        private Front current = Front.Cyber;
        private float spaceNext;
        private bool open, requireOwnship, mapWasUp;
        private float nextRefresh, nextPress, wordsAt = -100f;
        private int lastFaction, selectedNode, selectedTeam = -1, selectedTarget;
        private int pendingRequest;
        private float pendingAtWall, failedUntil;
        private bool refreshFaulted;
        private Front pendingFront;
        private string pendingWhat = "";
        private SpaceCommandKind pendingKind;
        private string words = "";
        private AvState wordsTone = AvState.Inert;
        private readonly bool[] hasBird = new bool[3];

        public bool IsOpen => open && window != null && window.IsOpen;
        public Front Current => current;

        public string LastWords => words;
        public float LastWordsAt => wordsAt;
        public AvState LastWordsTone => wordsTone;

        public void Configure(SupportManager supportManager, CallsController callsController, SpaceFeedController feedController, SpaceDesk spaceDesk)
        {
            desk = spaceDesk;
            manager = supportManager;
            calls = callsController;
            feed = feedController;
            if (manager != null) manager.SpaceReplied += OnReply;
        }

        private void OnDestroy()
        {
            if (manager != null) manager.SpaceReplied -= OnReply;
            Shut();
            WantFeeds(false);
        }

        public void ResetForScene()
        {
            Shut();
            ClearSelections();
            pendingRequest = 0;
            failedUntil = 0f; refreshFaulted = false;
            spaceNext = 0f;
            words = "";
            wordsAt = -100f;
            lastFaction = 0;
            WantFeeds(false);
        }

        public bool Open(Front front)
        {
            if (manager == null || front == Front.Space) return false; // SPACE lives on the OPS panel tab and the map
            if (IsOpen) { SelectFront(front); return true; }
            if (!SpaceCockpitThreatProbe.TryRead(out CockpitThreatSnapshot snap) || !snap.ValidOperator) { Say("NEGATIVE: NO OPERATOR · SPAWN OR TAKE A SEAT", AvState.Danger); return false; }
            requireOwnship = snap.ValidOwnship;
            if (window == null)
            {
                window = OpsFrontWindow.Create(transform, this);
                if (window == null) { Say("NEGATIVE: WINDOW UNAVAILABLE", AvState.Danger); return false; }
                window.Closed += OnClosed;
            }
            current = front;
            int faction = CurrentFaction();
            if (faction != lastFaction) ClearSelections();
            lastFaction = faction;

            if (calls != null && (calls.Armed != null || calls.TaskedArmedId != 0 || calls.SteeringCruise)) calls.Disarm();
            WantFeeds(true);
            bool shown;
            try { Build(); shown = window.Open(view); }
            catch (System.Exception e) { Plugin.Logger?.LogError("OPS front window build failed: " + e); shown = false; }
            if (!shown) { WantFeeds(false); Say("NEGATIVE: WINDOW COULD NOT OPEN", AvState.Danger); return false; }
            open = true;
            mapWasUp = DynamicMap.mapMaximized;
            badSince = -1f;
            nextRefresh = Time.unscaledTime + Refresh;
            return true;
        }

        public void Close()
        {
            if (window != null) window.Close();
        }

        private void Shut()
        {
            if (window != null && window.IsOpen) window.Close();
            open = false;
        }

        private void OnClosed() => open = false;

        private void ClearSelections()
        {
            selectedNode = 0; selectedTeam = -1; selectedTarget = 0;
            ShadowRoomView sof = view.Shadow;
            sof.HasPoint = false; sof.Reason = ""; sof.AimSeen = 0; sof.PickedId = 0;
        }

        private const float BadGraceSeconds = 4f;
        private float badSince = -1f;

        private void Update()
        {
            if (manager == null) return;
            if (feed != null) feed.ReportWatch = desk != null && desk.Active;
            WantFeeds(open);
            // SPACE verbs are sent with the window closed, so the no-answer timeout must run regardless.
            if (pendingRequest != 0 && Time.unscaledTime - pendingAtWall > 6f) { pendingRequest = 0; Say("NEGATIVE: NO ANSWER — PRESS AGAIN", AvState.Danger); }
            if (!open) return;
            if (window == null || !window.IsOpen) { OnClosed(); return; }

            bool mapUp = DynamicMap.mapMaximized;
            if (mapWasUp && !mapUp) { mapWasUp = false; Close(); return; }
            mapWasUp = mapUp;
            try
            {
                bool bad = !SpaceCockpitThreatProbe.TryRead(out CockpitThreatSnapshot snap) || !snap.ValidOperator || (requireOwnship && !snap.ValidOwnship) || CurrentFaction() != lastFaction;
                if (!bad) badSince = -1f;
                else
                {
                    if (badSince < 0f) badSince = Time.unscaledTime;
                    if (Time.unscaledTime - badSince >= BadGraceSeconds) { badSince = -1f; Close(); return; }
                }
                if (Time.unscaledTime < failedUntil || Time.unscaledTime < nextRefresh) return;
                nextRefresh = Time.unscaledTime + Refresh;
                Build();
                window.Paint(view);
                refreshFaulted = false;
                Footer();
            }
            catch (Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                if (!refreshFaulted) Plugin.Logger?.LogError("OPS front window refresh failed: " + e);
                refreshFaulted = true;
                nextRefresh = failedUntil;
            }
        }

        private void WantFeeds(bool on)
        {
            if (manager == null) return;
            manager.CyberFeed.Want(on && (current == Front.Cyber || current == Front.Sof));
            manager.SofFeed.Want(on && (current == Front.Sof || current == Front.Cyber));
        }

        private int CurrentFaction()
        {
            if (GameManager.GetLocalPlayer(out Player player) && player != null && player.HQ != null) return manager.FactionKeyOf(player.HQ);
            return 0;
        }

        private void Build() => Fill(view, current);

        // The SPACE tab's view, built without any window and cached for one refresh.
        internal FrontRoomView SpaceView()
        {
            if (manager == null) return null;
            if (Time.unscaledTime < spaceNext) return spaceView;
            spaceNext = Time.unscaledTime + Refresh;
            Fill(spaceView, Front.Space);
            return spaceView;
        }

        private void Fill(FrontRoomView view, Front front)
        {
            float now = SupportManager.MissionNow();
            FrontInputs c = Inputs(now, front);
            FrontMirror fm = manager.FrontMirror;
            FrontViews.Common(view, front, fm.State, fm.Known, c);
            switch (front)
            {
                case Front.Space:
                    OpsStateData ops = manager.OpsMirror.Known ? manager.OpsMirror.State : null;
                    // The views still speak kinds (P3 moves them to slots).
                    view.IncomingBird = ops != null && ops.Active && ops.IncomingBird >= 0 && ops.IncomingBird < OpsWire.SlotCount ? (int)ops.Slots[ops.IncomingBird].Kind : -1;
                    view.IncomingSeconds = view.IncomingBird < 0 ? 0f : Math.Max(0f, ops.IncomingDeadline - now);
                    view.IncomingLaunched = view.IncomingBird >= 0 && ops.IncomingLaunched;
                    view.IncomingClear = view.IncomingBird >= 0 && ops.IncomingClear;
                    view.IncomingPassSeconds = view.IncomingBird < 0 ? 0f : Math.Max(0f, ops.IncomingConjunctionAt - now);
                    view.OutgoingTrackId = ops != null && ops.Active ? ops.OutgoingTrackId : 0;
                    view.OutgoingSeconds = view.OutgoingTrackId == 0 ? 0f : Math.Max(0f, ops.OutgoingDeadline - now);
                    view.OutgoingLaunched = view.OutgoingTrackId != 0 && ops.OutgoingLaunched;
                    FrontViews.Orbit(view, c);
                    view.Ops = ops != null && ops.Active ? ops : null;
                    if (manager.Settings != null)
                    {
                        view.Slots.PadCap = manager.Settings.SpacePadCap.Value;
                        view.Slots.SatsPerPad = manager.Settings.SpaceSatsPerPad.Value;
                        view.Slots.KineticCap = manager.Settings.SpaceKineticCap.Value;
                    }
                    SpaceTabText.Mirror(view.Slots, view.Ops, now);
                    if (feed != null) { view.Feed = feed.View; view.CollectionReport = feed.CollectionReport(now); }
                    break;
                case Front.Cyber:
                    FrontViews.Network(view, c, manager.CyberMirror.State, manager.CyberMirror.Known, selectedNode);
                    if (view.Network.Active) selectedNode = view.Network.SelectedId;
                    if (pendingRequest != 0 && ((pendingKind >= SpaceCommandKind.CyberHop && pendingKind <= SpaceCommandKind.CyberDrop) || pendingKind == SpaceCommandKind.CyberPurge))
                    {
                        view.Network.Next = (pendingKind == SpaceCommandKind.CyberHop ? "HOP" : pendingKind == SpaceCommandKind.CyberBurn ? "BURN" : pendingKind == SpaceCommandKind.CyberPurge ? "PURGE" : "DROP") + " PENDING · " + Mathf.Max(0, (int)(Time.unscaledTime - pendingAtWall)) + " S · WAITING FOR THE HOST";
                        view.Network.NextTone = AvState.Info;
                    }
                    break;
                default:
                    FrontViews.Shadow(view, c, manager.SofMirror.State, manager.SofMirror.Known, manager.CyberMirror.Known ? manager.CyberMirror.State : null, selectedTeam, selectedTarget);

                    if (manager.SofMirror.Known) { selectedTeam = view.Shadow.SelectedSlot; selectedTarget = view.Shadow.SelectedTargetId; }
                    break;
            }
            FrontViews.Terms(view);
        }

        internal static MapFrame Frame()
        {
            Vector2 span = TheaterFrame.Resolve();
            return new MapFrame(span.x, span.y);
        }

        private FrontInputs Inputs(float now, Front front)
        {
            SpaceFeedMirror space = manager.SpaceMirror;
            OpsStateData ops = manager.OpsMirror.State;
            var c = new FrontInputs
            {
                Allocation = (int)manager.LocalAllocation, Grades = manager.LocalGrades(), Now = now, CostScale = manager.Settings != null ? manager.Settings.ProgrammeCostScale.Value : 1f,
                Utc = DateTime.UtcNow, Frame = Frame(), HasBird = hasBird,
                BirdsDown = manager.OpsMirror.Known ? ops.BirdsDown(now) : (byte)0, BirdsLaunched = manager.OpsMirror.Known ? ops.BirdsLaunched : (byte)0,
                EnemyTrackIds = manager.OpsMirror.Known && ops.Active ? EnemyKindTracks(ops) : null,
                SpaceLinked = space.Known && space.State.Active, Family = space.State.Family,
                RadarSeconds = SpaceFeedRules.RadarReadySeconds(space.State.RadarReadyAt, now), RadarUnavailable = space.State.RadarReadyAt == SpaceWire.RadarUnavailable,
                Price = id => manager.Quote(id).Cost, Faction = "", Callsign = ""
            };
            c.WorldKnown = FrontViews.World(front, manager.OpsMirror.Known && ops.Active ? ops : null, manager.CyberMirror.Known ? manager.CyberMirror.State : null,
                manager.SofMirror.Known ? manager.SofMirror.State : null, now, out c.World);
            if (c.World.FobUp) foreach (OpsRow r in ops.Rows) if (r.Domain == OpDomain.Sof && r.Kind == OpKind.Fob && r.State == OpState.Done && r.EndsAt > c.FobUntil) c.FobUntil = r.EndsAt;
            if (manager.OpsMirror.Known && ops.Active)
            {
                for (int k = 0; k < 3; k++)
                {
                    geoOwn[k] = ops.KindGeo((BirdKind)k, now);
                    int foe = ops.EnemyKindSlot((BirdKind)k);
                    geoFoe[k] = foe < 0 ? default : ops.Geo[OpsWire.SlotCount + foe];
                }
                for (int k = 0; k < kindPasses.Length; k++) { int s = ops.KindSlot((BirdKind)k, now); kindPasses[k] = s < 0 ? default : ops.Slots[s].Pass; }
                c.Geo = geoOwn; c.EnemyGeo = geoFoe; c.Collections = kindPasses;
            }
            if (calls != null && calls.TryAimPoint(out GlobalPosition aim)) { c.AimKnown = true; c.AimU = c.Frame.U(aim.x); c.AimV = c.Frame.V(aim.z); }
            c.Airbases = ReadAirbases(GameManager.GetLocalPlayer(out Player me) && me != null ? me.HQ : null);
            hasBird[0] = hasBird[1] = hasBird[2] = false;
            if (GameManager.GetLocalPlayer(out Player player) && player != null)
            {
                c.Faction = player.HQ != null && player.HQ.faction != null ? player.HQ.faction.factionName : "";
                c.Callsign = Callsign(player);
                if (player.HQ != null) for (int k = 0; k < 3; k++) hasBird[k] = manager.HasSpaceBird(player.HQ, (BirdKind)k);

                float funds = player.HQ != null ? player.HQ.factionFunds : 0f;
                if (manager.Settings != null && float.IsFinite(funds) && funds > 0f)
                    c.Trickle = Math.Min(funds * FrontRules.ClampShare(manager.Settings.FrontShare.Value), Math.Max(0f, manager.Settings.FrontShareCap.Value));
            }
            return c;
        }

        private readonly GeoBird[] geoOwn = new GeoBird[3], geoFoe = new GeoBird[3];
        private readonly OrbitCollection[] kindPasses = new OrbitCollection[OrbitCollection.SensorCount];
        private readonly int[] kindTracks = new int[3];

        private int[] EnemyKindTracks(OpsStateData ops)
        {
            for (int k = 0; k < kindTracks.Length; k++) { int s = ops.EnemyKindSlot((BirdKind)k); kindTracks[k] = s < 0 ? 0 : ops.EnemyTrackIds[s]; }
            return kindTracks;
        }
        private readonly List<AirbaseFix> airbaseFixes = new List<AirbaseFix>(32);
        private readonly Dictionary<int, string> airbaseNames = new Dictionary<int, string>(32);

        private List<AirbaseFix> ReadAirbases(FactionHQ mine)
        {
            airbaseFixes.Clear();
            if (FactionRegistry.airbaseLookup == null) return airbaseFixes;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            {
                try
                {
                    if (a == null || a.AttachedAirbase || a.UnitDestroyed()) continue;
                    int id = a.GetInstanceID();
                    if (!airbaseNames.TryGetValue(id, out string name)) airbaseNames[id] = name = MfdAirbaseFormatter.Format(a);
                    GlobalPosition p = (a.center != null ? a.center : a.transform).GlobalPosition();
                    FactionHQ hq = a.CurrentHQ;
                    airbaseFixes.Add(new AirbaseFix { X = p.x, Z = p.z, Name = name, Side = hq == null ? AirbaseSide.Neutral : hq == mine ? AirbaseSide.Own : AirbaseSide.Enemy });
                }
                catch (Exception) {  }
            }
            return airbaseFixes;
        }

        private static string Callsign(Player player)
        {
            try { return (player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard) ?? "").ToUpperInvariant(); }
            catch (Exception) { return ""; }
        }

        private void Footer()
        {
            Words(current, out string text, out AvState tone);
            window.Window.Footer.Set(text, tone);
        }

        // The footer line for a front: a pending send, the latest reply, the space feed's words (SPACE), else the resting hint.
        internal void Words(Front front, out string text, out AvState tone)
        {
            float now = SupportManager.MissionNow();
            text = Resting[Mathf.Clamp((int)front, 0, Resting.Length - 1)]; tone = AvState.Inert;
            if (pendingRequest != 0)
            {
                text = "SENDING" + (pendingWhat.Length > 0 ? " " + pendingWhat : "") + " · WAITING FOR THE HOST · " + Mathf.Max(0, (int)(Time.unscaledTime - pendingAtWall)) + " S";
                tone = AvState.Info;
                return;
            }
            bool mine = words.Length > 0 && now - wordsAt < WordsHold;
            bool theirs = calls != null && calls.LastWords.Length > 0 && now - calls.LastWordsAt < WordsHold;
            if (theirs && (!mine || calls.LastWordsAt >= wordsAt)) { text = calls.LastWords; tone = text.StartsWith("NEGATIVE", StringComparison.Ordinal) ? AvState.Danger : AvState.Info; }
            else if (mine) { text = words; tone = wordsTone; }
            else if (front == Front.Space && feed != null && feed.TryWords(now, out string spaceWords, out AvState spaceTone)) { text = spaceWords; tone = spaceTone; }
        }

        private void OnReply(SpaceReply reply)
        {
            if (pendingRequest == 0 || reply.RequestId != pendingRequest) return;
            if (pendingKind != SpaceCommandKind.None)
            {
                if (reply.Kind != pendingKind) return;
                pendingRequest = 0;
                nextRefresh = 0f;
                return;
            }
            bool truck = reply.Kind == SpaceCommandKind.TruckMove;
            if (!new SpaceCommand(reply.Protocol, reply.Kind, reply.RequestId).IsFrontVerb) return;
            pendingRequest = 0;
            var code = (FrontOutcome)reply.Outcome;
            words = (reply.Replayed ? "EARLIER · " : "") + (truck ? FrontWords.TruckMove(code) : FrontWords.Outcome(code, pendingFront, reply.Detail, reply.Claimant, reply.Charged));
            wordsTone = FrontWords.Good(code) ? AvState.Ready : AvState.Danger;
            wordsAt = SupportManager.MissionNow();
            AvUiSound.Play(FrontWords.Good(code) ? AvUiCue.Confirm : AvUiCue.Caution);
            nextRefresh = 0f;
        }

        private bool Sent(Front front, int request, string refusal, SpaceCommandKind kind = SpaceCommandKind.None, string what = "")
        {
            if (pendingRequest != 0) { Say("NEGATIVE: WAITING FOR THE HOST", AvState.Danger); return false; }
            if (request > 0) { pendingRequest = request; pendingFront = front; pendingKind = kind; pendingAtWall = Time.unscaledTime; pendingWhat = what; AvUiSound.Play(AvUiCue.Press); return true; }
            Say("NEGATIVE: " + refusal, AvState.Danger);
            return false;
        }

        private void Say(string text, AvState tone)
        {
            words = text; wordsTone = tone; wordsAt = SupportManager.MissionNow();
            AvUiSound.Play(tone == AvState.Danger ? AvUiCue.Caution : AvUiCue.Press);
            nextRefresh = 0f;
        }

        private bool Gate()
        {
            if (pendingRequest != 0) { Say("NEGATIVE: WAITING FOR THE HOST", AvState.Danger); return false; }
            if (Time.unscaledTime < nextPress) { Say("STAND BY · ONE PRESS AT A TIME", AvState.Info); return false; }
            nextPress = Time.unscaledTime + PressGap;
            return manager != null;
        }

        public void SetDirective(Front front, FrontDirective directive)
        {
            if (!Gate()) return;
            Sent(front, manager.FrontSetDirective(front, directive), "NO HOST LINK", SpaceCommandKind.None, FrontRules.Name(directive) + " POSTURE");
        }

        public bool Queue(Front front, ProgrammeId id, byte kind, bool hasPoint = false, float u = 0f, float v = 0f)
        {
            if (!Gate()) return false;
            MapFrame frame = Frame();
            return Sent(front, manager.FrontQueue(front, id, kind, hasPoint, frame.X(u), frame.Z(v)), "NOT A " + FrontRules.Name(front) + " PROGRAMME", SpaceCommandKind.None, "QUEUE " + FrontWords.Programme(id, kind));
        }

        public bool QueueAsat(int trackId, int padChoice = 0) =>
            trackId > 0 && Gate() && Sent(Front.Space, manager.FrontQueueAsat(trackId, padChoice), "NO HOST LINK", SpaceCommandKind.None, "QUEUE ASAT");

        internal void CaptureNow(BirdKind kind)
        {
            if (calls == null || manager == null || !manager.OpsMirror.Known) return;
            OpsStateData ops = manager.OpsMirror.State;
            float now = SupportManager.MissionNow();
            int slot = ops.KindSlot(kind, now);
            if (slot < 0) return;
            SupportActionId id = kind == BirdKind.Radar ? SupportActionId.Recon
                : kind == BirdKind.Optical ? SupportActionId.SatCamera : SupportActionId.Artillery;
            ops.Geo[slot].Project(now, out float u, out float v);
            MapFrame mf = Frame();
            calls.FireDirect(id, new GlobalPosition(mf.X(u), 0f, mf.Z(v)));
        }

        internal bool AirIntercept(int trackId) =>
            trackId > 0 && Gate() && Sent(Front.Space, manager.AirIntercept(trackId), "NO HOST LINK", SpaceCommandKind.None, "AIR INTERCEPT");

        public void Donate(Front front, ushort row, int amount)
        {
            if (!Gate()) return;
            Sent(front, manager.FrontDonate(front, row, amount), "NOTHING TO FUND", SpaceCommandKind.None, "CHIP IN " + amount + " AP");
        }

        public bool MoveTruck(int truck, float x, float z) =>
            Gate() && Sent(Front.Cyber, manager.MoveTruck(truck, x, z), "NO HOST LINK", SpaceCommandKind.None, "TRUCK MOVE");

        public void SelectFront(Front front)
        {
            if (front == current || front == Front.Space) return;
            current = front;
            WantFeeds(true);
            nextRefresh = 0f;
            if (open && window != null) { Build(); window.Paint(view); }
        }

        public void SelectNode(int nodeId) { selectedNode = selectedNode == nodeId ? FrontViews.Gone : nodeId; nextRefresh = 0f; }

        public void Hop(int nodeId) { if (nodeId > 0 && Gate()) Sent(Front.Cyber, manager.CyberHop(nodeId), "NO HOST LINK", SpaceCommandKind.CyberHop, "HOP"); }
        public void Burn(int nodeId) { if (nodeId > 0 && Gate()) Sent(Front.Cyber, manager.CyberBurn(nodeId), "NO HOST LINK", SpaceCommandKind.CyberBurn, "BURN"); }
        public void Drop(int nodeId) { if (nodeId > 0 && Gate()) Sent(Front.Cyber, manager.CyberDrop(nodeId), "NO HOST LINK", SpaceCommandKind.CyberDrop, "DROP"); }

        public void DropAll() { if (Gate()) Sent(Front.Cyber, manager.CyberDrop(0), "NO HOST LINK", SpaceCommandKind.CyberDrop, "DROP ALL"); }
        public void Purge() { if (Gate()) Sent(Front.Cyber, manager.CyberPurge(), "NO HOST LINK", SpaceCommandKind.CyberPurge, "PURGE"); }
        public void Sweep() { if (Gate()) Sent(Front.Sof, manager.SofSweep(), "NO HOST LINK", SpaceCommandKind.SofSweep, "SWEEP"); }

        public void SelectTeam(int slot) { selectedTeam = slot; nextRefresh = 0f; }

        public void SelectTarget(int targetId)
        {
            nextRefresh = 0f;
            if (targetId == selectedTarget) return;
            if (targetId != 0 && Time.unscaledTime < nextPick) return;
            nextPick = Time.unscaledTime + PickGap;
            selectedTarget = targetId;
        }

        private const float PickGap = 0.25f;
        private float nextPick;

        public void TeamOrder(int slot, int verb)
        {
            if (slot < 0 || verb < 0 || verb > 3 || !Gate() || !TeamOk(slot)) return;
            TeamVerb v = verb == 0 ? TeamVerb.Push : verb == 1 ? TeamVerb.Hold : verb == 2 ? TeamVerb.Exfil : TeamVerb.Lift;
            Sent(Front.Sof, manager.SofOrder(slot, v), "NO HOST LINK", SpaceCommandKind.SofOrder, v.ToString().ToUpperInvariant());
        }

        public void TeamMission(int slot, int missionKind, int targetId)
        {
            if (slot < 0 || !Gate() || !TeamOk(slot)) return;
            var kind = (MissionKind)missionKind;
            SofStateData s = manager.SofMirror.State;
            SofTargetRow target = default;
            bool have = targetId > 0 && s.Targets.Exists(t => t.Id == targetId) && TryTarget(s, targetId, out target);
            bool sent;
            if (kind == MissionKind.Recon)
            {
                if (FrontViews.TryPoint(targetId, out float px, out float pz)) sent = Sent(Front.Sof, manager.SofMission(slot, kind, 0, px, pz), "NO HOST LINK", SpaceCommandKind.SofMission, SofWords.Kind(kind));
                else if (!have) { Say("NEGATIVE: PICK A TARGET OR CLICK A MAP POINT FIRST", AvState.Danger); return; }
                else sent = Sent(Front.Sof, manager.SofMission(slot, kind, 0, target.X, target.Z), "NO HOST LINK", SpaceCommandKind.SofMission, SofWords.Kind(kind));
            }
            else if (!have) { Say("NEGATIVE: PICK A TARGET FIRST", AvState.Danger); return; }
            else sent = Sent(Front.Sof, manager.SofMission(slot, kind, targetId, 0f, 0f), "NO HOST LINK", SpaceCommandKind.SofMission, SofWords.Kind(kind));
            if (sent && kind == MissionKind.Recon && targetId < 0) view.Shadow.HasPoint = false;
        }

        private bool TeamOk(int slot)
        {
            foreach (SofTeamRow t in manager.SofMirror.State.Teams)
            {
                if (t.Slot != slot) continue;
                if (t.Mine || string.IsNullOrEmpty(t.Controller)) return true;
                Say("NEGATIVE: " + SofRules.Callsign(slot) + " IS COMMANDED BY " + t.Controller, AvState.Danger);
                return false;
            }
            Say("NEGATIVE: " + SofRules.Callsign(slot) + " IS NOT ON THE ROSTER", AvState.Danger);
            return false;
        }

        private static bool TryTarget(SofStateData s, int id, out SofTargetRow row)
        {
            foreach (SofTargetRow t in s.Targets) if (t.Id == id) { row = t; return true; }
            row = default;
            return false;
        }

        public void Touch() { if (feed != null && desk != null && desk.Active) feed.Touch(); }

        // ---- SPACE slot verbs (slot 0..8, pad 0..2; protocol 49) ----

        // IFrontActions still names it a bird kind; since P3 it is a slot.
        public void RelocateBird(int slot, float u, float v) => Move(slot, u, v);

        public bool Move(int slot, float u, float v)
        {
            Touch();
            return Gate() && Sent(Front.Space, manager.RelocateBird(slot, u, v), "NO SATELLITE", SpaceCommandKind.None, "MOVE");
        }

        public bool Dodge(int slot, bool advance) =>
            Gate() && Sent(Front.Space, manager.FrontRephaseBird(slot, advance), "NO SATELLITE", SpaceCommandKind.None, "DODGE");

        public bool NextPass(int slot, float u, float v) =>
            Gate() && Sent(Front.Space, manager.FrontBookPass(slot, u, v), "NO SATELLITE", SpaceCommandKind.None, "NEXT PASS");

        public bool CancelNextPass(int slot) =>
            Gate() && Sent(Front.Space, manager.FrontCancelPass(slot), "NO SATELLITE", SpaceCommandKind.None, "CANCEL PASS");

        public bool Deorbit(int slot) =>
            Gate() && Sent(Front.Space, manager.FrontDeorbit(slot), "NO SATELLITE", SpaceCommandKind.None, "DEORBIT");

        public bool SetAutoEvade(int slot, bool on) =>
            Gate() && Sent(Front.Space, manager.FrontSetAutoEvade(slot, on), "NO SATELLITE", SpaceCommandKind.None, "AUTO-EVADE " + (on ? "ON" : "OFF"));

        public bool Rehome(int slot, int pad) =>
            Gate() && Sent(Front.Space, manager.FrontRehome(slot, pad), "NO SATELLITE OR PAD", SpaceCommandKind.None, "RE-HOME TO " + SpaceProgression.PadName(pad));

        public bool SetAutoRebuild(int pad, bool on) =>
            Gate() && Sent(Front.Space, manager.FrontSetAutoRebuild(pad, on), "NO PAD", SpaceCommandKind.None, "AUTO-REBUILD " + (on ? "ON" : "OFF"));

        public bool SendOrbitalTarget(int contactId) => feed != null && Gate() && feed.SendOrbitalTarget(contactId);
    }
}
