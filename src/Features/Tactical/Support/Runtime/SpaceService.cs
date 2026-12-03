using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime.Actions;

namespace BoscaliSummer.Features.Support.Runtime
{
    /// <summary>Server SPACE truth: each faction's <see cref="SpaceFleet"/> (pads, 9 satellite slots) driven at 1 Hz, plus the pad sites on the map.</summary>
    internal sealed class SpaceService : MonoBehaviour, ISceneService
    {
        private const int MaximumFactions = 8, MaximumBases = 16, MaximumScanUnits = 4096;
        private const int Pads = SpaceProgression.MaxPads, Slots = SpaceProgression.SlotCount;
        private const float EnemyFuzzMetres = 2000f;
        private sealed class FactionSpace
        {
            public SpaceState State;

            public Unit[] Links;
            public readonly Unit[] Sites = new Unit[Pads];

            public float[] SiteX, SiteZ;
            public Airbase[] Parent;
            // Slot bits whose row finished building but whose pad was busy, down or captured.
            public int PendingCountdown;
            public readonly float[] StationU = new float[Slots], StationV = new float[Slots], Paid = new float[Slots];
            public readonly bool[] HasStation = new bool[Slots];
            public readonly int[] Before = new int[Slots];
            public readonly Missile[] Rockets = new Missile[Slots];
            public readonly GlobalPosition[] LaunchOrigins = new GlobalPosition[Slots];
            public IReadOnlyList<Unit> View;
            public SpaceObservations Observations;
            public TaskedDesk Tasked;

            public readonly Dictionary<ulong, string> Labels = new Dictionary<ulong, string>();
        }
        private struct IntentEntry { public string Words; public float NextAt; }
        private readonly struct Candidate
        {
            public readonly GlobalPosition Anchor;
            public readonly Airbase Parent;
            public readonly float RearScore;
            public Candidate(GlobalPosition anchor, Airbase parent, float score) { Anchor = anchor; Parent = parent; RearScore = score; }
        }

        private readonly Dictionary<FactionHQ, FactionSpace> factions = new Dictionary<FactionHQ, FactionSpace>();

        private readonly List<FrontPlacement.Base> heldBases = new List<FrontPlacement.Base>(MaximumBases);
        private readonly List<Component> heldSites = new List<Component>(MaximumBases);
        private readonly UplinkSpawner spawner = new UplinkSpawner();
        private readonly SpaceWatchOfficer watch = new SpaceWatchOfficer();
        private readonly Dictionary<FactionHQ, IntentEntry> intents = new Dictionary<FactionHQ, IntentEntry>();
        private SupportManager manager;
        private PhasedGate tickGate;
        private int tickRun;
        private bool ticking;
        private float nextCleanup;
        private float nextTaskedWarning;
        private bool coarse, costWarned;
        public int Generation { get; private set; } = 1;
        internal UplinkSpawner Spawner => spawner;
        // RodBlast reaches the pad sites through this (one SpaceService per scene).
        internal static SpaceService Active { get; private set; }

        public void Configure(SupportManager support)
        {
            manager = support;
            Active = this;
            watch.Configure(this, support);
        }

        public void ResetForScene()
        {
            foreach (var pair in factions)
            {
                pair.Value.Tasked?.Retire();
                for (int slot = 0; slot < Slots; slot++) ClearSlot(pair.Value, slot);
                pair.Value.State.Clear();
                pair.Value.Observations?.Dispose();
            }
            Generation = Generation == int.MaxValue ? 1 : Generation + 1;
            if (manager != null) manager.SpaceNet?.ResetForScene();
            watch.ResetForScene();
            intents.Clear();
            factions.Clear();
            tickGate.Reset();
            tickRun++;
            spawner.ResetForScene();
        }
        private void OnDestroy()
        {
            ResetForScene();
            if (ReferenceEquals(Active, this)) Active = null;
        }

        private readonly List<SpaceMark> snapMarks = new List<SpaceMark>(SpaceContacts.MaxMarks);

