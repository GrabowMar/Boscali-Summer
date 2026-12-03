using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class DroneTactics
    {
        private static bool Available(DroneRoster.Entry entry, Aircraft aircraft) =>
            entry.Alive && !entry.Occupied && entry.Role == VanguardRole.Drone &&
            entry.Missile.owner == aircraft && entry.Missile.NetworkHQ == aircraft.NetworkHQ;

        public static bool HasDrones(Aircraft aircraft, bool airOnly = false)
        {
            if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
                if (Available(entry, aircraft) && (!airOnly || !RemoraBoard.IsManta(entry.Missile))) return true;
            return false;
        }

        private static bool Hostile(Unit contact, Aircraft aircraft) => contact != null && !contact.disabled &&
            contact.NetworkHQ != null && contact.NetworkHQ != aircraft.NetworkHQ;

        public static bool IsAirTarget(Unit contact, Aircraft aircraft) => contact is Aircraft fighter && Hostile(fighter, aircraft) &&
            fighter.radarAlt >= 5f && aircraft.NetworkHQ.TryGetKnownPosition(fighter, out GlobalPosition position) &&
            FastMath.InRange(position, aircraft.GlobalPosition(), RemoraArcher.LockerRange);

        public static Unit AirTarget(Aircraft aircraft)
        {
            List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
            if (selected != null)
                foreach (Unit contact in selected)
                    if (IsAirTarget(contact, aircraft)) return contact;

            Unit nearest = null;
            float range = RemoraArcher.LockerRange;
            GlobalPosition origin = aircraft.GlobalPosition();
            foreach (TrackingInfo track in aircraft.NetworkHQ.trackingDatabase.Values)
            {
                if (track == null || !track.TryGetUnit(out Unit contact) || !IsAirTarget(contact, aircraft)) continue;
                float distance = FastMath.Distance(origin, track.lastKnownPosition);
                if (distance > range) continue;
                nearest = contact;
                range = distance;
            }
            return nearest;
        }

        public static Unit GroundThreat(Aircraft aircraft)
        {
            Unit nearest = null;
            float range = MantaRules.ShooterRange;
            GlobalPosition origin = aircraft.GlobalPosition();

            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (!(unit is Missile shot) || shot.disabled || shot.targetID != aircraft.persistentID ||
                    !GroundTarget(shot.owner, aircraft)) continue;
                float distance = FastMath.Distance(origin, shot.owner.GlobalPosition());
                if (distance > range) continue;
                nearest = shot.owner;
                range = distance;
            }
            if (nearest != null) return nearest;

            foreach (TrackingInfo track in aircraft.NetworkHQ.trackingDatabase.Values)
            {
                if (track == null || !track.TryGetUnit(out Unit contact) || !GroundTarget(contact, aircraft) ||
                    (contact.weaponStations.Count == 0 && !(contact.radar is Radar))) continue;
                float distance = FastMath.Distance(origin, track.lastKnownPosition);
                if (distance > range || !contact.CheckIsTarget(aircraft)) continue;
                nearest = contact;
                range = distance;
            }
            return nearest;
        }

        private static bool GroundTarget(Unit unit, Aircraft aircraft) => Hostile(unit, aircraft) &&
            (unit is GroundVehicle || unit is Building);

        public static bool Issue(Aircraft aircraft, DroneTacticalOrder order, Unit target)
        {
            if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;
            if (order == DroneTacticalOrder.TargetedAssault && !IsAirTarget(target, aircraft)) return false;
            if (order == DroneTacticalOrder.GroundStrike)
            {
                target = GroundThreat(aircraft);
                if (target == null) return false;
            }

            bool single = order == DroneTacticalOrder.TargetedAssault || order == DroneTacticalOrder.GroundStrike;
            Missile selected = single ? SelectDrone(aircraft, target, order == DroneTacticalOrder.GroundStrike) : null;
            if (single ? selected == null : !HasDrones(aircraft, airOnly: order == DroneTacticalOrder.DispersedAssault)) return false;

            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            {
                if (!Available(entry, aircraft)) continue;
                Missile drone = entry.Missile;
                bool covers = single ? drone != selected : order == DroneTacticalOrder.DispersedAssault && RemoraBoard.IsManta(drone);
                DroneOrders.AssignTactical(drone, covers ? DroneTacticalOrder.Cover : order, covers ? null : target);
            }
            return true;
        }

        private static Missile SelectDrone(Aircraft aircraft, Unit target, bool ground)
        {
            Missile best = null;
            float bestRange = float.PositiveInfinity;
            int bestPriority = -1;
            GlobalPosition position = target.GlobalPosition();
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            {
                if (!Available(entry, aircraft)) continue;
                Missile drone = entry.Missile;
                bool manta = RemoraBoard.IsManta(drone);
                if ((!ground && manta) || !VanguardRegistry.TryGet(drone, out VanguardFlight flight)) continue;
                int priority = ground ? (manta ? 1 : 0) : (flight.HasAirWeapons ? 1 : 0);
                float range = FastMath.Distance(drone.GlobalPosition(), position);
                if (priority < bestPriority || (priority == bestPriority && range >= bestRange)) continue;
                best = drone;
                bestRange = range;
                bestPriority = priority;
            }
            return best;
        }
    }
}
