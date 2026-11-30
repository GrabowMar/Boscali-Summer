using System;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class FrontService
    {
        private const float CollectionTickSeconds = 0.25f;
        private const double CollectionSliceMilliseconds = 1.5;

        private sealed class CollectionOrder
        {
            public FactionHQ Owner;
            public OrbitCollection View;
            public BirdKind Kind;
            public int Satellite, Revision;
            public float LossAt;
            public SpaceObservations.OpenWalk Walk;
        }

        private CollectionOrder runningCollection;
        private float nextCollectionTick;

        /// <summary>NEXT PASS bookings, one per slot, into the wire rows' Pass field.</summary>
        internal void FillPasses(FactionHQ owner, OpsSlotRow[] into)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionFront f)) return;
            for (int i = 0; i < into.Length && i < f.Collections.Length; i++) into[i].Pass = f.Collections[i]?.View ?? default;
        }

        internal bool CollectionImminent(FactionHQ owner, int slot, float now)
        {
            if ((uint)slot >= SpaceProgression.SlotCount || owner == null || !factions.TryGetValue(owner, out FactionFront f)) return false;
            CollectionOrder order = f.Collections[slot];
            return order != null && order.View.Status == OrbitCollection.Queued &&
                order.View.At <= now + SpaceProgression.Payload(order.Kind).Recharge * 1.5f;
        }

        private FrontResult BookCollection(FactionFront f, int[] ids, float now)
        {
            if (ids == null || ids.Length != 2 || (uint)ids[0] >= SpaceProgression.SlotCount ||
                !GeoSpace.TryUnpack(ids[1], out float u, out float v)) return new FrontResult(FrontOutcome.BadAmount);

            int slot = ids[0];
            if (f.Collections[slot]?.Walk != null || space == null || !space.TryGetStateCoarse(f.Owner, out SpaceState state))
                return new FrontResult(FrontOutcome.Unavailable);
            int instance = state.SlotInstance(slot);
            if (instance == 0) return new FrontResult(FrontOutcome.BirdLost);
            FleetSat sat = state.Fleet.Sat(slot);
            if (!SpaceProgression.Sensor(sat.Kind) || !manager.ActionEnabled(CollectionAction(sat.Kind))) return new FrontResult(FrontOutcome.Unavailable);
            if (!state.Linked(slot, now)) return new FrontResult(FrontOutcome.SatDark);
            var booking = new CollectionOrder { Owner = f.Owner, Kind = sat.Kind, Satellite = instance, View = new OrbitCollection { U = u, V = v, Status = OrbitCollection.Queued } };
            float soonest = Math.Max(now, Math.Max(sat.RechargeEnd, sat.BusyUntil));
            if (!Forecast(booking, state.SlotGeo(slot), soonest)) return new FrontResult(FrontOutcome.NoPass);
            f.Collections[slot] = booking;
            return new FrontResult(FrontOutcome.PassBooked, Mathf.CeilToInt(booking.View.At - now));
        }

        private static FrontResult CancelCollection(FactionFront f, int slot)
        {
            if ((uint)slot >= SpaceProgression.SlotCount) return new FrontResult(FrontOutcome.BadAmount);
            CollectionOrder booking = f.Collections[slot];
            if (booking == null || booking.Walk != null || booking.View.Status != OrbitCollection.Queued)
                return new FrontResult(FrontOutcome.NoPass);
            f.Collections[slot] = null;
            return new FrontResult(FrontOutcome.PassCancelled);
        }

        private static bool Forecast(CollectionOrder booking, in GeoBird bird, float soonest)
        {
            if (!bird.NextPass(soonest, booking.View.U, booking.View.V, GeoSpace.Footprint(booking.Kind, bird.Bus), out OrbitPass pass)) return false;
            booking.View.At = Math.Max(soonest, pass.PeakAt);
            booking.LossAt = pass.EndAt;
            booking.Revision = bird.OrbitRevision;
            return true;
        }

        private void TickCollections(float now)
        {
            if (runningCollection != null)
            {
                CollectionOrder booking = runningCollection;
                try
                {
                    if (booking.Walk.Step(CollectionSliceMilliseconds)) return;
                    RodGuard.Tell(booking.Owner, "ORBIT WATCH · COLLECTION COMPLETE · " + booking.Walk.Admitted + " CONTACTS RETURNED · REVIEW OPERATE");
                    CompleteCollection(booking, OrbitCollection.Collected, now);
                }
                catch (Exception e)
                {
                    CompleteCollection(booking, OrbitCollection.Missed, now);
                    PatchGuard.Report("Support orbital collection", e);
                }
                finally
                {
                    if (booking.Walk == null) runningCollection = null;
                }
            }

            if (space == null || now < nextCollectionTick) return;
            nextCollectionTick = now + CollectionTickSeconds;
            foreach (FactionFront f in order)
            for (int i = 0; i < f.Collections.Length; i++)
            {
                CollectionOrder booking = f.Collections[i];
                if (booking == null) continue;
                if (booking.View.Status != OrbitCollection.Queued)
                {
                    if (now - booking.View.At >= OrbitCollection.RetainSeconds) f.Collections[i] = null;
                    continue;
                }
                if (TryStartCollection(f, booking, i, now)) return;
            }
        }

        private bool TryStartCollection(FactionFront f, CollectionOrder booking, int index, float now)
        {
            FactionHQ owner = f.Owner;
            BirdTask task = CollectionTask(booking.Kind);
            SupportActionId action = CollectionAction(booking.Kind);
            int slot = space.TryGetStateCoarse(owner, out SpaceState state) ? state.SlotOfInstance(booking.Satellite) : -1;
            if (!manager.ActionEnabled(action) || slot < 0)
            {
                CompleteCollection(booking, OrbitCollection.Missed, now);
                return false;
            }
            // A re-homed satellite keeps its booking: follow it to its new slot when that slot is free.
            if (slot != index && f.Collections[slot] == null) { f.Collections[slot] = booking; f.Collections[index] = null; }

            GeoBird bird = state.SlotGeo(slot);
            if ((booking.Revision != bird.OrbitRevision && !Forecast(booking, bird, now)) || now > booking.LossAt)
            {
                CompleteCollection(booking, OrbitCollection.Missed, now);
                return false;
            }
            if (now < booking.View.At || !state.Linked(slot, now) ||
                !bird.Covers(now, booking.View.U, booking.View.V, GeoSpace.Footprint(booking.Kind, bird.Bus)) ||
                // shortcut: any ready covering satellite of the kind takes the pass, not only the booked one; pin the slot if recharge spread matters.
                !state.TryReserve(task, now, booking.View.U, booking.View.V, out SpaceTaskReservation receipt)) return false;

            var transaction = new SpaceActionTransaction(space, owner, state, receipt, manager.TaskSecondsOf(action));
            Vector2 span = TheaterFrame.Resolve();
            var point = new GlobalPosition((booking.View.U - 0.5f) * span.x, 0f, (0.5f - booking.View.V) * span.y);
            bool radar = booking.Kind == BirdKind.Radar;
            float radius = radar ? manager.Settings.SarSceneRadius.Value : manager.Settings.OpticalSceneRadius.Value;
            try { booking.Walk = space.BeginScan(owner, point, radius, radar, transaction.Commit, booked: true); }
            finally { transaction.Cancel(); }
            if (booking.Walk == null)
            {
                CompleteCollection(booking, OrbitCollection.Missed, now);
                return false;
            }
            runningCollection = booking;
            return true;
        }

        private static void CompleteCollection(CollectionOrder booking, byte status, float now)
        {
            booking.View.Status = status;
            booking.View.At = now;
            booking.Walk = null;
        }

        private static BirdTask CollectionTask(BirdKind kind) => kind == BirdKind.Radar ? BirdTask.Scan : BirdTask.Camera;
        private static SupportActionId CollectionAction(BirdKind kind) => kind == BirdKind.Radar ? SupportActionId.Recon : SupportActionId.SatCamera;
    }
}