        internal bool TryNearestMark(FactionHQ owner, float x, float z, float now, out SpaceMark mark)
        {
            mark = default;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction) || faction.Observations == null) return false;
            snapMarks.Clear();
            faction.Observations.Contacts.CopyMarks(now, snapMarks);
            return SpaceFireControl.TryNearestMark(snapMarks, x, z, now, out mark);
        }

        public bool TryGetState(FactionHQ owner, out SpaceState state)
        {
            state = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            if (!coarse) Refresh(faction, SupportManager.MissionNow());
            state = faction.State;
            return true;
        }

        public bool TryGetStateCoarse(FactionHQ owner, out SpaceState state)
        {
            state = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            state = faction.State;
            return true;
        }

        /// <summary>Read-only view; change it only through this service.</summary>
        internal bool TryGetFleet(FactionHQ owner, out SpaceFleet fleet)
        {
            fleet = owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.State.Fleet : null;
            return fleet != null;
        }

        internal IReadOnlyList<Unit> UplinksFor(FactionHQ owner) =>
            owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.View : Array.Empty<Unit>();

        private static FrontOutcome Done(FrontOutcome o) => o == FrontOutcome.Ok ? FrontOutcome.None : o;
        private static bool SlotOk(int slot) => slot >= 0 && slot < Slots;
        // The watch officer leaves a stationed satellite alone for a director gap or one orbit, as before slots.
        private static float Rest(SpaceFleet fleet, int slot) => Math.Max(GeoSpace.DirectorGap, GeoOrbit.PeriodSeconds(fleet.Sat(slot).Kind));
        private static string Name(SpaceFleet fleet, int slot) => SpaceProgression.SatName(fleet.Sat(slot).Kind, fleet.Sat(slot).Serial);
        private static void Log(FactionHQ owner, string text) => Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + " " + text);

        private static void Locate(FactionSpace faction, int slot)
        {
            Unit site = faction.Links[slot];
            if (site == null) return;
            GlobalPosition at = site.transform.position.ToGlobalPosition();
            faction.SiteX[slot] = (float)at.x; faction.SiteZ[slot] = (float)at.z;
        }

        // ---- satellites ----

        internal FrontOutcome CheckLaunch(FactionHQ owner, byte packedLaunch)
        {
            if (!GeoSpace.TryUnpackLaunch(packedLaunch, out BirdKind kind, out SatelliteBus bus, out int pad)) return FrontOutcome.NotAProgramme;
            if (!TryGetFleet(owner, out SpaceFleet fleet)) return FrontOutcome.Unavailable;
            return Done(fleet.CanLaunch(kind, bus, pad, out _));
        }

        /// <summary>Queue time: the slot goes Queued and counts toward its pad's load from now on.</summary>
        internal FrontOutcome ReserveLaunch(FactionHQ owner, byte packedLaunch, out int slot)
        {
            slot = -1;
            if (!GeoSpace.TryUnpackLaunch(packedLaunch, out BirdKind kind, out SatelliteBus bus, out int pad)) return FrontOutcome.NotAProgramme;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            FrontOutcome o = Done(f.State.Fleet.Launch(kind, bus, pad, out slot));
            if (o == FrontOutcome.None) ClearSlot(f, slot);
            return o;
        }

        /// <summary>The queued row went away (cancelled or refused): frees its Queued slot.</summary>
        internal void ReleaseLaunch(FactionHQ owner, int slot)
        {
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace f) || f.State.Fleet.Sat(slot).Phase != SatPhase.Queued) return;
            f.State.Fleet.Remove(slot);
            ClearSlot(f, slot);
        }

        /// <summary>The row finished building: countdown now, or held until the pad is idle, live and ours.</summary>
        internal FrontOutcome BeginLaunch(FactionHQ owner, int slot, bool hasPoint, float x, float z, float paid)
        {
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace f) || f.State.Fleet.Sat(slot).Phase != SatPhase.Queued)
                return FrontOutcome.BirdLost;
            Vector2 span = TheaterFrame.Resolve();
            f.HasStation[slot] = hasPoint && float.IsFinite(x) && float.IsFinite(z);
            f.StationU[slot] = f.HasStation[slot] ? GeoSpace.U(x, span.x) : 0f;
            f.StationV[slot] = f.HasStation[slot] ? GeoSpace.V(z, span.y) : 0f;
            f.Paid[slot] = float.IsFinite(paid) ? Math.Max(0f, paid) : 0f;
            f.PendingCountdown |= 1 << slot;
            TryCountdown(owner, f, slot, SupportManager.MissionNow());
            return FrontOutcome.None;
        }

        private void TryCountdown(FactionHQ owner, FactionSpace f, int slot, float now)
        {
            FrontOutcome o = f.State.Fleet.BeginCountdown(slot, now);
            if (o == FrontOutcome.KindUp || o == FrontOutcome.NeedsSensor)
            {
                // The launch check failed at the pad: the satellite never flies and its build is refunded.
                Log(owner, Name(f.State.Fleet, slot) + " launch refused (" + o + "); " + (int)f.Paid[slot] + " refunded.");
                if (f.Paid[slot] > 0f && Fronts != null) Fronts.RefundSpace(owner, f.Paid[slot], o == FrontOutcome.KindUp ? "KINETIC LIMIT" : "NO SENSOR");
                f.State.Fleet.Remove(slot);
                ClearSlot(f, slot);
                return;
            }
            if (o != FrontOutcome.Ok) return;
            f.PendingCountdown &= ~(1 << slot);
            SpaceFleet fleet = f.State.Fleet;
            FleetSat sat = fleet.Sat(slot);
            int pad = SpaceFleet.Home(slot);
            if (!spawner.TryLaunchOrigin(f.Sites[pad], sat.Bay, out GlobalPosition origin) ||
                !OrbitalLaunchRocket.TrySpawn(owner, origin, sat.LiftOffAt, sat.OrbitAt, out f.Rockets[slot]))
            {
                Log(owner, Name(fleet, slot) + " launch vehicle unavailable.");
                if (f.Paid[slot] > 0f && Fronts != null) Fronts.RefundSpace(owner, f.Paid[slot], "NO LAUNCH VEHICLE");
                fleet.AbortLaunch(slot, now, turnaround: false);
                ClearSlot(f, slot);
                return;
            }
            f.LaunchOrigins[slot] = origin;
            Log(owner, Name(fleet, slot) + " countdown on " + SpaceProgression.PadName(pad) + " bay " + (sat.Bay + 1) + ".");
        }

        internal FrontOutcome Rehome(FactionHQ owner, int slot, int pad, out int newSlot)
        {
            newSlot = slot;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (!SlotOk(slot)) return FrontOutcome.BirdLost;
            if (pad < 0 || pad >= Pads) return FrontOutcome.NoFreePad;
            SpaceFleet fleet = f.State.Fleet;
            FrontOutcome o = fleet.Rehome(slot, pad, SupportManager.MissionNow(), out newSlot);
            if (o != FrontOutcome.Ok) return o;
            if (newSlot != slot)
            {
                MoveSlot(f, slot, newSlot);
                Log(owner, Name(fleet, newSlot) + " re-homed to " + SpaceProgression.PadName(pad) + " (by hand).");
            }
            return FrontOutcome.None;
        }

        internal FrontOutcome Deorbit(FactionHQ owner, int slot, bool enemyAsatActive)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (!SlotOk(slot)) return FrontOutcome.BirdLost;
            SpaceFleet fleet = f.State.Fleet;
            string name = fleet.Sat(slot).Phase != SatPhase.None ? Name(fleet, slot) : "";
            // shortcut: the satellite frees its place at once instead of burning up for DeorbitSeconds; add a burn-up phase if the map should show it.
            FrontOutcome o = fleet.Deorbit(slot, SupportManager.MissionNow(), enemyAsatActive);
            if (o != FrontOutcome.Ok) return o;
            ClearSlot(f, slot);
            Log(owner, name + " deorbited.");
            return FrontOutcome.None;
        }

        internal FrontOutcome SetAutoEvade(FactionHQ owner, int slot, bool on)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (!SlotOk(slot) || f.State.Fleet.Sat(slot).Phase != SatPhase.Orbit) return FrontOutcome.BirdLost;
            if (f.State.Fleet.Dark(slot, SupportManager.MissionNow())) return FrontOutcome.SatDark;
            f.State.Fleet.SetAutoEvade(slot, on);
            return FrontOutcome.None;
        }

        internal FrontOutcome SetAutoRebuild(FactionHQ owner, int pad, bool on)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (pad < 0 || pad >= Pads) return FrontOutcome.NoPad;
            f.State.Fleet.SetAutoRebuild(pad, on);
            return FrontOutcome.None;
        }

        private static void ClearSlot(FactionSpace f, int slot)
        {
            if (f.Rockets[slot] != null) OrbitalLaunchRocket.Remove(f.Rockets[slot]);
            f.Rockets[slot] = null;
            f.LaunchOrigins[slot] = default;
            f.PendingCountdown &= ~(1 << slot);
            f.Paid[slot] = 0f; f.HasStation[slot] = false;
        }

        private static void MoveSlot(FactionSpace f, int from, int to)
        {
            f.Paid[to] = f.Paid[from]; f.HasStation[to] = f.HasStation[from];
            f.StationU[to] = f.StationU[from]; f.StationV[to] = f.StationV[from];
            if ((f.PendingCountdown & (1 << from)) != 0) f.PendingCountdown |= 1 << to;
            ClearSlot(f, from);
        }

        // ---- pads ----

        /// <summary>
        /// Picks the pad slot (0 = lowest empty, else lowest DOWN; 1..3 = PAD-n) and checks placement. A DOWN slot is rebuilt in place
        /// (half price) with no point or a point within reach of its old site.
        /// </summary>
        internal FrontOutcome CheckPad(FactionHQ owner, int padChoice, bool hasPoint, float x, float z, out int pad, out bool rebuild) =>
            CheckPad(owner, padChoice, hasPoint, x, z, out pad, out rebuild, out _);

        internal FrontOutcome CheckPad(FactionHQ owner, int padChoice, bool hasPoint, float x, float z, out int pad, out bool rebuild, out bool upgrade)
        {
            pad = -1; rebuild = false; upgrade = false;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (padChoice < 0 || padChoice > Pads) return FrontOutcome.NotAProgramme;
            SpaceFleet fleet = f.State.Fleet;
            if (padChoice > 0 && fleet.Live(padChoice - 1))
            {
                pad = padChoice - 1;
                if (fleet.Captured(pad)) return FrontOutcome.PadBusy;
                if (fleet.Pad(pad).Upgrading) return FrontOutcome.AlreadyQueued;
                if (fleet.PadTier(pad) >= SpaceProgression.MaxPadTier) return FrontOutcome.UplinksMax;
                upgrade = true;
                return FrontOutcome.None;
            }
            pad = padChoice > 0 ? padChoice - 1 : fleet.NextPadSlot();
            if (padChoice == 0 && pad < 0) pad = fleet.FirstPad(PadState.Down);
            PadState state = pad >= 0 ? fleet.State(pad) : PadState.Building;
            if (state != PadState.Down && !(state == PadState.None && pad < fleet.PadCap)) { pad = -1; return FrontOutcome.UplinksMax; }
            if (state == PadState.Down && SupportManager.MissionNow() < fleet.Pad(pad).CoolingEnd) return FrontOutcome.PadCooling;
            return Placement(owner, f, pad, hasPoint, x, z, out rebuild);
        }

        internal FrontOutcome ReservePad(FactionHQ owner, int pad, bool rebuild, bool upgrade = false)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            if (pad < 0 || pad >= Pads) return FrontOutcome.UplinksMax;
            SpaceFleet fleet = f.State.Fleet;
            if (upgrade) return Done(fleet.UpgradePad(pad));
            return Done(fleet.State(pad) == PadState.Down ? fleet.Rebuild(pad, SupportManager.MissionNow()) : fleet.BuildPad(pad));
        }

        internal void ReleasePad(FactionHQ owner, int pad, bool upgrade = false)
        {
            if (owner == null || pad < 0 || pad >= Pads || !factions.TryGetValue(owner, out FactionSpace f)) return;
            if (upgrade) f.State.Fleet.CancelUpgrade(pad);
            else if (f.State.Fleet.State(pad) == PadState.Building) f.State.Fleet.CancelPad(pad);
        }

        private FrontOutcome Placement(FactionHQ owner, FactionSpace f, int pad, bool hasPoint, float x, float z, out bool inPlace)
        {
            inPlace = f.State.Fleet.Pad(pad).Placed && (!hasPoint || Within(f.SiteX[pad], f.SiteZ[pad], x, z, FrontRules.PadPickMetres));
            if (inPlace && Held(owner, f.Parent[pad])) return FrontOutcome.None;
            if (inPlace && hasPoint) return FrontOutcome.NotHeld;
            // AUTO with the old parent lost: a new spot in the same slot (full price), the same rear-site choice as a first build.
            inPlace = false;
            CollectHeld(owner, f);
            if (!hasPoint)
            {
                foreach (FrontPlacement.Base b in heldBases) if (!b.Carrier) return FrontOutcome.None;
                return FrontOutcome.NoSite;
            }
            if (FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: false) < 0)
                return FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: true) >= 0 ? FrontOutcome.ShipBase : FrontOutcome.NotHeld;
            return Spaced(f, pad, x, z) ? FrontOutcome.None : FrontOutcome.PadTooClose;
        }

        private static bool Held(FactionHQ owner, Airbase airbase) => airbase != null && !airbase.disabled && airbase.CurrentHQ == owner;

        private static bool Within(float ax, float az, float bx, float bz, float metres) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz) <= metres * metres;

        // At least PadSpacingMetres from every other placed own pad.
        private static bool Spaced(FactionSpace f, int pad, float x, float z)
        {
            for (int p = 0; p < Pads; p++)
                if (p != pad && f.State.Fleet.Pad(p).Placed && Within(f.SiteX[p], f.SiteZ[p], x, z, SpaceProgression.PadSpacingMetres)) return false;
            return true;
        }

        /// <summary>In-place pad upgrade to next tier (T1->T2 or T2->T3); preserves homed satellites.</summary>
        internal bool TryUpgradePad(FactionHQ owner, int pad, out FrontOutcome why)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) { why = FrontOutcome.Unavailable; return false; }
            SpaceFleet fleet = f.State.Fleet;
            if (pad < 0 || pad >= Pads || !fleet.Live(pad)) { why = FrontOutcome.NoPad; fleet.CancelUpgrade(pad); return false; }
            if (fleet.Captured(pad)) { why = FrontOutcome.PadBusy; fleet.CancelUpgrade(pad); return false; }
            int curTier = fleet.PadTier(pad);
            if (curTier >= SpaceProgression.MaxPadTier) { why = FrontOutcome.UplinksMax; fleet.CancelUpgrade(pad); return false; }
            int nextTier = Math.Max(2, curTier + 1);
            if (!spawner.TryUpgrade(owner, f.Sites[pad], pad, nextTier, f.Parent[pad]))
            {
                why = FrontOutcome.Unavailable;
                fleet.CancelUpgrade(pad);
                return false;
            }
            fleet.PadUpgraded(pad, SupportManager.MissionNow());
            why = FrontOutcome.None;
            Log(owner, SpaceProgression.PadName(pad) + " upgraded to TIER " + nextTier + ".");
            return true;
        }

        internal FrontOutcome TryStartAsatBay(FactionHQ owner, int padChoice, float now, out int pad, out int bay,
            out float liftOffAt, out float ascentEndAt, out GlobalPosition padOrigin, out Missile rocket)
        {
            pad = -1; bay = -1; liftOffAt = ascentEndAt = 0f; padOrigin = default; rocket = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            SpaceFleet fleet = f.State.Fleet;
            FrontOutcome o = fleet.BeginAsatCountdown(padChoice, now, out pad, out bay, out liftOffAt, out ascentEndAt);
            if (o != FrontOutcome.Ok) return o;
            if (!spawner.TryLaunchOrigin(f.Sites[pad], bay, out padOrigin) ||
                !OrbitalLaunchRocket.TrySpawn(owner, padOrigin, liftOffAt, ascentEndAt, out rocket, groundAsat: true))
            {
                fleet.AbortAsatBay(pad, bay, now, turnaround: false);
                padOrigin = default; rocket = null;
                return FrontOutcome.Unavailable;
            }
            return FrontOutcome.None;
        }

        internal bool AsatBayOperable(FactionHQ owner, int pad, int bay, float now) =>
            owner != null && factions.TryGetValue(owner, out FactionSpace f) && f.State.Fleet.AsatBayOperable(pad, bay, now);

        internal void FinishAsatBay(FactionHQ owner, int pad, int bay, float now, bool turnaround)
        {
            if (owner != null && factions.TryGetValue(owner, out FactionSpace f))
                f.State.Fleet.AbortAsatBay(pad, bay, now, turnaround);
        }

        /// <summary>The reserved row finished: spawn the site (in place for a rebuild), never on a ship.</summary>
        internal bool TryBuildPad(FactionHQ owner, int pad, bool hasPoint, float x, float z, out FrontOutcome why)
        {
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace f)) { why = FrontOutcome.Unavailable; return false; }
            SpaceFleet fleet = f.State.Fleet;
            if (pad < 0 || pad >= Pads || fleet.State(pad) != PadState.Building) { why = FrontOutcome.NotQueued; return false; }
            why = Placement(owner, f, pad, hasPoint, x, z, out bool inPlace);
            Unit made = null;
            Airbase parent = null;
            if (why == FrontOutcome.None)
            {
                spawner.DiscardGroup(f.Sites[pad]);
                float diagonal = TheaterFrame.Resolve().magnitude;
                if (inPlace) made = PadNear(owner, f, pad, parent = f.Parent[pad], f.SiteX[pad], f.SiteZ[pad], diagonal, spaced: false);
                else if (hasPoint)
                {
                    parent = heldSites[FrontPlacement.NearestHeld(heldBases, x, z, FrontRules.PadPickMetres, allowCarrier: false)] as Airbase;
                    made = parent != null ? PadNear(owner, f, pad, parent, x, z, diagonal, spaced: true) : null;
                }
                else made = RearSite(owner, f, pad, diagonal, out parent);
                if (made == null) why = FrontOutcome.NoSpot;
            }
            if (why != FrontOutcome.None) { fleet.CancelPad(pad); return false; }
            f.Sites[pad] = f.Links[pad] = made;
            f.Parent[pad] = parent;
            Locate(f, pad);
            float now = SupportManager.MissionNow();
            int relink = 0;
            for (int i = pad * SpaceProgression.MaxSatsPerPad; i < (pad + 1) * SpaceProgression.MaxSatsPerPad; i++)
                if (fleet.Sat(i).Phase == SatPhase.Orbit && float.IsFinite(fleet.Sat(i).DarkAt)) relink |= 1 << i;
            fleet.PadBuilt(pad, now);
            Log(owner, SpaceProgression.PadName(pad) + " built at " + Mathf.RoundToInt(f.SiteX[pad]) + ", " + Mathf.RoundToInt(f.SiteZ[pad]) + ".");
            for (int i = 0; i < Slots; i++) if ((relink & (1 << i)) != 0) Log(owner, Name(fleet, i) + " relinked.");
            return true;
        }

        private Unit PadNear(FactionHQ owner, FactionSpace f, int pad, Airbase airbase, float x, float z, float diagonal, bool spaced)
        {
            if (airbase == null || airbase.center == null) return null;
            GlobalPosition c = airbase.center.position.ToGlobalPosition();
            FrontPlacement.TruckSpots(new[] { ((float)c.x, (float)c.z) }, x, z, FrontRules.PadPickMetres, pickSpots);
            foreach ((float X, float Z) p in pickSpots)
                if ((!spaced || Spaced(f, pad, p.X, p.Z)) && SupportTargeting.TryMapPoint(new GlobalPosition(p.X, 0f, p.Z), out Vector3 ground) &&
                    spawner.TryCreate(owner, pad, ground.ToGlobalPosition(), airbase, out Unit near)) return near;
            var spots = new List<Candidate>(36);
            CollectAround(owner, pad, airbase.center.position, airbase, diagonal, spots, 36, requireRear: false);
            spots.Sort((a, b) => Sq(a.Anchor, x, z).CompareTo(Sq(b.Anchor, x, z)));
            foreach (Candidate spot in spots)
                if ((!spaced || Spaced(f, pad, (float)spot.Anchor.x, (float)spot.Anchor.z)) && spawner.TryCreate(owner, pad, spot.Anchor, spot.Parent, out Unit made)) return made;
            return null;
        }

        private readonly List<(float X, float Z)> pickSpots = new List<(float X, float Z)>(37);

        private static double Sq(GlobalPosition p, float x, float z) => (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z);

        private void CollectHeld(FactionHQ owner, FactionSpace faction)
        {
            heldBases.Clear(); heldSites.Clear();
            if (FactionRegistry.airbaseLookup != null)
            {
                int inspected = 0;
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                {
                    if (++inspected > 128 || heldSites.Count >= MaximumBases) break;
                    if (a == null || a.disabled || a.AttachedAirbase || a.CurrentHQ != owner || a.center == null || spawner.IsFob(a)) continue;
                    GlobalPosition p = a.center.position.ToGlobalPosition();
                    heldBases.Add(new FrontPlacement.Base(heldSites.Count, (float)p.x, (float)p.z, true, false, true));
                    heldSites.Add(a);
                }
            }
            // Ships are listed only so a pick near one can say SHIP BASE; carriers are never pads.
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count && i < MaximumScanUnits && heldSites.Count < MaximumBases; i++)
            {
                if (!(units[i] is Ship ship) || ship.disabled || ship.NetworkHQ != owner || ship.GetAirbase() == null ||
                    UplinkSpawner.Down(ship, owner) || Array.IndexOf(faction.Links, ship) >= 0) continue;
                GlobalPosition p = ship.transform.position.ToGlobalPosition();
                heldBases.Add(new FrontPlacement.Base(heldSites.Count, (float)p.x, (float)p.z, true, true, false));
                heldSites.Add(ship);
            }
        }

        // AUTO: the most rear held airbase with a legal, spaced spot; then any spot round any held airbase.
        private Unit RearSite(FactionHQ owner, FactionSpace f, int pad, float diagonal, out Airbase parent)
        {
            parent = null;
            var legal = new List<Candidate>(MaximumBases);
            for (int i = 0; i < heldSites.Count; i++)
                if (heldSites[i] is Airbase airbase && TryAround(owner, pad, airbase.center.position, airbase, diagonal, out Candidate spot) &&
                    Spaced(f, pad, (float)spot.Anchor.x, (float)spot.Anchor.z)) legal.Add(spot);
            while (legal.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < legal.Count; i++) if (legal[i].RearScore > legal[best].RearScore) best = i;
                if (spawner.TryCreate(owner, pad, legal[best].Anchor, legal[best].Parent, out Unit made)) { parent = legal[best].Parent; return made; }
                legal.RemoveAt(best);
            }
            for (int i = 0; i < heldSites.Count; i++)
            {
                if (!(heldSites[i] is Airbase airbase)) continue;
                GlobalPosition c = airbase.center.position.ToGlobalPosition();
                Unit made = PadNear(owner, f, pad, airbase, (float)c.x, (float)c.z, diagonal, spaced: true);
                if (made != null) { parent = airbase; return made; }
            }
            return null;
        }

