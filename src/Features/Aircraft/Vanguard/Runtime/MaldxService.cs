using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class MaldxService : MonoBehaviour, ISceneService
    {
        private sealed class Bait
        {
            public Missile Missile;
            public Unit Launcher;
            public int Blinded, Drawn;
        }

        private struct Cloud
        {
            public GlobalPosition At;
            public float Until;
            public FactionHQ Hq;
            public Bait Source;
        }

        private static readonly List<Bait> Baits = new List<Bait>();
        private static readonly List<Cloud> Clouds = new List<Cloud>();
        private static readonly FieldInfo SemiActiveAim = AccessTools.Field(typeof(SARHSeeker), "targetTransform");
        private readonly HashSet<Missile> diverted = new HashSet<Missile>();
        private static readonly Dictionary<FactionHQ, MaldxLedger> Ledgers = new Dictionary<FactionHQ, MaldxLedger>();
        private readonly List<Radar> emitters = new List<Radar>();
        private readonly HashSet<Radar> unique = new HashSet<Radar>();
        private readonly List<uint> live = new List<uint>();
        private float nextScan, nextScreen;

        public void ResetForScene()
        {
            Presentation.MaldxChaff.Clear();
            Baits.Clear();
            Clouds.Clear();
            diverted.Clear();
            Ledgers.Clear();
            nextScan = nextScreen = 0f;
        }

        public static void Seed(Missile missile, GlobalPosition at)
        {
            Bait bait = Baits.Find(b => b.Missile == missile);
            if (bait == null || missile.NetworkHQ == null) return;
            Clouds.Add(new Cloud { At = at, Until = Time.timeSinceLevelLoad + MaldxRules.ChaffSeconds, Hq = missile.NetworkHQ, Source = bait });
        }

        private void Defend(float now)
        {
            Clouds.RemoveAll(c => c.Until <= now || c.Hq == null);
            diverted.RemoveWhere(threat => threat == null || threat.disabled);
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is not Missile threat || threat.disabled || threat.NetworkHQ == null ||
                    !SeductionRule.IsRadarSeeker(threat.GetSeekerType())) continue;
                if (!UnitRegistry.TryGetUnit(threat.targetID, out Unit target) || target is not Aircraft ||
                    target == null || target.disabled || target.NetworkHQ == null || target.NetworkHQ == threat.NetworkHQ) continue;
                if (!TrySpoof(threat, target)) Screen(threat, target);
            }
        }

        private bool TrySpoof(Missile threat, Unit target)
        {
            if (threat.seekerMode != Missile.SeekerMode.activeLock || threat.rb == null || diverted.Contains(threat)) return false;
            GlobalPosition from = threat.GlobalPosition();
            Vector3 toAircraft = target.GlobalPosition() - from;
            Vector3 forward = threat.transform.forward;
            Bait strongest = null;
            float nearest = float.PositiveInfinity;
            foreach (Bait bait in Baits)
            {
                Missile decoy = bait.Missile;
                if (decoy == null || decoy.disabled || decoy.rb == null || decoy.NetworkHQ != target.NetworkHQ ||
                    decoy.timeSinceSpawn < MaldxRules.SpoofDelay) continue;
                Vector3 toBait = decoy.GlobalPosition() - from;
                if (toBait.sqrMagnitude >= nearest) continue;
                float closing = Vector3.Dot(threat.rb.velocity - decoy.rb.velocity, toBait.normalized);
                if (!MaldxRules.SpoofOpportunity(toAircraft, toBait, forward, closing) ||
                    Physics.Linecast(threat.transform.position, decoy.transform.position, (int)PhysicsLayers.StaticsMask)) continue;
                strongest = bait;
                nearest = toBait.sqrMagnitude;
            }
            if (strongest == null || !TryCapture(threat, strongest.Missile)) return false;
            diverted.Add(threat);
            strongest.Drawn++;
            MaldxNet.Send(MaldxNet.Spoofed, strongest.Missile, strongest.Launcher, target.persistentID.Id, strongest.Drawn);
            return true;
        }

        private static void Screen(Missile threat, Unit target)
        {
            if (Clouds.Count == 0) return;
            GlobalPosition from = threat.GlobalPosition();
            Vector3 toTarget = target.GlobalPosition() - from;
            bool needsLiveBait = threat.GetComponent<ARHSeeker>() == null;
            int hit = Clouds.FindIndex(c => c.Hq == target.NetworkHQ && c.Hq != threat.NetworkHQ &&
                (!needsLiveBait || (c.Source.Missile != null && !c.Source.Missile.disabled)) && MaldxRules.Screens(c.At - from, toTarget));
            if (hit < 0) return;
            Bait bait = Clouds[hit].Source;
            if (!(needsLiveBait ? TryCapture(threat, bait.Missile) : SeekerCapture.Blind(threat, bait.Missile))) return;
            Clouds.RemoveAt(hit);
            bait.Blinded++;
            MaldxNet.Send(MaldxNet.Chaffed, bait.Missile, bait.Launcher, target.persistentID.Id, bait.Blinded);
        }

        private static bool TryCapture(Missile threat, Missile decoy)
        {
            if (threat.TryGetComponent(out SARHSeeker seeker))
            {
                if (SemiActiveAim?.FieldType != typeof(Transform)) return false;
                // The native semi-active seeker retains its own aim transform after a target-ID change.
                SemiActiveAim.SetValue(seeker, decoy.transform);
            }
            SeekerCapture.Retarget(threat, decoy);
            return true;
        }

        public static void Launched(Missile missile, Unit launcher)
        {
            if (missile == null || !missile.IsServer) return;
            var bait = new Bait { Missile = missile, Launcher = launcher };
            Baits.Add(bait);
            missile.onDisableUnit += _ => Down(bait);
            if (IsPlayer(launcher)) MaldxNet.Send(MaldxNet.Airborne, missile, launcher, 0u, 0);
        }

        private static void Down(Bait bait)
        {
            if (!Baits.Remove(bait)) return;
            if (IsPlayer(bait.Launcher)) MaldxNet.Send(MaldxNet.Down, bait.Missile, bait.Launcher, 0u, bait.Drawn);
        }

        private static bool IsPlayer(Unit unit) => unit is Aircraft a && a.Player != null;

        private void Update()
        {
            if (!GameAccess.IsServer()) return;
            float now = Time.timeSinceLevelLoad;
            if ((Baits.Count > 0 || Clouds.Count > 0 || diverted.Count > 0) && now >= nextScreen)
            {
                nextScreen = now + MaldxRules.ChaffInterval;
                Defend(now);
            }
            if (now < nextScan) return;
            nextScan = now + MaldxRules.ScanInterval;
            if (Baits.Count > 0) Scan(now);
            Refresh(now);
        }

        private void Scan(float now)
        {
            CollectEmitters();
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null) continue;
                MaldxLedger ledger = null;
                for (int i = 0; i < emitters.Count; i++)
                {
                    Unit site = emitters[i].GetAttachedUnit();
                    if (site.NetworkHQ == hq) continue;
                    Bait seen = SeenBy(emitters[i], site, hq);
                    if (seen == null) continue;
                    if (ledger == null && !Ledgers.TryGetValue(hq, out ledger)) Ledgers[hq] = ledger = new MaldxLedger();
                    if (!ledger.See(site.persistentID.Id, now, MaldxRules.ScanInterval)) continue;
                    Plugin.Logger?.LogInfo("[Vanguard] MALD-X exposed " + site.definition.unitName + " to " + (hq.faction != null ? hq.faction.factionName : null));
                    MaldxNet.Send(MaldxNet.Exposed, seen.Missile, seen.Launcher, site.persistentID.Id, ledger.Exposed(now));
                }
            }
        }

        private void CollectEmitters()
        {
            emitters.Clear();
            unique.Clear();
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                List<Radar> shared = GameAccess.GetHqRadars(hq);
                if (shared != null)
                    for (int i = 0; i < shared.Count; i++) AddEmitter(shared[i]);
            }
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
            {
                Unit unit = units[i];
                if (unit != null && !unit.disabled && !(unit is Aircraft) && !(unit is Missile)) AddEmitter(unit.radar as Radar);
            }
        }

        private void AddEmitter(Radar radar)
        {
            if (radar == null || !radar.activated || !radar.IsOperational() || radar.GetRadarRange() <= 0f) return;
            Unit site = radar.GetAttachedUnit();
            if (site == null || site.disabled || site is Aircraft || site is Missile || site.NetworkHQ == null) return;
            if (unique.Add(radar)) emitters.Add(radar);
        }

        private static Bait SeenBy(Radar radar, Unit site, FactionHQ hq)
        {
            if (radar.IsJammed()) return null;
            Transform scan = radar.GetScanPoint();
            if (scan == null) scan = site.transform;
            GlobalPosition from = scan.GlobalPosition();
            float range = radar.GetRadarRange();
            for (int i = 0; i < Baits.Count; i++)
            {
                Missile m = Baits[i].Missile;
                if (m == null || m.disabled || m.NetworkHQ != hq) continue;
                GlobalPosition at = m.GlobalPosition();
                Vector3 to = at - from;
                if (to.sqrMagnitude > range * range) continue;
                if (!MaldxRules.AboveHorizon(from.y, at.y, new Vector2(to.x, to.z).magnitude)) continue;
                if (Physics.Linecast(scan.position, m.transform.position, (int)PhysicsLayers.StaticsMask)) continue;
                return Baits[i];
            }
            return null;
        }

        private void Refresh(float now)
        {
            if (Ledgers.Count == 0) return;
            foreach (KeyValuePair<FactionHQ, MaldxLedger> pair in Ledgers)
            {
                if (pair.Key == null) continue;
                pair.Value.Live(now, live);
                for (int i = 0; i < live.Count; i++)
                {
                    if (!UnitRegistry.TryGetUnit(new PersistentID { Id = live[i] }, out Unit site) || site.disabled)
                    {
                        pair.Value.Forget(live[i]);
                        continue;
                    }
                    pair.Key.RpcUpdateTrackingInfo(site.persistentID);
                }
            }
        }
    }
}
