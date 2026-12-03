using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class OpsService
    {
        private sealed class Flight
        {
            public int Id;
            public OpsFlightKind Kind;
            public FactionOps Attacker;
            public AsatTarget Target;
            public float X, Z, ConjunctionAt, PlumeEndsAt;
            public Missile Rocket;
            public int Pad = -1, Bay = -1;
            public float AscentEndsAt;
            public bool Evaded;
        }

        // The slot is resolved each tick from the instance, so a re-home keeps the lock.
        private readonly struct AsatTarget
        {
            public readonly FactionHQ Owner;
            public readonly int Instance, TrackId;
            public readonly SpaceState Origin;

            public AsatTarget(FactionHQ owner, int instance, int trackId, SpaceState origin)
            { Owner = owner; Instance = instance; TrackId = trackId; Origin = origin; }
        }

        private sealed partial class FactionOps
        {
            public Missile PendingRocket;
            public int PendingPad = -1, PendingBay = -1, PendingPadChoice;
            public GlobalPosition PendingOrigin;
            public bool WaitingForBay;
            public AsatTarget PendingTarget;
            public float LaunchAt, AscentEndsAt, ConjunctionAt, NextReveal;
            public int AsatsUsed;
            public readonly int[] TrackIds = new int[SpaceProgression.SlotCount];
            public readonly int[] TrackInstances = new int[SpaceProgression.SlotCount];
            public readonly int[] PadFlightIds = new int[SpaceProgression.SlotCount];
            public readonly float[] PadFlightEnds = new float[SpaceProgression.SlotCount];
            public SpaceState TrackedState;
        }

        private readonly List<Flight> flights = new List<Flight>(OpsWire.MaxFlights);
        private int flightSerial, trackSerial;

        partial void ResetEffects()
        {
            foreach (var pair in factions)
            {
                DiscardPendingAsat(pair.Value, turnaround: false);
                pair.Value.AsatsUsed = 0;
                System.Array.Clear(pair.Value.PadFlightIds, 0, pair.Value.PadFlightIds.Length);
                System.Array.Clear(pair.Value.PadFlightEnds, 0, pair.Value.PadFlightEnds.Length);
            }
            for (int i = 0; i < flights.Count; i++)
                if (flights[i].Rocket != null) OrbitalLaunchRocket.Remove(flights[i].Rocket);
            flights.Clear();
            flightSerial = trackSerial = 0;
        }

        partial void TickEffects(float now)
        {
            TickFlights(now);
            TickLaunchers(now);
            TickPadAscents(now);

            foreach (var pair in factions)
            {
                OpSlot s = pair.Value.Desk.Slot(OpDomain.Sof);
                if (s.Kind == OpKind.Fob && s.State == OpState.Done && s.EffectEnds > now && sof != null && !sof.FobUp(pair.Key)) pair.Value.Desk.EndEffect(OpDomain.Sof);
            }
        }

        internal bool RunProgramme(FactionHQ owner, ProgrammeId id, int heldId = 0)
        {
            if (!Enabled || owner == null || !factions.TryGetValue(owner, out FactionOps f)) return false;
            switch (id)
            {
                case ProgrammeId.ZeroDay:
                    return cyber != null && cyber.TryBestSamNode(owner, out int node) && cyber.TryNodeTarget(owner, node, out OpTarget sam) && FireZeroDay(f, sam);
                case ProgrammeId.Fob:
                    return sof != null && ((heldId != 0 && sof.TryHeldTarget(owner, heldId, out OpTarget spot)) || sof.TryHeldTarget(owner, sof.FirstHeldId(owner), out spot)) && FireFob(f, spot);
                case ProgrammeId.Asat: return RunAsatProgramme(owner, 0) == FrontOutcome.None;
                default:
                    return false;
            }
        }

        private bool FireFob(FactionOps f, in OpTarget target)
        {
            if (sof == null || !sof.StartFob(f.Owner, target.Id, out float until))
            {
                Plugin.Logger?.LogWarning("[Support.Ops] " + f.Owner.name + " FOB could not start: the held building " + target.Id + " is gone; every member is refunded.");
                f.Desk.Fail(OpDomain.Sof);
                return false;
            }
            f.Desk.SetEffectEnd(OpDomain.Sof, until);
            f.Desk.AddPing(OpKind.Fob, OpPingPhase.Execute, 30f);
            RodGuard.Warn(f.Owner, "ENEMY FORWARD BASE LIVE — THEIR SOF TEAMS NOW RAISE IN THE FIELD");
            return true;
        }

        private void DiscardPendingAsat(FactionOps f, bool turnaround)
        {
            if (f.PendingRocket != null) OrbitalLaunchRocket.Remove(f.PendingRocket);
            if (f.PendingPad >= 0 && f.PendingBay >= 0 && space != null)
                space.FinishAsatBay(f.Owner, f.PendingPad, f.PendingBay, SupportManager.MissionNow(), turnaround);
            f.PendingRocket = null;
            f.PendingPad = -1;
            f.PendingBay = -1;
            f.WaitingForBay = false;
            f.PendingOrigin = default;
        }

        private void RefundAsat(FactionOps f, float share, string why)
        {
            if (manager.Fronts != null && manager.Settings != null)
                manager.Fronts.RefundSpace(f.Owner, FrontRules.Cost(ProgrammeId.Asat, manager.Settings.ProgrammeCostScale.Value) * share, why);
        }

        // A target that died before conjunction is refunded in full and not counted against the mission cap.
        private void ForgiveAsat(FactionOps f, string why)
        {
            f.AsatsUsed = Mathf.Max(0, f.AsatsUsed - 1);
            RefundAsat(f, 1f, why);
        }

        private static string SatName(SpaceState state, int slot)
        {
            if (state == null || slot < 0) return "SATELLITE";
            FleetSat s = state.Fleet.Sat(slot);
            return SpaceProgression.SatName(s.Kind, s.Serial);
        }

        private FactionOps TrackedEnemy(FactionHQ owner, out SpaceState enemyState, bool needBirds = true)
        {
            enemyState = null;
            if (space == null) return null;
            FactionOps best = null;
            float share = -1f;
            foreach (FactionOps side in factions.Values)
            {
                if (side.Owner == null || side.Owner == owner || !space.TryGetStateCoarse(side.Owner, out SpaceState state) || (needBirds && state.AliveMask == 0)) continue;
                float rank = manager.ObjectiveShare(side.Owner);
                if (!float.IsFinite(rank)) rank = 0f;
                if (rank <= share) continue;
                best = side;
                enemyState = state;
                share = rank;
            }
            return best;
        }

        private int TrackId(FactionOps side, SpaceState state, int slot)
        {
            if (!ReferenceEquals(side.TrackedState, state))
            {
                side.TrackedState = state;
                System.Array.Clear(side.TrackInstances, 0, side.TrackInstances.Length);
            }
            int instance = (state.AliveMask >> slot & 1) != 0 ? state.SlotInstance(slot) : 0;
            if (instance == 0) return 0;
            if (side.TrackInstances[slot] != instance)
            {
                int id = 0;
                // A re-homed satellite changes slot but keeps its instance, so it keeps its track id.
                for (int j = 0; j < side.TrackInstances.Length; j++)
                    if (side.TrackInstances[j] == instance) { id = side.TrackIds[j]; side.TrackInstances[j] = 0; }
                side.TrackInstances[slot] = instance;
                side.TrackIds[slot] = id != 0 ? id : ++trackSerial;
            }
            return side.TrackIds[slot];
        }

        /// <summary>The requested track, or with none requested: dark targets first, then the lowest fuel, then sensors before the kinetic.</summary>
        internal bool TryResolveAsatQueueTrack(FactionHQ owner, int requestedTrackId, out int targetTrack)
        {
            targetTrack = 0;
            if (!Enabled || owner == null || !factions.ContainsKey(owner)) return false;
            FactionOps enemy = TrackedEnemy(owner, out SpaceState state);
            if (enemy == null) return false;
            int dark = state.DarkMask(SupportManager.MissionNow());
            int best = -1;
            for (int slot = 0; slot < SpaceProgression.SlotCount; slot++)
            {
                int id = TrackId(enemy, state, slot);
                if (id == 0) continue;
                if (requestedTrackId != 0)
                {
                    if (id != requestedTrackId) continue;
                    targetTrack = id;
                    return true;
                }
                if (best < 0 || AsatBefore(dark, state, slot, best)) best = slot;
            }
            if (best < 0) return false;
            targetTrack = enemy.TrackIds[best];
            return true;
        }

        private static bool AsatBefore(int dark, SpaceState state, int a, int b)
        {
            bool darkA = (dark >> a & 1) != 0, darkB = (dark >> b & 1) != 0;
            if (darkA != darkB) return darkA;
            float fuelA = state.SlotGeo(a).Fuel, fuelB = state.SlotGeo(b).Fuel;
            if (fuelA != fuelB) return fuelA < fuelB;
            return SpaceProgression.Sensor(state.Fleet.Sat(a).Kind) && !SpaceProgression.Sensor(state.Fleet.Sat(b).Kind);
        }

        internal FrontOutcome CheckAsatQueue(FactionHQ owner, int requestedTrack, out int targetTrack, int padChoice = 0)
        {
            targetTrack = 0;
            if (!Enabled) return FrontOutcome.OpsDisabled;
            if (space == null || owner == null || !space.TryGetFleet(owner, out SpaceFleet fleet) || fleet.LivePads == 0) return FrontOutcome.NoPad;
            if (padChoice > 0 && !fleet.Live(padChoice - 1)) return FrontOutcome.NoPad;
            if (!factions.TryGetValue(owner, out FactionOps side) || AsatBusy(side)) return FrontOutcome.Unavailable;
            return TryResolveAsatQueueTrack(owner, requestedTrack, out targetTrack) ? FrontOutcome.None : FrontOutcome.NoEnemyTrack;
        }

        private bool AsatBusy(FactionOps side) =>
            side.PendingTarget.Instance > 0 || side.AsatsUsed >= AsatRules.MissionCap || flights.Exists(flight => flight.Attacker == side);

        /// <summary>True from launcher spawn to conjunction while an enemy ASAT is aimed at the satellite in this slot (deorbit lock).</summary>
        internal bool AsatThreatens(FactionHQ owner, int slot)
        {
            if (owner == null || space == null || (uint)slot >= SpaceProgression.SlotCount || !space.TryGetStateCoarse(owner, out SpaceState state)) return false;
            int instance = state.SlotInstance(slot);
            if (instance == 0) return false;
            float now = SupportManager.MissionNow();
            foreach (FactionOps side in factions.Values)
                if (side.PendingTarget.Instance == instance && side.PendingTarget.Owner == owner) return true;
            foreach (Flight flight in flights)
                if (flight.Target.Instance == instance && flight.Target.Owner == owner && now < flight.ConjunctionAt) return true;
            return false;
        }

        private bool TryFindTrack(int id, out AsatTarget target)
        {
            target = default;
            if (id <= 0 || space == null) return false;
            foreach (FactionOps side in factions.Values)
            {
                if (!space.TryGetStateCoarse(side.Owner, out SpaceState state) || !ReferenceEquals(side.TrackedState, state)) continue;
                for (int i = 0; i < side.TrackIds.Length; i++)
                {
                    int instance = side.TrackInstances[i];
                    if (side.TrackIds[i] != id || instance == 0 || state.SlotOfInstance(instance) < 0) continue;
                    target = new AsatTarget(side.Owner, instance, id, state);
                    return true;
                }
            }
            return false;
        }

        private bool TrackLive(in AsatTarget target, out SpaceState state, out int slot)
        {
            state = null;
            slot = -1;
            if (target.Instance <= 0 || space == null || !space.TryGetStateCoarse(target.Owner, out state) ||
                !AsatRules.SameSatellite(target.Origin, state, target.Instance)) return false;
            slot = state.SlotOfInstance(target.Instance);
            return true;
        }

        internal FrontResult Rephase(FactionHQ owner, int[] ids, float now)
        {
            if (!Enabled || space == null) return new FrontResult(FrontOutcome.Unavailable);
            if (ids == null || ids.Length != 2 || (uint)ids[0] >= SpaceProgression.SlotCount || ids[1] < 0 || ids[1] > 1)
                return new FrontResult(FrontOutcome.BadAmount);
            if (!space.TryGetStateCoarse(owner, out SpaceState state)) return new FrontResult(FrontOutcome.BirdLost);
            GeoBird before = state.SlotGeo(ids[0]);
            switch (space.TryRephase(owner, ids[0], AsatRules.RetimeShift(ids[1] == 1), now, out GeoBird after, holdStation: true))
            {
                case GeoSpace.Refusal.None:
                    return new FrontResult(FrontOutcome.Rephased, Mathf.CeilToInt(after.Eta(now)), Mathf.RoundToInt(before.DeltaV - after.DeltaV));
                case GeoSpace.Refusal.Moving: return new FrontResult(FrontOutcome.Burning);
                case GeoSpace.Refusal.NoFuel: return new FrontResult(FrontOutcome.NoDeltaV);
                case GeoSpace.Refusal.NoMove: return new FrontResult(FrontOutcome.NoMove);
                case GeoSpace.Refusal.Dark: return new FrontResult(FrontOutcome.SatDark);
                default: return new FrontResult(FrontOutcome.BirdLost);
            }
        }

        private bool FlightSlotAvailable()
        {
            int reserved = flights.Count;
            foreach (FactionOps faction in factions.Values) if (faction.PendingTarget.Instance > 0) reserved++;
            return reserved < OpsWire.MaxFlights;
        }

        internal FrontOutcome LaunchFromAircraft(FactionHQ owner, int trackId, GlobalPosition at, float now)
        {
            if (trackId <= 0) return FrontOutcome.NoEnemyTrack;
            FrontOutcome refusal = CheckAsatQueue(owner, trackId, out int visibleTrack);
            if (refusal != FrontOutcome.None) return refusal;
            if (!FlightSlotAvailable()) return FrontOutcome.Unavailable;
            if (!TryFindTrack(visibleTrack, out AsatTarget target) || target.Owner == owner ||
                !TrackLive(target, out SpaceState state, out int slot)) return FrontOutcome.NoEnemyTrack;
            if (!AsatRules.TryForecast(state.SlotGeo(slot), now, out float conjunctionAt)) return FrontOutcome.NoPass;
            FactionOps side = factions[owner];
            side.AsatsUsed++;
            StartFlight(side, target, at, now, conjunctionAt, SatName(state, slot));
            return FrontOutcome.Ok;
        }

        internal FrontOutcome RunAsatProgramme(FactionHQ owner, int trackId, int padChoice = 0)
        {
            if (!Enabled || owner == null || !factions.TryGetValue(owner, out FactionOps side) || AsatBusy(side) || !FlightSlotAvailable()) return FrontOutcome.Unavailable;
            if (trackId == 0 && !TryResolveAsatQueueTrack(owner, 0, out trackId)) return FrontOutcome.NoEnemyTrack;
            if (!TryFindTrack(trackId, out AsatTarget target) || target.Owner == owner) return FrontOutcome.NoEnemyTrack;
            int slot = target.Origin.SlotOfInstance(target.Instance);
            string name = SatName(target.Origin, slot);
            float now = SupportManager.MissionNow();
            if (space == null || !space.TryGetFleet(owner, out SpaceFleet fleet) || fleet.LivePads == 0 ||
                (padChoice > 0 && !fleet.Live(padChoice - 1))) return FrontOutcome.NoPad;

            side.AsatsUsed++;
            side.PendingTarget = target;
            side.PendingPadChoice = Mathf.Clamp(padChoice, 0, SpaceProgression.MaxPads);
            side.WaitingForBay = true;
            if (!TryStageAsatOnPad(side, slot, name, now, out FrontOutcome stageOutcome))
            {
                if (stageOutcome == FrontOutcome.PadBusy)
                {
                    RodGuard.Tell(owner, "ASAT QUEUED ON " + (padChoice > 0 ? SpaceProgression.PadName(padChoice - 1) : "PAD") + " — WAITING FOR LAUNCH BAY");
                    return FrontOutcome.None;
                }
                side.AsatsUsed = Mathf.Max(0, side.AsatsUsed - 1);
                side.PendingTarget = default;
                side.WaitingForBay = false;
                return stageOutcome;
            }
            return FrontOutcome.None;
        }

        private bool TryStageAsatOnPad(FactionOps side, int targetSlot, string targetName, float now, out FrontOutcome outcome)
        {
            outcome = space.TryStartAsatBay(side.Owner, side.PendingPadChoice, now, out int pad, out int bay,
                out float liftOffAt, out float ascentEndAt, out GlobalPosition origin, out Missile rocket);
            if (outcome != FrontOutcome.None) return false;
            if (!AsatRules.TryForecast(side.PendingTarget.Origin.SlotGeo(targetSlot), liftOffAt, out float conjunctionAt))
            {
                if (rocket != null) OrbitalLaunchRocket.Remove(rocket);
                space.FinishAsatBay(side.Owner, pad, bay, now, turnaround: false);
                outcome = FrontOutcome.NoPass;
                return false;
            }
            int countdown = Mathf.Max(1, Mathf.RoundToInt(liftOffAt - now));
            side.WaitingForBay = false;
            side.PendingPad = pad;
            side.PendingBay = bay;
            side.PendingOrigin = origin;
            side.PendingRocket = rocket;
            side.LaunchAt = liftOffAt;
            side.AscentEndsAt = ascentEndAt;
            side.ConjunctionAt = conjunctionAt;
            side.NextReveal = now;
            side.Desk.AddPing(OpKind.Asat, OpPingPhase.Execute, countdown + 5f, 0, manager.FactionKeyOf(side.PendingTarget.Owner));
            RodGuard.Tell(side.Owner, "ASAT STAGED ON " + SpaceProgression.PadName(pad) + " BAY " + (bay + 1) + " — " + targetName + " · T-" + countdown + " S");
            RodGuard.Tell(side.PendingTarget.Owner, "ENEMY ASAT ON " + SpaceProgression.PadName(pad) + " — KILL PAD OR INTERCEPT IN BOOST (T-" + countdown + " S) FOR " + targetName);
            return true;
        }

        private void TickLaunchers(float now)
        {
            foreach (FactionOps f in factions.Values)
            {
                AsatTarget target = f.PendingTarget;
                if (target.Instance == 0) continue;
                bool live = TrackLive(target, out SpaceState state, out int slot);
                if (f.WaitingForBay)
                {
                    if (!live || space == null || !space.TryGetFleet(f.Owner, out SpaceFleet fleet) || fleet.LivePads == 0 ||
                        (f.PendingPadChoice > 0 && !fleet.Live(f.PendingPadChoice - 1)))
                    {
                        f.PendingTarget = default;
                        f.WaitingForBay = false;
                        if (live) RefundAsat(f, AsatRules.LauncherLostRefund, "ASAT pad lost while waiting for bay");
                        else ForgiveAsat(f, "ASAT target gone while waiting for bay");
                        continue;
                    }
                    if (!TryStageAsatOnPad(f, slot, SatName(state, slot), now, out FrontOutcome o) && o != FrontOutcome.PadBusy)
                    {
                        f.PendingTarget = default;
                        f.WaitingForBay = false;
                        ForgiveAsat(f, "ASAT pass window closed");
                    }
                    continue;
                }

                bool bayUp = space != null && f.PendingPad >= 0 && space.AsatBayOperable(f.Owner, f.PendingPad, f.PendingBay, now) &&
                    !OrbitalLaunchRocket.Lost(f.PendingRocket);
                if (!bayUp || !live)
                {
                    f.PendingTarget = default;
                    f.Desk.RemovePing(OpKind.Asat, OpPingPhase.Execute);
                    DiscardPendingAsat(f, turnaround: false);
                    string reason = live ? "ASAT SCRUBBED ON THE PAD" : "TARGET TRACK LOST";
                    if (live) RefundAsat(f, AsatRules.LauncherLostRefund, "ASAT destroyed or pad lost");
                    else ForgiveAsat(f, "ASAT target gone before launch");
                    RodGuard.Tell(f.Owner, reason + " — STRIKE ABORTED");
                    RodGuard.Tell(target.Owner, reason + " — STRIKE ABORTED");
                    continue;
                }
                if (now >= f.LaunchAt)
                {
                    Missile rocket = f.PendingRocket;
                    int pad = f.PendingPad, bay = f.PendingBay;
                    float ascentEnd = f.AscentEndsAt;
                    GlobalPosition at = f.PendingOrigin;
                    f.PendingRocket = null; f.PendingPad = -1; f.PendingBay = -1; f.PendingTarget = default;
                    f.Desk.RemovePing(OpKind.Asat, OpPingPhase.Execute);
                    if (now >= f.ConjunctionAt || !AsatRules.OpportunityRemains(state.SlotGeo(slot), f.ConjunctionAt))
                    {
                        RodGuard.Tell(f.Owner, "ASAT ABORTED — COMMITTED PASS NO LONGER LINES UP");
                        RodGuard.Tell(target.Owner, "CONJUNCTION BROKEN — ENEMY LAUNCH ABORTED");
                        if (rocket != null) OrbitalLaunchRocket.Remove(rocket);
                        if (space != null) space.FinishAsatBay(f.Owner, pad, bay, now, turnaround: false);
                    }
                    else if (!FireAsat(f, target, at, rocket, pad, bay, ascentEnd, now, f.ConjunctionAt))
                    {
                        RodGuard.Tell(f.Owner, "ASAT LAUNCH ABORTED");
                        RefundAsat(f, AsatRules.LauncherLostRefund, "ASAT launch aborted");
                        if (rocket != null) OrbitalLaunchRocket.Remove(rocket);
                        if (space != null) space.FinishAsatBay(f.Owner, pad, bay, now, turnaround: false);
                    }
                    continue;
                }
                if (now < f.NextReveal) continue;
                f.NextReveal = now + 5f;
                try { if (f.PendingRocket != null) target.Owner.RpcUpdateTrackingInfo(f.PendingRocket.persistentID); }
                catch (System.Exception e) { Plugin.Logger?.LogDebug("[Support.Ops] ASAT reveal refused: " + e.Message); }
            }
        }

        private bool FireAsat(FactionOps f, in AsatTarget target, GlobalPosition at, Missile rocket, int pad, int bay, float ascentEnd, float now, float conjunctionAt)
        {
            if (flights.Count >= OpsWire.MaxFlights || OrbitalLaunchRocket.Lost(rocket) || !TrackLive(target, out SpaceState state, out int slot)) return false;
            StartFlight(f, target, at, now, conjunctionAt, SatName(state, slot), rocket, pad, bay, ascentEnd);
            return true;
        }

        private void StartFlight(FactionOps f, in AsatTarget target, GlobalPosition at, float now, float conjunctionAt, string targetName,
            Missile rocket = null, int pad = -1, int bay = -1, float ascentEnd = 0f)
        {
            flights.Add(new Flight { Id = ++flightSerial, Kind = OpsFlightKind.GroundAsat, Attacker = f, Target = target, X = (float)at.x, Z = (float)at.z,
                ConjunctionAt = conjunctionAt, PlumeEndsAt = now + AsatRules.PlumeSeconds, Rocket = rocket, Pad = pad, Bay = bay, AscentEndsAt = ascentEnd });
            RodGuard.Tell(f.Owner, "ASAT AWAY — CONJUNCTION FORECAST T-" + Mathf.CeilToInt(AsatRules.ForecastBand(conjunctionAt) - now) + " S");
            RodGuard.Tell(target.Owner, "ASAT LAUNCH DETECTED — " + targetName + " CONJUNCTION T-" + Mathf.CeilToInt(conjunctionAt - now) + " S · DODGE");
            f.Desk.SetEffectEnd(OpDomain.Cyber, conjunctionAt);
            f.Desk.AddPing(OpKind.Asat, OpPingPhase.Launch, conjunctionAt - now + 5f, 0, manager.FactionKeyOf(target.Owner));
        }

        internal bool RegisterAirAsat(FactionHQ shooterHq, Vector3 worldPos, int requestedSlot = -1)
        {
            if (!Enabled || shooterHq == null || space == null || !factions.TryGetValue(shooterHq, out FactionOps side)) return false;
            if (flights.Count >= OpsWire.MaxFlights) return false;
            FactionOps enemy = TrackedEnemy(shooterHq, out SpaceState enemyState);
            if (enemy == null || enemyState == null) return false;

            float now = SupportManager.MissionNow();
            Vector2 span = TheaterFrame.Resolve();
            int chosenSlot = -1;
            float bestDist = float.MaxValue;
            float maxDist = AsatAirEnvelope.MaxRangeM * 1.15f;

            for (int slot = 0; slot < SpaceProgression.SlotCount; slot++)
            {
                if (!enemyState.Linked(slot, now)) continue;
                int id = TrackId(enemy, enemyState, slot);
                if (id == 0) continue;
                GeoBird g = enemyState.SlotGeo(slot);
                g.Project(now, out float su, out float sv);
                float dx = (su - 0.5f) * span.x - worldPos.x;
                float dz = (0.5f - sv) * span.y - worldPos.z;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (requestedSlot == slot && dist <= maxDist * 1.25f) { chosenSlot = slot; break; }
                if (dist <= maxDist && dist < bestDist) { chosenSlot = slot; bestDist = dist; }
            }
            if (chosenSlot < 0) return false;

            int targetTrackId = TrackId(enemy, enemyState, chosenSlot);
            int targetInstance = enemyState.SlotInstance(chosenSlot);
            if (targetTrackId == 0 || targetInstance == 0) return false;

            float flightSec = AsatAirEnvelope.AirAsatFlightSeconds;
            float conjunctionAt = now + flightSec;
            var target = new AsatTarget(enemy.Owner, targetInstance, targetTrackId, enemyState);
            flights.Add(new Flight
            {
                Id = ++flightSerial,
                Kind = OpsFlightKind.AirAsat,
                Attacker = side,
                Target = target,
                X = worldPos.x,
                Z = worldPos.z,
                ConjunctionAt = conjunctionAt,
                PlumeEndsAt = conjunctionAt
            });
            string satName = SatName(enemyState, chosenSlot);
            RodGuard.Tell(shooterHq, "ASAT-79 APOGEE AWAY — INTERCEPTING " + satName + " · T-" + Mathf.CeilToInt(flightSec) + " S");
            RodGuard.Tell(enemy.Owner, "AIR-LAUNCHED ASAT DETECTED — " + satName + " CONJUNCTION T-" + Mathf.CeilToInt(flightSec) + " S · EVADE");
            side.Desk.AddPing(OpKind.Asat, OpPingPhase.Launch, flightSec + 2f, 0, manager.FactionKeyOf(enemy.Owner));
            return true;
        }

        private void TickPadAscents(float now)
        {
            if (space == null) return;
            foreach (FactionOps side in factions.Values)
            {
                for (int slot = 0; slot < side.PadFlightIds.Length; slot++)
                {
                    if (space.TryGetAscent(side.Owner, slot, now, out _, out _, out float end))
                    {
                        if (side.PadFlightIds[slot] == 0 || end != side.PadFlightEnds[slot])
                        {
                            side.PadFlightIds[slot] = ++flightSerial;
                            side.PadFlightEnds[slot] = end;
                        }
                    }
                    else
                    {
                        side.PadFlightIds[slot] = 0;
                        side.PadFlightEnds[slot] = 0f;
                    }
                }
            }
        }

        private void TickFlights(float now)
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                Flight flight = flights[i];
                AsatTarget target = flight.Target;
                bool live = TrackLive(target, out SpaceState state, out int slot);
                if (flight.Kind == OpsFlightKind.GroundAsat && flight.Rocket != null)
                {
                    if (now < flight.AscentEndsAt && OrbitalLaunchRocket.Lost(flight.Rocket))
                    {
                        flights.RemoveAt(i);
                        flight.Attacker.Desk.RemovePing(OpKind.Asat, OpPingPhase.Launch);
                        flight.Rocket = null;
                        RodGuard.Tell(flight.Attacker.Owner, "ASAT INTERCEPTED IN BOOST PHASE");
                        RodGuard.Tell(target.Owner, "ENEMY ASAT DESTROYED IN BOOST PHASE — SATELLITE SAFE");
                        continue;
                    }
                    if (now >= flight.AscentEndsAt)
                    {
                        OrbitalLaunchRocket.Remove(flight.Rocket);
                        flight.Rocket = null;
                    }
                }
                if (now < flight.ConjunctionAt)
                {
                    if (live && !flight.Evaded && now >= flight.ConjunctionAt - AsatRules.AutoEvadeLeadSeconds) AutoEvade(flight, state, slot, now);
                    continue;
                }
                flights.RemoveAt(i);
                flight.Attacker.Desk.RemovePing(OpKind.Asat, OpPingPhase.Launch);
                if (flight.Rocket != null) { OrbitalLaunchRocket.Remove(flight.Rocket); flight.Rocket = null; }
                if (!live)
                {
                    ForgiveAsat(flight.Attacker, "ASAT target gone before conjunction");
                    RodGuard.Tell(flight.Attacker.Owner, "ASAT MISSED — TARGET TRACK LOST · REFUNDED");
                    continue;
                }
                string name = SatName(state, slot);
                BirdKind kind = state.Fleet.Sat(slot).Kind;
                bool dodged = !AsatRules.OpportunityRemains(state.SlotGeo(slot), flight.ConjunctionAt);
                if (!dodged && state.KillSlot(slot, now))
                {
                    flight.Attacker.Desk.AddPing(OpKind.Asat, OpPingPhase.Loss, OpsRules.LossPingSeconds, (int)kind, manager.FactionKeyOf(target.Owner));
                    RodGuard.Tell(target.Owner, "ASAT IMPACT — " + name + " LOST");
                    RodGuard.Tell(flight.Attacker.Owner, "ASAT HIT — ENEMY " + name + " LOST");
                }
                else if (dodged)
                {
                    RodGuard.Tell(target.Owner, "ASAT EVADED — " + name + " MISSED THE CONJUNCTION");
                    RodGuard.Tell(flight.Attacker.Owner, "ASAT MISSED — COMMITTED PASS RETIMED");
                }
                else RodGuard.Tell(flight.Attacker.Owner, "ASAT MISSED — TARGET TRACK LOST");
            }
        }

        // AUTO-EVADE: the host dodges once at T-20 s if nobody did, when the satellite allows it and has the fuel.
        private void AutoEvade(Flight flight, SpaceState state, int slot, float now)
        {
            if (!state.Fleet.Sat(slot).AutoEvade || state.Fleet.Dark(slot, now) ||
                !AsatRules.TryDefenseRetime(state.SlotGeo(slot), now, flight.ConjunctionAt, out bool advance)) return;
            flight.Evaded = true;
            if (space.TryRephase(flight.Target.Owner, slot, AsatRules.RetimeShift(advance), now, out _, holdStation: true) == GeoSpace.Refusal.None)
                RodGuard.Tell(flight.Target.Owner, "AUTO-EVADE — " + SatName(state, slot) + " RETIMING ITS PASS");
        }

        partial void FillBirdsAndFlights(FactionHQ viewer, float now, OpsStateData into)
        {
            if (space == null) return;
            space.FillOwn(viewer, now, into);
            FactionOps enemy = TrackedEnemy(viewer, out SpaceState theirs);
            // Design §3: enemy satellite sectors need ≥1 own live pad; enemy pads (a 2 km cell) stay visible without one.
            if (enemy != null && space.TryGetFleet(viewer, out SpaceFleet ownFleet) && ownFleet.LivePads > 0)
            {
                for (int i = 0; i < SpaceProgression.SlotCount; i++)
                {
                    into.EnemyTrackIds[i] = TrackId(enemy, theirs, i);
                    if (into.EnemyTrackIds[i] == 0) continue;
                    GeoBird bird = theirs.SlotGeo(i);
                    float u = AsatRules.TrackSector(bird.U(now)), v = AsatRules.TrackSector(bird.V(now));
                    into.Geo[OpsWire.SlotCount + i] = new GeoBird(u, v, u, v, 0f, 0f, SatelliteBus.Balanced, theirs.Fleet.Sat(i).Kind, 0f, 0f, 0f, 0);
                    if (theirs.Linked(i, now)) into.EnemyLive |= (ushort)(1 << i);
                }
            }
            FactionOps siteEnemy = enemy ?? TrackedEnemy(viewer, out _, needBirds: false);
            if (siteEnemy != null) space.CopyEnemySites(siteEnemy.Owner, now, into.EnemySites);
            foreach (FactionOps side in factions.Values)
            {
                AsatTarget target = side.PendingTarget;
                if (target.Instance == 0 || now >= side.LaunchAt) continue;
                if (side.Owner == viewer)
                {
                    into.OutgoingTrackId = target.TrackId;
                    into.OutgoingDeadline = side.LaunchAt;
                }
                if (target.Owner == viewer && (into.IncomingBird < 0 || side.LaunchAt < into.IncomingDeadline) && TrackLive(target, out SpaceState pendingState, out int slot))
                {
                    into.IncomingBird = slot;
                    into.IncomingDeadline = side.LaunchAt;
                    into.IncomingConjunctionAt = side.ConjunctionAt;
                    into.IncomingClear = !AsatRules.OpportunityRemains(pendingState.SlotGeo(slot), side.ConjunctionAt);
                }
            }
            foreach (Flight flight in flights)
            {
                if (now >= flight.ConjunctionAt) continue;
                bool own = flight.Attacker.Owner == viewer;
                if (own)
                {
                    into.OutgoingTrackId = flight.Target.TrackId;
                    into.OutgoingDeadline = AsatRules.ForecastBand(flight.ConjunctionAt);
                    into.OutgoingLaunched = true;
                }
                if (now < flight.PlumeEndsAt)
                    into.Flights.Add(new OpsFlightRow
                    {
                        Id = flight.Id,
                        Kind = flight.Kind,
                        X = own ? flight.X : Mathf.Round(flight.X / 5000f) * 5000f,
                        Z = own ? flight.Z : Mathf.Round(flight.Z / 5000f) * 5000f,
                        EndsAt = flight.PlumeEndsAt,
                        Seconds = (byte)(flight.Kind == OpsFlightKind.AirAsat ? (int)AsatAirEnvelope.AirAsatFlightSeconds : AsatRules.PlumeSeconds)
                    });
                if (flight.Target.Owner != viewer || (into.IncomingLaunched && flight.ConjunctionAt >= into.IncomingDeadline) ||
                    !TrackLive(flight.Target, out SpaceState flightState, out int slot)) continue;
                into.IncomingBird = slot;
                into.IncomingDeadline = into.IncomingConjunctionAt = flight.ConjunctionAt;
                into.IncomingLaunched = true;
                into.IncomingClear = !AsatRules.OpportunityRemains(flightState.SlotGeo(slot), flight.ConjunctionAt);
            }
            AddPadAscentFlights(viewer, factions.TryGetValue(viewer, out FactionOps viewerOps) ? viewerOps : null, true, now, into);
            if (siteEnemy != null) AddPadAscentFlights(siteEnemy.Owner, siteEnemy, false, now, into);
        }

        private void AddPadAscentFlights(FactionHQ hq, FactionOps side, bool own, float now, OpsStateData into)
        {
            if (hq == null || side == null || space == null) return;
            for (int slot = 0; slot < side.PadFlightIds.Length && into.Flights.Count < OpsWire.MaxFlights; slot++)
            {
                int id = side.PadFlightIds[slot];
                if (id <= 0 || !space.TryGetAscent(hq, slot, now, out float px, out float pz, out float end) ||
                    end != side.PadFlightEnds[slot] || end <= now + 0.5f) continue;
                if (into.Flights.Exists(r => r.Id == id)) continue;
                into.Flights.Add(new OpsFlightRow
                {
                    Id = id,
                    Kind = OpsFlightKind.OrbitalLaunch,
                    X = own ? px : Mathf.Round(px / 5000f) * 5000f,
                    Z = own ? pz : Mathf.Round(pz / 5000f) * 5000f,
                    EndsAt = end,
                    Seconds = (byte)SpaceProgression.AscentSeconds
                });
            }
        }

        private FactionHQ HqOfKey(int key)
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (key == 0 || hqs == null || manager == null) return null;
            foreach (FactionHQ hq in hqs) if (hq != null && manager.FactionKeyOf(hq) == key) return hq;
            return null;
        }

        private bool FireZeroDay(FactionOps f, in OpTarget target)
        {
            float now = SupportManager.MissionNow();
            bool truckNear = cyber != null && cyber.EnemyTruckWithin(target.Victim, target.X, target.Z, OpsRules.EwHalveMetres);
            float seconds = OpsRules.ZeroDayEffectSeconds(truckNear);
            if (cyber == null || !cyber.AddSamNetFail(f.Owner, target, seconds))
            {
                Plugin.Logger?.LogWarning("[Support.Ops] " + f.Owner.name + " SAM NET FAIL could not be applied (CYBER desk missing or the effect book is full); every member is refunded.");
                f.Desk.Fail(OpDomain.Cyber);
                return false;
            }
            f.Desk.SetEffectEnd(OpDomain.Cyber, now + seconds);
            f.Desk.AddPing(OpKind.ZeroDay, OpPingPhase.Execute, seconds, 0, target.Victim);
            FactionHQ hit = HqOfKey(target.Victim);
            if (hit != null) RodGuard.Tell(hit, "SAM NET FAILURE — ENEMY ZERO-DAY ON OUR SAM CLUSTER FOR " + (int)seconds + " S" + (truckNear ? "" : " · AN EW TRUCK WITHIN 18 KM HALVES IT"));
            Plugin.Logger?.LogInfo("[Support.Ops] " + f.Owner.name + " SAM NET FAIL on node " + target.Id + " for " + (int)seconds + " s" + (truckNear ? " (enemy EW truck within 18 km: halved)." : "."));
            return true;
        }
    }
}
