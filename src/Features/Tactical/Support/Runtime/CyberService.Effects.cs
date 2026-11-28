using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        private const float RevealPulseSeconds = 20f;

        private sealed class RevealJob { public Unit Truck; public FactionHQ Enemy; public float Until, Next; }

        private readonly CyberRadarScaler scaler = new CyberRadarScaler();
        private readonly List<RevealJob> reveals = new List<RevealJob>(4);

        private readonly List<Unit> radarUnits = new List<Unit>();
        private float nextRadarScan;

        internal bool BlocksLive { get; private set; }

        partial void ResetEffects()
        {
            scaler.RestoreAll();
            reveals.Clear();
            radarUnits.Clear();
            nextRadarScan = 0f;
            BlocksLive = false;
        }

        partial void TickEffects(float now)
        {
            bool live = false;
            foreach (var pair in factions)
                if (pair.Value.Desk.Effects.AnyShareBlock(now) || pair.Value.Desk.Effects.AnyLaunchBlock(now)) { live = true; break; }
            BlocksLive = live;
            ApplyRadarEffects(now);
            RunReveals(now);
        }

        internal float BirdCooldownFactor(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.CooldownFactor(key, now), true);

        internal float BirdOpticalFactor(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.OpticalFactor(key, now), false);

        internal float TraceFactorOf(FactionHQ victim) => EffectFold(victim, (book, key, now) => book.TraceFactor(key, now), true);

        private float EffectFold(FactionHQ victim, Func<CyberEffectBook, int, float, float> read, bool max)
        {
            if (victim == null || factions.Count == 0) return 1f;
            int key = manager.FactionKeyOf(victim);
            float now = SupportManager.MissionNow(), f = 1f;
            foreach (var pair in factions)
            {
                if (pair.Value.Owner == victim) continue;
                float v = read(pair.Value.Desk.Effects, key, now);
                f = max ? Mathf.Max(f, v) : Mathf.Min(f, v);
            }
            return f;
        }

        internal bool LaunchBlocked(Unit shooter)
        {
            if (factions.Count == 0 || shooter == null || shooter is Aircraft || shooter is Missile || shooter.NetworkHQ == null) return false;
            float now = SupportManager.MissionNow();
            bool any = false;
            foreach (var pair in factions) if (pair.Value.Desk.Effects.AnyLaunchBlock(now)) { any = true; break; }
            if (!any) return false;
            bool sam = shooter.definition is VehicleDefinition d && (d.vehicleType == VehicleType.R_SAM || d.vehicleType == VehicleType.IR_SAM);
            GlobalPosition p = shooter.transform.position.ToGlobalPosition();
            int key = manager.FactionKeyOf(shooter.NetworkHQ);
            foreach (var pair in factions)
                if (pair.Value.Owner != shooter.NetworkHQ && pair.Value.Desk.Effects.LaunchBlocked(key, sam, (float)p.x, (float)p.z, now)) return true;
            return false;
        }

        internal bool ShareBlocked(Unit detectorUnit)
        {
            if (factions.Count == 0 || detectorUnit == null || detectorUnit is Aircraft || detectorUnit is Missile || detectorUnit.NetworkHQ == null) return false;
            float now = SupportManager.MissionNow();
            bool any = false;
            foreach (var pair in factions) if (pair.Value.Desk.Effects.AnyShareBlock(now)) { any = true; break; }
            if (!any) return false;
            GlobalPosition p = detectorUnit.transform.position.ToGlobalPosition();
            int key = manager.FactionKeyOf(detectorUnit.NetworkHQ);
            foreach (var pair in factions)
                if (pair.Value.Owner != detectorUnit.NetworkHQ && pair.Value.Desk.Effects.ShareBlocked(key, (float)p.x, (float)p.z, now)) return true;
            return false;
        }

        private void ApplyRadarEffects(float now)
        {
            bool any = false;
            foreach (var pair in factions) if (pair.Value.Desk.Effects.Count > 0) { any = true; break; }
            if (!any && !scaler.Active) return;
            List<Unit> all = UnitRegistry.allUnits;
            if (all == null || all.Count > MaximumScanUnits) { scaler.RestoreAll(); return; }

            if (radarUnits.Count == 0 || now >= nextRadarScan)
            {
                nextRadarScan = now + 5f;
                radarUnits.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    Unit unit = all[i];
                    if (unit != null && unit.NetworkHQ != null && !(unit is Aircraft) && !(unit is Missile) && unit.radar is Radar r && r != null) radarUnits.Add(unit);
                }
            }
            scaler.Begin();
            for (int i = 0; i < radarUnits.Count; i++)
            {
                Unit unit = radarUnits[i];
                if (unit == null || unit.disabled || unit.NetworkHQ == null || !(unit.radar is Radar radar) || radar == null) continue;
                int victim = manager.FactionKeyOf(unit.NetworkHQ);
                GlobalPosition p = unit.transform.position.ToGlobalPosition();
                float factor = 1f;
                foreach (var pair in factions)
                {
                    if (pair.Value.Owner == unit.NetworkHQ) continue;
                    factor = Mathf.Min(factor, pair.Value.Desk.Effects.RadarRangeFactor(victim, unit.persistentID.Id, (float)p.x, (float)p.z, now));
                }
                scaler.Apply(radar, factor);
            }
            scaler.End();
        }

        partial void RevealTraced(FactionCyber f, CyberEvent e)
        {
            if (e.Kind != CyberEventKind.Traced) return;
            foreach (AnchorSlot slot in f.Slots)
            {
                if (slot.Kind != AnchorKind.EwTruck || f.Anchors.RevealUntil(slot.Index) <= SupportManager.MissionNow() || slot.Unit == null) continue;
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs == null) continue;

                for (int r = reveals.Count - 1; r >= 0; r--) if (reveals[r].Truck == slot.Unit) reveals.RemoveAt(r);
                foreach (FactionHQ enemy in hqs)
                    if (enemy != null && enemy != f.Owner && reveals.Count < 16)
                        reveals.Add(new RevealJob { Truck = slot.Unit, Enemy = enemy, Until = f.Anchors.RevealUntil(slot.Index), Next = 0f });
            }
            Plugin.Logger?.LogInfo("[Support.Cyber] " + f.Owner.name + " intrusion " + e.Intrusion + " TRACED: the source truck is revealed for 120 s.");
        }

        private void RunReveals(float now)
        {
            for (int i = reveals.Count - 1; i >= 0; i--)
            {
                RevealJob job = reveals[i];
                if (now >= job.Until || job.Truck == null || job.Truck.disabled || job.Enemy == null) { reveals.RemoveAt(i); continue; }
                if (now < job.Next) continue;
                job.Next = now + RevealPulseSeconds;
                try { job.Enemy.RpcUpdateTrackingInfo(job.Truck.persistentID); }
                catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Cyber] Trace reveal refused: " + e.Message); }
            }
        }
    }
}
