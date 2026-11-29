using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class SpaceWatchOfficer
    {
        private const int MaximumFactions = 8;
        private SpaceService service;
        private SupportManager manager;
        private readonly Dictionary<FactionHQ, FactionRun> runs = new Dictionary<FactionHQ, FactionRun>();
        private readonly List<FactionHQ> factions = new List<FactionHQ>(MaximumFactions);

        public void Configure(SpaceService spaceService, SupportManager support)
        {
            service = spaceService;
            manager = support;
        }

        public void HoldStation(FactionHQ owner, int slot, float until)
        {
            FactionRun run = RunFor(owner);
            if (run != null && (uint)slot < SpaceProgression.SlotCount) run.RestUntil[slot] = Math.Max(run.RestUntil[slot], until);
        }

        public void Tick(float missionNow)
        {
            if (service == null || manager == null || !SpaceRules.MissionTime(missionNow)) return;
            service.CopyFactions(factions);
            for (int i = 0; i < factions.Count; i++)
            {
                FactionRun run = RunFor(factions[i]);
                if (run == null) continue;
                run.Host.Pump(missionNow, run.Brain.Policy, 1.5);
                RepositionBirds(factions[i], run, missionNow);
                if (!run.Brain.Policy.Due(missionNow)) continue;
                if (run.Host.Humans == 0)
                {
                    run.Brain.Policy.Defer(missionNow, 2f);
                    continue;
                }
                if (manager.Fronts != null) run.Brain.Policy.Bias = manager.Fronts.BiasFor(factions[i], Domain.Fronts.Front.Space);
                try { run.Brain.Step(run.Host, missionNow); }
                catch (Exception e)
                {
                    run.Brain.Policy.NoteScanFailed(missionNow);
                    Plugin.Logger?.LogWarning("[Support.Overlord] " + run.Host.Name + " step failed: " + e.Message);
                }
            }
        }

        private void RepositionBirds(FactionHQ owner, FactionRun run, float now)
        {
            // Human satellites may be tasked but are never moved by the watch officer.
            if (now < run.NextGeoLook || manager.HumanCount(owner) > 0) return;
            run.NextGeoLook = now + 5f;
            if (!service.TryWatchParts(owner, out SpaceState state, out SpaceObservations observations, out _)) return;
            float x, z;
            DirectorBias bias = manager.Fronts != null ? manager.Fronts.BiasFor(owner, Domain.Fronts.Front.Space) : default;
            if (bias.HasFocus) { x = bias.FocusX; z = bias.FocusZ; }
            else
            {
                run.Reveals.Clear();
                observations.Contacts.CopyReveals(now, run.Reveals);
                if (run.Reveals.Count == 0) return;
                x = z = 0f;
                for (int i = 0; i < run.Reveals.Count; i++) { x += run.Reveals[i].X; z += run.Reveals[i].Z; }
                x /= run.Reveals.Count; z /= run.Reveals.Count;
            }
            Vector2 span = Core.Game.TheaterFrame.Resolve();
            float u = GeoSpace.U(x, span.x), v = GeoSpace.V(z, span.y);
            int slot = GeoSpace.PickBird(state, now, run.RestUntil, u, v);
            if (slot < 0) return;
            if (manager.Fronts != null && manager.Fronts.CollectionImminent(owner, slot, now)) return;
            if (service.TryRelocate(owner, slot, u, v, now, out _) == GeoSpace.Refusal.None) run.RestUntil[slot] = now + GeoSpace.DirectorGap;
        }

        public void ResetForScene()
        {
            foreach (var pair in runs) pair.Value.Brain.Reset();
            runs.Clear();
            factions.Clear();
        }

        private FactionRun RunFor(FactionHQ owner)
        {
            if (runs.TryGetValue(owner, out FactionRun run)) return run;
            if (runs.Count >= MaximumFactions) return null;
            run = new FactionRun(service, manager, owner);
            runs.Add(owner, run);
            return run;
        }

        private sealed class FactionRun
        {
            public readonly WatchOfficerBrain Brain = new WatchOfficerBrain();
            public readonly Host Host;
            public readonly float[] RestUntil = new float[SpaceProgression.SlotCount];
            public readonly List<SpaceContact> Reveals = new List<SpaceContact>(SpaceContacts.MaxReveals);
            public float NextGeoLook;
            public FactionRun(SpaceService service, SupportManager manager, FactionHQ owner) { Host = new Host(service, manager, owner); }
        }

        private sealed class Host : IWatchHost
        {
            private const float MapRefreshSeconds = 10f;
            private const int MaximumBases = 128, MaximumSites = 8;

            private readonly SpaceService service;
            private readonly SupportManager manager;
            private readonly FactionHQ owner;
            private readonly List<SpaceContact> reveals = new List<SpaceContact>(SpaceContacts.MaxReveals);
            private readonly List<Vector2> friendly = new List<Vector2>(16);
            private readonly List<WatchSite> sites = new List<WatchSite>(MaximumSites);
            private readonly List<float> siteRank = new List<float>(MaximumSites);
            private float nextMapRefresh;
            private int requestId;

            public Host(SpaceService service, SupportManager manager, FactionHQ owner)
            {
                this.service = service; this.manager = manager; this.owner = owner;
            }

            public string Name => owner != null ? owner.name : "?";
            public int Humans => manager.HumanCount(owner);

            public void Gather(float now, ref WatchInputs inputs, List<WatchTarget> targets, List<WatchSite> into)
            {
                inputs.Linked = false;
                if (!service.TryWatchParts(owner, out SpaceState state, out SpaceObservations observations, out TaskedDesk desk)) return;
                SpaceContacts contacts = observations.Contacts;
                contacts.Prune(now);
                inputs.Linked = state.LiveUplinkCount > 0;
                inputs.BoardCount = desk.Board.Count;
                inputs.BoardCapacity = desk.Capacity;
                inputs.OverlordPosts = desk.Board.CountWatchOfficer(now, TaskedDomain.Space);
                inputs.LiveMarks = contacts.MarkCount;
                inputs.RodReadyIn = Ready(state, SupportActionId.Artillery, BirdTask.Rod, now);
                inputs.RadarReadyIn = Ready(state, SupportActionId.Recon, BirdTask.Scan, now);
                inputs.OpticalReadyIn = Ready(state, SupportActionId.SatCamera, BirdTask.Camera, now);
                RefreshMap(now);

                contacts.CopyReveals(now, reveals);
                for (int i = 0; i < reveals.Count && targets.Count < SpaceContacts.MaxReveals; i++)
                {
                    SpaceContact c = reveals[i];

                    if (c.Classification != ContactClass.EnemyGround || contacts.TryMark(c.Id, now, out _)) continue;
                    if (!observations.TryApprovedUnit(c.Id, now, out Unit unit) || unit == null) continue;
                    UnitDefinition definition = unit.definition;
                    float value = definition != null ? definition.value : 0f;
                    WatchKind kind = definition != null
                        ? WatchOfficerPolicy.KindOf(definition.code, definition.roleIdentity.antiSurface, definition.roleIdentity.antiAir) : WatchKind.Other;
                    targets.Add(new WatchTarget(c.Id, c.X, c.Z, value, kind, c.Moving, IsStrategic(unit), c.ExpiresAt, FrontMeters(c.X, c.Z)));
                }
                Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
                if (inputs.RadarReadyIn <= 0f)
                    foreach (WatchSite site in sites)
                        if (Overhead(state, BirdKind.Radar, now, site, span)) into.Add(site);
                if (into.Count > 0) return;
                inputs.RadarReadyIn = float.PositiveInfinity;
                if (inputs.OpticalReadyIn <= 0f)
                    foreach (WatchSite site in sites)
                        if (site.OpticalOk && Overhead(state, BirdKind.Optical, now, site, span)) into.Add(site);
            }

            // A covering satellite of the kind that has no NEXT PASS of its own coming up.
            private bool Overhead(SpaceState state, BirdKind kind, float now, in WatchSite site, Vector2 span)
            {
                int slot = state.CoveringSlot(kind, now, GeoSpace.U(site.X, span.x), GeoSpace.V(site.Z, span.y));
                return slot >= 0 && !(manager.Fronts != null && manager.Fronts.CollectionImminent(owner, slot, now));
            }

            private float Ready(SpaceState state, SupportActionId action, BirdTask task, float now) =>
                manager.ActionEnabled(action) ? state.ReadyIn(task, now) : float.PositiveInfinity;

            private bool IsStrategic(Unit unit)
            {
                try
                {
                    return owner.trackingDatabase != null && owner.trackingDatabase.TryGetValue(unit.persistentID, out TrackingInfo track) &&
                        track != null && owner.IsStrategicTarget(track);
                }
                catch (Exception) { return false; }
            }

            private float FrontMeters(float x, float z)
            {
                if (friendly.Count == 0) return -1f;
                float best = float.PositiveInfinity;
                for (int i = 0; i < friendly.Count; i++)
                {
                    float dx = friendly[i].x - x, dz = friendly[i].y - z;
                    best = Mathf.Min(best, dx * dx + dz * dz);
                }
                return Mathf.Sqrt(best);
            }

            private void RefreshMap(float now)
            {
                if (now < nextMapRefresh) return;
                nextMapRefresh = now + MapRefreshSeconds;
                friendly.Clear(); sites.Clear(); siteRank.Clear();
                if (FactionRegistry.airbaseLookup == null) return;
                int inspected = 0;
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (++inspected > MaximumBases) break;
                    if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.center == null || airbase.CurrentHQ != owner) continue;
                    GlobalPosition p = airbase.center.position.ToGlobalPosition();
                    if (friendly.Count < friendly.Capacity) friendly.Add(new Vector2(p.x, p.z));
                }
                inspected = 0;
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (++inspected > MaximumBases) break;
                    if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.center == null ||
                        airbase.CurrentHQ == null || airbase.CurrentHQ == owner) continue;
                    GlobalPosition p = airbase.center.position.ToGlobalPosition();
                    float rank = FrontMeters(p.x, p.z);
                    int at = siteRank.Count;
                    while (at > 0 && siteRank[at - 1] > rank) at--;
                    if (at >= MaximumSites) continue;

                    sites.Insert(at, new WatchSite(airbase.GetInstanceID(), p.x, p.z)); siteRank.Insert(at, rank);
                    if (sites.Count > MaximumSites) { sites.RemoveAt(sites.Count - 1); siteRank.RemoveAt(siteRank.Count - 1); }
                }
                for (int i = 0; i < sites.Count; i++)
                    sites[i] = new WatchSite(sites[i].Key, sites[i].X, sites[i].Z, OpticalDay(sites[i].X, sites[i].Z));
            }

            private static bool OpticalDay(float x, float z)
            {
                if (!SpaceSky.TrySample(new GlobalPosition(x, 0f, z), out WeatherViewSample sky)) return false;
                return SpaceFeedRules.Optical(true, sky) == OpticalVerdict.Ok && SpaceFeedRules.RadiusFactor(sky, false) >= 0.75f;
            }

            public MarkVerdict Mark(int contactId)
            {
                MarkVerdict verdict = service.ObservationsFor(owner)?.Mark(SpaceContacts.WatchOfficerId, contactId, false) ?? MarkVerdict.NoContact;
                Plugin.Logger?.LogDebug("[Support.Overlord] " + Name + " MARK #" + contactId + " -> " + verdict);
                return verdict;
            }

            public TaskedOutcome Send(int[] markIds, int count)
            {
                if (!service.TryWatchParts(owner, out _, out _, out TaskedDesk desk)) return TaskedOutcome.Unavailable;
                var ids = new int[count];
                Array.Copy(markIds, ids, count);
                TaskedResult result = desk.SendWatchOfficer(++requestId, ids);
                Plugin.Logger?.LogInfo("[Support.Overlord] " + Name + " TASKED post " + (result.Outcome == TaskedOutcome.Posted ? "#" + result.CallId : "refused") +
                    " x" + count + " -> " + result.Outcome + " (source WATCH OFFICER).");
                return result.Outcome;
            }

            public bool Scan(WatchScan kind, in WatchSite site)
            {
                if (pending.Walk != null || !service.TryWatchParts(owner, out SpaceState state, out _, out _)) return false;
                bool radar = kind == WatchScan.Radar;
                SupportActionId action = radar ? SupportActionId.Recon : SupportActionId.SatCamera;
                if (!manager.ActionEnabled(action)) return false;
                float now = SupportManager.MissionNow();
                BirdKind bird = radar ? BirdKind.Radar : BirdKind.Optical;
                Vector2 span = BoscaliSummer.Core.Game.TheaterFrame.Resolve();
                if (!Overhead(state, bird, now, site, span) ||
                    !state.TryReserve(radar ? BirdTask.Scan : BirdTask.Camera, now, GeoSpace.U(site.X, span.x), GeoSpace.V(site.Z, span.y), out SpaceTaskReservation receipt)) return false;
                var transaction = new SpaceActionTransaction(service, owner, state, receipt, manager.TaskSecondsOf(action));
                var point = new GlobalPosition(site.X, 0f, site.Z);
                SpaceObservations.OpenWalk walk;
                try { walk = service.BeginScan(owner, point, radar ? manager.Settings.SarSceneRadius.Value : manager.Settings.OpticalSceneRadius.Value, radar, transaction.Commit); }
                catch (Exception e)
                {
                    transaction.Cancel();
                    Plugin.Logger?.LogWarning("[Support.Overlord] " + Name + " scan failed: " + e.Message);
                    return false;
                }
                if (walk == null) { transaction.Cancel(); return false; }

                pending = new PendingScan { Walk = walk, Radar = radar, SiteKey = site.Key };
                return true;
            }

            private struct PendingScan { public SpaceObservations.OpenWalk Walk; public bool Radar; public int SiteKey; }
            private PendingScan pending;

            public void Pump(float now, WatchOfficerPolicy policy, double budgetMs)
            {
                PendingScan p = pending;
                if (p.Walk == null) return;
                bool more;
                try { more = p.Walk.Step(budgetMs); }
                catch (Exception e)
                {
                    pending = default; policy.NoteScanFailed(now, p.SiteKey);
                    Plugin.Logger?.LogWarning("[Support.Overlord] " + Name + " scan failed: " + e.Message);
                    return;
                }
                if (more) return;
                pending = default;
                Plugin.Logger?.LogInfo("[Support.Overlord] " + Name + " " + (p.Radar ? "RADAR SCAN" : "SAT CAMERA") + " of a public objective -> " + p.Walk.Admitted + " contact(s).");
            }
        }
    }
}
