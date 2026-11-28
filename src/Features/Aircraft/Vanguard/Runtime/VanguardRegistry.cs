using System.Collections.Generic;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class VanguardRegistry
    {
        private static readonly Dictionary<Missile, VanguardFlight> Flights = new Dictionary<Missile, VanguardFlight>();

        public static bool TryGet(Missile missile, out VanguardFlight flight) => Flights.TryGetValue(missile, out flight);

        public static bool IsAegisTargeting(Unit launcher, Missile threat)
        {
            if (launcher == null || threat == null) return false;
            foreach (VanguardFlight flight in Flights.Values)
                if (flight.Role == VanguardRole.Interceptor && flight.Launcher == launcher && flight.Target == threat &&
                    flight.Missile != null && !flight.Missile.disabled) return true;
            return false;
        }

        public static void Add(Missile missile, VanguardFlight flight)
        {
            Flights[missile] = flight;
            missile.onDisableUnit += OnDisabled;
        }

        public static int NextDroneSlot(Unit launcher)
        {
            var used = new HashSet<int>();
            foreach (VanguardFlight flight in Flights.Values)
                if (flight.Role == VanguardRole.Drone && flight.Launcher == launcher) used.Add(flight.Slot);
            return FormationSlot.FirstFree(used);
        }

        public static void CutTowed(Unit launcher)
        {
            if (launcher == null) return;
            var cut = new List<VanguardFlight>();
            foreach (VanguardFlight flight in Flights.Values)
                if (flight.Role == VanguardRole.Towed && flight.Launcher == launcher) cut.Add(flight);
            foreach (VanguardFlight flight in cut) flight.CutKite(KiteCut.Replaced);
        }

        public static void Clear() => Flights.Clear();

        private static void OnDisabled(Unit unit)
        {
            unit.onDisableUnit -= OnDisabled;
            if (unit is Missile missile) Flights.Remove(missile);
        }
    }

    internal static class DroneOrders
    {
        private struct Cue
        {
            public Unit Target;
            public int Seq;
        }

        private static readonly Dictionary<Unit, Cue> Cues = new Dictionary<Unit, Cue>();
        private static readonly List<Unit> Stale = new List<Unit>();
        private static int nextSeq;

        public static Unit StrikeTarget(Unit launcher) => StrikeTarget(launcher, out _);

        public static Unit StrikeTarget(Unit launcher, out int cue)
        {
            cue = 0;
            if (launcher == null) return null;
            if (Cues.TryGetValue(launcher, out Cue order))
            {
                if (Alive(launcher) && Alive(order.Target))
                {
                    cue = order.Seq;
                    return order.Target;
                }
                Cues.Remove(launcher);
            }

            if (!(launcher is Aircraft ai) || ai.disabled || ai.Player != null || ai.weaponManager == null) return null;
            List<Unit> picks = ai.weaponManager.GetTargetList();
            Unit pick = picks != null && picks.Count > 0 ? picks[0] : null;
            return Alive(pick) && pick.NetworkHQ != ai.NetworkHQ ? pick : null;
        }

        public static void Order(Unit launcher, Unit strikeTarget)
        {
            if (launcher == null) return;
            Stale.Clear();
            foreach (KeyValuePair<Unit, Cue> pair in Cues)
                if (!Alive(pair.Key) || !Alive(pair.Value.Target)) Stale.Add(pair.Key);
            foreach (Unit gone in Stale) Cues.Remove(gone);
            if (strikeTarget == null) Cues.Remove(launcher);
            else Cues[launcher] = new Cue { Target = strikeTarget, Seq = ++nextSeq };
        }

        public static void Clear()
        {
            Cues.Clear();
            Rammers.Clear();
            Claims.Clear();
        }

        private static bool Alive(Unit unit) => unit != null && !unit.disabled;

        private static readonly HashSet<Unit> Rammers = new HashSet<Unit>();

        private static readonly Dictionary<Missile, Unit> Claims = new Dictionary<Missile, Unit>();
        private static readonly List<Missile> StaleClaims = new List<Missile>();

        public static bool RamMode(Unit launcher) => launcher != null && Rammers.Contains(launcher);

        public static void SetRamMode(Unit launcher, bool on)
        {
            if (launcher == null) return;
            if (on) Rammers.Add(launcher); else Rammers.Remove(launcher);
        }

        public static bool Claimed(Unit target, Missile by, List<Missile> own = null)
        {
            if (target == null) return false;
            foreach (KeyValuePair<Missile, Unit> claim in Claims)
                if (claim.Key != by && claim.Value == target && Alive(claim.Key) && (own == null || !own.Contains(claim.Key))) return true;
            return false;
        }

        public static void Claim(Missile by, Unit target)
        {
            if (by == null) return;
            StaleClaims.Clear();
            foreach (Missile drone in Claims.Keys) if (!Alive(drone)) StaleClaims.Add(drone);
            foreach (Missile drone in StaleClaims) Claims.Remove(drone);
            if (target == null || by.disabled) Claims.Remove(by); else Claims[by] = target;
        }
    }
}
