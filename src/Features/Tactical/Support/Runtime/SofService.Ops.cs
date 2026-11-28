using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SofService
    {
        private const float FobSeconds = OpsRules.FobSeconds;

        private sealed partial class FactionSof
        {
            public float FobUntil;
            public int FobHeldId;
            public Unit FobSupply, FobFuel;
        }

        internal event Action<FactionHQ, SofEvent> Observed;

        partial void TickFob(FactionSof f, float now)
        {
            if (f.FobUntil <= 0f) return;
            bool held = false;
            foreach (HeldBuilding h in f.Desk.Held) if (h.Id == f.FobHeldId) { held = true; break; }
            if (now >= f.FobUntil || !held) EndFob(f, held ? "expired" : "the building was retaken or destroyed");
        }

        internal bool TryHeldTarget(FactionHQ owner, int heldId, out OpTarget target)
        {
            target = default;
            if (owner == null || !factions.TryGetValue(owner, out FactionSof f)) return false;
            foreach (HeldBuilding h in f.Desk.Held)
                if (h.Id == heldId) { target = new OpTarget(h.Id, h.X, h.Z, 0); return true; }
            return false;
        }

        internal bool HeldAlive(FactionHQ owner, int heldId) => TryHeldTarget(owner, heldId, out _);

        internal bool FobUp(FactionHQ owner) => owner != null && factions.TryGetValue(owner, out FactionSof f) && f.FobUntil > SupportManager.MissionNow();

        internal int HeldNear(FactionHQ owner, float x, float z, float within)
        {
            if (!TryDesk(owner, out SofDesk desk)) return 0;
            int best = 0;
            float bestD = within;
            foreach (HeldBuilding h in desk.Held)
            {
                float d = SofRules.Distance(x, z, h.X, h.Z);
                if (d <= bestD) { bestD = d; best = h.Id; }
            }
            return best;
        }

        internal FrontOutcome CheckFob(FactionHQ owner, bool hasPoint, float x, float z)
        {
            if (owner == null || !factions.ContainsKey(owner)) return FrontOutcome.Unavailable;
            if (FobUp(owner)) return FrontOutcome.FobMax;
            return (hasPoint ? HeldNear(owner, x, z, FrontRules.FobPickMetres) : FirstHeldId(owner)) != 0 ? FrontOutcome.None : FrontOutcome.NoHeldBuilding;
        }

        internal bool StartFob(FactionHQ owner, int heldId, out float until)
        {
            until = 0f;
            if (owner == null || !factions.TryGetValue(owner, out FactionSof f) || !TryHeldTarget(owner, heldId, out OpTarget spot)) return false;
            float now = SupportManager.MissionNow();
            until = Mathf.Max(f.FobUntil, now) + FobSeconds;
            if (f.FobUntil > now && f.FobHeldId != heldId) DiscardFobVehicles(f);
            f.FobUntil = until; f.FobHeldId = heldId;
            f.Desk.FobActive = true; f.Desk.FobX = spot.X; f.Desk.FobZ = spot.Z;
            f.Desk.ExtendHeld(heldId, until);
            if (SupportTargeting.TryMapPoint(new GlobalPosition(spot.X, 0f, spot.Z), out Vector3 ground))
            {
                GlobalPosition at = ground.ToGlobalPosition();
                f.FobSupply = EnsureFobVehicle(owner, f.FobSupply, at, false, 0);
                f.FobFuel = EnsureFobVehicle(owner, f.FobFuel, at, true, 1);
            }
            Plugin.Logger?.LogInfo("[Support.Sof] " + owner.name + " FOB up on held building " + heldId + " until " + (int)until + " s, rearm=" + (f.FobSupply != null ? "yes" : "no") + ", refuel=" + (f.FobFuel != null ? "yes" : "no") + ".");
            return true;
        }

        private Unit EnsureFobVehicle(FactionHQ owner, Unit current, GlobalPosition at, bool fuel, int ordinal)
        {
            if (current != null && !current.disabled) return current;
            if (!ReferenceEquals(current, null)) spawner.DiscardGroup(current);
            return spawner.TryCreateFobSupply(owner, ordinal, at, fuel, out Unit made) ? made : null;
        }

        private void DiscardFobVehicles(FactionSof f)
        {
            if (!ReferenceEquals(f.FobSupply, null)) spawner.DiscardGroup(f.FobSupply);
            if (!ReferenceEquals(f.FobFuel, null)) spawner.DiscardGroup(f.FobFuel);
            f.FobSupply = null; f.FobFuel = null;
        }

        private void EndFob(FactionSof f, string why)
        {
            f.FobUntil = 0f; f.FobHeldId = 0;
            f.Desk.FobActive = false;
            DiscardFobVehicles(f);
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " FOB ended: " + why + ".");
        }
    }
}
