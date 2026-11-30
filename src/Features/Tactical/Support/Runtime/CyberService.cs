using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService : MonoBehaviour, ISceneService
    {
        private const int MaximumFactions = 8, MaximumBases = 16, MaximumScanUnits = 4096;

        private const float TruckRingMetres = 3000f;

        private sealed class AnchorSlot
        {
            public AnchorKind Kind;
            public int Index;

            public Unit Unit;
            public float Baseline;

            public Airbase Parent;

            public float PackUntil, PackX, PackZ;
        }

        private sealed partial class FactionCyber
        {
            public FactionHQ Owner;
            public int Key;
            public CyberAnchorSet Anchors;

            public readonly List<AnchorSlot> Slots = new List<AnchorSlot>(4);
            public CyberDesk Desk;
        }

        private sealed class Ports : ICyberPorts
        {
            private readonly CyberService service;
            private readonly FactionCyber faction;
            public Ports(CyberService service, FactionCyber faction) { this.service = service; this.faction = faction; }
            public float Now => SupportManager.MissionNow();
            public int Humans => service.manager != null ? service.manager.HumanCount(faction.Owner) : 1;
            public int Owner => faction.Key;
            public CyberOutcome TrySpend(ulong op, int cr, out int detail) => service.manager.CyberSpend(faction.Owner, op, cr, out detail);
            public void Refund(ulong op, int cr) => service.manager.CyberRefund(faction.Owner, op, cr);
            public CyberOutcome PostPackage(ulong op, in CyberNode node, in PackageDef def, bool exploit, float effort) =>
                service.manager.PostCyberPackage(faction.Owner, op, node, def, effort);
        }

        private readonly Dictionary<FactionHQ, FactionCyber> factions = new Dictionary<FactionHQ, FactionCyber>();
        private readonly CyberAnchorSpawner spawner = new CyberAnchorSpawner();

        private readonly List<FrontPlacement.Base> heldBases = new List<FrontPlacement.Base>(MaximumBases);
        private readonly List<Airbase> heldAirbases = new List<Airbase>(MaximumBases);
        private readonly List<(float X, float Z)> centers = new List<(float X, float Z)>(4);
        private readonly List<(float X, float Z)> truckSpots = new List<(float X, float Z)>(37);
        private SupportManager manager;
        private SpaceService space;
        private PhasedGate tickGate;
        private int tickRun;
        private bool ticking;
        private float nextCleanup, nextWarning;

        partial void TickNodes(FactionCyber f, float now);
        partial void TickEffects(float now);
        partial void TickDefence(float now);
        partial void RecordEvent(FactionCyber f, CyberEvent e);
        partial void RevealTraced(FactionCyber f, CyberEvent e);
        partial void ResetEffects();
        partial void ResetPackages();

        internal static CyberService Active { get; private set; }
        internal CyberAnchorSpawner Spawner => spawner;
        internal int Generation { get; private set; } = 1;

        public void Configure(SupportManager support, SpaceService spaceService)
        {
            manager = support;
            space = spaceService;
            Active = this;
        }

        public void ResetForScene()
        {
            foreach (var pair in factions) pair.Value.Desk.Reset();
            ResetEffects();
            ResetPackages();
            Generation = Generation == int.MaxValue ? 1 : Generation + 1;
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

        internal bool TryDesk(FactionHQ owner, out CyberDesk desk)
        {
            desk = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionCyber f)) return false;
            desk = f.Desk;
            return true;
        }

        internal bool HasFactions => factions.Count > 0;

        internal bool HasCyber(FactionHQ owner) => owner != null && factions.ContainsKey(owner);

        private void Update()
        {
            if (manager == null || manager.Settings == null || !manager.Settings.Enabled.Value || !manager.Settings.CyberEnabled.Value)
            {
                if (factions.Count > 0) ResetForScene();
                if (Time.unscaledTime >= nextCleanup) { nextCleanup = Time.unscaledTime + 1f; spawner.RetryCleanup(); }
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();
            if (ticking || !tickGate.Due(now, 1f, 0.25f)) return;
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
                    if (!factions.TryGetValue(hq, out FactionCyber f))
                    {
                        if (factions.Count >= MaximumFactions) continue;
                        factions.Add(hq, f = Open(hq));
                        Plugin.Logger?.LogInfo("[Support.Cyber] " + hq.name + ": desk open, no anchors until the front builds them (" + CyberAnchorSpawner.Describe() + ").");
                    }
                    TickFaction(f, now);
                    await UniTask.Yield();
                    if (run != tickRun) return;
                }
                TickEffects(now);
                await UniTask.Yield();
                if (run != tickRun) return;
                TickDefence(now);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning) { nextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Cyber] Tick failed: " + e.Message); }
            }
            finally { ticking = false; }
        }

        private void TickFaction(FactionCyber f, float now)
        {
            for (int i = 0; i < f.Slots.Count; i++) if (f.Slots[i].PackUntil > 0f && now >= f.Slots[i].PackUntil) Unpack(f, f.Slots[i]);
            foreach (AnchorSlot slot in f.Slots) Measure(f, slot, now);
            TickNodes(f, now);
            f.Desk.Tick();
        }

        private void OnEvent(FactionCyber f, CyberEvent e)
        {
            RecordEvent(f, e);
            RevealTraced(f, e);
            try { Observed?.Invoke(f.Owner, e, VictimOf(f, e)); }
            catch (Exception ex) { Plugin.Logger?.LogWarning("[Support.Cyber] An observer failed: " + ex.Message); }
        }

        private static void Measure(FactionCyber f, AnchorSlot slot, float now)
        {
            Unit unit = slot.Unit;
            float fraction = slot.Baseline > 0f ? Mathf.Clamp01(UplinkSpawner.Health(unit) / slot.Baseline) : 0f;
            bool down = UplinkSpawner.Down(unit, f.Owner);
            f.Anchors.Set(slot.Kind, slot.Index, fraction, down, now);
            if (!down && unit != null)
            {
                GlobalPosition p = unit.transform.position.ToGlobalPosition();
                f.Anchors.SetPosition(slot.Kind, slot.Index, (float)p.x, (float)p.z);
            }
        }

        private FactionCyber Open(FactionHQ owner)
        {
            var f = new FactionCyber { Owner = owner, Key = manager.FactionKeyOf(owner), Anchors = new CyberAnchorSet(0, 0) };
            f.Desk = new CyberDesk(new Ports(this, f), f.Anchors);
            f.Desk.EnemyTraceFactor = _ => TraceFactorOf(f.Owner);
            f.Desk.Happened += e => OnEvent(f, e);
            return f;
        }

        internal FrontOutcome CheckDataCenter(FactionHQ owner, bool hasPoint, float x, float z)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionCyber f)) return FrontOutcome.Unavailable;
            if (FreeIndex(f, AnchorKind.DataCenter) < 0) return FrontOutcome.DataCentersMax;
            CollectHeld(owner);
            if (hasPoint) return FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: false) >= 0 ? FrontOutcome.None : FrontOutcome.NotHeld;
            return heldBases.Count > 0 ? FrontOutcome.None : FrontOutcome.NoSite;
        }

        internal bool TryBuildDataCenter(FactionHQ owner, bool hasPoint, float x, float z, out FrontOutcome why)
        {
            why = CheckDataCenter(owner, hasPoint, x, z);
            if (why != FrontOutcome.None) return false;
            FactionCyber f = factions[owner];
            int index = FreeIndex(f, AnchorKind.DataCenter);
            Discard(f, AnchorKind.DataCenter, index);
            float diagonal = TheaterFrame.Resolve().magnitude;
            var sites = new List<Site>();
            var cands = new List<SiteCandidate>();
            var order = new List<int>();
            if (hasPoint)
            {
                Airbase parent = heldAirbases[FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: false)];

                GlobalPosition c = parent.center.position.ToGlobalPosition();
                var pickSpots = new List<(float X, float Z)>(37);
                FrontPlacement.TruckSpots(new[] { ((float)c.x, (float)c.z) }, x, z, FrontRules.PadPickMetres, pickSpots);
                foreach ((float X, float Z) p in pickSpots)
                    if (SupportTargeting.TryMapPoint(new GlobalPosition(p.X, 0f, p.Z), out Vector3 ground)) sites.Add(new Site(parent, ground.ToGlobalPosition()));
                Collect(owner, parent, diagonal, sites, cands);
                for (int i = 0; i < sites.Count; i++) order.Add(i);
                order.Sort((a, b) => Sq(sites[a].Anchor, x, z).CompareTo(Sq(sites[b].Anchor, x, z)));
            }
            else
            {
                foreach (Airbase airbase in heldAirbases) Collect(owner, airbase, diagonal, sites, cands);
                CyberPlacement.Pick(cands, diagonal, 1, null, 0f, order);
            }
            foreach (int id in order)
            {
                if (!spawner.TryCreateCenter(owner, index, sites[id].Anchor, sites[id].Parent, out Unit made)) continue;
                if (!Place(f, AnchorKind.DataCenter, index, made, sites[id].Parent)) break;
                Plugin.Logger?.LogInfo("[Support.Cyber] " + owner.name + " DATA CENTER " + (index + 1) + " built by " + sites[id].Parent.name + " at " +
                    Mathf.RoundToInt((float)made.GlobalPosition().x) + ", " + Mathf.RoundToInt((float)made.GlobalPosition().z) + ".");
                return true;
            }
            why = FrontOutcome.NoSpot;
            return false;
        }

        internal FrontOutcome CheckTruck(FactionHQ owner, bool hasPoint, float x, float z, IReadOnlyList<(float X, float Z)> queuedCenters)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionCyber f)) return FrontOutcome.Unavailable;
            int running = f.Anchors.LiveCount(AnchorKind.DataCenter) + (queuedCenters != null ? queuedCenters.Count : 0);
            if (running <= 0) return FrontOutcome.NoDataCenter;

            if (f.Anchors.LiveCount(AnchorKind.EwTruck) + Packing(f) + 1 > running) return FrontOutcome.DataCenterFull;
            if (!hasPoint) return FrontOutcome.None;
            CopyCenters(f);
            if (queuedCenters != null) centers.AddRange(queuedCenters);
            return FrontPlacement.WithinReach(centers, x, z, FrontRules.TruckReachMetres) ? FrontOutcome.None : FrontOutcome.TooFar;
        }

        internal bool TryDeployTruck(FactionHQ owner, bool hasPoint, float x, float z, out FrontOutcome why)
        {
            why = CheckTruck(owner, hasPoint, x, z, null);
            if (why != FrontOutcome.None) return false;
            FactionCyber f = factions[owner];
            int index = FreeIndex(f, AnchorKind.EwTruck);
            Discard(f, AnchorKind.EwTruck, index);
            Unit made = null;
            if (hasPoint) { CopyCenters(f); TruckNear(owner, index, x, z, out made); }
            else
            {
                CopyCenters(f);

                for (int step = 0; step < 12 && made == null && centers.Count > 0; step++)
                {
                    float angle = (step * 5 % 12) * Mathf.PI / 6f;
                    TryTruckAt(owner, index, centers[0].X + Mathf.Sin(angle) * TruckRingMetres, centers[0].Z + Mathf.Cos(angle) * TruckRingMetres, out made);
                }
            }
            if (made == null || !Place(f, AnchorKind.EwTruck, index, made, null)) { why = FrontOutcome.NoSpot; return false; }
            Plugin.Logger?.LogInfo("[Support.Cyber] " + owner.name + " EW TRUCK " + (index + 1) + " deployed.");
            return true;
        }

        internal FrontOutcome MoveTruck(FactionHQ owner, int truck, float x, float z)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionCyber f)) return FrontOutcome.Unavailable;
            AnchorSlot slot = Find(f, AnchorKind.EwTruck, truck);
            if (slot != null && slot.PackUntil > 0f) return FrontOutcome.TruckBusy;
            if (slot == null || f.Anchors.Health(AnchorKind.EwTruck, truck) == AnchorHealth.Down) return FrontOutcome.NoSite;
            CopyCenters(f);
            if (!FrontPlacement.WithinReach(centers, x, z, FrontRules.TruckReachMetres)) return FrontOutcome.TooFar;
            float now = SupportManager.MissionNow();
            if (spawner.Owns(slot.Unit)) spawner.DiscardGroup(slot.Unit);
            slot.Unit = null;
            f.Anchors.Set(AnchorKind.EwTruck, truck, 0f, true, now);
            slot.PackUntil = now + FrontRules.TruckPackSeconds; slot.PackX = x; slot.PackZ = z;
            f.BaseRound = 0;
            Plugin.Logger?.LogInfo("[Support.Cyber] " + f.Owner.name + " EW TRUCK " + (truck + 1) + " packing up.");
            return FrontOutcome.Ok;
        }

        private void Unpack(FactionCyber f, AnchorSlot slot)
        {
            slot.PackUntil = 0f;
            bool hadSpot = f.Anchors.TryPosition(AnchorKind.EwTruck, slot.Index, out float oldX, out float oldZ);
            CopyCenters(f);
            if ((TruckNear(f.Owner, slot.Index, slot.PackX, slot.PackZ, out Unit made) || (hadSpot && TryTruckAt(f.Owner, slot.Index, oldX, oldZ, out made))) &&
                Place(f, AnchorKind.EwTruck, slot.Index, made, null))
                Plugin.Logger?.LogInfo("[Support.Cyber] " + f.Owner.name + " EW TRUCK " + (slot.Index + 1) + " redeployed.");
            else Plugin.Logger?.LogWarning("[Support.Cyber] " + f.Owner.name + " EW TRUCK " + (slot.Index + 1) + " found no ground to redeploy on: it stays down.");
        }

        private bool TruckNear(FactionHQ owner, int index, float x, float z, out Unit made)
        {
            FrontPlacement.TruckSpots(centers, x, z, FrontRules.TruckReachMetres, truckSpots);
            foreach ((float X, float Z) spot in truckSpots) if (TryTruckAt(owner, index, spot.X, spot.Z, out made)) return true;
            made = null;
            return false;
        }

        private bool TryTruckAt(FactionHQ owner, int index, float x, float z, out Unit made)
        {
            SupportTargeting.TryMapPoint(new GlobalPosition(x, 0f, z), out Vector3 ground);
            return spawner.TryCreateTruckNear(owner, index, ground.ToGlobalPosition(), null, out made);
        }

        internal int PackingTrucks(FactionHQ owner) => owner != null && factions.TryGetValue(owner, out FactionCyber f) ? Packing(f) : 0;

        private static int Packing(FactionCyber f)
        {
            int n = 0;
            foreach (AnchorSlot s in f.Slots) if (s.Kind == AnchorKind.EwTruck && s.PackUntil > 0f) n++;
            return n;
        }

        private static int FreeIndex(FactionCyber f, AnchorKind kind)
        {
            foreach (AnchorSlot s in f.Slots)
                if (s.Kind == kind && s.PackUntil <= 0f && f.Anchors.Health(kind, s.Index) == AnchorHealth.Down) return s.Index;
            int next = f.Anchors.Count(kind);
            return next < (kind == AnchorKind.EwTruck ? AnchorRules.MaxTrucks : AnchorRules.MaxDataCenters) ? next : -1;
        }

        private static AnchorSlot Find(FactionCyber f, AnchorKind kind, int index)
        {
            foreach (AnchorSlot s in f.Slots) if (s.Kind == kind && s.Index == index) return s;
            return null;
        }

        private void Discard(FactionCyber f, AnchorKind kind, int index)
        {
            AnchorSlot slot = Find(f, kind, index);
            if (slot == null) return;
            if (spawner.Owns(slot.Unit)) spawner.DiscardGroup(slot.Unit);
            slot.Unit = null;
        }

        private bool Place(FactionCyber f, AnchorKind kind, int index, Unit unit, Airbase parent)
        {
            GlobalPosition p = unit.transform.position.ToGlobalPosition();
            if (index >= f.Anchors.Count(kind) && f.Anchors.Add(kind, (float)p.x, (float)p.z) != index) { spawner.DiscardGroup(unit); return false; }
            AnchorSlot slot = Find(f, kind, index);
            if (slot == null)
            {
                f.Slots.Add(slot = new AnchorSlot { Kind = kind, Index = index });
                f.Slots.Sort((a, b) => a.Kind != b.Kind ? ((int)a.Kind).CompareTo((int)b.Kind) : a.Index.CompareTo(b.Index));
            }
            slot.Unit = unit; slot.Baseline = UplinkSpawner.Health(unit); slot.Parent = parent; slot.PackUntil = 0f;
            f.Anchors.Restore(kind, index, (float)p.x, (float)p.z, SupportManager.MissionNow());
            f.BaseRound = 0;
            return true;
        }

        private void CopyCenters(FactionCyber f)
        {
            centers.Clear();
            foreach (AnchorSlot s in f.Slots)
                if (s.Kind == AnchorKind.DataCenter && f.Anchors.Health(s.Kind, s.Index) != AnchorHealth.Down && f.Anchors.TryPosition(s.Kind, s.Index, out float cx, out float cz))
                    centers.Add((cx, cz));
        }

        private static double Sq(GlobalPosition p, float x, float z) => (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z);

        private sealed class Site
        {
            public Airbase Parent; public GlobalPosition Anchor;
            public Site(Airbase parent, GlobalPosition anchor) { Parent = parent; Anchor = anchor; }
        }

        private void CollectHeld(FactionHQ owner)
        {
            heldBases.Clear(); heldAirbases.Clear();
            if (FactionRegistry.airbaseLookup == null) return;
            int inspected = 0;
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (++inspected > 128 || heldAirbases.Count >= MaximumBases) break;
                if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.CurrentHQ != owner || airbase.center == null) continue;
                GlobalPosition p = airbase.center.position.ToGlobalPosition();
                heldBases.Add(new FrontPlacement.Base(heldAirbases.Count, (float)p.x, (float)p.z, true, false, true));
                heldAirbases.Add(airbase);
            }
        }

        private void Collect(FactionHQ owner, Airbase parent, float diagonal, List<Site> sites, List<SiteCandidate> cands)
        {
            float exclusion = Mathf.Clamp(500f * Mathf.Clamp(diagonal / 150000f, 0.4f, 2.5f), 250f, 1000f);
            float radius = parent.GetRadius() + exclusion + 160f;
            for (int ring = 0; ring < 3; ring++)
                for (int step = 0; step < 12; step++)
                {
                    if (cands.Count >= CyberPlacement.MaxCandidates) return;
                    float angle = (step * 5 % 12) * Mathf.PI / 6f;
                    Vector3 desired = parent.center.position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * (radius + ring * 260f);
                    GlobalPosition anchor = desired.ToGlobalPosition();
                    if (!spawner.TryPlanCenter(anchor, parent, out GlobalPosition[] cp, out _)) continue;
                    float front = SupportTargeting.FrontDistanceOf(owner, desired);
                    sites.Add(new Site(parent, anchor));
                    cands.Add(new SiteCandidate(sites.Count - 1, (float)cp[0].x, (float)cp[0].z, front, front));
                }
        }
    }
}
