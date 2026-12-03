using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum PadState : byte { None, Building, Live, Damaged, Down }
    internal enum PadPhase : byte { Idle, Countdown, Ascent, Turnaround }
    internal enum SatPhase : byte { None, Queued, Launching, Orbit }

    internal struct FleetPad
    {
        public bool Placed, Building, Upgrading, AutoRebuild;
        public byte Tier;
        public float Health, PhaseEnd, LostAt;
        public PadPhase Phase;

        public float CoolingEnd => LostAt + SpaceProgression.RebuildCooling;
    }

    internal struct FleetSat
    {
        public SatPhase Phase;
        public BirdKind Kind;
        public SatelliteBus Bus;
        public int Serial, Rounds, Bay;
        public bool AutoEvade;
        // RechargeEnd is pushed back by the time spent DARK (recharge paused).
        public float Fuel, RechargeEnd, BusyUntil, LiftOffAt, OrbitAt, DarkAt, HandoverUntil;
        // Orbit track and the runtime instance id; Move copies both with the rest of the struct.
        public GeoBird Geo;
        public int Instance;
    }

    /// <summary>Slot bits (1 &lt;&lt; slot) of what one Tick resolved.</summary>
    internal readonly struct FleetEvents
    {
        public readonly int Orbited, WentDark, Linked, Cancelled;

        public FleetEvents(int orbited, int wentDark, int linked, int cancelled)
        { Orbited = orbited; WentDark = wentDark; Linked = linked; Cancelled = cancelled; }
    }

    /// <summary>One faction's SPACE infrastructure: 3 pads, 9 satellite slots, home pad = slot / 3 (design §3). Pure; time passed in.</summary>
    internal sealed class SpaceFleet
    {
        private const int PerPad = SpaceProgression.MaxSatsPerPad;
        private struct BayStatus
        {
            public PadPhase Phase;
            public float Until;
            public float AscentSeconds;
            public float TurnaroundSeconds;
        }

        private readonly FleetPad[] pads = new FleetPad[SpaceProgression.MaxPads];
        private readonly BayStatus[,] bays = new BayStatus[SpaceProgression.MaxPads, SpaceProgression.MaxLaunchBays];
        private readonly int[] usableBays = new int[SpaceProgression.MaxPads];
        private readonly FleetSat[] sats = new FleetSat[SpaceProgression.SlotCount];
        private readonly bool[] captured = new bool[SpaceProgression.MaxPads];
        private readonly float[] capturedAt = new float[SpaceProgression.MaxPads];
        private int padCap, satsPerPad, kineticCap;
        private float lastTick;

        public SpaceFleet(int padCap = SpaceProgression.MaxPads, int satsPerPad = PerPad, int kineticCap = SpaceProgression.MaxKinetic)
        {
            PadCap = padCap; SatsPerPad = satsPerPad; KineticCap = kineticCap;
            for (int p = 0; p < pads.Length; p++) pads[p].AutoRebuild = true;
        }

        // Lowering a host cap mid-mission deletes nothing; it only stops new pads and launches.
        public int PadCap { get => padCap; set => padCap = SpaceProgression.HostPadCap(value); }
        public int SatsPerPad { get => satsPerPad; set => satsPerPad = SpaceProgression.HostSatsPerPad(value); }
        public int KineticCap { get => kineticCap; set => kineticCap = SpaceProgression.HostKineticCap(value); }

        public bool FirstPadUsed { get; private set; }
        public float ArmingUntil { get; private set; } = float.NegativeInfinity;

        public float LastTick => lastTick;
        public FleetPad Pad(int pad) => pads[pad];
        public FleetSat Sat(int slot) => sats[slot];
        public static int Home(int slot) => slot / PerPad;

        // ---- pads ----

        public PadState State(int pad)
        {
            FleetPad p = pads[pad];
            return p.Building ? PadState.Building : !p.Placed ? PadState.None : p.Health <= 0f ? PadState.Down :
                p.Health <= SpaceRules.DamagedHealth ? PadState.Damaged : PadState.Live;
        }

        public bool Live(int pad) => State(pad) == PadState.Live || State(pad) == PadState.Damaged;
        public int LivePads { get { int n = 0; for (int p = 0; p < pads.Length; p++) if (Live(p)) n++; return n; } }
        public int PadTier(int pad) => pad >= 0 && pad < pads.Length ? (pads[pad].Tier > 0 ? pads[pad].Tier : (pads[pad].Placed ? 1 : 0)) : 0;
        public int HighestLiveTier { get { int best = 0; for (int p = 0; p < pads.Length; p++) if (Live(p)) best = Math.Max(best, PadTier(p)); return best; } }
        public int LaunchBays(int pad) => SpaceProgression.LaunchBaysForTier(Math.Max(1, PadTier(pad)));
        public int PadSatsCap(int pad) => Live(pad) ? SpaceProgression.SatsForTier(PadTier(pad), satsPerPad) : 0;
        public int Load(int pad) { int n = 0; for (int i = 0; i < PerPad; i++) if (sats[pad * PerPad + i].Phase != SatPhase.None) n++; return n; }
        // A captured pad cannot launch, so it takes no new work (AUTO, re-home and the auto re-home skip it too).
        public int Room(int pad) => Live(pad) && !captured[pad] ? Math.Max(0, PadSatsCap(pad) - Load(pad)) : 0;
        public int FreeRoom { get { int n = 0; for (int p = 0; p < pads.Length; p++) n += Room(p); return n; } }
        public int Capacity { get { int n = 0; for (int p = 0; p < pads.Length; p++) n += PadSatsCap(p); return n; } }
        public int FirstPad(PadState state) { for (int p = 0; p < pads.Length; p++) if (State(p) == state) return p; return -1; }

        public int NextPadSlot() { for (int p = 0; p < padCap; p++) if (State(p) == PadState.None) return p; return -1; }

        public float PadPrice(int pad, float scale) => SpaceProgression.PadPrice(pad, !FirstPadUsed, scale);

        /// <summary>Live pad with most room, undamaged first, lowest slot on ties; -1 when none fits.</summary>
        public int AutoPad(BirdKind kind = BirdKind.Optical, SatelliteBus bus = SatelliteBus.Balanced)
        {
            bool needT2 = SpaceProgression.RequiresComplexTier2(kind, bus);
            int best = -1, bestScore = 0;
            for (int p = 0; p < pads.Length; p++)
            {
                if (Room(p) <= 0 || (needT2 && PadTier(p) < 2)) continue;
                int score = Room(p) + (State(p) == PadState.Live ? 10 : 0) + PadTier(p) * 2;
                if (score > bestScore) { best = p; bestScore = score; }
            }
            return best;
        }

        public bool CanUpgradePad(int pad) => pad >= 0 && pad < padCap && Live(pad) && !captured[pad] && !pads[pad].Building && !pads[pad].Upgrading && PadTier(pad) < SpaceProgression.MaxPadTier;

        public FrontOutcome UpgradePad(int pad)
        {
            if (pad < 0 || pad >= padCap || !Live(pad)) return FrontOutcome.NoPad;
            if (captured[pad]) return FrontOutcome.PadBusy;
            if (pads[pad].Upgrading) return FrontOutcome.AlreadyQueued;
            if (PadTier(pad) >= SpaceProgression.MaxPadTier) return FrontOutcome.UplinksMax;
            pads[pad].Upgrading = true;
            return FrontOutcome.Ok;
        }

        public void CancelUpgrade(int pad) { if (pad >= 0 && pad < pads.Length) pads[pad].Upgrading = false; }

        public bool PadUpgraded(int pad, float now)
        {
            if (pad < 0 || pad >= pads.Length || !Live(pad)) { CancelUpgrade(pad); return false; }
            ref FleetPad p = ref pads[pad];
            p.Upgrading = false;
            int next = Math.Min(SpaceProgression.MaxPadTier, Math.Max(1, PadTier(pad)) + 1);
            p.Tier = (byte)next;
            p.Health = 1f;
            usableBays[pad] = (1 << SpaceProgression.LaunchBaysForTier(next)) - 1;
            UpdatePadPhase(pad);
            for (int i = 0; i < PerPad; i++) Relink(pad * PerPad + i, now);
            return true;
        }

        public FrontOutcome BuildPad(int pad)
        {
            if (pad < 0 || pad >= padCap || State(pad) != PadState.None) return FrontOutcome.UplinksMax;
            pads[pad].Building = true;
            return FrontOutcome.Ok;
        }

        /// <summary>Queue a rebuild of a DOWN slot (50 % price, or full price at a new spot: the caller prices it).</summary>
        public FrontOutcome Rebuild(int pad, float now)
        {
            if (pad < 0 || pad >= pads.Length || State(pad) != PadState.Down) return FrontOutcome.NoPad;
            if (now < pads[pad].CoolingEnd) return FrontOutcome.PadCooling;
            pads[pad].Building = true;
            return FrontOutcome.Ok;
        }

        public bool WantsRebuild(int pad, float now) => pads[pad].AutoRebuild && State(pad) == PadState.Down && now >= pads[pad].CoolingEnd;
        public void SetAutoRebuild(int pad, bool on) => pads[pad].AutoRebuild = on;

        /// <summary>Build row cancelled: the slot returns to what it was (empty or DOWN).</summary>
        public void CancelPad(int pad) => pads[pad].Building = false;

        /// <summary>Build or rebuild finished: the pad is live at Tier 1 and relinks every satellite homed on it.</summary>
        public void PadBuilt(int pad, float now)
        {
            ref FleetPad p = ref pads[pad];
            p.Building = false; p.Upgrading = false; p.Placed = true; p.Health = 1f;
            p.Tier = Math.Max((byte)1, p.Tier);
            int bayCount = SpaceProgression.LaunchBaysForTier(p.Tier);
            usableBays[pad] = (1 << bayCount) - 1;
            for (int bay = 0; bay < bayCount; bay++)
                if (bays[pad, bay].Phase != PadPhase.Ascent) bays[pad, bay] = default;
            UpdatePadPhase(pad);
            captured[pad] = false;
            if (pad == 0) FirstPadUsed = true;
            for (int i = 0; i < PerPad; i++) Relink(pad * PerPad + i, now);
        }

        /// <summary>Returns the scrub refund when this drop to 0 % lost the pad.</summary>
        public float SetPadHealth(int pad, float health, float now, float costScale = 1f)
        {
            if (!Live(pad)) return 0f;
            float h = Math.Clamp(float.IsFinite(health) ? health : 0f, 0f, 1f);
            if (h <= 0f) return PadLost(pad, now, costScale);
            pads[pad].Health = captured[pad] ? Math.Min(h, SpaceRules.DamagedHealth) : h;
            return 0f;
        }

        /// <summary>Airbase captured: the pad stays a target but is DAMAGED at best and cannot launch.</summary>
        public bool Captured(int pad) => captured[pad];

        public void SetCaptured(int pad, bool on)
        {
            if (on && !captured[pad]) capturedAt[pad] = lastTick;
            captured[pad] = on;
            if (on && Live(pad)) pads[pad].Health = Math.Min(pads[pad].Health, SpaceRules.DamagedHealth);
        }

        /// <summary>
        /// Pad goes DOWN: a countdown is scrubbed (50 % refund returned), an ascent flies on, orbiting satellites are
        /// auto re-homed into free room (sensors first, then fuel) and everything left homed here starts its grace.
        /// </summary>
        public float PadLost(int pad, float now, float costScale = 1f)
        {
            if (!Live(pad)) return 0f;
            ref FleetPad p = ref pads[pad];
            float refund = 0f;
            for (int i = 0; i < PerPad; i++)
            {
                ref FleetSat s = ref sats[pad * PerPad + i];
                if (s.Phase == SatPhase.Launching && now < s.LiftOffAt)
                {
                    refund += SpaceProgression.Cost(s.Kind, s.Bus, costScale) * SpaceProgression.ScrubRefund;
                    s = default;
                }
            }
            p.Health = 0f; p.LostAt = now; p.Upgrading = false;
            int bayCount = LaunchBays(pad);
            p.Tier = 0;
            usableBays[pad] = 0;
            for (int bay = 0; bay < bayCount; bay++)
                if (bays[pad, bay].Phase != PadPhase.Ascent) bays[pad, bay] = default;
            UpdatePadPhase(pad);

            for (;;)
            {
                int best = -1;
                for (int i = 0; i < PerPad; i++)
                {
                    int slot = pad * PerPad + i;
                    if (sats[slot].Phase == SatPhase.Orbit && float.IsPositiveInfinity(sats[slot].DarkAt) &&
                        (best < 0 || SpaceProgression.RehomeRank(sats[slot].Kind, sats[slot].Fuel) > SpaceProgression.RehomeRank(sats[best].Kind, sats[best].Fuel)))
                        best = slot;
                }
                int to = AutoPad();
                if (best < 0 || to < 0) break;
                Move(best, to, now);
            }
            for (int i = 0; i < PerPad; i++)
            {
                ref FleetSat s = ref sats[pad * PerPad + i];
                if (s.Phase == SatPhase.Launching || s.Phase == SatPhase.Orbit) s.DarkAt = Math.Min(s.DarkAt, now + SpaceRules.DarkGraceSeconds);
            }
            return refund;
        }

        // ---- satellites ----

        public int Count(BirdKind kind) { int n = 0; foreach (FleetSat s in sats) if (s.Phase != SatPhase.None && s.Kind == kind) n++; return n; }
        public int Occupied { get { int n = 0; foreach (FleetSat s in sats) if (s.Phase != SatPhase.None) n++; return n; } }
        public int Limit(BirdKind kind) => kind == BirdKind.Kinetic ? SpaceProgression.KineticLimit(LivePads, kineticCap) : SpaceProgression.Payload(kind).Limit;

        public bool Dark(int slot, float now) => sats[slot].Phase != SatPhase.None && now >= sats[slot].DarkAt;
        public bool InGrace(int slot, float now) => sats[slot].Phase != SatPhase.None && float.IsFinite(sats[slot].DarkAt) && now < sats[slot].DarkAt;
        public bool InHandover(int slot, float now) => sats[slot].Phase == SatPhase.Orbit && now < sats[slot].HandoverUntil;
        public int DarkOn(int pad, float now) { int n = 0; for (int i = 0; i < PerPad; i++) if (Dark(pad * PerPad + i, now)) n++; return n; }

        public bool Ready(int slot, float now)
        {
            FleetSat s = sats[slot];
            return s.Phase == SatPhase.Orbit && !Dark(slot, now) && !InHandover(slot, now) && now >= s.BusyUntil && now >= s.RechargeEnd &&
                (SpaceProgression.Payload(s.Kind).Unlimited || s.Rounds > 0);
        }

        public int FirstSat(SatPhase phase) { for (int i = 0; i < sats.Length; i++) if (sats[i].Phase == phase) return i; return -1; }

        /// <summary>The in-grace satellite closest to going dark, or -1.</summary>
        public int GraceSlot(float now)
        {
            int best = -1;
            for (int i = 0; i < sats.Length; i++) if (InGrace(i, now) && (best < 0 || sats[i].DarkAt < sats[best].DarkAt)) best = i;
            return best;
        }

        public int NextSerial(BirdKind kind)
        {
            for (int n = 1; ; n++)
            {
                bool used = false;
                foreach (FleetSat s in sats) used |= s.Phase != SatPhase.None && s.Kind == kind && s.Serial == n;
                if (!used) return n;
            }
        }

        /// <summary>Design §3 launch check, in order. <paramref name="padChoice"/>: 0 = AUTO, 1..3 = PAD-n.</summary>
        public FrontOutcome CanLaunch(BirdKind kind, SatelliteBus bus, int padChoice, out int pad)
        {
            pad = -1;
            if ((int)kind >= SpaceRules.BirdCount || bus > SatelliteBus.Wideband || padChoice < 0 || padChoice > SpaceProgression.MaxPads)
                return FrontOutcome.NotAProgramme;
            if (LivePads == 0 || (padChoice > 0 && !Live(padChoice - 1))) return FrontOutcome.NoPad;
            pad = padChoice > 0 ? padChoice - 1 : AutoPad();
            if (pad < 0 || Room(pad) == 0) { pad = -1; return FrontOutcome.PadFull; }
            if (Occupied >= padCap * satsPerPad) return FrontOutcome.BirdsUp;
            if (Count(kind) >= Limit(kind)) return FrontOutcome.KindUp;
            if (kind == BirdKind.Kinetic && !SpaceProgression.Drive(bus).Kinetic) return FrontOutcome.DriverTooLight;
            bool needT2 = SpaceProgression.RequiresComplexTier2(kind, bus);
            if (needT2 && (padChoice > 0 ? PadTier(padChoice - 1) < 2 : HighestLiveTier < 2)) { pad = -1; return FrontOutcome.NeedsTier2Pad; }
            if (padChoice == 0 && needT2)
            {
                pad = AutoPad(kind, bus);
                if (pad < 0 || Room(pad) == 0) { pad = -1; return FrontOutcome.PadFull; }
            }
            if (kind == BirdKind.Kinetic && !SensorUp()) return FrontOutcome.NeedsSensor;
            return FrontOutcome.Ok;
        }

        /// <summary>Reserves a slot for a queued row (it counts toward its pad's load from now on).</summary>
        public FrontOutcome Launch(BirdKind kind, SatelliteBus bus, int padChoice, out int slot)
        {
            slot = -1;
            FrontOutcome o = CanLaunch(kind, bus, padChoice, out int pad);
            if (o != FrontOutcome.Ok) return o;
            slot = FreeSlot(pad);
            sats[slot] = new FleetSat
            {
                Phase = SatPhase.Queued, Kind = kind, Bus = bus, Serial = NextSerial(kind), Rounds = SpaceProgression.Payload(kind).Rounds,
                AutoEvade = true, Fuel = 100f, DarkAt = float.PositiveInfinity, OrbitAt = float.PositiveInfinity
            };
            return FrontOutcome.Ok;
        }

        /// <summary>The row finished building: its home pad counts down (30 s, 45 s damaged), then 40 s ascent.</summary>
        public FrontOutcome BeginCountdown(int slot, float now)
        {
            if (sats[slot].Phase != SatPhase.Queued) return FrontOutcome.NotQueued;
            // Design §3: the kinetic checks are re-run at launch (the slot itself already counts once).
            if (sats[slot].Kind == BirdKind.Kinetic && Count(BirdKind.Kinetic) - 1 >= Limit(BirdKind.Kinetic)) return FrontOutcome.KindUp;
            if (sats[slot].Kind == BirdKind.Kinetic && !SensorUp()) return FrontOutcome.NeedsSensor;
            int pad = Home(slot);
            if (!Live(pad)) return FrontOutcome.NoPad;
            if (captured[pad]) return FrontOutcome.PadBusy;
            int tier = Math.Max(1, PadTier(pad));
            int bay = 0;
            int bayCount = SpaceProgression.LaunchBaysForTier(tier);
            while (bay < bayCount && ((usableBays[pad] & (1 << bay)) == 0 || bays[pad, bay].Phase != PadPhase.Idle)) bay++;
            if (bay == bayCount) return FrontOutcome.PadBusy;
            float liftOff = now + SpaceProgression.CountdownForTier(tier, State(pad) == PadState.Damaged);
            bays[pad, bay] = new BayStatus
            {
                Phase = PadPhase.Countdown, Until = liftOff,
                AscentSeconds = SpaceProgression.AscentSeconds,
                TurnaroundSeconds = SpaceProgression.TurnaroundForTier(tier)
            };
            sats[slot].Phase = SatPhase.Launching;
            sats[slot].Bay = bay;
            sats[slot].LiftOffAt = liftOff;
            sats[slot].OrbitAt = liftOff + SpaceProgression.AscentSeconds;
            UpdatePadPhase(pad);
            return FrontOutcome.Ok;
        }

        public bool BayIdle(int pad, int bay) => pad >= 0 && pad < pads.Length && bay >= 0 && bay < LaunchBays(pad) &&
            Live(pad) && !captured[pad] && (usableBays[pad] & (1 << bay)) != 0 && bays[pad, bay].Phase == PadPhase.Idle;

        public PadPhase BayPhase(int pad, int bay) => pad >= 0 && pad < pads.Length && bay >= 0 && bay < SpaceProgression.MaxLaunchBays ? bays[pad, bay].Phase : PadPhase.Idle;
        public float BayUntil(int pad, int bay) => pad >= 0 && pad < pads.Length && bay >= 0 && bay < SpaceProgression.MaxLaunchBays ? bays[pad, bay].Until : 0f;

        /// <summary>Reserves an idle pad bay for a Ground ASAT direct-ascent interceptor launch.</summary>
        public FrontOutcome BeginAsatCountdown(int padChoice, float now, out int pad, out int bay, out float liftOffAt, out float ascentEndAt)
        {
            pad = -1; bay = -1; liftOffAt = ascentEndAt = 0f;
            if (padChoice < 0 || padChoice > SpaceProgression.MaxPads) return FrontOutcome.BadAmount;
            if (LivePads == 0 || (padChoice > 0 && !Live(padChoice - 1))) return FrontOutcome.NoPad;
            if (padChoice > 0)
            {
                int p = padChoice - 1;
                if (captured[p]) return FrontOutcome.PadBusy;
                for (int b = 0; b < LaunchBays(p); b++)
                    if (BayIdle(p, b)) { pad = p; bay = b; break; }
            }
            else
            {
                int bestTier = -1;
                for (int p = 0; p < pads.Length; p++)
                {
                    if (!Live(p) || captured[p]) continue;
                    int t = PadTier(p);
                    if (t <= bestTier) continue;
                    for (int b = 0; b < LaunchBays(p); b++)
                        if (BayIdle(p, b)) { pad = p; bay = b; bestTier = t; break; }
                }
            }
            if (pad < 0 || bay < 0) return FrontOutcome.PadBusy;
            int tier = Math.Max(1, PadTier(pad));
            liftOffAt = now + SpaceProgression.AsatCountdownForTier(tier, State(pad) == PadState.Damaged);
            ascentEndAt = liftOffAt + SpaceProgression.AsatAscentSeconds;
            bays[pad, bay] = new BayStatus
            {
                Phase = PadPhase.Countdown, Until = liftOffAt,
                AscentSeconds = SpaceProgression.AsatAscentSeconds,
                TurnaroundSeconds = SpaceProgression.TurnaroundForTier(tier)
            };
            UpdatePadPhase(pad);
            return FrontOutcome.Ok;
        }

        public bool AsatBayOperable(int pad, int bay, float now) =>
            pad >= 0 && pad < pads.Length && bay >= 0 && bay < SpaceProgression.MaxLaunchBays &&
            Live(pad) && !captured[pad] && (usableBays[pad] & (1 << bay)) != 0;

        public void AbortAsatBay(int pad, int bay, float now, bool turnaround)
        {
            if (pad < 0 || pad >= pads.Length || bay < 0 || bay >= SpaceProgression.MaxLaunchBays) return;
            bays[pad, bay] = turnaround && Live(pad)
                ? new BayStatus { Phase = PadPhase.Turnaround, Until = now + SpaceProgression.TurnaroundForTier(PadTier(pad)) }
                : default;
            UpdatePadPhase(pad);
        }

        public void SetUsableBays(int pad, int mask) => usableBays[pad] = mask;

        public void AbortLaunch(int slot, float now, bool turnaround)
        {
            FleetSat sat = sats[slot];
            if (sat.Phase != SatPhase.Launching) return;
            int pad = Home(slot);
            bays[pad, sat.Bay] = turnaround
                ? new BayStatus { Phase = PadPhase.Turnaround, Until = now + SpaceProgression.TurnaroundForTier(PadTier(pad)) }
                : default;
            sats[slot] = default;
            UpdatePadPhase(pad);
        }

        private void UpdatePadPhase(int pad)
        {
            ref FleetPad site = ref pads[pad];
            site.Phase = PadPhase.Idle;
            site.PhaseEnd = 0f;
            int count = LaunchBays(pad);
            for (int bay = 0; bay < count; bay++)
            {
                BayStatus candidate = bays[pad, bay];
                // Surface the next launch event ahead of either bay's turnaround.
                if (PhasePriority(candidate.Phase) < PhasePriority(site.Phase) ||
                    (candidate.Phase == site.Phase && candidate.Until < site.PhaseEnd))
                {
                    site.Phase = candidate.Phase;
                    site.PhaseEnd = candidate.Until;
                }
            }
        }

        private static int PhasePriority(PadPhase phase) => phase == PadPhase.Idle ? int.MaxValue : (int)phase;

        /// <summary>Move a queued row or an orbiting satellite (healthy, in grace or dark) to a live pad with room; 30 s handover in orbit.</summary>
        public FrontOutcome Rehome(int slot, int pad, float now, out int newSlot)
        {
            newSlot = slot;
            SatPhase phase = sats[slot].Phase;
            if (phase == SatPhase.None) return FrontOutcome.BirdLost;
            if (phase == SatPhase.Launching) return FrontOutcome.PadBusy;
            if (pad == Home(slot) && Live(pad)) return FrontOutcome.Ok;
            if (pad < 0 || pad >= pads.Length || Room(pad) == 0) return FrontOutcome.NoFreePad;
            newSlot = Move(slot, pad, now);
            return FrontOutcome.Ok;
        }

        /// <summary>Burns up and frees the place. A kinetic leaves its remaining recharge as ARMING debt for the next one.</summary>
        public FrontOutcome Deorbit(int slot, float now, bool enemyAsatActive)
        {
            if (sats[slot].Phase != SatPhase.Orbit) return FrontOutcome.BirdLost;
            if (Dark(slot, now)) return FrontOutcome.SatDark;
            if (enemyAsatActive) return FrontOutcome.DeorbitBlocked;
            if (sats[slot].Kind == BirdKind.Kinetic) ArmingUntil = Math.Max(ArmingUntil, sats[slot].RechargeEnd);
            sats[slot] = default;
            return FrontOutcome.Ok;
        }

        /// <summary>Killed by the enemy, or its queued row cancelled: frees the place, passes nothing on.</summary>
        public void Remove(int slot) => sats[slot] = default;

        /// <summary>Use the payload: busy, then recharge × damaged home pad × jam [1, 4]; a kinetic spends a round.</summary>
        public FrontOutcome Fire(int slot, float now, float jam = 1f)
        {
            if (sats[slot].Phase != SatPhase.Orbit) return FrontOutcome.BirdLost;
            if (Dark(slot, now)) return FrontOutcome.SatDark;
            if (!Ready(slot, now)) return FrontOutcome.Unavailable;
            ref FleetSat s = ref sats[slot];
            PayloadStats stats = SpaceProgression.Payload(s.Kind);
            float factor = (State(Home(slot)) == PadState.Damaged ? SpaceRules.DamagedCooldownFactor : 1f) * (float.IsFinite(jam) ? Math.Clamp(jam, 1f, 4f) : 1f);
            s.BusyUntil = now + stats.Busy;
            s.RechargeEnd = now + stats.Recharge * factor;
            if (!stats.Unlimited) s.Rounds--;
            return FrontOutcome.Ok;
        }

        public float RechargeLeft(int slot, float now) => Math.Max(0f, sats[slot].RechargeEnd - now);

        public void SetFuel(int slot, float fuel) => sats[slot].Fuel = Math.Clamp(float.IsFinite(fuel) ? fuel : 0f, 0f, 100f);
        public void SetGeo(int slot, in GeoBird g) { sats[slot].Geo = g; SetFuel(slot, g.Fuel); }
        public void SetInstance(int slot, int instance) => sats[slot].Instance = instance;
        public void SetAutoEvade(int slot, bool on) => sats[slot].AutoEvade = on;

        // Client mirror (SpaceTabText.Mirror): rebuilt from the OPS wire every refresh, no checks.
        public void Restore(int pad, in FleetPad p) => pads[pad] = p;
        public void Restore(int slot, in FleetSat s) => sats[slot] = s;
        public void Restore(bool firstPadUsed, float now) { FirstPadUsed = firstPadUsed; lastTick = now; }

        /// <summary>Pad phases, orbit arrival (ARMING), recharge (paused while dark), grace → DARK, handover end, stale rows on DOWN or captured pads.</summary>
        public FleetEvents Tick(float now)
        {
            float last = lastTick;
            lastTick = Math.Max(lastTick, now);
            for (int p = 0; p < pads.Length; p++)
            {
                int bayCount = LaunchBays(p);
                for (int bay = 0; bay < bayCount; bay++)
                {
                    ref BayStatus status = ref bays[p, bay];
                    while (status.Phase != PadPhase.Idle && now >= status.Until)
                    {
                        float ascent = status.AscentSeconds > 0f ? status.AscentSeconds : SpaceProgression.AscentSeconds;
                        float turn = status.TurnaroundSeconds > 0f ? status.TurnaroundSeconds : SpaceProgression.TurnaroundForTier(PadTier(p));
                        if (status.Phase == PadPhase.Countdown) { status.Phase = PadPhase.Ascent; status.Until += ascent; }
                        else if (status.Phase == PadPhase.Ascent) { status.Phase = PadPhase.Turnaround; status.Until += turn; }
                        else status = default;
                    }
                }
                UpdatePadPhase(p);
            }
            int orbited = 0, dark = 0, linked = 0, cancelled = 0;
            for (int i = 0; i < sats.Length; i++)
            {
                ref FleetSat s = ref sats[i];
                int bit = 1 << i;
                int home = Home(i);
                if (s.Phase == SatPhase.Queued && ((State(home) == PadState.Down && now >= pads[home].LostAt + SpaceProgression.RowWaitSeconds) ||
                    (captured[home] && now >= capturedAt[home] + SpaceProgression.RowWaitSeconds)))
                {
                    s = default; cancelled |= bit; continue;
                }
                if (s.Phase == SatPhase.Launching && now >= s.OrbitAt)
                {
                    s.Phase = SatPhase.Orbit; orbited |= bit;
                    s.RechargeEnd = s.Kind == BirdKind.Kinetic ? ArmingUntil : 0f;
                }
                if (s.Phase == SatPhase.None) continue;
                if (s.DarkAt > last && s.DarkAt <= now) dark |= bit;
                if (s.Phase != SatPhase.Orbit) continue;
                Pause(ref s, Math.Max(last, s.DarkAt), now);
                if (s.HandoverUntil > last && s.HandoverUntil <= now) linked |= bit;
            }
            return new FleetEvents(orbited, dark, linked, cancelled);
        }

        // An in-grace sensor still works (design: grace = "works 120 s more"); only DARK ones stop counting.
        private bool SensorUp()
        {
            for (int i = 0; i < sats.Length; i++)
                if (sats[i].Phase == SatPhase.Orbit && SpaceProgression.Sensor(sats[i].Kind) && lastTick < sats[i].DarkAt) return true;
            return false;
        }

        private void Relink(int slot, float now)
        {
            ref FleetSat s = ref sats[slot];
            if (s.Phase == SatPhase.Orbit) Pause(ref s, Math.Max(lastTick, s.DarkAt), now);
            s.DarkAt = float.PositiveInfinity;
        }

        private static void Pause(ref FleetSat s, float from, float to)
        {
            if (to > from && s.RechargeEnd > from) s.RechargeEnd += to - from;
        }

        private int FreeSlot(int pad) { for (int i = 0; i < PerPad; i++) if (sats[pad * PerPad + i].Phase == SatPhase.None) return pad * PerPad + i; return -1; }

        private int Move(int slot, int pad, float now)
        {
            int to = FreeSlot(pad);
            sats[to] = sats[slot];
            sats[slot] = default;
            Relink(to, now);
            if (sats[to].Phase == SatPhase.Orbit) sats[to].HandoverUntil = now + SpaceProgression.HandoverSeconds;
            return to;
        }
    }
}
