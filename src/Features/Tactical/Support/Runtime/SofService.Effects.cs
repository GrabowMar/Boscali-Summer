using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SofService
    {
        private const int MaximumReveals = 8, MaximumPulse = 48, MaximumPulsesPerTick = 2;
        private const float PulseSeconds = 20f;

        private sealed class RevealJob { public float X, Z, Radius, Until, Next; }
        private sealed class LaseRef { public int Count; public bool Owned; }

        private readonly HashSet<uint> pulsed = new HashSet<uint>();
        private int passPulses, passRevealed, pulseCursor;

        private sealed partial class FactionSof
        {
            public readonly List<RevealJob> Reveals = new List<RevealJob>(MaximumReveals);
            public readonly Dictionary<int, Unit> Lased = new Dictionary<int, Unit>(4);

            public readonly Dictionary<Unit, LaseRef> LaseRefs = new Dictionary<Unit, LaseRef>(4);
            public float NextHeldPulse, TapUntil;

            public readonly List<KeyValuePair<int, SofEvent>> Ring = new List<KeyValuePair<int, SofEvent>>(3);
            public int EventSeq;
        }

        partial void ResetEffects()
        {
            foreach (var pair in factions)
            {
                FactionSof f = pair.Value;
                foreach (var held in new List<KeyValuePair<Unit, LaseRef>>(f.LaseRefs)) if (held.Value.Owned) Unlase(f, held.Key);
                f.Lased.Clear();
                f.LaseRefs.Clear();
                f.Reveals.Clear();
            }
        }

        partial void RecordEvent(FactionSof f, SofEvent e)
        {
            f.Ring.Add(new KeyValuePair<int, SofEvent>(++f.EventSeq, e));
            while (f.Ring.Count > SofWire.MaxEvents) f.Ring.RemoveAt(0);
        }

        partial void TickEffects(FactionSof f, float now)
        {
            pulsed.Clear(); passPulses = 0; passRevealed = 0;
            RunReveals(f, now);
            if (f.Desk.Held.Count > 0 && now >= f.NextHeldPulse && passPulses < MaximumPulsesPerTick)
            {
                f.NextHeldPulse = now + SofRules.HeldRevealPulseSeconds;
                foreach (HeldBuilding h in f.Desk.Held) Pulse(f, h.X, h.Z, SofRules.HeldObserveRadius, false);
            }
        }

        private void StartReveal(FactionSof f, float x, float z, float radius, float seconds)
        {
            if (f.Reveals.Count >= MaximumReveals) f.Reveals.RemoveAt(0);
            f.Reveals.Add(new RevealJob { X = x, Z = z, Radius = radius, Until = SupportManager.MissionNow() + seconds, Next = 0f });
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " RECON reveals " + Mathf.RoundToInt(radius) + " m for " + Mathf.RoundToInt(seconds) + " s.");
        }

        private void RunReveals(FactionSof f, float now)
        {
            for (int i = f.Reveals.Count - 1; i >= 0; i--)
            {
                RevealJob job = f.Reveals[i];
                if (now >= job.Until) { f.Reveals.RemoveAt(i); continue; }
                if (now < job.Next) continue;
                if (passPulses >= MaximumPulsesPerTick) break;
                job.Next = now + PulseSeconds;
                Pulse(f, job.X, job.Z, job.Radius, true);
            }
        }

        private void Pulse(FactionSof f, float x, float z, float radius, bool includeBuildings)
        {
            List<Unit> all = UnitRegistry.allUnits;
            if (all == null || all.Count == 0) return;
            float r2 = radius * radius;
            passPulses++;

            int n = all.Count, span = Math.Min(n, MaximumScanUnits), start = n > span ? pulseCursor % n : 0;
            if (n > span) pulseCursor = start + span;
            for (int k = 0; k < span && passRevealed < MaximumPulse; k++)
            {
                Unit unit = all[(start + k) % n];
                if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == f.Owner || unit is Aircraft || unit is Missile) continue;
                if (!(unit is GroundVehicle) && !(includeBuildings && unit is Building building && !(building.definition is BuildingDefinition def && def.buildingType == BuildingType.CIV))) continue;
                GlobalPosition p = unit.transform.position.ToGlobalPosition();
                float dx = (float)p.x - x, dz = (float)p.z - z;
                if (dx * dx + dz * dz > r2 || !pulsed.Add(unit.persistentID.Id)) continue;
                try { f.Owner.RpcUpdateTrackingInfo(unit.persistentID); passRevealed++; }
                catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Reveal refused: " + e.Message); return; }
            }
        }

        private bool Lase(FactionSof f, int slot, uint key, bool on)
        {
            try
            {
                if (on)
                {
                    if (!f.Obs.TryUnit(key, out Unit unit) || unit.disabled) return false;
                    if (f.Lased.TryGetValue(slot, out Unit previous)) { f.Lased.Remove(slot); ReleaseLase(f, previous); }
                    if (!f.LaseRefs.TryGetValue(unit, out LaseRef held))
                    {
                        held = new LaseRef { Owned = !f.Owner.IsTargetLased(unit) };
                        if (held.Owned) f.Owner.UpdateLasedState(unit, true);
                        f.LaseRefs[unit] = held;
                    }
                    held.Count++;
                    f.Lased[slot] = unit;
                    Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " " + SofRules.Callsign(slot) + " lases " + unit.UniqueName + ".");
                    return true;
                }
                if (f.Lased.TryGetValue(slot, out Unit mine)) { f.Lased.Remove(slot); ReleaseLase(f, mine); }
                manager.WithdrawSofPost(f.Owner, SupportActionId.SofLase, slot);
                return true;
            }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Lase failed: " + e.Message); return false; }
        }

        private static void ReleaseLase(FactionSof f, Unit unit)
        {
            if (!f.LaseRefs.TryGetValue(unit, out LaseRef held) || --held.Count > 0) return;
            f.LaseRefs.Remove(unit);
            if (held.Owned) Unlase(f, unit);
        }

        private static void Unlase(FactionSof f, Unit unit)
        {
            try
            {
                if (unit != null && !unit.disabled && f.Owner != null && f.Owner.IsTargetLased(unit)) f.Owner.UpdateLasedState(unit, false);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Sof] Unlase failed: " + e.Message); }
        }

        private bool Sabotage(FactionSof f, AnchorSub sub, uint key) =>
            f.Obs.TryUnit(key, out Unit target) && SabotageUnit(f, sub, target);

        private bool SabotageUnit(FactionSof f, AnchorSub sub, Unit unit)
        {
            if (unit == null || unit.disabled) return false;
            try
            {
                List<UnitPart> parts = unit.GetAllParts();
                if (parts == null || parts.Count == 0 || parts.Count > 256 || UplinkSpawner.CriticalPart == null) return false;
                int hit = 0;
                for (int i = 0; i < parts.Count && !unit.disabled; i++)
                {
                    UnitPart part = parts[i];
                    if (part == null || part.IsDetached() || !(bool)UplinkSpawner.CriticalPart.GetValue(part)) continue;
                    part.TakeDamage(0f, 0f, 0f, 0f, 100000f, default(PersistentID));
                    hit++;
                }

                if (hit == 0 && unit is GroundVehicle)
                    for (int i = 0; i < parts.Count && !unit.disabled; i++)
                    {
                        UnitPart part = parts[i];
                        if (part == null || part.IsDetached()) continue;
                        part.TakeDamage(0f, 0f, 0f, 0f, 100000f, default(PersistentID));
                        hit++;
                    }
                if (hit == 0) return false;
                Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " sabotaged " + sub + " " + unit.UniqueName + ".");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("[Support.Sof] Sabotage failed: " + e.Message);
                return false;
            }
        }

        private bool Tap(FactionSof f, uint key, float seconds)
        {
            float now = SupportManager.MissionNow();
            f.TapUntil = Mathf.Max(f.TapUntil, now + seconds);
            bool applied = cyber != null && cyber.AddTraceCut(f.Owner, unchecked((int)key & 0x7FFFFFFF), seconds);
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " NETWORK TAP for " + Mathf.RoundToInt(seconds) + " s" + (applied ? "." : " (no CYBER desk: nothing to cut)."));
            return true;
        }
    }
}
