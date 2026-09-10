using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime.Actions;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class SpaceService : MonoBehaviour, ISceneService
    {
        private const int MaximumFactions = 8, MaximumBases = 16, MaximumScanUnits = 4096;
        private sealed class FactionSpace
        {
            public SpaceState State;

            public Unit[] Links;
            public float[] Baseline;

            public float[] SiteX, SiteZ;
            public IReadOnlyList<Unit> View;
            public SpaceObservations Observations;
            public TaskedDesk Tasked;

            public readonly Dictionary<ulong, string> Labels = new Dictionary<ulong, string>();
        }
        private struct IntentEntry { public string Words; public float NextAt; }
        private readonly struct Candidate
        {
            public readonly GlobalPosition Anchor;
            public readonly Airbase Parent;
            public readonly float RearScore;
            public Candidate(GlobalPosition anchor, Airbase parent, float score) { Anchor = anchor; Parent = parent; RearScore = score; }
        }

        private readonly Dictionary<FactionHQ, FactionSpace> factions = new Dictionary<FactionHQ, FactionSpace>();

        private readonly List<FrontPlacement.Base> heldBases = new List<FrontPlacement.Base>(MaximumBases);
        private readonly List<Component> heldSites = new List<Component>(MaximumBases);
        private readonly UplinkSpawner spawner = new UplinkSpawner();
        private readonly SpaceWatchOfficer watch = new SpaceWatchOfficer();
        private readonly Dictionary<FactionHQ, IntentEntry> intents = new Dictionary<FactionHQ, IntentEntry>();
        private SupportManager manager;
        private PhasedGate tickGate;
        private float nextCleanup;
        private float nextTaskedWarning;
        private bool coarse;
        public int Generation { get; private set; } = 1;
        internal UplinkSpawner Spawner => spawner;

        public void Configure(SupportManager support)
        {
            manager = support;
            watch.Configure(this, support);
        }

        public void ResetForScene()
        {
            foreach (var pair in factions)
            {
                pair.Value.Tasked?.Retire();
                pair.Value.State.Clear();
                pair.Value.Observations?.Dispose();
            }
            Generation = Generation == int.MaxValue ? 1 : Generation + 1;
            if (manager != null) manager.SpaceNet?.ResetForScene();
            watch.ResetForScene();
            intents.Clear();
            factions.Clear();
            tickGate.Reset();
            spawner.ResetForScene();
        }
        private void OnDestroy() => ResetForScene();

        private readonly List<SpaceMark> snapMarks = new List<SpaceMark>(SpaceContacts.MaxMarks);

        internal bool TryNearestMark(FactionHQ owner, float x, float z, float now, out SpaceMark mark)
        {
            mark = default;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction) || faction.Observations == null) return false;
            snapMarks.Clear();
            faction.Observations.Contacts.CopyMarks(now, snapMarks);
            return SpaceFireControl.TryNearestMark(snapMarks, x, z, now, out mark);
        }

        public bool TryGetState(FactionHQ owner, out SpaceState state)
        {
            state = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            if (!coarse) Refresh(owner, faction, SupportManager.MissionNow());
            state = faction.State;
            return true;
        }

        public bool TryGetStateCoarse(FactionHQ owner, out SpaceState state)
        {
            state = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            state = faction.State;
            return true;
        }

        internal IReadOnlyList<Unit> UplinksFor(FactionHQ owner) =>
            owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.View : Array.Empty<Unit>();

        private static void Locate(FactionSpace faction, int slot)
        {
            Unit site = faction.Links[slot];
            if (site == null) return;
            GlobalPosition at = site.transform.position.ToGlobalPosition();
            faction.SiteX[slot] = (float)at.x; faction.SiteZ[slot] = (float)at.z;
        }

        internal void CopySites(FactionHQ owner, List<OpsSiteRow> into)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return;

            bool rebuilding = faction.State.UplinkCount == faction.Links.Length &&
                manager != null && manager.Fronts != null && manager.Fronts.HasProgramme(owner, ProgrammeId.UplinkSite);
            for (int i = 0; i < faction.Links.Length && into.Count < OpsWire.MaxSites; i++)
            {
                if (!faction.State.PadPresent(i)) continue;
                bool down = faction.State.UplinkDown(i);
                into.Add(new OpsSiteRow { Slot = (byte)i, State = !down ? SiteState.Up : rebuilding ? SiteState.Rebuilding : SiteState.Down, X = faction.SiteX[i], Z = faction.SiteZ[i] });
                if (down) rebuilding = false;
            }
        }

        internal FrontOutcome CheckLaunch(FactionHQ owner, BirdKind kind)
        {
            if ((byte)kind >= SpaceRules.BirdCount || !TryGetState(owner, out SpaceState s)) return FrontOutcome.Unavailable;
            var live = new FrontWorld { PadsLive = s.LiveUplinkCount, BirdsUp = (byte)(~s.DownMask & ((1 << SpaceRules.BirdCount) - 1)) };
            return FrontLadder.Check(Front.Space, ProgrammeId.LaunchSatellite, (byte)kind, live, default);
        }

        internal bool TryLaunchBird(FactionHQ owner, BirdKind kind, SatelliteBus bus = SatelliteBus.Balanced, bool hasPoint = false, float x = 0f, float z = 0f)
        {
            if (CheckLaunch(owner, kind) != FrontOutcome.None) return false;
            Vector2 span = TheaterFrame.Resolve();
            float now = SupportManager.MissionNow();
            if (!factions[owner].State.Launch(kind, bus, hasPoint, GeoSpace.U(x, span.x), GeoSpace.V(z, span.y), now)) return false;
            if (hasPoint) watch.HoldStation(owner, kind, now);
            Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + " " + kind + " bird launched into orbit (" + bus + " bus).");
            return true;
        }

        internal FrontOutcome CheckPad(FactionHQ owner, bool hasPoint, float x, float z)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return FrontOutcome.Unavailable;
            RefreshPads(owner, faction, SupportManager.MissionNow());
            if (FreeSlot(faction) < 0) return FrontOutcome.UplinksMax;
            if (!hasPoint) return AnyFoothold(owner) ? FrontOutcome.None : FrontOutcome.NoSite;
            CollectHeld(owner, faction);
            return FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: true) >= 0 ? FrontOutcome.None : FrontOutcome.NotHeld;
        }

        private static bool AnyFoothold(FactionHQ owner)
        {
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                    if (a != null && !a.disabled && !a.AttachedAirbase && a.CurrentHQ == owner && a.center != null) return true;
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count && i < MaximumScanUnits; i++)
                if (units[i] != null && !units[i].disabled && units[i].NetworkHQ == owner) return true;
            return false;
        }

        internal bool TryBuildPad(FactionHQ owner, bool hasPoint, float x, float z, out FrontOutcome why)
        {
            why = CheckPad(owner, hasPoint, x, z);
            if (why != FrontOutcome.None) return false;
            FactionSpace faction = factions[owner];
            int slot = FreeSlot(faction);
            spawner.DiscardGroup(faction.Links[slot]);
            float diagonal = TheaterFrame.Resolve().magnitude;
            Unit made = null;
            if (hasPoint)
            {
                Component site = heldSites[FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: true)];
                if (site is Ship carrier) made = carrier;
                else if (site is Airbase airbase) made = PadNear(owner, slot, airbase, x, z, diagonal);
            }
            else
            {
                CollectHeld(owner, faction);
                made = RearSite(owner, slot, diagonal);
            }
            if (made == null) { why = FrontOutcome.NoSpot; return false; }
            faction.Links[slot] = made;
            faction.Baseline[slot] = UplinkSpawner.Health(made);
            Locate(faction, slot);
            faction.State.PlacePad(slot);
            Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + " PAD-" + (slot + 1) + (made is Ship ? " built aboard " + made.name
                : " built at " + Mathf.RoundToInt(faction.SiteX[slot]) + ", " + Mathf.RoundToInt(faction.SiteZ[slot])) + ".");
            return true;
        }

        private Unit PadNear(FactionHQ owner, int slot, Airbase airbase, float x, float z, float diagonal)
        {
            GlobalPosition c = airbase.center.position.ToGlobalPosition();
            FrontPlacement.TruckSpots(new[] { ((float)c.x, (float)c.z) }, x, z, FrontRules.PadPickMetres, pickSpots);
            foreach ((float X, float Z) p in pickSpots)
                if (SupportTargeting.TryMapPoint(new GlobalPosition(p.X, 0f, p.Z), out Vector3 ground) &&
                    spawner.TryCreate(owner, slot, ground.ToGlobalPosition(), airbase, out Unit near)) return near;
            var spots = new List<Candidate>(36);
            CollectAround(owner, airbase.center.position, airbase, diagonal, spots, 36, requireRear: false);
            spots.Sort((a, b) => Sq(a.Anchor, x, z).CompareTo(Sq(b.Anchor, x, z)));
            foreach (Candidate spot in spots)
                if (spawner.TryCreate(owner, slot, spot.Anchor, spot.Parent, out Unit made)) return made;
            return null;
        }

        private readonly List<(float X, float Z)> pickSpots = new List<(float X, float Z)>(37);

        private static double Sq(GlobalPosition p, float x, float z) => (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z);

        private static int FreeSlot(FactionSpace faction)
        {
            for (int i = 0; i < faction.Links.Length; i++) if (!faction.State.PadPresent(i)) return i;
            for (int i = 0; i < faction.Links.Length; i++) if (faction.State.UplinkDown(i)) return i;
            return -1;
        }

        private void CollectHeld(FactionHQ owner, FactionSpace faction)
        {
            heldBases.Clear(); heldSites.Clear();
            if (FactionRegistry.airbaseLookup != null)
            {
                int inspected = 0;
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                {
                    if (++inspected > 128 || heldSites.Count >= MaximumBases) break;
                    if (a == null || a.disabled || a.AttachedAirbase || a.CurrentHQ != owner || a.center == null) continue;
                    GlobalPosition p = a.center.position.ToGlobalPosition();
                    heldBases.Add(new FrontPlacement.Base(heldSites.Count, (float)p.x, (float)p.z, true, false, true));
                    heldSites.Add(a);
                }
            }
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count && i < MaximumScanUnits && heldSites.Count < MaximumBases; i++)
            {
                if (!(units[i] is Ship ship) || ship.disabled || ship.NetworkHQ != owner || ship.GetAirbase() == null ||
                    UplinkSpawner.Down(ship, owner) || Array.IndexOf(faction.Links, ship) >= 0) continue;
                GlobalPosition p = ship.transform.position.ToGlobalPosition();
                heldBases.Add(new FrontPlacement.Base(heldSites.Count, (float)p.x, (float)p.z, true, true, false));
                heldSites.Add(ship);
            }
        }

        private Unit RearSite(FactionHQ owner, int slot, float diagonal)
        {
            var legal = new List<Candidate>(MaximumBases);
            for (int i = 0; i < heldSites.Count; i++)
                if (heldSites[i] is Airbase airbase && TryAround(owner, airbase.center.position, airbase, diagonal, out Candidate spot)) legal.Add(spot);
            while (legal.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < legal.Count; i++) if (legal[i].RearScore > legal[best].RearScore) best = i;
                if (spawner.TryCreate(owner, slot, legal[best].Anchor, legal[best].Parent, out Unit made)) return made;
                legal.RemoveAt(best);
            }
            for (int i = 0; i < heldSites.Count; i++) if (heldSites[i] is Ship carrier) return carrier;
            List<Unit> units = UnitRegistry.allUnits;

            for (int i = 0, origins = 0; units != null && i < units.Count && i < MaximumScanUnits && origins < 16; i++)
            {
                Unit unit = units[i];
                if (unit == null || unit.disabled || unit.NetworkHQ != owner) continue;
                origins++;
                Vector3 origin = unit.startPosition.ToLocalPosition();
                if (unit is Aircraft) origin.y = Datum.LocalSeaY + 100f;
                if (GroundPlacement.DryGround(origin, out _) && TryAround(owner, origin, null, diagonal, out Candidate field) &&
                    spawner.TryCreate(owner, slot, field.Anchor, field.Parent, out Unit made)) return made;
            }
            return null;
        }

        internal bool TryWatchParts(FactionHQ owner, out SpaceState state, out SpaceObservations observations, out TaskedDesk desk)
        {
            state = null; observations = null; desk = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            state = faction.State; observations = faction.Observations; desk = faction.Tasked;
            return state != null && observations != null && desk != null;
        }

        internal void CopyFactions(List<FactionHQ> into)
        {
            into.Clear();
            foreach (var pair in factions) if (into.Count < MaximumFactions) into.Add(pair.Key);
        }

        internal string IntentFor(FactionHQ owner)
        {
            if (owner == null || !GameAccess.IsServer()) return IntentWords.Unknown;
            float t = Time.unscaledTime;
            if (intents.TryGetValue(owner, out IntentEntry known) && t < known.NextAt) return known.Words;
            string words = ReadIntent(owner);
            if (intents.Count < MaximumFactions || intents.ContainsKey(owner)) intents[owner] = new IntentEntry { Words = words, NextAt = t + 5f };
            return words;
        }

        private string ReadIntent(FactionHQ owner)
        {
            if (!ModuleServices.TryGet(out IEnemyIntentSource source) || (source is UnityEngine.Object unity && unity == null)) return IntentWords.Unknown;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return IntentWords.Unknown;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq == owner || hq.faction == null) continue;

                if (manager == null || manager.HumanCount(hq) > 0) continue;
                if (source.TryGetMainEffort(hq.faction.factionName, out string label)) return IntentWords.ForEnemy(0, label);
            }
            return IntentWords.Unknown;
        }

        private string LabelOf(FactionSpace faction, FactionHQ owner, ulong player)
        {
            if (faction.Labels.TryGetValue(player, out string known)) return known;
            string label = manager != null ? manager.PlayerLabel(owner, player) : "";

            if (label.Length > 0 && faction.Labels.Count < SpaceContacts.MaxPlayers)
                faction.Labels[player] = SpaceWire.Clean(label, SpaceWire.MaxMaker);
            return SpaceWire.Clean(label, SpaceWire.MaxMaker);
        }

        private int RadarDeadline(SpaceState state, float now)
        {
            if (manager == null || !manager.ActionEnabled(SupportActionId.Recon)) return SpaceWire.RadarUnavailable;
            float wait = state.ReadyIn(BirdTask.Scan, now);
            if (float.IsInfinity(wait)) return SpaceWire.RadarUnavailable;
            return wait <= 0.05f ? 0 : SpaceMirror.GateDeadline(now, wait);
        }

        internal bool TryGetDesk(FactionHQ owner, out TaskedDesk desk)
        {
            desk = owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.Tasked : null;
            return desk != null;
        }

        internal SpaceObservations ObservationsFor(FactionHQ owner) =>
            owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.Observations : null;

        internal int OpenWindow(FactionHQ owner, GlobalPosition point, float radius, BirdKind source,
            float minimumSpeed, float maximumSpeed) =>
            ObservationsFor(owner)?.Open(point, radius, source, minimumSpeed, maximumSpeed) ?? -1;

        internal SupportResult Overwatch(FactionHQ owner, GlobalPosition at, float radius, int units, float seconds, out int followed)
        {
            followed = 0;
            SpaceObservations observations = ObservationsFor(owner);
            if (observations == null) return SupportResult.CapabilityUnavailable;
            followed = observations.Follow(at, radius, units, seconds);
            return followed > 0 ? SupportResult.Accepted : SupportResult.NoMovers;
        }

        internal int OpenOptical(FactionHQ owner, GlobalPosition point, float baseRadius, out SupportResult refusal)
        {
            if (!OpticalRadius(owner, point, baseRadius, out float radius, out refusal)) return -1;
            int admitted = OpenWindow(owner, point, radius, BirdKind.Optical, 0f, float.MaxValue);
            if (admitted < 0) refusal = SupportResult.SpawnFailed;
            return admitted;
        }

        private static bool OpticalRadius(FactionHQ owner, GlobalPosition point, float baseRadius, out float radius, out SupportResult refusal)
        {
            refusal = SupportResult.Accepted; radius = 0f;
            bool known = SpaceSky.TrySample(point, out WeatherViewSample sky);
            OpticalVerdict verdict = SpaceFeedRules.Optical(known, sky);
            if (verdict != OpticalVerdict.Ok)
            {
                refusal = verdict == OpticalVerdict.NightUnavailable ? SupportResult.OpticalNight : SupportResult.SkyUnknown;
                return false;
            }

            float jam = CyberService.Active != null ? CyberService.Active.BirdOpticalFactor(owner) : 1f;
            radius = SpaceFeedRules.OpticalRadius(baseRadius, sky) * jam;
            return true;
        }

        internal SpaceObservations.OpenWalk BeginScan(FactionHQ owner, GlobalPosition point, float radius, bool radar, Func<bool> authorize = null, bool booked = false)
        {
            SpaceObservations observations = ObservationsFor(owner);
            if (observations == null) return null;
            if (radar) return observations.BeginOpen(point, radius, BirdKind.Radar, 0f,
                booked ? SpaceRevealWindow.AnySpeed : ReconAction.StationaryThreshold, authorize, booked);
            return OpticalRadius(owner, point, radius, out float optical, out _)
                ? observations.BeginOpen(point, optical, BirdKind.Optical, 0f, float.MaxValue, authorize, booked) : null;
        }

        private bool TryDesk(Player player, out TaskedDesk desk)
        {
            desk = null;
            if (!GameAccess.IsServer() || player == null || player.HQ == null || PlayerIdentity.Of(player) == PlayerIdentity.None ||
                manager == null || manager.Settings == null || !manager.Settings.Enabled.Value || !factions.TryGetValue(player.HQ, out FactionSpace faction)) return false;
            desk = faction.Tasked;
            return desk != null;
        }

        internal TaskedResult SendTasked(Player player, int[] markIds, int requestId) =>
            TryDesk(player, out TaskedDesk desk) ? desk.Send(PlayerIdentity.Of(player), requestId, markIds)
                : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal TaskedResult SendOrbitalIntel(Player player, int requestId, int contactId) =>
            TryDesk(player, out TaskedDesk desk) ? desk.SendOrbitalIntel(PlayerIdentity.Of(player), requestId, contactId)
                : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal TaskedResult ClaimTasked(Player player, int postId, int requestId, bool favorite = false) =>
            TryDesk(player, out TaskedDesk desk) ? desk.Claim(PlayerIdentity.Of(player), requestId, postId, favorite)
                : new TaskedResult(TaskedOutcome.Unavailable, postId, requestId);

        internal bool TryTaskedResult(Player player, int requestId, out TaskedResult result)
        {
            result = default;
            return TryDesk(player, out TaskedDesk desk) && desk.TryResult(PlayerIdentity.Of(player), requestId, out result);
        }

        internal void SubscribeTasked(FactionHQ owner, Action<ulong, int, TaskedResult> handler)
        {
            if (owner != null && handler != null && factions.TryGetValue(owner, out FactionSpace faction) && faction.Tasked != null)
                faction.Tasked.Resolved += handler;
        }

        internal bool FillFeed(Player viewer, bool rows, SpaceFeedState into, List<SpaceContact> reveals, List<SpaceMark> marks,
            List<TaskedPostInfo> posts)
        {
            coarse = true;
            try { return FillFeedCore(viewer, rows, into, reveals, marks, posts); }
            finally { coarse = false; }
        }

        private bool FillFeedCore(Player viewer, bool rows, SpaceFeedState into, List<SpaceContact> reveals, List<SpaceMark> marks,
            List<TaskedPostInfo> posts)
        {
            into.Active = false; into.Feed = false; into.Family = SpaceFamilyState.Dark;
            into.UplinksLive = 0; into.UplinksTotal = 0; into.LiveMarks = 0; into.Gate = TaskedOutcome.None; into.GateDetail = 0;
            into.NewestPost = 0; into.NewestAction = default; into.NewestTargets = 0; into.NewestWatchOfficer = false; into.NewestOwn = false;
            into.NewestMaker = ""; into.RadarReadyAt = 0; into.Intent = "";
            into.ClearRows();
            if (viewer == null || viewer.HQ == null || manager == null || !factions.TryGetValue(viewer.HQ, out FactionSpace faction) ||
                faction.Observations == null) return false;
            float now = SupportManager.MissionNow();
            if (!SpaceRules.MissionTime(now)) return false;
            SpaceContacts contacts = faction.Observations.Contacts;
            contacts.Prune(now);
            into.Active = true;
            into.Family = faction.State.Family(now);
            into.UplinksLive = (byte)faction.State.LiveUplinkCount;
            into.UplinksTotal = (byte)faction.State.UplinkCount;
            into.LiveMarks = (byte)Math.Min(SpaceContacts.MaxMarks, contacts.MarkCount);
            into.Gate = manager.TaskedGate(viewer, out int detail);
            detail = Math.Max(0, detail);

            into.GateDetail = into.Gate == TaskedOutcome.Cooldown ? SpaceMirror.GateDeadline(now, manager.ServerCooldownRemaining(viewer, SupportActionId.Artillery))
                : SpaceMirror.GateIsDeadline(into.Gate) ? SpaceMirror.GateDeadline(now, detail) : detail;
            ulong salt = manager.SpaceNet != null ? manager.SpaceNet.Salt : 0UL;
            ulong viewerId = PlayerIdentity.Of(viewer);
            into.RadarReadyAt = RadarDeadline(faction.State, now);
            string intent = IntentFor(viewer.HQ);
            into.Intent = IntentWords.IsKnown(intent) ? intent : "";
            if (faction.Tasked != null)
            {
                faction.Tasked.Board.Snapshot(now, posts);
                int newest = -1;
                for (int i = 0; i < posts.Count; i++) if (newest < 0 || posts[i].Call.Id > posts[newest].Call.Id) newest = i;
                if (newest >= 0)
                {
                    TaskedCall call = posts[newest].Call;
                    into.NewestPost = call.Id; into.NewestAction = call.Action;
                    into.NewestTargets = (byte)Math.Clamp(call.MarkCount, 1, TaskedBoard.MaxMarks);
                    into.NewestWatchOfficer = call.WatchOfficer;
                    into.NewestOwn = !call.WatchOfficer && call.Maker == viewerId;
                    into.NewestMaker = call.WatchOfficer || into.NewestOwn ? "" : LabelOf(faction, viewer.HQ, call.Maker);
                }
            }
            if (!rows) return true;
            into.Feed = true;
            contacts.CopyReveals(now, reveals);
            for (int i = 0; i < reveals.Count && into.Contacts.Count < SpaceWire.MaxContacts; i++)
            {
                SpaceContact c = reveals[i];

                if (!SpaceWire.Codable(c.X) || !SpaceWire.Codable(c.Z)) continue;

                ProbableClass probable = SpaceProbable.Of(c.Classification, c.Id, c.ObservationGeneration, salt, out byte percent, booked: c.IsBooked(now));
                into.Contacts.Add(new FeedContact { Id = c.Id, UnitId = faction.Observations.UnitIdOf(c, now), X = c.X, Z = c.Z,
                    Class = probable, Percent = percent, Moving = c.Moving, Booked = c.IsBooked(now), Source = c.Source, Expires = c.ExpiresAt });
            }
            contacts.CopyMarks(now, marks);
            for (int i = 0; i < marks.Count && into.Marks.Count < SpaceWire.MaxMarks; i++)
                if (SpaceWire.Codable(marks[i].X) && SpaceWire.Codable(marks[i].Z))
                    into.Marks.Add(new FeedMark { Id = marks[i].Id, X = marks[i].X, Z = marks[i].Z, Moving = marks[i].Moving,
                    Source = marks[i].Source, Expires = marks[i].ExpiresAt });
            if (faction.Tasked == null) return true;
            for (int i = 0; i < posts.Count && into.Posts.Count < SpaceWire.MaxPosts; i++)
            {
                TaskedCall call = posts[i].Call;
                bool own = !call.WatchOfficer && call.Maker == viewerId;
                const int price = 0, payoff = 0;

                var points = new FeedPoint[call.MarkCount];
                bool codable = points.Length > 0;
                for (int m = 0; m < points.Length && codable; m++)
                {
                    SpaceMark mark = call.MarkAt(m);
                    codable = SpaceWire.Codable(mark.X) && SpaceWire.Codable(mark.Z);
                    points[m] = new FeedPoint { X = mark.X, Z = mark.Z, Source = mark.Source };
                }
                if (!codable) continue;
                into.Posts.Add(new FeedPost { CallId = call.Id, Action = call.Action, WatchOfficer = call.WatchOfficer, Own = own,
                    Launching = posts[i].Launching, Points = points, Price = price, Payoff = payoff, Expires = call.ExpiresAt,
                    Claimant = posts[i].Held ? manager.PlayerLabel(viewer.HQ, posts[i].Holder) : "",
                    Maker = call.WatchOfficer || own ? "" : LabelOf(faction, viewer.HQ, call.Maker) });
            }
            return true;
        }

        internal bool TryHolder(FactionHQ owner, int callId, out ulong pilot)
        {
            pilot = 0;
            return owner != null && factions.TryGetValue(owner, out FactionSpace faction) && faction.Tasked != null &&
                faction.Tasked.TryHolder(callId, out pilot);
        }

        private void Update()
        {
            if (manager == null || manager.Settings == null || !manager.Settings.Enabled.Value)
            {
                if (factions.Count > 0) ResetForScene();
                if (Time.unscaledTime >= nextCleanup)
                {
                    nextCleanup = Time.unscaledTime + 1f;
                    spawner.RetryCleanup();
                }
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer &&
                GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();

            foreach (var pair in factions)
            {
                try { pair.Value.Tasked?.Tick(); }
                catch (Exception e)
                {
                    if (Time.unscaledTime >= nextTaskedWarning)
                    {
                        nextTaskedWarning = Time.unscaledTime + 10f;
                        Plugin.Logger?.LogWarning("[Support.Tasked] Desk tick failed: " + e.Message);
                    }
                }
            }
            if (manager.Settings.WatchOfficerEnabled.Value)
            {
                try { watch.Tick(now); }
                catch (Exception e)
                {
                    if (Time.unscaledTime >= nextTaskedWarning)
                    {
                        nextTaskedWarning = Time.unscaledTime + 10f;
                        Plugin.Logger?.LogWarning("[Support.Overlord] Watch officer tick failed: " + e.Message);
                    }
                }
            }
            try { manager.SpaceNet?.Tick(); }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextTaskedWarning)
                {
                    nextTaskedWarning = Time.unscaledTime + 10f;
                    Plugin.Logger?.LogWarning("[Support.Space] Mirror poll failed: " + e.Message);
                }
            }
            if (!tickGate.Due(now, 1f, 0f)) return;
            spawner.RetryCleanup();

            foreach (var pair in factions)
                pair.Value.State.JamFactor = (CyberService.Active != null ? CyberService.Active.BirdCooldownFactor(pair.Key) : 1f) * (manager != null && manager.Fronts != null ? manager.Fronts.SpaceCooldownFactor(pair.Key) : 1f);
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null) continue;
                if (!factions.TryGetValue(hq, out FactionSpace faction))
                {
                    if (factions.Count >= MaximumFactions) continue;
                    faction = Open(hq);
                }
                Refresh(hq, faction, now);
            }
        }

        private FactionSpace Open(FactionHQ owner)
        {
            int pads = FrontRules.PadCap;
            var links = new Unit[pads];
            var faction = new FactionSpace { State = new SpaceState(pads), Links = links, Baseline = new float[pads], SiteX = new float[pads], SiteZ = new float[pads],
                View = Array.AsReadOnly(links), Observations = new SpaceObservations(owner) };
            faction.Tasked = manager != null ? manager.CreateTaskedDesk(this, owner, faction.Observations) : null;
            SeedGeo(owner, faction.State);
            factions.Add(owner, faction);
            SubscribeTasked(owner, (player, request, result) => { if (manager != null) manager.SpaceNet?.OnTaskedResolved(owner, player, request, result); });
            Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + ": SPACE open, no pad and no satellite until built.");
            return faction;
        }

        private static void Refresh(FactionHQ owner, FactionSpace faction, float now)
        {
            faction.Observations?.Tick(now);
            RefreshPads(owner, faction, now);
        }

        private static void RefreshPads(FactionHQ owner, FactionSpace faction, float now)
        {
            for (int i = 0; i < faction.Links.Length; i++)
            {
                if (!faction.State.PadPresent(i)) continue;
                Unit link = faction.Links[i];
                float health = faction.Baseline[i] > 0f ? Mathf.Clamp01(UplinkSpawner.Health(link) / faction.Baseline[i]) : 0f;
                faction.State.SetUplink(i, health, UplinkSpawner.Down(link, owner), now);
            }
        }

        private static void SeedGeo(FactionHQ owner, SpaceState state)
        {
            float ownU = 0f, ownV = 0f, foeU = 0f, foeV = 0f; int own = 0, foe = 0;
            Vector2 span = TheaterFrame.Resolve();
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                {
                    if (a == null || a.AttachedAirbase || a.UnitDestroyed() || a.CurrentHQ == null) continue;
                    GlobalPosition p = (a.center != null ? a.center : a.transform).GlobalPosition();
                    float u = GeoSpace.U(p.x, span.x), v = GeoSpace.V(p.z, span.y);
                    if (a.CurrentHQ == owner) { ownU += u; ownV += v; own++; } else { foeU += u; foeV += v; foe++; }
                }
            if (own == 0) { ownU = 0.35f; ownV = 0.5f; } else { ownU /= own; ownV /= own; }
            if (foe == 0) { foeU = 1f - ownU; foeV = 1f - ownV; } else { foeU /= foe; foeV /= foe; }
            var hu = new float[3]; var hv = new float[3];
            GeoSpace.Defaults(ownU, ownV, foeU, foeV, hu, hv);
            state.SetHomes(hu, hv);
        }

        internal GeoSpace.Refusal TryRelocate(FactionHQ owner, int bird, float u, float v, float now, out GeoBird after, bool holdStation = false)
        {
            after = default;
            if (owner == null || bird < 0 || bird >= SpaceRules.BirdCount || !factions.TryGetValue(owner, out FactionSpace faction)) return GeoSpace.Refusal.Dead;
            GeoSpace.Refusal why = faction.State.Relocate((BirdKind)bird, now, u, v);
            after = faction.State.Geo((BirdKind)bird);
            if (why == GeoSpace.Refusal.None)
            {
                if (holdStation) watch.HoldStation(owner, (BirdKind)bird, now + after.Duration);
                Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + " " + GeoSpace.Names[bird] + " bird transfers to node " + after.ToU.ToString("0.00") + "," + after.ToV.ToString("0.00") + " (reserve " + Mathf.RoundToInt(after.DeltaV) + " m/s).");
            }
            return why;
        }

        internal GeoSpace.Refusal TryRephase(FactionHQ owner, int bird, float shiftSeconds, float now, out GeoBird after, bool holdStation = false)
        {
            after = default;
            if (owner == null || bird < 0 || bird >= SpaceRules.BirdCount || !factions.TryGetValue(owner, out FactionSpace faction)) return GeoSpace.Refusal.Dead;
            var kind = (BirdKind)bird;
            GeoSpace.Refusal why = faction.State.Rephase(kind, now, shiftSeconds);
            after = faction.State.Geo(kind);
            if (why == GeoSpace.Refusal.None && holdStation) watch.HoldStation(owner, kind, after.ArrivalAt);
            return why;
        }

        private bool TryAround(FactionHQ owner, Vector3 origin, Airbase parent, float diagonal, out Candidate candidate)
        {
            var found = new List<Candidate>(1);
            CollectAround(owner, origin, parent, diagonal, found, 1, requireRear: true);
            candidate = found.Count > 0 ? found[0] : default;
            return found.Count > 0;
        }

        private void CollectAround(FactionHQ owner, Vector3 origin, Airbase parent, float diagonal,
            List<Candidate> candidates, int limit, bool requireRear)
        {
            float exclusion = Mathf.Clamp(500f * Mathf.Clamp(diagonal / 150000f, 0.4f, 2.5f), 250f, 1000f);
            float radius = (parent != null ? parent.GetRadius() : 500f) + exclusion + 120f;
            for (int ring = 0; ring < 3; ring++)
                for (int step = 0; step < 12; step++)
                {
                    if (candidates.Count >= limit) return;
                    float angle = (step * 5 % 12) * Mathf.PI / 6f;
                    Vector3 desired = origin + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * (radius + ring * 240f);
                    float rear = 0f;
                    if ((requireRear && !RearScore(owner, desired, diagonal, out rear)) ||
                        !spawner.TryPlan(desired.ToGlobalPosition(), parent, out _, out _)) continue;
                    candidates.Add(new Candidate(desired.ToGlobalPosition(), parent, rear));
                }
        }

        private static bool RearScore(FactionHQ owner, Vector3 desired, float diagonal, out float score)
        {
            score = 0f;
            if (ModuleServices.TryGet(out ITerritoryIngress territory))
            {
                GlobalPosition point = desired.ToGlobalPosition();
                if (territory.TryNearestEdge(owner.GetInstanceID(), point.x, point.z, out float x, out float z))
                {
                    float dx = point.x - x, dz = point.z - z;
                    score = Mathf.Sqrt(dx * dx + dz * dz);
                    return territory.TryGetHoldStrength(owner.GetInstanceID(), point.x, point.z, out float hold) &&
                        hold >= 0f && score <= Mathf.Max(40000f, diagonal * 0.25f);
                }
            }
            float nearest = float.PositiveInfinity;
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (airbase == null || airbase.disabled || airbase.center == null || airbase.CurrentHQ == null || airbase.CurrentHQ == owner) continue;
                    Vector3 delta = desired - airbase.center.position; delta.y = 0f;
                    nearest = Mathf.Min(nearest, delta.magnitude);
                }
            if (float.IsInfinity(nearest)) return true;
            score = nearest;

            return nearest * 0.5f <= Mathf.Max(40000f, diagonal * 0.25f);
        }
    }
}
