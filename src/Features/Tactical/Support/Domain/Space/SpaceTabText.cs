using System;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum SatChip : byte { None, Queued, Launching, Ready, Busy, Recharge, Arming, Moving, Handover, DarkIn, Dark, Stranded, Spent, Asat }

    /// <summary>OPS SPACE tab text (design §4): the client fleet mirror, step, chips, lock and refusal lines. Pure; time passed in.</summary>
    internal static class SpaceTabText
    {
        public static readonly string[] Steps = { "SITE", "DRIVE", "PAYLOAD", "LAUNCH", "OPERATE" };

        // Wizard order: cheapest drive and the recommended first payload come first.
        public static readonly SatelliteBus[] Drives = { SatelliteBus.Wideband, SatelliteBus.Balanced, SatelliteBus.Agile };
        public static readonly BirdKind[] Payloads = { BirdKind.Radar, BirdKind.Optical, BirdKind.Kinetic };

        private static string Clock(float seconds) => FrontRules.Clock(seconds);
        private static string Whole(float value) => ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);

        /// <summary>Rebuilds <paramref name="f"/> from the mirrored OPS state so SpaceProgression and the checks read it like the host's.</summary>
        public static void Mirror(SpaceFleet f, OpsStateData ops, float now)
        {
            bool firstPadUsed = false;
            for (int p = 0; p < SpaceProgression.MaxPads; p++) f.Restore(p, new FleetPad { AutoRebuild = true });
            for (int i = 0; ops != null && i < ops.Sites.Count; i++)
            {
                OpsSiteRow s = ops.Sites[i];
                if (s.Slot >= SpaceProgression.MaxPads) continue;
                float h = s.Health / 100f, lostAt = s.CoolingEnd - SpaceProgression.RebuildCooling;
                var pad = new FleetPad
                {
                    AutoRebuild = s.AutoRebuild, Upgrading = s.Upgrading,
                    Tier = s.Tier > 0 ? s.Tier : (byte)(s.State == SiteState.Building ? 0 : 1),
                    Phase = s.Phase, PhaseEnd = s.PhaseEnd, Placed = s.State != SiteState.Building
                };
                switch (s.State)
                {
                    case SiteState.Up: pad.Health = Math.Max(h, SpaceRules.DamagedHealth + 0.01f); break;
                    case SiteState.Damaged: pad.Health = Math.Clamp(h, 0.01f, SpaceRules.DamagedHealth); break;
                    case SiteState.Down: pad.LostAt = lostAt; break;
                    default: pad.Building = true; pad.LostAt = lostAt; break;
                }
                firstPadUsed |= s.Slot == 0 && pad.Placed;
                f.Restore(s.Slot, pad);
            }
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                int bit = 1 << i;
                bool alive = ops != null && (ops.AliveMask & bit) != 0, launching = ops != null && (ops.LaunchingMask & bit) != 0;
                if (!alive && !launching) { f.Restore(i, default(FleetSat)); continue; }
                OpsSlotRow r = ops.Slots[i];
                bool dark = (ops.DarkMask & bit) != 0;
                GeoBird geo = alive ? ops.Geo[i] : default;
                f.Restore(i, new FleetSat
                {
                    Phase = alive ? SatPhase.Orbit : float.IsFinite(r.OrbitAt) ? SatPhase.Launching : SatPhase.Queued,
                    Kind = r.Kind, Bus = r.Bus, Serial = r.Serial, Rounds = r.Rounds, AutoEvade = r.AutoEvade,
                    OrbitAt = r.OrbitAt, BusyUntil = r.BusyUntil, HandoverUntil = r.HandoverUntil,
                    DarkAt = dark ? Math.Min(r.DarkAt, now) : r.DarkAt,
                    // A dark slot's recharge is paused at the receive time (OpsSlotRow note).
                    RechargeEnd = dark ? now + Math.Max(0f, r.RechargeEnd - ops.Now) : r.RechargeEnd,
                    Geo = geo, Fuel = alive ? geo.Fuel : 100f,
                });
            }
            f.Restore(firstPadUsed, now);
        }

        /// <summary>SITE · DRIVE · PAYLOAD · LAUNCH · OPERATE index for the step strip.</summary>
        public static int Step(SpaceStage stage, SpaceFleet f, bool drivePicked, bool payloadPicked)
        {
            switch (stage)
            {
                case SpaceStage.Pad:
                case SpaceStage.Building: return 0;
                case SpaceStage.Launch: return !drivePicked ? 1 : !payloadPicked ? 2 : 3;
                case SpaceStage.Launching: return 3;
                default: return f.FirstSat(SatPhase.Orbit) >= 0 ? 4 : 3;
            }
        }

        public static string Name(SpaceFleet f, int slot)
        {
            FleetSat s = f.Sat(slot);
            return s.Phase == SatPhase.None ? "" : SpaceProgression.SatName(s.Kind, s.Serial);
        }

        public static float DodgeFuel(SatelliteBus bus) => 100f * SpaceProgression.DodgeDeltaV / SpaceProgression.Drive(bus).Tank;

        public static SatChip Chip(SpaceFleet f, int slot, float now, bool asat)
        {
            FleetSat s = f.Sat(slot);
            if (s.Phase == SatPhase.None) return SatChip.None;
            if (s.Phase == SatPhase.Queued) return SatChip.Queued;
            if (s.Phase == SatPhase.Launching) return SatChip.Launching;
            if (asat) return SatChip.Asat;
            if (f.Dark(slot, now)) return SatChip.Dark;
            if (f.InGrace(slot, now)) return SatChip.DarkIn;
            if (f.InHandover(slot, now)) return SatChip.Handover;
            if (s.Geo.Moving(now)) return SatChip.Moving;
            if (s.Fuel <= 0f) return SatChip.Stranded;
            if (now < s.BusyUntil) return SatChip.Busy;
            if (now < s.RechargeEnd)
                // Only an inherited recharge (deorbit-relaunch) runs on a kinetic that never fired.
                return s.Kind == BirdKind.Kinetic && s.Rounds >= SpaceProgression.Payload(s.Kind).Rounds ? SatChip.Arming : SatChip.Recharge;
            return !SpaceProgression.Payload(s.Kind).Unlimited && s.Rounds <= 0 ? SatChip.Spent : SatChip.Ready;
        }

        public static string ChipText(SpaceFleet f, int slot, float now, SatChip chip)
        {
            FleetSat s = f.Sat(slot);
            switch (chip)
            {
                case SatChip.Queued: return "QUEUED";
                case SatChip.Launching: return "LAUNCH " + Clock(s.OrbitAt - now);
                case SatChip.Ready: return "READY";
                case SatChip.Busy: return "BUSY " + Clock(s.BusyUntil - now);
                case SatChip.Recharge: return "RECHARGE " + Clock(s.RechargeEnd - now);
                case SatChip.Arming: return "ARMING " + Clock(s.RechargeEnd - now);
                case SatChip.Moving: return "MOVING " + Clock(s.Geo.Eta(now));
                case SatChip.Handover: return "HANDOVER " + Clock(s.HandoverUntil - now);
                case SatChip.DarkIn: return "DARK IN " + Clock(s.DarkAt - now);
                case SatChip.Dark: return "DARK";
                case SatChip.Stranded: return "STRANDED";
                case SatChip.Spent: return "NO ROUNDS";
                case SatChip.Asat: return "ASAT!";
                default: return "";
            }
        }

        /// <summary>Why the payload's actions cannot fire now ("" = they can, subject to the aim).</summary>
        public static string ActionLock(SpaceFleet f, int slot, float now)
        {
            SatChip c = Chip(f, slot, now, false);
            switch (c)
            {
                case SatChip.None:
                case SatChip.Queued:
                case SatChip.Launching: return "NOT IN ORBIT YET";
                case SatChip.Dark: return "DARK · RE-HOME OR REBUILD " + SpaceProgression.PadName(SpaceFleet.Home(slot));
                case SatChip.Handover:
                case SatChip.Busy:
                case SatChip.Recharge:
                case SatChip.Arming: return ChipText(f, slot, now, c);
                case SatChip.Spent: return "NO ROUNDS LEFT · DEORBIT TO REPLACE";
                default: return "";
            }
        }

        public static string MoveLock(SpaceFleet f, int slot, float now)
        {
            SatChip c = Chip(f, slot, now, false);
            if (c == SatChip.None || c == SatChip.Queued || c == SatChip.Launching) return "NOT IN ORBIT YET";
            if (c == SatChip.Dark) return "DARK · NO MOVE";
            if (c == SatChip.Handover || c == SatChip.Moving) return ChipText(f, slot, now, c);
            return c == SatChip.Stranded ? "STRANDED · NO FUEL" : "";
        }

        public static string DodgeLock(SpaceFleet f, int slot, float now)
        {
            SatChip c = Chip(f, slot, now, false);
            if (c == SatChip.None || c == SatChip.Queued || c == SatChip.Launching) return "NOT IN ORBIT YET";
            if (c == SatChip.Dark) return "DARK · NO DODGE";
            if (c == SatChip.Moving) return ChipText(f, slot, now, c);
            return f.Sat(slot).Fuel < DodgeFuel(f.Sat(slot).Bus) ? "NO FUEL FOR A DODGE" : "";
        }

        public static string DeorbitLock(SpaceFleet f, int slot, float now, bool asatInbound)
        {
            if (f.Sat(slot).Phase != SatPhase.Orbit) return "NOT IN ORBIT YET";
            if (f.Dark(slot, now)) return "DARK · CANNOT DEORBIT";
            return asatInbound ? "LOCKED · ASAT INBOUND" : "";
        }

        /// <summary>"" when a re-home is possible; <paramref name="onlyPad"/> is the single target pad, else -1 (pick one).</summary>
        public static string RehomeLock(SpaceFleet f, int slot, out int onlyPad)
        {
            onlyPad = -1;
            FleetSat s = f.Sat(slot);
            if (s.Phase == SatPhase.None) return "NO SATELLITE";
            if (s.Phase == SatPhase.Launching) return "LAUNCHING";
            int home = SpaceFleet.Home(slot), n = 0;
            for (int p = 0; p < SpaceProgression.MaxPads; p++)
                if (p != home && f.Room(p) > 0) { n++; onlyPad = p; }
            if (n == 0) return "NO LIVE PAD WITH ROOM";
            if (n > 1) onlyPad = -1;
            return "";
        }

        /// <summary>The wizard's refusal for (payload, drive, pad choice 0 = AUTO), naming the fix; "" when it can launch.</summary>
        public static string LaunchRefusal(SpaceFleet f, BirdKind kind, SatelliteBus bus, int padChoice, float scale)
        {
            FrontOutcome o = f.CanLaunch(kind, bus, padChoice, out _);
            switch (o)
            {
                case FrontOutcome.Ok: return "";
                case FrontOutcome.NoPad: return padChoice > 0 ? SpaceProgression.PadName(padChoice - 1) + " NOT LIVE" : SpaceProgression.RebuildPad(f) >= 0 ? RebuildFirst(f) : "BUILD A LAUNCH PAD FIRST";
                case FrontOutcome.PadFull: return padChoice > 0 ? SpaceProgression.PadName(padChoice - 1) + " FULL" : Full(f, scale);
                case FrontOutcome.BirdsUp: return OrbitFull(f);
                case FrontOutcome.KindUp: return SpaceProgression.KindText(f, kind);
                case FrontOutcome.DriverTooLight: return "NEEDS STANDARD OR HEAVY BUS";
                case FrontOutcome.NeedsTier2Pad: return "UPGRADE A PAD TO TIER 2 FIRST";
                case FrontOutcome.NeedsSensor: return "NEEDS A SENSOR UP";
                default: return o.ToString().ToUpperInvariant();
            }
        }

        /// <summary>"ALL PADS FULL · BUILD PAD-2 (350)" or, at the pad cap, "ORBIT FULL 9/9 · DEORBIT ONE TO REPLACE".</summary>
        public static string Full(SpaceFleet f, float scale)
        {
            int next = f.NextPadSlot();
            return next >= 0 ? "ALL PADS FULL · BUILD " + SpaceProgression.PadName(next) + " (" + Whole(f.PadPrice(next, scale)) + ")"
                : SpaceProgression.RebuildPad(f) >= 0 ? RebuildFirst(f) : OrbitFull(f);
        }

        /// <summary>Every pad slot used and one DOWN: the fix is its REBUILD row, not a new pad or a deorbit.</summary>
        public static string RebuildFirst(SpaceFleet f) => SpaceProgression.PadName(SpaceProgression.RebuildPad(f)) + " DOWN · REBUILD IT IN LAUNCH";

        private static string OrbitFull(SpaceFleet f) => "ORBIT FULL " + f.Occupied + "/" + f.Capacity + " · DEORBIT ONE TO REPLACE";

        /// <summary>Why a picked pad spot is refused before it is sent; "" when it looks legal.</summary>
        public static string PadMiss(string nearestBase, float outsideKm, int tooClosePad)
        {
            if (tooClosePad >= 0) return "TOO CLOSE TO " + SpaceProgression.PadName(tooClosePad);
            if (string.IsNullOrEmpty(nearestBase)) return "NO HELD AIRBASE";
            return outsideKm > 0f ? "OUTSIDE RING · NEAREST " + nearestBase + " " + outsideKm.ToString("0.0", CultureInfo.InvariantCulture) + " KM" : "";
        }

        /// <summary>"SATS 4/6 · DARK 0 · FUNDS 340 (+62/MIN)".</summary>
        public static string StatusText(SpaceFleet f, float now, int funds, int rate)
        {
            int up = 0, dark = 0;
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                if (f.Sat(i).Phase != SatPhase.Orbit) continue;
                up++;
                if (f.Dark(i, now)) dark++;
            }
            return "SATS " + up + "/" + f.Capacity + " · DARK " + dark + " · FUNDS " + funds + " (+" + rate + "/MIN)";
        }

        /// <summary>The pad the PAD LOST alert is about: home of the satellite closest to going dark, else the first DOWN pad, else -1.</summary>
        public static int LostPad(SpaceFleet f, float now)
        {
            int s = f.GraceSlot(now);
            return s >= 0 ? SpaceFleet.Home(s) : f.FirstPad(PadState.Down);
        }

        /// <summary>"PAD-2 LOST · 2 DARK IN 1:43", "PAD-2 LOST · 2 DARK" or "PAD-2 LOST".</summary>
        public static string LostText(SpaceFleet f, int pad, float now)
        {
            int grace = 0, dark = 0;
            float soonest = float.PositiveInfinity;
            for (int i = 0; i < SpaceProgression.MaxSatsPerPad; i++)
            {
                int slot = pad * SpaceProgression.MaxSatsPerPad + i;
                if (f.InGrace(slot, now)) { grace++; soonest = Math.Min(soonest, f.Sat(slot).DarkAt); }
                else if (f.Dark(slot, now)) dark++;
            }
            string text = SpaceProgression.PadName(pad) + " LOST";
            if (grace > 0) return text + " · " + grace + " DARK IN " + Clock(soonest - now);
            return dark > 0 ? text + " · " + dark + " DARK" : text;
        }

        /// <summary>Rebuild button: "REBUILD 175", "COOLING 0:12", or "" when the pad is not DOWN.</summary>
        public static string RebuildText(SpaceFleet f, int pad, float now, float scale)
        {
            if (f.State(pad) != PadState.Down) return "";
            float cool = f.Pad(pad).CoolingEnd - now;
            return cool > 0f ? "COOLING " + Clock(cool) : "REBUILD " + Whole(SpaceProgression.RebuildPrice(pad, scale));
        }

        /// <summary>Pad row detail: "LIVE 82 % · COUNTDOWN 0:18 · 2/3".</summary>
        public static string PadText(SpaceFleet f, int pad, float now)
        {
            PadState s = f.State(pad);
            FleetPad p = f.Pad(pad);
            switch (s)
            {
                case PadState.None: return "EMPTY SLOT";
                case PadState.Building: return p.Placed ? "REBUILDING" : "BUILDING";
                case PadState.Down: return "DOWN · " + f.DarkOn(pad, now) + " DARK · " + f.Load(pad) + "/" + SpaceProgression.SatsForTier(Math.Max(1, f.PadTier(pad)), f.SatsPerPad);
            }
            int tier = Math.Max(1, f.PadTier(pad));
            string text = "T" + tier + " · " + (s == PadState.Damaged ? "DAMAGED " : "LIVE ") + Whole(p.Health * 100f) + " %";
            if (p.Upgrading) text += " · UPGRADING T" + Math.Min(SpaceProgression.MaxPadTier, tier + 1);
            else if (p.Phase != PadPhase.Idle && p.PhaseEnd > now) text += " · " + p.Phase.ToString().ToUpperInvariant() + " " + Clock(p.PhaseEnd - now);
            return text + " · " + f.Load(pad) + "/" + Math.Max(1, f.PadSatsCap(pad));
        }
    }
}