#if !PUBLIC_RELEASE
        internal bool DebugKillPad(FactionHQ owner, int pad)
        {
            if (owner == null || pad < 0 || pad >= Pads || !factions.TryGetValue(owner, out FactionSpace f) || !f.State.Fleet.Live(pad)) return false;
            spawner.DiscardGroup(f.Sites[pad]);
            return true;
        }

        internal FrontOutcome DebugFire(FactionHQ owner, int slot)
        {
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace f)) return FrontOutcome.Unavailable;
            return Done(f.State.Fleet.Fire(slot, SupportManager.MissionNow(), f.State.JamFactor));
        }
#endif

        // ---- ops wire fill ----

        internal void FillOwn(FactionHQ viewer, float now, OpsStateData into)
        {
            if (viewer == null || into == null || !factions.TryGetValue(viewer, out FactionSpace f)) return;
            SpaceState state = f.State;
            SpaceFleet fleet = state.Fleet;
            into.AliveMask = state.AliveMask;
            into.DarkMask = state.DarkMask(now);
            into.LaunchingMask = state.LaunchingMask;
            into.SatCap = (byte)(fleet.PadCap * fleet.SatsPerPad);
            into.BirdsLaunched = state.LaunchedMask;
            for (int i = 0; i < Slots; i++)
            {
                FleetSat s = fleet.Sat(i);
                ref OpsSlotRow row = ref into.Slots[i];
                bool any = s.Phase != SatPhase.None;
                row.Loadout = any ? OpsWire.Loadout(s.Kind, s.Bus, s.Rounds, s.AutoEvade) : (byte)0;
                row.Serial = any ? (byte)Math.Clamp(s.Serial, 0, 255) : (byte)0;
                row.OrbitAt = s.OrbitAt; row.RechargeEnd = s.RechargeEnd; row.BusyUntil = s.BusyUntil;
                row.DarkAt = any ? s.DarkAt : float.PositiveInfinity; row.HandoverUntil = s.HandoverUntil;
                into.Geo[i] = s.Phase == SatPhase.Orbit ? s.Geo : default;
            }
            into.Sites.Clear();
            for (int p = 0; p < Pads && into.Sites.Count < OpsWire.MaxSites; p++)
            {
                PadState ps = fleet.State(p);
                if (ps == PadState.None) continue;
                FleetPad pad = fleet.Pad(p);
                into.Sites.Add(new OpsSiteRow
                {
                    Slot = (byte)p, Tier = (byte)fleet.PadTier(p), Upgrading = pad.Upgrading,
                    State = Site(ps, pad.Placed), X = f.SiteX[p], Z = f.SiteZ[p], Phase = pad.Phase, PhaseEnd = pad.PhaseEnd,
                    Health = (byte)Mathf.RoundToInt(Mathf.Clamp01(pad.Health) * 100f), AutoRebuild = pad.AutoRebuild,
                    CoolingEnd = ps == PadState.Down ? pad.CoolingEnd : 0f
                });
            }
        }

        internal bool TryGetAscent(FactionHQ owner, int slot, float now, out float x, out float z, out float end)
        {
            x = z = end = 0f;
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace f)) return false;
            FleetSat sat = f.State.Fleet.Sat(slot);
            if (sat.Phase != SatPhase.Launching || now < sat.LiftOffAt || now >= sat.OrbitAt ||
                OrbitalLaunchRocket.Lost(f.Rockets[slot])) return false;
            x = (float)f.LaunchOrigins[slot].x;
            z = (float)f.LaunchOrigins[slot].z;
            end = sat.OrbitAt;
            return true;
        }

        /// <summary>Enemy pads: exact during countdown and ascent (LAUNCH DETECTED), else a 2 km grid cell.</summary>
        internal void CopyEnemySites(FactionHQ enemy, float now, List<OpsSiteRow> into)
        {
            if (enemy == null || into == null || !factions.TryGetValue(enemy, out FactionSpace f)) return;
            SpaceFleet fleet = f.State.Fleet;
            for (int p = 0; p < Pads && into.Count < OpsWire.MaxEnemySites; p++)
            {
                FleetPad pad = fleet.Pad(p);
                if (!pad.Placed) continue;
                // shortcut: exact only while launching; enemy radar cover and a spotted site vehicle are not modelled yet (design §3 Enemy view).
                bool exact = pad.Phase == PadPhase.Countdown || pad.Phase == PadPhase.Ascent;
                into.Add(new OpsSiteRow
                {
                    Slot = (byte)p, Tier = (byte)fleet.PadTier(p), State = Site(fleet.State(p), true), Phase = pad.Phase, Exact = exact,
                    X = exact ? f.SiteX[p] : Mathf.Round(f.SiteX[p] / EnemyFuzzMetres) * EnemyFuzzMetres,
                    Z = exact ? f.SiteZ[p] : Mathf.Round(f.SiteZ[p] / EnemyFuzzMetres) * EnemyFuzzMetres
                });
            }
        }

        private static SiteState Site(PadState state, bool placed) => state switch
        {
            PadState.Live => SiteState.Up,
            PadState.Damaged => SiteState.Damaged,
            PadState.Down => SiteState.Down,
            _ => placed ? SiteState.Rebuilding : SiteState.Building
        };

        internal bool TryWatchParts(FactionHQ owner, out SpaceState state, out SpaceObservations observations, out TaskedDesk desk)
        {
            state = null; observations = null; desk = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionSpace faction)) return false;
            state = faction.State; observations = faction.Observations; desk = faction.Tasked;
            return state != null && observations != null && desk != null;
        }

        internal void CopyFactions(List<FactionHQ> into)
        {
            into.Clear();
            foreach (var pair in factions) if (into.Count < MaximumFactions) into.Add(pair.Key);
        }

        internal string IntentFor(FactionHQ owner)
        {
            if (owner == null || !GameAccess.IsServer()) return IntentWords.Unknown;
            float t = Time.unscaledTime;
            if (intents.TryGetValue(owner, out IntentEntry known) && t < known.NextAt) return known.Words;
            string words = ReadIntent(owner);
            if (intents.Count < MaximumFactions || intents.ContainsKey(owner)) intents[owner] = new IntentEntry { Words = words, NextAt = t + 5f };
            return words;
        }

        private string ReadIntent(FactionHQ owner)
        {
            if (!ModuleServices.TryGet(out IEnemyIntentSource source) || (source is UnityEngine.Object unity && unity == null)) return IntentWords.Unknown;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return IntentWords.Unknown;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq == owner || hq.faction == null) continue;

                if (manager == null || manager.HumanCount(hq) > 0) continue;
                if (source.TryGetMainEffort(hq.faction.factionName, out string label)) return IntentWords.ForEnemy(0, label);
            }
            return IntentWords.Unknown;
        }

        private string LabelOf(FactionSpace faction, FactionHQ owner, ulong player)
        {
            if (faction.Labels.TryGetValue(player, out string known)) return known;
            string label = manager != null ? manager.PlayerLabel(owner, player) : "";

            if (label.Length > 0 && faction.Labels.Count < SpaceContacts.MaxPlayers)
                faction.Labels[player] = SpaceWire.Clean(label, SpaceWire.MaxMaker);
            return SpaceWire.Clean(label, SpaceWire.MaxMaker);
        }

        private int RadarDeadline(SpaceState state, float now)
        {
            if (manager == null || !manager.ActionEnabled(SupportActionId.Recon)) return SpaceWire.RadarUnavailable;
            float wait = state.ReadyIn(BirdTask.Scan, now);
            if (float.IsInfinity(wait)) return SpaceWire.RadarUnavailable;
            return wait <= 0.05f ? 0 : SpaceMirror.GateDeadline(now, wait);
        }

        internal bool TryGetDesk(FactionHQ owner, out TaskedDesk desk)
        {
            desk = owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.Tasked : null;
            return desk != null;
        }

        internal SpaceObservations ObservationsFor(FactionHQ owner) =>
            owner != null && factions.TryGetValue(owner, out FactionSpace faction) ? faction.Observations : null;

        internal int OpenWindow(FactionHQ owner, GlobalPosition point, float radius, BirdKind source,
            float minimumSpeed, float maximumSpeed) =>
            ObservationsFor(owner)?.Open(point, radius, source, minimumSpeed, maximumSpeed) ?? -1;

        internal SupportResult Overwatch(FactionHQ owner, GlobalPosition at, float radius, int units, float seconds, out int followed)
        {
            followed = 0;
            SpaceObservations observations = ObservationsFor(owner);
            if (observations == null) return SupportResult.CapabilityUnavailable;
            followed = observations.Follow(at, radius, units, seconds);
            return followed > 0 ? SupportResult.Accepted : SupportResult.NoMovers;
        }

        internal int OpenOptical(FactionHQ owner, GlobalPosition point, float baseRadius, out SupportResult refusal)
        {
            if (!OpticalRadius(owner, point, baseRadius, out float radius, out refusal)) return -1;
            int admitted = OpenWindow(owner, point, radius, BirdKind.Optical, 0f, float.MaxValue);
            if (admitted < 0) refusal = SupportResult.SpawnFailed;
            return admitted;
        }

        private static bool OpticalRadius(FactionHQ owner, GlobalPosition point, float baseRadius, out float radius, out SupportResult refusal)
        {
            refusal = SupportResult.Accepted; radius = 0f;
            bool known = SpaceSky.TrySample(point, out WeatherViewSample sky);
            OpticalVerdict verdict = SpaceFeedRules.Optical(known, sky);
            if (verdict != OpticalVerdict.Ok)
            {
                refusal = verdict == OpticalVerdict.NightUnavailable ? SupportResult.OpticalNight : SupportResult.SkyUnknown;
                return false;
            }

            float jam = CyberService.Active != null ? CyberService.Active.BirdOpticalFactor(owner) : 1f;
            radius = SpaceFeedRules.OpticalRadius(baseRadius, sky) * jam;
            return true;
        }

        internal SpaceObservations.OpenWalk BeginScan(FactionHQ owner, GlobalPosition point, float radius, bool radar, Func<bool> authorize = null, bool booked = false)
        {
            SpaceObservations observations = ObservationsFor(owner);
            if (observations == null) return null;
            if (radar) return observations.BeginOpen(point, radius, BirdKind.Radar, 0f,
                booked ? SpaceRevealWindow.AnySpeed : ReconAction.StationaryThreshold, authorize, booked);
            return OpticalRadius(owner, point, radius, out float optical, out _)
                ? observations.BeginOpen(point, optical, BirdKind.Optical, 0f, float.MaxValue, authorize, booked) : null;
        }

        private bool TryDesk(Player player, out TaskedDesk desk)
        {
            desk = null;
            if (!GameAccess.IsServer() || player == null || player.HQ == null || PlayerIdentity.Of(player) == PlayerIdentity.None ||
                manager == null || manager.Settings == null || !manager.Settings.Enabled.Value || !factions.TryGetValue(player.HQ, out FactionSpace faction)) return false;
            desk = faction.Tasked;
            return desk != null;
        }

        internal TaskedResult SendTasked(Player player, int[] markIds, int requestId) =>
            TryDesk(player, out TaskedDesk desk) ? desk.Send(PlayerIdentity.Of(player), requestId, markIds)
                : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal TaskedResult SendOrbitalIntel(Player player, int requestId, int contactId) =>
            TryDesk(player, out TaskedDesk desk) ? desk.SendOrbitalIntel(PlayerIdentity.Of(player), requestId, contactId)
                : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal TaskedResult ClaimTasked(Player player, int postId, int requestId, bool favorite = false) =>
            TryDesk(player, out TaskedDesk desk) ? desk.Claim(PlayerIdentity.Of(player), requestId, postId, favorite)
                : new TaskedResult(TaskedOutcome.Unavailable, postId, requestId);

        internal bool TryTaskedResult(Player player, int requestId, out TaskedResult result)
        {
            result = default;
            return TryDesk(player, out TaskedDesk desk) && desk.TryResult(PlayerIdentity.Of(player), requestId, out result);
        }

        internal void SubscribeTasked(FactionHQ owner, Action<ulong, int, TaskedResult> handler)
        {
            if (owner != null && handler != null && factions.TryGetValue(owner, out FactionSpace faction) && faction.Tasked != null)
                faction.Tasked.Resolved += handler;
        }

        internal bool FillFeed(Player viewer, bool rows, SpaceFeedState into, List<SpaceContact> reveals, List<SpaceMark> marks,
            List<TaskedPostInfo> posts)
        {
            coarse = true;
            try { return FillFeedCore(viewer, rows, into, reveals, marks, posts); }
            finally { coarse = false; }
        }

        private bool FillFeedCore(Player viewer, bool rows, SpaceFeedState into, List<SpaceContact> reveals, List<SpaceMark> marks,
            List<TaskedPostInfo> posts)
        {
            into.Active = false; into.Feed = false; into.Family = SpaceFamilyState.Dark;
            into.UplinksLive = 0; into.UplinksTotal = 0; into.LiveMarks = 0; into.Gate = TaskedOutcome.None; into.GateDetail = 0;
            into.NewestPost = 0; into.NewestAction = default; into.NewestTargets = 0; into.NewestWatchOfficer = false; into.NewestOwn = false;
            into.NewestMaker = ""; into.RadarReadyAt = 0; into.Intent = "";
            into.ClearRows();
            if (viewer == null || viewer.HQ == null || manager == null || !factions.TryGetValue(viewer.HQ, out FactionSpace faction) ||
                faction.Observations == null) return false;
            float now = SupportManager.MissionNow();
            if (!SpaceRules.MissionTime(now)) return false;
            SpaceContacts contacts = faction.Observations.Contacts;
            contacts.Prune(now);
            into.Active = true;
            into.Family = faction.State.Family(now);
            into.UplinksLive = (byte)faction.State.LiveUplinkCount;
            into.UplinksTotal = (byte)faction.State.UplinkCount;
            into.LiveMarks = (byte)Math.Min(SpaceContacts.MaxMarks, contacts.MarkCount);
            into.Gate = manager.TaskedGate(viewer, out int detail);
            detail = Math.Max(0, detail);

            into.GateDetail = into.Gate == TaskedOutcome.Cooldown ? SpaceMirror.GateDeadline(now, manager.ServerCooldownRemaining(viewer, SupportActionId.Artillery))
                : SpaceMirror.GateIsDeadline(into.Gate) ? SpaceMirror.GateDeadline(now, detail) : detail;
            ulong salt = manager.SpaceNet != null ? manager.SpaceNet.Salt : 0UL;
            ulong viewerId = PlayerIdentity.Of(viewer);
            into.RadarReadyAt = RadarDeadline(faction.State, now);
            string intent = IntentFor(viewer.HQ);
            into.Intent = IntentWords.IsKnown(intent) ? intent : "";
            if (faction.Tasked != null)
            {
                faction.Tasked.Board.Snapshot(now, posts);
                int newest = -1;
                for (int i = 0; i < posts.Count; i++) if (newest < 0 || posts[i].Call.Id > posts[newest].Call.Id) newest = i;
                if (newest >= 0)
                {
                    TaskedCall call = posts[newest].Call;
                    into.NewestPost = call.Id; into.NewestAction = call.Action;
                    into.NewestTargets = (byte)Math.Clamp(call.MarkCount, 1, TaskedBoard.MaxMarks);
                    into.NewestWatchOfficer = call.WatchOfficer;
                    into.NewestOwn = !call.WatchOfficer && call.Maker == viewerId;
                    into.NewestMaker = call.WatchOfficer || into.NewestOwn ? "" : LabelOf(faction, viewer.HQ, call.Maker);
                }
            }
            if (!rows) return true;
            into.Feed = true;
            contacts.CopyReveals(now, reveals);
            for (int i = 0; i < reveals.Count && into.Contacts.Count < SpaceWire.MaxContacts; i++)
            {
                SpaceContact c = reveals[i];

                if (!SpaceWire.Codable(c.X) || !SpaceWire.Codable(c.Z)) continue;

                ProbableClass probable = SpaceProbable.Of(c.Classification, c.Id, c.ObservationGeneration, salt, out byte percent, booked: c.IsBooked(now));
                into.Contacts.Add(new FeedContact { Id = c.Id, UnitId = faction.Observations.UnitIdOf(c, now), X = c.X, Z = c.Z,
                    Class = probable, Percent = percent, Moving = c.Moving, Booked = c.IsBooked(now), Source = c.Source, Expires = c.ExpiresAt });
            }
            contacts.CopyMarks(now, marks);
            for (int i = 0; i < marks.Count && into.Marks.Count < SpaceWire.MaxMarks; i++)
                if (SpaceWire.Codable(marks[i].X) && SpaceWire.Codable(marks[i].Z))
                    into.Marks.Add(new FeedMark { Id = marks[i].Id, X = marks[i].X, Z = marks[i].Z, Moving = marks[i].Moving,
                    Source = marks[i].Source, Expires = marks[i].ExpiresAt });
            if (faction.Tasked == null) return true;
            for (int i = 0; i < posts.Count && into.Posts.Count < SpaceWire.MaxPosts; i++)
            {
                TaskedCall call = posts[i].Call;
                bool own = !call.WatchOfficer && call.Maker == viewerId;
                const int price = 0, payoff = 0;

                var points = new FeedPoint[call.MarkCount];
                bool codable = points.Length > 0;
                for (int m = 0; m < points.Length && codable; m++)
                {
                    SpaceMark mark = call.MarkAt(m);
                    codable = SpaceWire.Codable(mark.X) && SpaceWire.Codable(mark.Z);
                    points[m] = new FeedPoint { X = mark.X, Z = mark.Z, Source = mark.Source };
                }
                if (!codable) continue;
                into.Posts.Add(new FeedPost { CallId = call.Id, Action = call.Action, WatchOfficer = call.WatchOfficer, Own = own,
                    Launching = posts[i].Launching, Points = points, Price = price, Payoff = payoff, Expires = call.ExpiresAt,
                    Claimant = posts[i].Held ? manager.PlayerLabel(viewer.HQ, posts[i].Holder) : "",
                    Maker = call.WatchOfficer || own ? "" : LabelOf(faction, viewer.HQ, call.Maker) });
            }
            return true;
        }

        internal bool TryHolder(FactionHQ owner, int callId, out ulong pilot)
        {
            pilot = 0;
            return owner != null && factions.TryGetValue(owner, out FactionSpace faction) && faction.Tasked != null &&
                faction.Tasked.TryHolder(callId, out pilot);
        }

        private void Update()
        {
            if (manager == null || manager.Settings == null || !manager.Settings.Enabled.Value)
            {
                if (factions.Count > 0) ResetForScene();
                if (Time.unscaledTime >= nextCleanup)
                {
                    nextCleanup = Time.unscaledTime + 1f;
                    spawner.RetryCleanup();
                }
                return;
            }
            if (!GameAccess.IsServer() || (GameManager.gameState != GameState.SinglePlayer &&
                GameManager.gameState != GameState.Multiplayer)) return;
            float now = SupportManager.MissionNow();

            foreach (var pair in factions)
            {
                try { pair.Value.Tasked?.Tick(); }
                catch (Exception e)
                {
                    if (Time.unscaledTime >= nextTaskedWarning)
                    {
                        nextTaskedWarning = Time.unscaledTime + 10f;
                        Plugin.Logger?.LogWarning("[Support.Tasked] Desk tick failed: " + e.Message);
                    }
                }
            }
            if (manager.Settings.WatchOfficerEnabled.Value)
            {
                try { watch.Tick(now); }
                catch (Exception e)
                {
                    if (Time.unscaledTime >= nextTaskedWarning)
                    {
                        nextTaskedWarning = Time.unscaledTime + 10f;
                        Plugin.Logger?.LogWarning("[Support.Overlord] Watch officer tick failed: " + e.Message);
                    }
                }
            }
            try { manager.SpaceNet?.Tick(); }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextTaskedWarning)
                {
                    nextTaskedWarning = Time.unscaledTime + 10f;
                    Plugin.Logger?.LogWarning("[Support.Space] Mirror poll failed: " + e.Message);
                }
            }
            if (ticking || !tickGate.Due(now, 1f, 0f)) return;
            TickAsync(now).Forget();
        }

        // Unity objects are main-thread only, so the 1 s tick is sliced over frames rather than moved to a worker thread.
        private async UniTaskVoid TickAsync(float now)
        {
            int run = tickRun;
            ticking = true;
            try
            {
                spawner.RetryCleanup();
                foreach (var pair in factions)
                    pair.Value.State.JamFactor = (CyberService.Active != null ? CyberService.Active.BirdCooldownFactor(pair.Key) : 1f) * (manager != null && manager.Fronts != null ? manager.Fronts.SpaceCooldownFactor(pair.Key) : 1f);
                var hqs = FactionRegistry.GetAllHQs();
                if (hqs == null) return;
                foreach (FactionHQ hq in new List<FactionHQ>(hqs))
                {
                    if (hq == null) continue;
                    if (!factions.TryGetValue(hq, out FactionSpace faction))
                    {
                        if (factions.Count >= MaximumFactions) continue;
                        faction = Open(hq);
                    }
                    Refresh(faction, now);
                    Step(hq, faction, now);
                    await UniTask.Yield();
                    if (run != tickRun) return;
                }
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextTaskedWarning) { nextTaskedWarning = Time.unscaledTime + 10f; Plugin.Logger?.LogWarning("[Support.Space] Tick failed: " + e.Message); }
            }
            finally { ticking = false; }
        }

        private FactionSpace Open(FactionHQ owner)
        {
            var links = new Unit[Pads];
            var faction = new FactionSpace { State = new SpaceState(Pads), Links = links, SiteX = new float[Pads], SiteZ = new float[Pads],
                Parent = new Airbase[Pads], View = Array.AsReadOnly(links), Observations = new SpaceObservations(owner) };
            faction.Tasked = manager != null ? manager.CreateTaskedDesk(this, owner, faction.Observations) : null;
            SeedGeo(owner, faction.State);
            ApplyCaps(faction.State.Fleet);
            factions.Add(owner, faction);
            SubscribeTasked(owner, (player, request, result) => { if (manager != null) manager.SpaceNet?.OnTaskedResolved(owner, player, request, result); });
            Plugin.Logger?.LogInfo("[Support.Space] " + owner.name + ": SPACE open, no pad and no satellite until built.");
            WarnCosts();
            return faction;
        }

        private FrontService Fronts => manager != null ? manager.Fronts : null;

        private float CostScale => manager != null && manager.Settings != null ? manager.Settings.ProgrammeCostScale.Value : 1f;

        // Host caps are re-read every tick; lowering one deletes nothing.
        private void ApplyCaps(SpaceFleet fleet)
        {
            if (manager == null || manager.Settings == null) return;
            fleet.PadCap = manager.Settings.SpacePadCap.Value;
            fleet.SatsPerPad = manager.Settings.SpaceSatsPerPad.Value;
            fleet.KineticCap = manager.Settings.SpaceKineticCap.Value;
        }

        private void WarnCosts()
        {
            if (costWarned || manager == null || manager.Settings == null) return;
            costWarned = true;
            float scale = FrontRules.Sane(CostScale);
            if (scale * 450f > manager.Settings.FrontSeed.Value)
                Plugin.Logger?.LogWarning("[Support.Space] Host: PROGRAMME COSTS x" + scale.ToString("0.00") + " makes a first pad and satellite cost more than the FRONT SEED.");
            float heavy = SpaceProgression.Cost(BirdKind.Kinetic, SatelliteBus.Agile, scale);
            if (heavy > FrontRules.BudgetCap)
                Plugin.Logger?.LogWarning("[Support.Space] Host: a HEAVY KINETIC costs " + heavy + ", over the " + FrontRules.BudgetCap + " front cap; it can never be funded.");
        }

        private static void Refresh(FactionSpace faction, float now) => faction.Observations?.Tick(now);

        /// <summary>The 1 s fleet tick: pads, held countdowns, phases, then the fleet's events turned into geo, logs, refunds and rows.</summary>
        private void Step(FactionHQ owner, FactionSpace f, float now)
        {
            SpaceState state = f.State;
            SpaceFleet fleet = state.Fleet;
            ApplyCaps(fleet);
            for (int i = 0; i < Slots; i++) f.Before[i] = fleet.Sat(i).Phase == SatPhase.Orbit ? fleet.Sat(i).Instance : 0;
            RefreshPads(owner, f, now);
            for (int i = 0; i < Slots; i++)
            {
                if (f.Before[i] == 0 || fleet.Sat(i).Instance == f.Before[i]) continue;
                int to = state.SlotOfInstance(f.Before[i]);
                if (to >= 0 && to != i) Log(owner, Name(fleet, to) + " re-homed to " + SpaceProgression.PadName(SpaceFleet.Home(to)) + " (auto).");
            }

            for (int i = 0; i < Slots; i++)
            {
                if (fleet.Sat(i).Phase == SatPhase.Launching && OrbitalLaunchRocket.Lost(f.Rockets[i]))
                {
                    Log(owner, Name(fleet, i) + " launch vehicle destroyed. Payload lost.");
                    RodGuard.Tell(owner, Name(fleet, i) + " LAUNCH VEHICLE DESTROYED");
                    fleet.AbortLaunch(i, now, turnaround: true);
                    ClearSlot(f, i);
                }
                if ((f.PendingCountdown & (1 << i)) == 0) continue;
                if (fleet.Sat(i).Phase != SatPhase.Queued) f.PendingCountdown &= ~(1 << i);
                else TryCountdown(owner, f, i, now);
            }

            FleetEvents ev = fleet.Tick(now);
            int stale = 0, built = 0;
            for (int i = 0; i < Slots; i++)
            {
                int bit = 1 << i;
                if ((ev.Orbited & bit) != 0)
                {
                    state.Arrive(i, f.HasStation[i], f.StationU[i], f.StationV[i], now);
                    Log(owner, Name(fleet, i) + " in orbit.");
                    float arming = fleet.Sat(i).RechargeEnd - now;
                    if (arming > 0f) Log(owner, Name(fleet, i) + " ARMING " + Mathf.CeilToInt(arming) + " s.");
                    if (f.HasStation[i]) watch.HoldStation(owner, i, now + Rest(fleet, i));
                    ClearSlot(f, i);
                }
                if ((ev.WentDark & bit) != 0)
                {
                    Log(owner, Name(fleet, i) + " DARK.");
                    RodGuard.Tell(owner, Name(fleet, i) + " WENT DARK · RE-HOME IT OR REBUILD " + SpaceProgression.PadName(SpaceFleet.Home(i)));
                }
                if ((ev.Linked & bit) != 0) Log(owner, Name(fleet, i) + " relinked.");
                if ((ev.Cancelled & bit) != 0)
                {
                    // A row whose build finished already left the book: refund what it paid; the rest are still rows there.
                    if ((f.PendingCountdown & bit) != 0) { if (f.Paid[i] > 0f && Fronts != null) Fronts.RefundSpace(owner, f.Paid[i], "PAD DOWN"); built |= bit; }
                    else stale |= bit;
                    ClearSlot(f, i);
                }
                if (fleet.Sat(i).Phase == SatPhase.None) ClearSlot(f, i);
            }
            if (stale != 0 && Fronts != null) Fronts.OnSlotsCancelled(owner, stale);

            for (int p = 0; p < Pads; p++)
                if (fleet.WantsRebuild(p, now) && CheckPad(owner, p + 1, false, 0f, 0f, out _, out bool inPlace) == FrontOutcome.None && inPlace && Fronts != null)
                    Fronts.QueueRebuild(owner, p, now);
        }

        private void RefreshPads(FactionHQ owner, FactionSpace f, float now)
        {
            SpaceFleet fleet = f.State.Fleet;
            for (int p = 0; p < Pads; p++)
            {
                if (!fleet.Live(p)) continue;
                bool captured = !Held(owner, f.Parent[p]);
                fleet.SetCaptured(p, captured);
                int bays = spawner.OperableBays(f.Sites[p], owner, fleet.LaunchBays(p), captured, out float health, out f.Links[p]);
                fleet.SetUsableBays(p, bays);
                float refund = fleet.SetPadHealth(p, health, now, CostScale);
                if (fleet.Live(p))
                {
                    for (int slot = p * SpaceProgression.MaxSatsPerPad; slot < (p + 1) * SpaceProgression.MaxSatsPerPad; slot++)
                    {
                        FleetSat sat = fleet.Sat(slot);
                        if (sat.Phase != SatPhase.Launching || now >= sat.LiftOffAt ||
                            (!captured && (bays & (1 << sat.Bay)) != 0)) continue;
                        Log(owner, Name(fleet, slot) + " launch scrubbed.");
                        refund += f.Paid[slot] * SpaceProgression.ScrubRefund;
                        fleet.AbortLaunch(slot, now, turnaround: false);
                        ClearSlot(f, slot);
                    }
                }
                if (refund > 0f && Fronts != null) Fronts.RefundSpace(owner, refund, "SCRUB");
                if (!fleet.Live(p)) Log(owner, SpaceProgression.PadName(p) + " LOST.");
            }
        }

        private static void SeedGeo(FactionHQ owner, SpaceState state)
        {
            float ownU = 0f, ownV = 0f, foeU = 0f, foeV = 0f; int own = 0, foe = 0;
            Vector2 span = TheaterFrame.Resolve();
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
                {
                    if (a == null || a.AttachedAirbase || a.UnitDestroyed() || a.CurrentHQ == null) continue;
                    GlobalPosition p = (a.center != null ? a.center : a.transform).GlobalPosition();
                    float u = GeoSpace.U(p.x, span.x), v = GeoSpace.V(p.z, span.y);
                    if (a.CurrentHQ == owner) { ownU += u; ownV += v; own++; } else { foeU += u; foeV += v; foe++; }
                }
            if (own == 0) { ownU = 0.35f; ownV = 0.5f; } else { ownU /= own; ownV /= own; }
            if (foe == 0) { foeU = 1f - ownU; foeV = 1f - ownV; } else { foeU /= foe; foeV /= foe; }
            var hu = new float[3]; var hv = new float[3];
            GeoSpace.Defaults(ownU, ownV, foeU, foeV, hu, hv);
            state.SetHomes(hu, hv);
        }

        internal GeoSpace.Refusal TryRelocate(FactionHQ owner, int slot, float u, float v, float now, out GeoBird after, bool holdStation = false)
        {
            after = default;
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace faction)) return GeoSpace.Refusal.Dead;
            GeoSpace.Refusal why = faction.State.RelocateSlot(slot, now, u, v);
            after = faction.State.SlotGeo(slot);
            if (why == GeoSpace.Refusal.None)
            {
                if (holdStation) watch.HoldStation(owner, slot, now + after.Duration + Rest(faction.State.Fleet, slot));
                Log(owner, Name(faction.State.Fleet, slot) + " transfers to node " + after.ToU.ToString("0.00") + "," + after.ToV.ToString("0.00") + " (reserve " + Mathf.RoundToInt(after.DeltaV) + " m/s).");
            }
            return why;
        }

        internal GeoSpace.Refusal TryRephase(FactionHQ owner, int slot, float shiftSeconds, float now, out GeoBird after, bool holdStation = false)
        {
            after = default;
            if (owner == null || !SlotOk(slot) || !factions.TryGetValue(owner, out FactionSpace faction)) return GeoSpace.Refusal.Dead;
            GeoSpace.Refusal why = faction.State.RephaseSlot(slot, now, shiftSeconds);
            after = faction.State.SlotGeo(slot);
            if (why == GeoSpace.Refusal.None && holdStation) watch.HoldStation(owner, slot, after.ArrivalAt + Rest(faction.State.Fleet, slot));
            return why;
        }

        private bool TryAround(FactionHQ owner, int pad, Vector3 origin, Airbase parent, float diagonal, out Candidate candidate)
        {
            var found = new List<Candidate>(1);
            CollectAround(owner, pad, origin, parent, diagonal, found, 1, requireRear: true);
            candidate = found.Count > 0 ? found[0] : default;
            return found.Count > 0;
        }

        private void CollectAround(FactionHQ owner, int pad, Vector3 origin, Airbase parent, float diagonal,
            List<Candidate> candidates, int limit, bool requireRear)
        {
            float exclusion = Mathf.Clamp(500f * Mathf.Clamp(diagonal / 150000f, 0.4f, 2.5f), 250f, 1000f);
            float radius = (parent != null ? parent.GetRadius() : 500f) + exclusion + 120f;
            for (int ring = 0; ring < 3; ring++)
                for (int step = 0; step < 12; step++)
                {
                    if (candidates.Count >= limit) return;
                    float angle = (step * 5 % 12) * Mathf.PI / 6f;
                    Vector3 desired = origin + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * (radius + ring * 240f);
                    float rear = 0f;
                    if ((requireRear && !RearScore(owner, desired, diagonal, out rear)) ||
                        !spawner.CanPlace(pad, desired.ToGlobalPosition(), parent)) continue;
                    candidates.Add(new Candidate(desired.ToGlobalPosition(), parent, rear));
                }
        }

        private static bool RearScore(FactionHQ owner, Vector3 desired, float diagonal, out float score)
        {
            score = 0f;
            if (ModuleServices.TryGet(out ITerritoryIngress territory))
            {
                GlobalPosition point = desired.ToGlobalPosition();
                if (territory.TryNearestEdge(owner.GetInstanceID(), point.x, point.z, out float x, out float z))
                {
                    float dx = point.x - x, dz = point.z - z;
                    score = Mathf.Sqrt(dx * dx + dz * dz);
                    return territory.TryGetHoldStrength(owner.GetInstanceID(), point.x, point.z, out float hold) &&
                        hold >= 0f && score <= Mathf.Max(40000f, diagonal * 0.25f);
                }
            }
            float nearest = float.PositiveInfinity;
            if (FactionRegistry.airbaseLookup != null)
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                {
                    if (airbase == null || airbase.disabled || airbase.center == null || airbase.CurrentHQ == null || airbase.CurrentHQ == owner) continue;
                    Vector3 delta = desired - airbase.center.position; delta.y = 0f;
                    nearest = Mathf.Min(nearest, delta.magnitude);
                }
            if (float.IsInfinity(nearest)) return true;
            score = nearest;

            return nearest * 0.5f <= Mathf.Max(40000f, diagonal * 0.25f);
        }
    }
}
