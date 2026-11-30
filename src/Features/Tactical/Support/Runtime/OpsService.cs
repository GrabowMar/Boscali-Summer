using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class OpsService : MonoBehaviour, ISceneService
    {
        private const int MaximumFactions = 8;

        private sealed partial class FactionOps
        {
            public FactionHQ Owner;
            public int Key;
            public OpsDesk Desk;
            public int EventSeq;
            public string Name;
            public readonly List<KeyValuePair<int, OpEvent>> Ring = new List<KeyValuePair<int, OpEvent>>(OpsWire.MaxEvents);
        }

        private sealed class Ports : IOpsPorts
        {
            private readonly OpsService service;
            private readonly FactionOps faction;
            public Ports(OpsService service, FactionOps faction) { this.service = service; this.faction = faction; }
            public float Now => SupportManager.MissionNow();
            public void Refund(ulong op, int cr) => service.manager.OpsRefund(faction.Owner, op, cr);
            public int NextPingSeq() => ++service.pingSeq;
        }

        private readonly Dictionary<FactionHQ, FactionOps> factions = new Dictionary<FactionHQ, FactionOps>();
        private SupportManager manager;
        private SpaceService space;
        private CyberService cyber;
        private SofService sof;
        private PhasedGate tickGate;
        private int tickRun;
        private bool ticking;
        private float nextWarning;
        private int pingSeq;

        partial void ResetEffects();
        partial void TickEffects(float now);

        internal static OpsService Active { get; private set; }

        public void Configure(SupportManager support, SpaceService spaceService, CyberService cyberService, SofService sofService)
        {
            manager = support; space = spaceService; cyber = cyberService; sof = sofService;
            Active = this;
        }

        public void ResetForScene()
        {
            foreach (var pair in factions) pair.Value.Desk.Reset();
            ResetEffects();
            factions.Clear();
            tickGate.Reset();
            tickRun++;
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            ResetForScene();
        }

        private bool Enabled => manager != null && manager.Settings != null && manager.Settings.Enabled.Value && manager.Settings.OpsEnabled.Value;

        private void Update()
        {
            if (!Enabled)
            {
                if (factions.Count > 0)
                {
                    foreach (var pair in factions) pair.Value.Desk.Withdraw();
                    ResetForScene();
                }
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();
            if (ticking || !tickGate.Due(now, 1f, 0.75f)) return;
            TickAsync(now).Forget();
        }

        // Unity objects are main-thread only, so the 1 s tick is sliced over frames rather than moved to a worker thread.
        private async UniTaskVoid TickAsync(float now)
        {
            int run = tickRun;
            ticking = true;
            try
            {
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs == null) return;
                foreach (FactionHQ hq in hqs)
                {
                    if (hq == null || factions.ContainsKey(hq) || factions.Count >= MaximumFactions) continue;
                    if ((space != null && space.TryGetStateCoarse(hq, out _)) || (cyber != null && cyber.HasCyber(hq)) || (sof != null && sof.HasSof(hq))) Establish(hq);
                }
                foreach (var pair in factions) pair.Value.Desk.Tick();
                await UniTask.Yield();
                if (run != tickRun) return;
                TickEffects(now);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning) { nextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Ops] Tick failed: " + e.Message); }
            }
            finally { ticking = false; }
        }

        private void Establish(FactionHQ hq)
        {
            var f = new FactionOps { Owner = hq, Key = manager.FactionKeyOf(hq) };
            f.Desk = new OpsDesk(new Ports(this, f));
            f.Desk.Happened += e => OnOp(f, e);
            factions.Add(hq, f);
            Plugin.Logger?.LogInfo("[Support.Ops] " + hq.name + ": OPERATIONS ready (" + CyberAnchorSpawner.DescribeLauncher() + ", " + CyberAnchorSpawner.DescribeFobSupply() + ").");
        }

        private void OnOp(FactionOps f, OpEvent e)
        {
            f.Ring.Add(new KeyValuePair<int, OpEvent>(++f.EventSeq, e));
            while (f.Ring.Count > OpsWire.MaxEvents) f.Ring.RemoveAt(0);
            Plugin.Logger?.LogInfo("[Support.Ops] " + f.Owner.name + " " + OpsWords.Event(e.Kind, e.Op) + ".");
        }

        internal OpResult Verb(Player player, in SpaceCommand command)
        {
            if (!GameAccess.IsServer() || player == null || player.HQ == null || !Enabled) return new OpResult(OpOutcome.Unavailable);
            if (PlayerIdentity.Of(player) == PlayerIdentity.None) return new OpResult(OpOutcome.Unavailable);
            if (!factions.ContainsKey(player.HQ)) return new OpResult(OpOutcome.Offline);
            return new OpResult(OpOutcome.Unavailable);
        }

        internal bool FillState(Player viewer, OpsStateData into)
        {
            into.Active = false; into.CyberOps = false; into.SofOps = false; into.BirdsLaunched = 0; into.SatCap = 0;
            into.AliveMask = into.DarkMask = into.LaunchingMask = into.EnemyLive = 0;
            into.IncomingBird = -1; into.IncomingLaunched = into.IncomingClear = false; into.IncomingDeadline = into.IncomingConjunctionAt = 0f;
            into.OutgoingTrackId = 0; into.OutgoingLaunched = false; into.OutgoingDeadline = 0f;
            Array.Clear(into.Slots, 0, into.Slots.Length);
            Array.Clear(into.Geo, 0, into.Geo.Length);
            Array.Clear(into.EnemyTrackIds, 0, into.EnemyTrackIds.Length);
            into.Rows.Clear(); into.Pings.Clear(); into.Events.Clear(); into.Flights.Clear(); into.Sites.Clear(); into.EnemySites.Clear(); into.Log.Clear();
            if (viewer == null || viewer.HQ == null || !Enabled || !factions.TryGetValue(viewer.HQ, out FactionOps f))
            {
                if (viewer != null && viewer.HQ != null) manager.CopyOverlordLog(viewer.HQ, into.Log);
                return false;
            }
            float now = SupportManager.MissionNow();
            into.Active = true;
            into.CyberOps = cyber != null && cyber.HasCyber(viewer.HQ);
            into.SofOps = sof != null && sof.HasSof(viewer.HQ);
            int viewerKey = f.Key;
            foreach (var pair in factions)
            {
                if (pair.Key == viewer.HQ) continue;
                foreach (OpPing p in pair.Value.Desk.Pings)
                {
                    if (into.Pings.Count >= OpsWire.MaxPings || now >= p.Until) continue;
                    if (p.Victim != viewerKey && !(p.Victim == 0 && p.Kind == OpKind.Fob)) continue;
                    into.Pings.Add(new OpsPingRow { Kind = p.Kind, Phase = p.Phase, Seq = p.Seq, Until = p.Until, Detail = (byte)p.Detail, Name = pair.Value.Name ??= FactionName(pair.Key) });
                }
            }
            for (int i = 0; i < f.Ring.Count && into.Events.Count < OpsWire.MaxEvents; i++)
            {
                OpEvent e = f.Ring[i].Value;
                into.Events.Add(new OpsEventRow { Seq = f.Ring[i].Key, Kind = e.Kind, Domain = e.Domain, Op = e.Op });
            }
            FillBirdsAndFlights(viewer.HQ, now, into);
            if (manager.Fronts != null) manager.Fronts.FillPasses(viewer.HQ, into.Slots);
            manager.CopyOverlordLog(viewer.HQ, into.Log);
            return true;
        }

        private static string FactionName(FactionHQ hq)
        {
            string name = hq != null && hq.faction != null ? hq.faction.factionName : "";
            return string.IsNullOrWhiteSpace(name) ? "ENEMY" : SpaceWire.Clean(name.Trim().ToUpperInvariant(), OpsWire.MaxName);
        }

        partial void FillBirdsAndFlights(FactionHQ viewer, float now, OpsStateData into);
    }
}
