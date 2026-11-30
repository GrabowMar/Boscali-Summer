using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SofService : MonoBehaviour, ISceneService
    {
        private const int MaximumFactions = 8, MaximumBases = 16, MaximumScanUnits = 4096;
        private const float RefreshSeconds = 10f, CampRadius = 6500f;

        private const float CampSpacingMetres = 3000f;

        private sealed class CampSlot
        {
            public int Index;

            public Unit Unit;
            public float Baseline;
        }

        private sealed partial class FactionSof
        {
            public FactionHQ Owner;
            public int Key;
            public SofCampSet Camps;
            public readonly List<CampSlot> Slots = new List<CampSlot>(CampRules.MaxCamps);
            public SofDesk Desk;
            public readonly SofObservations Obs = new SofObservations();
            public readonly List<SofSeed> Seeds = new List<SofSeed>(64);
            public readonly HashSet<uint> Keep = new HashSet<uint>();
            public System.Random Rng;
            public float NextRefresh;
        }

        private sealed class Ports : ISofPorts
        {
            private readonly SofService service;
            private readonly FactionSof faction;
            public Ports(SofService service, FactionSof faction) { this.service = service; this.faction = faction; }
            public float Now => SupportManager.MissionNow();
            public SofOutcome TrySpend(ulong op, int cr, out int detail) => service.manager.SofSpend(faction.Owner, op, cr, out detail);
            public void Refund(ulong op, int cr) => service.manager.SofRefund(faction.Owner, op, cr);
            public SofScene Scene(float x, float z) => faction.Obs.Scene(x, z, service.Stared(faction.Owner, x, z));
            public bool CyberNear(float x, float z) => service.cyber != null && service.cyber.HoldsNodeNear(faction.Owner, x, z, SofRules.RingBoostMetres);
            public bool Roll(int chancePercent) => faction.Rng.Next(100) < chancePercent;
            public void Reveal(float x, float z, float radius, float seconds) => service.StartReveal(faction, x, z, radius, seconds);
            public bool LaseBegin(int slot, uint key, float x, float z) => service.Lase(faction, slot, key, true);
            public void LaseEnd(int slot, uint key) { service.Lase(faction, slot, key, false); }
            public bool TargetAlive(TargetKind kind, AnchorSub sub, uint key) => faction.Obs.Alive(kind, key);
            public bool Sabotage(AnchorSub sub, uint key) => service.Sabotage(faction, sub, key);
            public bool Tap(TargetKind kind, uint key, float seconds) => service.Tap(faction, key, seconds);
            public bool BuildingAlive(uint key) => faction.Obs.Alive(TargetKind.Building, key);
            public bool PostCover(int slot, float x, float z) => service.manager.PostSofPost(faction.Owner, SupportActionId.SofCover, slot, x, z, faction.Desk.Teams[slot].Raiser);
            public bool PostLase(int slot, float x, float z) => service.manager.PostSofPost(faction.Owner, SupportActionId.SofLase, slot, x, z, faction.Desk.Teams[slot].Raiser);
            public void Pay(ulong pilot, int cr) => service.manager.SofPay(faction.Owner, pilot, cr);
        }

        private readonly Dictionary<FactionHQ, FactionSof> factions = new Dictionary<FactionHQ, FactionSof>();
        private readonly CyberAnchorSpawner spawner = new CyberAnchorSpawner();
        private readonly List<KeyValuePair<AnchorSub, Unit>> enemyAnchors = new List<KeyValuePair<AnchorSub, Unit>>(16);

        private readonly List<FrontPlacement.Base> landBases = new List<FrontPlacement.Base>(32);
        private readonly List<Airbase> heldAirbases = new List<Airbase>(MaximumBases);
        private readonly List<(float X, float Z)> campSpots = new List<(float X, float Z)>(37);
        private SupportManager manager;
        private SpaceService space;
        private CyberService cyber;
        private PhasedGate tickGate;
        private int tickRun;
        private bool ticking;
        private float nextCleanup, nextWarning;

        partial void TickEffects(FactionSof f, float now);
        partial void TickLift(FactionSof f, float now);
        partial void RecordEvent(FactionSof f, SofEvent e);
        partial void ResetEffects();
        partial void TickFob(FactionSof f, float now);
        partial void TickDefence(float now);

        internal static SofService Active { get; private set; }

        public void Configure(SupportManager support, SpaceService spaceService, CyberService cyberService)
        {
            manager = support;
            space = spaceService;
            cyber = cyberService;
            Active = this;
        }

        public void ResetForScene()
        {
            foreach (var pair in factions) pair.Value.Desk.Reset();
            ResetEffects();
            factions.Clear();
            tickGate.Reset();
            tickRun++;
            spawner.ResetForScene();
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            ResetForScene();
        }

        internal bool HasSof(FactionHQ owner) => owner != null && factions.ContainsKey(owner);

        internal SofResult TrainTeam(FactionHQ owner) =>
            owner != null && factions.TryGetValue(owner, out FactionSof f) ? f.Desk.Raise(Domain.Space.SpaceContacts.WatchOfficerId) : new SofResult(SofOutcome.Unavailable);

        internal bool TryDesk(FactionHQ owner, out SofDesk desk)
        {
            desk = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSof f)) return false;
            desk = f.Desk;
            return true;
        }

        internal bool IsCampUnit(Unit unit) => spawner.Owns(unit);

        private bool Stared(FactionHQ owner, float x, float z)
        {
            if (space == null) return false;
            float now = SupportManager.MissionNow();
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return false;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq == owner) continue;
                SpaceObservations obs = space.ObservationsFor(hq);
                if (obs != null && obs.Covers(x, z, now)) return true;
            }
            return false;
        }

        private void Update()
        {
            if (manager == null || manager.Settings == null || !manager.Settings.Enabled.Value || !manager.Settings.SofEnabled.Value)
            {
                if (factions.Count > 0) ResetForScene();
                if (Time.unscaledTime >= nextCleanup) { nextCleanup = Time.unscaledTime + 1f; spawner.RetryCleanup(); }
                return;
            }
            if (!GameAccess.IsServer() || !MissionManager.IsRunning ||
                (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();
            foreach (var pair in factions) pair.Value.Obs.Step();
            if (ticking || !tickGate.Due(now, 1f, 0.5f)) return;
            TickAsync(now).Forget();
        }

        // Unity objects are main-thread only, so the 1 s tick is sliced over frames rather than moved to a worker thread.
        private async UniTaskVoid TickAsync(float now)
        {
            int run = tickRun;
            ticking = true;
            try
            {
                spawner.RetryCleanup();
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs == null) return;
                foreach (FactionHQ hq in new List<FactionHQ>(hqs))
                {
                    if (hq == null) continue;
                    if (!factions.TryGetValue(hq, out FactionSof f))
                    {
                        if (factions.Count >= MaximumFactions) continue;
                        factions.Add(hq, f = Open(hq));
                        Plugin.Logger?.LogInfo("[Support.Sof] " + hq.name + ": desk open, no camp until the front builds one (" + CyberAnchorSpawner.DescribeCamp() + ").");
                    }
                    TickFaction(f, now);
                    await UniTask.Yield();
                    if (run != tickRun) return;
                }
                TickDefence(now);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning) { nextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Sof] Tick failed: " + e.Message); }
            }
            finally { ticking = false; }
        }

        private void TickFaction(FactionSof f, float now)
        {
            foreach (CampSlot slot in f.Slots) Measure(f, slot, now);

            foreach (SofTeam t in f.Desk.Teams)
                if (t.Active && t.Raiser != Domain.Space.SpaceContacts.WatchOfficerId && !manager.InFaction(f.Owner, t.Raiser)) t.Raiser = Domain.Space.SpaceContacts.WatchOfficerId;
            f.Obs.Snapshot(f.Owner, now);
            if (now >= f.NextRefresh) { f.NextRefresh = now + RefreshSeconds; RefreshTargets(f); }
            TickLift(f, now);
            f.Desk.Tick();
            TickEffects(f, now);
            TickFob(f, now);
        }

        private void RefreshTargets(FactionSof f)
        {
            FillEnemyAnchors(f);
            f.Desk.CollectKeep(f.Keep);
            f.Obs.Build(f.Owner, u => spawner.Owns(u) || (cyber != null && cyber.IsAnchorUnit(u)) || (space != null && space.Spawner.Owns(u)), enemyAnchors, f.Keep, f.Seeds);
            f.Desk.Refresh(f.Seeds);
        }

        private void FillEnemyAnchors(FactionSof f)
        {
            enemyAnchors.Clear();
            foreach (var pair in factions)
            {
                if (pair.Key == f.Owner) continue;
                foreach (CampSlot s in pair.Value.Slots) if (s.Unit != null) enemyAnchors.Add(new KeyValuePair<AnchorSub, Unit>(AnchorSub.Camp, s.Unit));
            }
            if (cyber != null) cyber.CollectEnemyAnchors(f.Owner, enemyAnchors);
            if (space != null)
            {
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs != null)
                    foreach (FactionHQ hq in hqs)
                    {
                        if (hq == null || hq == f.Owner) continue;
                        foreach (Unit unit in space.UplinksFor(hq)) if (unit != null) enemyAnchors.Add(new KeyValuePair<AnchorSub, Unit>(AnchorSub.Uplink, unit));
                    }
            }
        }

        private void OnEvent(FactionSof f, SofEvent e)
        {
            RecordEvent(f, e);
            if (e.Kind == SofEventKind.Unpinned || e.Kind == SofEventKind.Lost) manager.WithdrawSofPost(f.Owner, SupportActionId.SofCover, e.Slot);
            if (e.Kind == SofEventKind.Lost) manager.WithdrawSofPost(f.Owner, SupportActionId.SofLase, e.Slot);
            try { Observed?.Invoke(f.Owner, e); }
            catch (Exception ex) { Plugin.Logger?.LogWarning("[Support.Sof] An observer failed: " + ex.Message); }
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " " + SofPageWords.EventLine(new SofEventRow { Kind = e.Kind, Slot = (byte)e.Slot, Mission = e.Mission }) + ".");
        }

        private static void Measure(FactionSof f, CampSlot slot, float now)
        {
            Unit unit = slot.Unit;
            float fraction = slot.Baseline > 0f ? Mathf.Clamp01(UplinkSpawner.Health(unit) / slot.Baseline) : 0f;
            bool down = UplinkSpawner.Down(unit, f.Owner);
            f.Camps.Set(slot.Index, fraction, down, now);
            if (!down && unit != null)
            {
                GlobalPosition p = unit.transform.position.ToGlobalPosition();
                f.Camps.SetPosition(slot.Index, (float)p.x, (float)p.z);
            }
        }

        private FactionSof Open(FactionHQ owner)
        {
            var f = new FactionSof { Owner = owner, Key = manager.FactionKeyOf(owner), Camps = new SofCampSet(CampRules.MaxCamps), Rng = new System.Random(unchecked(owner.GetInstanceID() * 7919 + 17)) };
            f.Desk = new SofDesk(new Ports(this, f), f.Camps);
            f.Desk.Happened += e => OnEvent(f, e);
            return f;
        }

        internal FrontOutcome CheckCamp(FactionHQ owner, bool hasPoint, float x, float z)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSof f)) return FrontOutcome.Unavailable;
            if (f.Camps.FreeSlot() < 0) return FrontOutcome.CampsMax;
            CollectBases(owner);
            if (hasPoint) return FrontPlacement.OwnGround(landBases, x, z) ? FrontOutcome.None : FrontOutcome.NotOwnGround;
            return heldAirbases.Count > 0 ? FrontOutcome.None : FrontOutcome.NoSite;
        }

        internal bool TryBuildCamp(FactionHQ owner, bool hasPoint, float x, float z, out FrontOutcome why)
        {
            why = CheckCamp(owner, hasPoint, x, z);
            if (why != FrontOutcome.None) return false;
            FactionSof f = factions[owner];
            int index = f.Camps.FreeSlot();
            CampSlot slot = f.Slots.Find(s => s.Index == index);
            if (slot != null)
            {
                if (spawner.Owns(slot.Unit)) spawner.DiscardGroup(slot.Unit);
                slot.Unit = null;
            }
            Unit made = hasPoint ? CampNear(owner, index, x, z) : RearCamp(f, index);
            if (made == null) { why = FrontOutcome.NoSpot; return false; }
            if (slot == null)
            {
                f.Slots.Add(slot = new CampSlot { Index = index });
                f.Slots.Sort((a, b) => a.Index.CompareTo(b.Index));
            }
            slot.Unit = made; slot.Baseline = UplinkSpawner.Health(made);
            GlobalPosition p = made.transform.position.ToGlobalPosition();
            f.Camps.Place(index, (float)p.x, (float)p.z);
            Plugin.Logger?.LogInfo("[Support.Sof] " + owner.name + " CAMP " + (index + 1) + " built at " + Mathf.RoundToInt((float)p.x) + ", " + Mathf.RoundToInt((float)p.z) + ".");
            return true;
        }

        private Unit CampNear(FactionHQ owner, int index, float x, float z)
        {
            FrontPlacement.CampSpots(landBases, x, z, campSpots);
            foreach ((float X, float Z) spot in campSpots)
            {
                SupportTargeting.TryMapPoint(new GlobalPosition(spot.X, 0f, spot.Z), out Vector3 ground);
                if (spawner.TryCreateCamp(owner, index, ground.ToGlobalPosition(), null, out Unit made)) return made;
            }
            return null;
        }

        private sealed class Site
        {
            public Airbase Parent; public GlobalPosition Anchor;
            public Site(Airbase parent, GlobalPosition anchor) { Parent = parent; Anchor = anchor; }
        }

        private Unit RearCamp(FactionSof f, int index)
        {
            var sites = new List<Site>(); var cands = new List<SiteCandidate>(); var avoid = new List<SiteCandidate>(CampRules.MaxCamps); var picks = new List<int>();
            foreach (Airbase airbase in heldAirbases) Collect(f.Owner, airbase, sites, cands);
            if (cands.Count == 0 && heldAirbases.Count > 0) CollectWide(f.Owner, heldAirbases, sites, cands);
            for (int i = 0; i < f.Camps.Capacity; i++)
                if (i != index && f.Camps.Health(i) != AnchorHealth.Down && f.Camps.TryPosition(i, out float cx, out float cz)) avoid.Add(new SiteCandidate(i, cx, cz, 0f, 0f));
            float diagonal = TheaterFrame.Resolve().magnitude;
            CyberPlacement.Pick(cands, diagonal, CampRules.MaxCamps, avoid, CampSpacingMetres, picks);
            foreach (int id in picks)
                if (spawner.TryCreateCamp(f.Owner, index, sites[id].Anchor, sites[id].Parent, out Unit made)) return made;
            return null;
        }

        private void CollectBases(FactionHQ owner)
        {
            landBases.Clear(); heldAirbases.Clear();
            if (FactionRegistry.airbaseLookup == null) return;
            int inspected = 0;
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (++inspected > 128) break;
                if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.center == null) continue;
                bool ours = airbase.CurrentHQ == owner;
                GlobalPosition p = airbase.center.position.ToGlobalPosition();
                landBases.Add(new FrontPlacement.Base(landBases.Count, (float)p.x, (float)p.z, ours, false, true));
                if (ours && heldAirbases.Count < MaximumBases) heldAirbases.Add(airbase);
            }
        }

        private void Collect(FactionHQ owner, Airbase parent, List<Site> sites, List<SiteCandidate> cands)
        {
            for (int ring = 0; ring < 2; ring++)
                for (int step = 0; step < 12; step++)
                {
                    if (cands.Count >= CyberPlacement.MaxCandidates) return;
                    TryAdd(owner, parent, (step * 5 % 12) * Mathf.PI / 6f, CampRadius + ring * 1000f, sites, cands);
                }
        }

        private const int WideBudget = 96, WideRings = 6, WideBearings = 16;
        private int wideCursor;

        private void CollectWide(FactionHQ owner, List<Airbase> bases, List<Site> sites, List<SiteCandidate> cands)
        {
            int total = bases.Count * WideRings * WideBearings, tries = Math.Min(total, WideBudget);
            for (int k = 0; k < tries && cands.Count < CyberPlacement.MaxCandidates; k++)
            {
                int i = (wideCursor + k) % total;
                TryAdd(owner, bases[i / (WideRings * WideBearings)], i % WideBearings * 2f * Mathf.PI / WideBearings, 3000f + i / WideBearings % WideRings * 1800f, sites, cands);
            }
            wideCursor = (wideCursor + tries) % total;
        }

        private void TryAdd(FactionHQ owner, Airbase parent, float angle, float radius, List<Site> sites, List<SiteCandidate> cands)
        {
            Vector3 desired = parent.center.position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
            GlobalPosition anchor = desired.ToGlobalPosition();
            if (!spawner.TryPlanCamp(anchor, parent, out GlobalPosition[] cp, out _)) return;
            float front = SupportTargeting.FrontDistanceOf(owner, desired);
            sites.Add(new Site(parent, anchor));
            cands.Add(new SiteCandidate(sites.Count - 1, (float)cp[0].x, (float)cp[0].z, front, front));
        }
    }
}
