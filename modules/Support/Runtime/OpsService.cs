using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Modules.Support.Domain.Ops;
using BoscaliSummer.Modules.Support.Domain.Space;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Modules.Support.Runtime
{
    /// <summary>
    /// Host-owned OPERATIONS (CYBER/SOF spec 3, core 7a): one <see cref="OpsDesk"/> per faction (its enemy pings), the effects of the three operations that the FrontService
    /// programmes start, the faction view and the retired-verb answer. Everything here is host-only; clients read the OPERATIONS state through the mirror. A 1 Hz host tick and
    /// scene reset like the other services. This file is the desks, the verb answer and the view; <c>OpsService.Effects</c> holds the effects.
    /// </summary>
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

        /// <summary>What the pure desk needs from the live game: the clock, the refund and the ping sequence.</summary>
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
        private float nextWarning;
        private int pingSeq;

        // Optional hooks: each is implemented by the effects file (the call is removed when it is not).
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
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            ResetForScene();
        }

        private bool Enabled => manager?.Settings != null && manager.Settings.Enabled.Value && manager.Settings.OpsEnabled.Value;

        // ---- Host tick -----------------------------------------------------------------------------

        private void Update()
        {
            if (!Enabled)
            {
                if (factions.Count > 0)
                {
                    // Switched off mid-mission: every unfinished operation is withdrawn and every member gets their pledge back.
                    foreach (var pair in factions) pair.Value.Desk.Withdraw();
                    ResetForScene();
                }
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();
            if (!tickGate.Due(now, 1f, 0.75f)) return;   // 1 Hz slot .75 (table in HighCommandManager)
            try { Tick(now); }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning) { nextWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Ops] Tick failed: " + e.Message); }
            }
        }

        private void Tick(float now)
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || factions.ContainsKey(hq) || factions.Count >= MaximumFactions) continue;
                if ((space != null && space.TryGetStateCoarse(hq, out _)) || (cyber != null && cyber.HasCyber(hq)) || (sof != null && sof.HasSof(hq))) Establish(hq);
            }
            foreach (var pair in factions) pair.Value.Desk.Tick();
            TickEffects(now);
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

        // ---- Verbs ---------------------------------------------------------------------------------

        /// <summary>
        /// The OPERATIONS verbs (FUND, PLAN, CANCEL) are retired: the ASAT, ZERO-DAY and FOB effects are started by the FrontService. The host answers every one with UNAVAILABLE,
        /// or OFFLINE when the player's faction has no OPERATIONS desk.
        /// </summary>
        internal OpResult Verb(Player player, in SpaceCommand command)
        {
            if (!GameAccess.IsServer() || player == null || player.HQ == null || !Enabled) return new OpResult(OpOutcome.Unavailable);
            if (PlayerIdentity.Of(player) == PlayerIdentity.None) return new OpResult(OpOutcome.Unavailable);
            if (!factions.ContainsKey(player.HQ)) return new OpResult(OpOutcome.Offline);
            return new OpResult(OpOutcome.Unavailable);
        }

        // ---- The faction view ----------------------------------------------------------------------

        /// <summary>
        /// Fills the viewer's OPERATIONS view. Own satellites for the viewer's faction only; another faction's operation appears only as a ping; an ASAT in flight is everyone's.
        /// The rows list stays empty (no operation bars since the verbs were retired). False when the faction has no OPERATIONS (<c>Active</c> stays false).
        /// </summary>
        internal bool FillState(Player viewer, OpsStateData into)
        {
            into.Active = false; into.CyberOps = false; into.SofOps = false; into.BirdsDown = 0; into.EnemyBirdsDown = 7; into.BirdsLaunched = 0;
            into.IncomingBird = -1; into.IncomingLaunched = into.IncomingClear = false; into.IncomingDeadline = into.IncomingConjunctionAt = 0f;
            into.OutgoingTrackId = 0; into.OutgoingLaunched = false; into.OutgoingDeadline = 0f;
            Array.Clear(into.BirdPercent, 0, into.BirdPercent.Length);
            Array.Clear(into.Geo, 0, into.Geo.Length);
            Array.Clear(into.EnemyTrackIds, 0, into.EnemyTrackIds.Length);
            Array.Clear(into.Collections, 0, into.Collections.Length);
            into.Rows.Clear(); into.Pings.Clear(); into.Events.Clear(); into.Flights.Clear(); into.Sites.Clear(); into.Log.Clear();
            if (viewer == null || viewer.HQ == null || !Enabled || !factions.TryGetValue(viewer.HQ, out FactionOps f))
            {
                if (viewer != null && viewer.HQ != null) manager.CopyOverlordLog(viewer.HQ, into.Log); // OVERLORD still talks to its own console when OPERATIONS is off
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
                    // A ping reaches only the faction it concerns: the victim (a FOB, which has none, reaches every other faction). A third party learns nothing.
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
            if (manager.Fronts != null) manager.Fronts.FillCollections(viewer.HQ, into.Collections);
            manager.CopyOverlordLog(viewer.HQ, into.Log); // OVERLORD's own actions and their reasons: this faction's console only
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
