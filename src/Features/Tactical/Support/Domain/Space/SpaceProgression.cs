using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum SpaceStage : byte { Pad, Building, Launch, Launching, Operate, PadsFull, AtCap, PadLost }

    internal readonly struct DriveStats
    {
        public readonly string Name;
        public readonly float Cost, BuildSeconds, Tank, Move;
        public readonly bool Kinetic;

        public DriveStats(string name, float cost, float build, float tank, float move, bool kinetic)
        { Name = name; Cost = cost; BuildSeconds = build; Tank = tank; Move = move; Kinetic = kinetic; }

        public int Dodges => (int)(Tank / SpaceProgression.DodgeDeltaV);
    }

    internal readonly struct PayloadStats
    {
        public readonly string Name;
        public readonly float Cost, BuildSeconds, Busy, Recharge;
        public readonly int Rounds, Limit;

        public PayloadStats(string name, float cost, float build, float busy, float recharge, int rounds, int limit)
        { Name = name; Cost = cost; BuildSeconds = build; Busy = busy; Recharge = recharge; Rounds = rounds; Limit = limit; }

        public bool Unlimited => Rounds == 0;
    }

    /// <summary>What the player has picked in the wizard plus the front-queue ETAs the fleet does not own.</summary>
    internal readonly struct SpaceAsk
    {
        public readonly BirdKind Kind;
        public readonly SatelliteBus Bus;
        public readonly int Pad;
        public readonly float CostScale, PadEta, RowEta;

        public SpaceAsk(BirdKind kind, SatelliteBus bus, int pad = 0, float costScale = 1f, float padEta = 0f, float rowEta = 0f)
        { Kind = kind; Bus = bus; Pad = pad; CostScale = costScale; PadEta = padEta; RowEta = rowEta; }
    }

    /// <summary>The single SPACE stats table (design §3) and the stage/NEXT text (design §2). Pure.</summary>
    internal static class SpaceProgression
    {
        public const int MaxPads = 3, MaxPadTier = 3, MaxLaunchBays = 2, MaxSatsPerPad = 3, SlotCount = MaxPads * MaxSatsPerPad, MaxKinetic = 2;
        public const float FirstPadPrice = 150f, NewPadPrice = 200f, NewPadSeconds = 75f,
            RebuildShare = 0.5f, RebuildSeconds = 75f, RebuildCooling = 30f,
            CountdownSeconds = 30f, DamagedCountdownSeconds = 45f, AscentSeconds = 40f,
            AsatAscentSeconds = 26f, TurnaroundSeconds = 60f,
            HandoverSeconds = 30f, ScrubRefund = 0.5f, RowWaitSeconds = 300f, DeorbitSeconds = 10f, DodgeDeltaV = 200f,
            PadSpacingMetres = 10000f, RodPadShare = 0.6f, RodPadFloor = 0.5f;


        private static readonly float[] tierUpgradePrices = { 0f, 200f, 250f, 350f }, tierUpgradeSeconds = { 0f, 75f, 90f, 110f };
        private static readonly float[] tierTurnarounds = { 60f, 60f, 45f, 30f }, tierAsatCountdowns = { 40f, 40f, 28f, 18f };
        private static readonly float[] tierCountdowns = { 30f, 30f, 25f, 20f };
        private static readonly int[] tierSats = { 2, 2, 3, 3 };

        // Indexed by the SatelliteBus byte: Balanced 0 = STANDARD, Agile 1 = HEAVY, Wideband 2 = LIGHT.
        private static readonly DriveStats[] drives =
        {
            new DriveStats("STANDARD", 80f, 20f, 1000f, 1.0f, true),
            new DriveStats("HEAVY", 200f, 45f, 1500f, 0.8f, true),
            new DriveStats("LIGHT", 0f, 0f, 600f, 1.4f, false),
        };

        // Indexed by BirdKind: Optical, Radar, Kinetic. Kinetic's limit is KineticLimit(), not this field.
        private static readonly PayloadStats[] payloads =
        {
            // Sensors cap at 4 each so a full 3x3 constellation (9) is reachable with 2 kinetics.
            new PayloadStats("OPTICAL", 250f, 75f, 21f, 90f, 0, 4),
            new PayloadStats("RADAR", 300f, 90f, 21f, 60f, 0, 4),
            new PayloadStats("KINETIC", 400f, 120f, 14f, 600f, 4, MaxKinetic),
        };

        public static DriveStats Drive(SatelliteBus bus) => drives[(int)bus];
        public static PayloadStats Payload(BirdKind kind) => payloads[(int)kind];
        public static float Footprint(BirdKind kind) => GeoSpace.Reach[(int)kind];
        public static bool Sensor(BirdKind kind) => kind != BirdKind.Kinetic;

        public static float Cost(BirdKind kind, SatelliteBus bus, float scale) => Scaled(Payload(kind).Cost + Drive(bus).Cost, scale);
        public static float BuildSeconds(BirdKind kind, SatelliteBus bus) => Payload(kind).BuildSeconds + Drive(bus).BuildSeconds;
        public static float ToOrbitSeconds(BirdKind kind, SatelliteBus bus) => BuildSeconds(kind, bus) + CountdownSeconds + AscentSeconds;

        public static float PadPrice(int pad, bool firstPad1, float scale) => Scaled(pad == 0 && firstPad1 ? FirstPadPrice : NewPadPrice, scale);
        public static float PadSeconds(int pad) => NewPadSeconds;
        public static float RebuildPrice(int pad, float scale) => Scaled(NewPadPrice * RebuildShare, scale);
        public static float PadUpgradePrice(int nextTier, float scale) => Scaled(tierUpgradePrices[Math.Clamp(nextTier, 1, MaxPadTier)], scale);
        public static float PadUpgradeSeconds(int nextTier) => tierUpgradeSeconds[Math.Clamp(nextTier, 1, MaxPadTier)];
        public static bool RequiresComplexTier2(BirdKind kind, SatelliteBus bus) => kind == BirdKind.Kinetic || bus == SatelliteBus.Agile;
        public static int LaunchBaysForTier(int tier) => tier >= MaxPadTier ? MaxLaunchBays : 1;
        public static int SatsForTier(int tier, int hostCap = MaxSatsPerPad) => Math.Min(HostSatsPerPad(hostCap), tierSats[Math.Clamp(tier, 0, MaxPadTier)]);
        public static float TurnaroundForTier(int tier) => tierTurnarounds[Math.Clamp(tier, 0, MaxPadTier)];
        public static float CountdownForTier(int tier, bool damaged) => tierCountdowns[Math.Clamp(tier, 0, MaxPadTier)] + (damaged ? 15f : 0f);
        public static float AsatCountdownForTier(int tier, bool damaged) => tierAsatCountdowns[Math.Clamp(tier, 0, MaxPadTier)] + (damaged ? 10f : 0f);

        public static string TierName(int tier) => Math.Clamp(tier, 1, MaxPadTier) switch
        {
            1 => "T1 PAD",
            2 => "T2 COMPLEX",
            _ => "T3 SPACEPORT"
        };

        public static string TierTitle(int tier) => Math.Clamp(tier, 1, MaxPadTier) switch
        {
            1 => "TIER 1 · EXPEDITIONARY PAD",
            2 => "TIER 2 · LAUNCH COMPLEX",
            _ => "TIER 3 · ORBITAL SPACEPORT"
        };

        public static string TierFacilities(int tier) => Math.Clamp(tier, 1, MaxPadTier) switch
        {
            1 => "1 BAY · 2 LINKS · SPAAG · 60S TURNAROUND",
            2 => "1 BAY · 3 LINKS · HEAVY/KINETIC · RADAR SAM · 45S",
            _ => "2 BAYS · 3 LINKS · HELI FOB · HEAVY SAM · 30S"
        };

        public static string NextTierUnlocks(int currentTier) => currentTier switch
        {
            1 => "UNLOCKS: HEAVY BUS · KINETIC PAYLOAD · 3RD LINK · 45S · SAM",
            2 => "UNLOCKS: 2ND LAUNCH BAY · HELI FOB · 30S TURNAROUND · MANPADS",
            _ => "MAX TIER REACHED"
        };

        public static int KineticLimit(int livePads, int hostCap) => Math.Max(0, Math.Min(MaxKinetic, Math.Min(livePads, hostCap)));

        public static int HostPadCap(int v) => Math.Clamp(v, 1, MaxPads);
        public static int HostSatsPerPad(int v) => Math.Clamp(v, 1, MaxSatsPerPad);
        public static int HostKineticCap(int v) => Math.Clamp(v, 0, MaxKinetic);

        /// <summary>Re-home priority, higher first: sensors before kinetics, then more fuel.</summary>
        public static float RehomeRank(BirdKind kind, float fuel) => (Sensor(kind) ? 1000f : 0f) + fuel;

        public static string PadName(int pad) => "PAD-" + (pad + 1);
        public static int PadRank(int pad) => pad + 1;
        public static int LaunchBays(int pad) => PadRank(pad) == MaxPads ? MaxLaunchBays : 1;
        public static string PadFacilities(int pad) => TierFacilities(PadRank(pad));
        public static string SatName(BirdKind kind, int serial) => Payload(kind).Name + "-" + serial;

        private static float Scaled(float value, float scale) => Math.Max(1f, (float)Math.Round(value * FrontRules.Sane(scale)));

        /// <summary>"3/3 RADAR", "1/1 KINETIC · BUILD PAD-2" or "NO ROD IN THIS GAME".</summary>
        public static string KindText(SpaceFleet f, BirdKind kind)
        {
            if (kind == BirdKind.Kinetic && (f.KineticCap == 0 || f.PadCap * f.SatsPerPad < 2)) return "NO ROD IN THIS GAME";
            string text = f.Count(kind) + "/" + f.Limit(kind) + " " + Payload(kind).Name;
            int next = f.NextPadSlot();
            return kind == BirdKind.Kinetic && f.Limit(kind) < Math.Min(MaxKinetic, f.KineticCap) && next >= 0 ? text + " · BUILD " + PadName(next) : text;
        }

        /// <summary>"PAD-1 2/3 · PAD-2 DOWN 2 DARK · PAD-3 1:12". <paramref name="padEta"/> may be null.</summary>
        public static string CapacityText(SpaceFleet f, float now, float[] padEta = null)
        {
            string text = "";
            for (int p = 0; p < MaxPads; p++)
            {
                PadState s = f.State(p);
                if (s == PadState.None) continue;
                string part = PadName(p) + " ";
                if (s == PadState.Building) part += padEta != null && p < padEta.Length && padEta[p] > 0f ? FrontRules.Clock(padEta[p]) : "BUILDING";
                else if (s == PadState.Down) { int dark = f.DarkOn(p, now); part += "DOWN" + (dark > 0 ? " " + dark + " DARK" : ""); }
                else part += f.Load(p) + "/" + f.PadSatsCap(p);
                text += (text.Length > 0 ? " · " : "") + part;
            }
            return text;
        }

        public static SpaceStage Stage(SpaceFleet f, float now)
        {
            if (f.GraceSlot(now) >= 0) return SpaceStage.PadLost;
            bool building = f.FirstPad(PadState.Building) >= 0;
            if (f.LivePads == 0) return building ? SpaceStage.Building : SpaceStage.Pad;
            if (f.FreeRoom == 0) return building ? SpaceStage.Building : f.NextPadSlot() >= 0 ? SpaceStage.PadsFull : SpaceStage.AtCap;
            if (f.FirstSat(SatPhase.Orbit) >= 0) return SpaceStage.Operate;
            return f.FirstSat(SatPhase.Launching) >= 0 || f.FirstSat(SatPhase.Queued) >= 0 ? SpaceStage.Launching : SpaceStage.Launch;
        }

        public static string Next(SpaceFleet f, float now, in SpaceAsk ask)
        {
            switch (Stage(f, now))
            {
                case SpaceStage.PadLost:
                {
                    int s = f.GraceSlot(now);
                    FleetSat sat = f.Sat(s);
                    return "Re-home " + Name(sat) + " or rebuild " + PadName(SpaceFleet.Home(s)) + " within " + FrontRules.Clock(sat.DarkAt - now) + ".";
                }
                case SpaceStage.Pad when RebuildPad(f) >= 0:
                case SpaceStage.AtCap when RebuildPad(f) >= 0:
                {
                    int p = RebuildPad(f);
                    float cool = f.Pad(p).CoolingEnd - now;
                    return cool > 0f ? PadName(p) + " can be rebuilt in " + FrontRules.Clock(cool) + "."
                        : "Rebuild " + PadName(p) + " (" + RebuildPrice(p, ask.CostScale) + " funds) in LAUNCH.";
                }
                case SpaceStage.Pad:
                    return f.FirstPadUsed ? "Build a launch pad near a held airbase." : "Build your first launch pad near a held airbase.";
                case SpaceStage.Building:
                    return PadName(f.FirstPad(PadState.Building)) + " ready in " + FrontRules.Clock(ask.PadEta) + ". Chip in to speed it up.";
                case SpaceStage.PadsFull: return "Build " + PadName(f.NextPadSlot()) + " to add satellites.";
                case SpaceStage.AtCap: return "Orbit full " + f.Occupied + "/" + f.Capacity + ". Deorbit one to replace it.";
                case SpaceStage.Operate: return "Press AIM on " + Name(f.Sat(FirstLinked(f, now))) + ", then right-click the map.";
                case SpaceStage.Launching:
                {
                    int s = f.FirstSat(SatPhase.Launching);
                    float eta = s >= 0 ? f.Sat(s).OrbitAt - now : ask.RowEta + CountdownSeconds + AscentSeconds;
                    if (s < 0) s = f.FirstSat(SatPhase.Queued);
                    return Name(f.Sat(s)) + " reaches orbit in " + FrontRules.Clock(eta) + ".";
                }
                default:
                {
                    if (f.CanLaunch(ask.Kind, ask.Bus, ask.Pad, out int pad) != FrontOutcome.Ok && pad < 0) pad = f.AutoPad();
                    return "Launch " + SatName(ask.Kind, f.NextSerial(ask.Kind)) + " from " + PadName(Math.Max(0, pad)) + " (" +
                        Cost(ask.Kind, ask.Bus, ask.CostScale) + " funds, " + FrontRules.Clock(ToOrbitSeconds(ask.Kind, ask.Bus)) + " to orbit).";
                }
            }
        }

        /// <summary>The DOWN pad to rebuild when every pad slot is used (no new pad can be built), else -1.</summary>
        public static int RebuildPad(SpaceFleet f) => f.NextPadSlot() < 0 ? f.FirstPad(PadState.Down) : -1;

        /// <summary>First satellite in orbit that is not dark, else the first in orbit, else -1.</summary>
        public static int FirstLinked(SpaceFleet f, float now)
        {
            for (int i = 0; i < SlotCount; i++) if (f.Sat(i).Phase == SatPhase.Orbit && !f.Dark(i, now)) return i;
            return f.FirstSat(SatPhase.Orbit);
        }

        private static string Name(in FleetSat sat) => SatName(sat.Kind, sat.Serial);
    }
}
