using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum ChatterPersona { Veteran, Rookie, Hothead, Ice, Joker, Book }

internal static class ChatterPersonas
{
    private static readonly string[] Keys = { "veteran", "rookie", "hothead", "ice", "joker", "book" };
    public static int Count => Keys.Length;

    public static string Key(ChatterPersona persona) => Keys[Math.Max(0, Math.Min(Count - 1, (int)persona))];

    public static ChatterPersona Parse(string name)
    {
        switch ((name ?? "").Trim().ToLowerInvariant())
        {
            case "professional": return ChatterPersona.Veteran;
            case "aggressive": return ChatterPersona.Hothead;
            case "calm": return ChatterPersona.Ice;
            case "dry": return ChatterPersona.Joker;
        }
        return Enum.TryParse(name, true, out ChatterPersona parsed) && Enum.IsDefined(typeof(ChatterPersona), parsed) ? parsed : ChatterPersona.Veteran;
    }
}

internal enum WingRank { Rookie, Wingman, Veteran, Ace, Legend }
internal enum PilotRecoveryStatus { None, Downed, Missing, Captured }

internal enum PilotPerk
{
    Toughness, Commando, NotchExpert, FastLearner, QuickDraw, Standoff,
    Countermeasures, Ghost, Talented,
    Snapshot, HeadOnJoust, EnergyFighter, ApexHunter, SalvoSpecialist, TargetMaster,
    WingmanInstinct, TerrainHugger, BreakTurn, EarlyWarning
}

/// <summary>
/// Wingman ranks and perks: experience needed per rank, random perk grants, perk names and descriptions, and the numbers
/// for damage, escape and missile misses.
/// </summary>
internal static class PilotPerks
{
    public static readonly int Count = Enum.GetValues(typeof(PilotPerk)).Length;
    public const float GuidanceOffset = 350f;
    public const float CommandoChance = 0.60f;
    public const float EscapeDelay = 90f;

    public static int XpForRank(WingRank rank) =>
        WingTuning.XpPerRank * (int)rank * ((int)rank + 1) / 2;

    public static WingRank RankFor(int xp)
    {
        WingRank rank = WingRank.Rookie;
        while (rank < WingRank.Legend && xp >= XpForRank(rank + 1)) rank++;
        return rank;
    }

    public static int AddXp(int current, int award) =>
        (int)Math.Min(int.MaxValue, (long)Math.Max(0, current) + Math.Max(0, award));

    public static int DesiredPerkCount(List<PilotPerk> owned, WingRank rank)
    {
        int extra = (owned != null && owned.Contains(PilotPerk.Talented)) ? 3 : 0;
        return Math.Min((int)rank + extra, Count);
    }

    public static void GrantThroughRank(List<PilotPerk> owned, WingRank rank, Func<int, int> random)
    {
        while (owned.Count < DesiredPerkCount(owned, rank))
        {
            var available = new List<PilotPerk>();
            for (int i = 0; i < Count; i++)
                if (!owned.Contains((PilotPerk)i)) available.Add((PilotPerk)i);
            if (available.Count == 0) return;
            owned.Add(available[random(available.Count)]);
        }
    }

    public static string RankName(WingRank rank)
    {
        switch (rank)
        {
            case WingRank.Wingman: return "WINGMAN";
            case WingRank.Veteran: return "VETERAN";
            case WingRank.Ace: return "ACE";
            case WingRank.Legend: return "LEGEND";
            default: return "ROOKIE";
        }
    }

    public static string Name(PilotPerk perk)
    {
        switch (perk)
        {
            case PilotPerk.Toughness: return "TOUGHNESS";
            case PilotPerk.Commando: return "COMMANDO";
            case PilotPerk.NotchExpert: return "NOTCH EXPERT";
            case PilotPerk.FastLearner: return "FAST LEARNER";
            case PilotPerk.QuickDraw: return "QUICK DRAW";
            case PilotPerk.Standoff: return "STANDOFF";
            case PilotPerk.Countermeasures: return "COUNTERMEASURES";
            case PilotPerk.Ghost: return "GHOST";
            case PilotPerk.Talented: return "TALENTED";
            case PilotPerk.Snapshot: return "SNAPSHOT";
            case PilotPerk.HeadOnJoust: return "HEAD-ON JOUST";
            case PilotPerk.EnergyFighter: return "ENERGY FIGHTER";
            case PilotPerk.ApexHunter: return "APEX HUNTER";
            case PilotPerk.SalvoSpecialist: return "SALVO SPECIALIST";
            case PilotPerk.TargetMaster: return "TARGET MASTER";
            case PilotPerk.WingmanInstinct: return "WINGMAN INSTINCT";
            case PilotPerk.TerrainHugger: return "TERRAIN HUGGER";
            case PilotPerk.BreakTurn: return "BREAK TURN";
            case PilotPerk.EarlyWarning: return "EARLY WARNING";
            default: return "UNKNOWN";
        }
    }

    public static string Description(PilotPerk perk)
    {
        switch (perk)
        {
            case PilotPerk.Toughness: return "50% less seated-pilot damage; does not strengthen the airframe.";
            case PilotPerk.Commando: return "One 60% escape chance after landing alive; return after 90 seconds if still free and alive.";
            case PilotPerk.NotchExpert: return "40% guidance-error chance against radar missiles first encountered within 15 degrees of a beam approach, while moving over 30m/s.";
            case PilotPerk.FastLearner: return "50% more XP from every award.";
            case PilotPerk.QuickDraw: return "40% shorter interval between wing standing-fire shots from formation.";
            case PilotPerk.Standoff: return "30% longer reach for wing standing fire from formation; never beyond a missile's own range.";
            case PilotPerk.Countermeasures: return "Halves dispenser burst intervals and doubles ECM jamming intensity.";
            case PilotPerk.Ghost: return "35% guidance disruption chance against all incoming guided missiles (ARH, SARH, and IR seekers).";
            case PilotPerk.Talented: return "Grants 3 additional skill slots.";
            case PilotPerk.Snapshot: return "40% wider off-boresight tolerance for standing fire and Splash from formation.";
            case PilotPerk.HeadOnJoust: return "Standing fire and Splash launch from 25% farther when the target closes head-on faster than 350 m/s.";
            case PilotPerk.EnergyFighter: return "Keeps airspeed above corner speed in sustained maneuvers and trades altitude to prevent dogfight stalls.";
            case PilotPerk.ApexHunter: return "Radar missiles in standing fire and Splash launch from 40% farther above 4,000 m. Flies slightly more aggressively.";
            case PilotPerk.SalvoSpecialist: return "Splash also fires from a second missile type in reach (up to two missiles).";
            case PilotPerk.TargetMaster: return "Holds an attack order's target 50% longer through a short loss: a target saturated with missiles in flight.";
            case PilotPerk.WingmanInstinct: return "30% faster rejoin acceleration and 25% tighter station-keeping in escort formations.";
            case PilotPerk.TerrainHugger: return "25 m lower pull-up margin and low-level bank limit. The formation's height stays the wing's.";
            case PilotPerk.BreakTurn: return "Reacts at once to a missile inside 2,500 m while flying with the wing.";
            case PilotPerk.EarlyWarning: return "Reacts 1.5 seconds sooner to an incoming missile while flying with the wing.";
            default: return "Unknown perk.";
        }
    }

    public static float PilotDamage(float amount, bool enabled) => amount > 0f && enabled ? amount * 0.5f : amount;
    public static float EscapeChance(bool commando) => commando ? CommandoChance : 0f;

    public static float MissileErrorChance(bool ghost, bool notching) =>
        (float)Math.Min(0.85d, 1d - (ghost ? 0.65d : 1d) * (notching ? 0.55d : 1d));

    public static int Experience(int amount, bool fastLearner) => amount <= 0 ? 0 :
        (int)Math.Min(int.MaxValue, fastLearner ? ((long)amount * 3 + 1) / 2 : amount);
}

/// <summary>
/// Makes up a pilot's name, free callsign and short background story from word lists; used for recruited wingmen, enemy
/// aces and Pilot Studio.
/// </summary>
internal static class PilotIdentity
{
    public static string Name(Func<int, int> next) =>
        ((char)('A' + next(26))) + ". " + Surnames[next(Surnames.Length)];

    public static string Callsign(Func<int, int> next, Func<string, bool> taken)
    {
        int start = next(Callsigns.Length);
        for (int i = 0; i < Callsigns.Length; i++)
        {
            string candidate = Callsigns[(start + i) % Callsigns.Length];
            if (!taken(candidate)) return candidate;
        }
        string stem = Callsigns[start];
        int suffix = 2;
        while (taken(stem + "-" + suffix)) suffix++;
        return stem + "-" + suffix;
    }

    public static string Background(Func<int, int> next, ChatterPersona persona) =>
        Postings[next(Postings.Length)] + " " + Habits[next(Habits.Length)] + " " +
        RadioHabits[HabitOf[(int)persona]][next(RadioHabits[HabitOf[(int)persona]].Length)];

    private static readonly string[] Surnames =
    {
        "Brennan", "Okonkwo", "Haldor", "Petrov", "Mancini", "Rask", "Oyelaran", "Steiner",
        "Adeyemi", "Alvarez", "Andersen", "Arslan", "Bae", "Baptiste", "Bauer", "Bennett",
        "Carvalho", "Chen", "Costa", "Dahl", "Dawson", "Demir", "Diallo", "Duarte",
        "Eriksson", "Farouk", "Fischer", "Flores", "Fontaine", "Gallo", "Garcia", "Ghosh",
        "Haddad", "Han", "Hayashi", "Herrera", "Ibrahim", "Ivanov", "Jensen", "Kaur",
        "Keller", "Kim", "Kovacs", "Kowalski", "Larsen", "Laurent", "Leclerc", "Lehtinen",
        "Lindholm", "Malik", "Marin", "Mensah", "Meyer", "Moreau", "Nakamura", "Navarro",
        "Nguyen", "Novak", "Nwosu", "Orlov", "Park", "Patel", "Pereira", "Quinn",
        "Reyes", "Rossi", "Sato", "Shah", "Silva", "Singh", "Sorensen", "Sullivan",
        "Tanaka", "Torres", "Tran", "Varga", "Vega", "Voss", "Weber", "Zielinski",
    };

    private static readonly string[] Callsigns =
    {
        "TALLY", "GRAVEL", "ANVIL", "SABLE", "PICKET", "RIPTIDE", "LANTERN", "DRAYMAN",
        "BADGER", "BANDSAW", "BELL", "BLACKBIRD", "BLUEJAY", "BOLT", "BRASS", "BREAKER",
        "BRICK", "BUCKLER", "CABLE", "CAIRN", "CANDLE", "CHALK", "CINDER", "CIRRUS",
        "COBALT", "COPPER", "CROW", "DASH", "DEADEYE", "DECOY", "DINGO", "DOWNSHIFT",
        "DRIFTER", "DUSTOFF", "ECHO", "EMBER", "FABLE", "FALCON", "FERRITE", "FLINT",
        "FOGHORN", "FOXGLOVE", "FROST", "GADFLY", "GANNET", "GASKET", "GHOST", "GLINT",
        "GOSHAWK", "GROUSE", "HALO", "HATCH", "HATCHET", "HERON", "HUSH", "IBIS", "JACKDAW",
        "JAVELIN", "KESTREL", "KITE", "LATCH", "LOCKSTEP", "MAGPIE", "MARLIN", "MERIDIAN", "MICA",
        "MOTH", "NEEDLE", "NICKEL", "NOMAD", "OARLOCK", "ONYX", "OSPREY", "PATCH",
        "PEREGRINE", "PIPER", "QUARRY", "QUILL", "RATCHET", "REDTAIL", "RELAY", "RIVET",
        "ROOK", "RUDDER", "SALT", "SHINGLE", "SLATE", "SPARROW", "SPECTER", "SPOOL",
        "STITCH", "TANGENT", "THIMBLE", "THISTLE", "TORCH", "TRACER", "VALKYRIE", "WREN", "ZIPPER",
    };

    private static readonly string[] Postings =
    {
        "Transferred from a coastal patrol unit after its airstrip closed.",
        "Learned to fly supply runs between isolated mountain settlements.",
        "Former flight-test technician who traded the telemetry desk for a cockpit.",
        "Joined the squadron after a conversion course from heavy transports.",
        "Came through the reserve program while working nights in an engine shop.",
        "Former reconnaissance pilot with a habit of noticing the second road out.",
        "Trained at an inland academy where crosswinds were part of every checkride.",
        "Flew civilian survey routes before volunteering for military conversion.",
        "Returned to flying after a posting at a remote radar station.",
        "Moved from maritime search and rescue into armed escort work.",
        "Grew up beside a freight airfield and paid for lessons loading cargo.",
        "Qualified on helicopters before moving to fixed-wing operations.",
        "Former ferry pilot accustomed to unfamiliar cockpits and short briefings.",
        "Finished flight school on a dispersed strip with a temporary control tower.",
        "Left an aerobatic team when its aircraft were requisitioned.",
        "Began as a crew chief and still knows the maintenance staff by name.",
        "Transferred from a night-navigation training detachment.",
        "Flew medical supplies along the coast before joining the reserves.",
        "Arrived from an electronic-warfare unit with a battered notebook of radar signatures.",
        "Was assigned here after an advanced interception course.",
        "Learned instrument flying in weather that kept the rest of the school grounded.",
        "Spent a previous posting testing emergency procedures in a simulator.",
        "Entered flight training through an engineering scholarship.",
        "Former agricultural pilot with an unusually good eye for wires and pylons.",
        "Requested a frontline transfer after a quiet posting as a liaison pilot.",
        "Flew geological surveys over the northern plateau before enlisting.",
        "Completed conversion training with a unit that no longer exists.",
        "Served as a navigation instructor before returning to an operational squadron.",
        "Learned formation discipline towing gliders at a small civilian club.",
        "Transferred from a transport wing during the latest reorganization.",
        "Flew border observation routes from a succession of temporary airfields.",
        "Earned a commission after years servicing aircraft on the night shift.",
    };

    private static readonly string[] Habits =
    {
        "Draws escape routes on the back of every briefing sheet.",
        "Checks the fuel figures twice before discussing anything else.",
        "Keeps a folded map in a pocket even when the navigation system works.",
        "Collects unit patches but refuses to sew them onto a flight suit.",
        "Carries a cheap watch set to the airfield's clock.",
        "Writes letters home after every flight and rarely mentions the flying.",
        "Can identify most engines before the aircraft comes into view.",
        "Always brings an extra pencil to the briefing.",
        "Keeps the same dented mug on the ready-room shelf.",
        "Studies weather reports with more interest than the mission board.",
        "Marks safe forced-landing sites on routine transit flights.",
        "Plays correspondence chess with someone at a distant base.",
        "Repairs old radios during stand-downs.",
        "Remembers ground crews' coffee orders better than their ranks.",
        "Saves every handwritten note from the maintenance team.",
        "Has a tiny sketchbook full of unfamiliar coastlines.",
        "Counts aircraft returning to the pattern before leaving the apron.",
        "Refuses to change a pair of badly faded flying gloves.",
        "Reads detective novels with the last page carefully folded shut.",
        "Makes elaborate breakfasts whenever the alert schedule allows.",
        "Keeps a list of good landing strips and bad vending machines.",
        "Practices recognition silhouettes on scraps of packaging.",
        "Tunes the ready-room guitar but almost never plays it.",
        "Records a short voice diary after debriefing.",
        "Labels personal tools so carefully that nobody borrows them twice.",
        "Still carries a lucky token from the first solo flight.",
        "Takes the long way to the hangar to check the windsock.",
        "Trades paperback books with transport crews.",
        "Knows the distance to home from every base on the route map.",
        "Prefers a quiet walk around the aircraft to a motivational speech.",
        "Keeps a photograph tucked inside the checklist cover.",
        "Treats every debrief as a chance to learn one useful thing.",
    };

    private static readonly string[][] RadioHabits =
    {
        new[]
        {
            "Radio calls are precise, even off duty.",
            "Reads back the details everyone else assumes.",
            "Likes a clear plan and a clean handover.",
            "Leaves room on the frequency for the next voice.",
            "Corrects mistakes quietly and records them honestly.",
            "Has a checklist for the checklist.",
        },
        new[]
        {
            "Sounds impatient whenever the flight is holding.",
            "Volunteers first and asks about the weather second.",
            "Treats the training scoreboard as unfinished business.",
            "Keeps radio calls short and full of urgency.",
            "Wants the first slot on the launch schedule.",
            "Turns almost every ready-room game into a competition.",
        },
        new[]
        {
            "Speaks at the same measured pace during an alarm as at breakfast.",
            "Can make a long holding pattern sound uneventful.",
            "Waits for the frequency to clear before answering.",
            "Is usually the person who reminds the flight to breathe.",
            "Never raises a voice to win an argument.",
            "Makes time to check on the newest member of the flight.",
        },
        new[]
        {
            "Delivers jokes so flatly that new arrivals miss them.",
            "Describes alarming weather as a minor scheduling problem.",
            "Has an unflattering nickname for every aircraft flown.",
            "Keeps the best remarks for the moment after the danger passes.",
            "Answers compliments with a complaint about the coffee.",
            "Insists the aircraft is the difficult half of the partnership.",
        },
        new[]
        {
            "Reports everything twice and apologises for the second time.",
            "Still keeps the first-solo photograph inside the helmet bag.",
            "Asks the questions the rest of the flight stopped asking.",
            "Writes down what the old hands say and reads it before every sortie.",
            "Has not yet learned to sound calm, only to fly calm.",
        },
        new[]
        {
            "Uses fewer words on the radio than anyone on the base.",
            "Was once timed at four syllables for an entire engagement.",
            "Nobody has heard the voice change pitch, in the air or out of it.",
            "Debriefs in numbers and leaves the adjectives to others.",
            "Regards an exclamation mark as a maintenance fault.",
        },
    };

    private static readonly int[] HabitOf = { 2, 4, 1, 5, 3, 0 };
}

internal enum PortraitBody { Male = 0, Female = 1 }

internal readonly struct PortraitSelection : IEquatable<PortraitSelection>
{
    public PortraitBody Body { get; }
    public int Face { get; }
    public int Hair { get; }
    public int Uniform { get; }
    public int Accessory { get; }
    public int Backdrop { get; }

    public PortraitSelection(PortraitBody body, int face, int hair, int uniform, int accessory, int backdrop)
    {
        Body = body;
        Face = face;
        Hair = hair;
        Uniform = uniform;
        Accessory = Math.Max(0, Math.Min(PilotPortraitGenerator.AccessoryCount - 1, accessory));
        Backdrop = backdrop;
    }

    public bool Equals(PortraitSelection other) =>
        Body == other.Body && Face == other.Face && Hair == other.Hair && Uniform == other.Uniform &&
        Accessory == other.Accessory && Backdrop == other.Backdrop;

    public override bool Equals(object obj) => obj is PortraitSelection other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = (int)Body;
            hash = hash * 31 + Face;
            hash = hash * 31 + Hair;
            hash = hash * 31 + Uniform;
            hash = hash * 31 + Accessory;
            return hash * 31 + Backdrop;
        }
    }

    public static bool operator ==(PortraitSelection left, PortraitSelection right) => left.Equals(right);
    public static bool operator !=(PortraitSelection left, PortraitSelection right) => !left.Equals(right);
}

internal readonly struct ResolvedPortraitParts
{
    public int FaceTile { get; }
    public int HairTile { get; }
    public int UniformTile { get; }
    public int FrontCollarTile { get; }
    public int AccessoryTile { get; }
    public int BackdropTile { get; }

    public ResolvedPortraitParts(int faceTile, int hairTile, int uniformTile, int frontCollarTile, int accessoryTile, int backdropTile)
    {
        FaceTile = faceTile;
        HairTile = hairTile;
        UniformTile = uniformTile;
        FrontCollarTile = frontCollarTile;
        AccessoryTile = accessoryTile;
        BackdropTile = backdropTile;
    }
}

/// <summary>
/// Builds a pilot's portrait picture from atlas tiles (face, hair, uniform, accessory, backdrop) and picks a fixed look
/// from the name and faction.
/// </summary>
internal static class PilotPortraitGenerator
{
    public const int Width = 256, Height = 320, AtlasColumns = 8, AtlasRows = 16;
    public const int AtlasWidth = Width * AtlasColumns, AtlasHeight = Height * AtlasRows, AtlasTileCount = AtlasColumns * AtlasRows;
    public const int FacesPerBody = 8, HairCount = 9, UniformCount = 14, AccessoryCount = 8, BackdropCount = 8;

    private const int MaleFaceStart = 0, FemaleFaceStart = 8, MaleHairStart = 16, FemaleHairStart = 24;
    private const int MaleUniformStart = 32, FemaleUniformStart = 40, BdfAccessoryStart = 48, PalaAccessoryStart = 55;
    private const int FrontCollarStart = 62, BackdropStart = 78, OriginalUniformCount = 8;
    private const int AdditionalUniformStart = 86, AdditionalFrontCollarStart = 98;

    public static PortraitSelection DefaultSelection => new PortraitSelection(PortraitBody.Male, 0, 0, 0, 0, 0);

    public static PortraitSelection Normalize(PortraitSelection selection)
    {
        PortraitBody body = selection.Body == PortraitBody.Female ? PortraitBody.Female : PortraitBody.Male;
        return new PortraitSelection(
            body,
            Math.Clamp(selection.Face, 0, FacesPerBody - 1),
            Math.Clamp(selection.Hair, 0, HairCount - 1),
            Math.Clamp(selection.Uniform, 0, UniformCount - 1),
            Math.Clamp(selection.Accessory, 0, AccessoryCount - 1),
            Math.Clamp(selection.Backdrop, 0, BackdropCount - 1));
    }

    public static ResolvedPortraitParts Resolve(PortraitSelection selection)
    {
        selection = Normalize(selection);
        bool female = selection.Body == PortraitBody.Female;
        int face = (female ? FemaleFaceStart : MaleFaceStart) + selection.Face;
        int hair = selection.Hair == 0 || selection.Accessory == 5 || selection.Accessory == 6
            ? -1 : (female ? FemaleHairStart : MaleHairStart) + selection.Hair - 1;
        int uniform, frontCollar;
        if (selection.Uniform < OriginalUniformCount)
        {
            uniform = (female ? FemaleUniformStart : MaleUniformStart) + selection.Uniform;
            frontCollar = FrontCollarStart + (female ? OriginalUniformCount : 0) + selection.Uniform;
        }
        else
        {
            int variant = (female ? UniformCount - OriginalUniformCount : 0) + selection.Uniform - OriginalUniformCount;
            uniform = AdditionalUniformStart + variant;
            frontCollar = AdditionalFrontCollarStart + variant;
        }
        bool pala = selection.Uniform == 2 || selection.Uniform == 3 || selection.Uniform == 6 || selection.Uniform == 7 ||
            selection.Uniform == 10 || selection.Uniform == 11 || selection.Uniform == 13;
        int accessory = selection.Accessory == 0 ? -1 :
            (pala ? PalaAccessoryStart : BdfAccessoryStart) + selection.Accessory - 1;
        return new ResolvedPortraitParts(face, hair, uniform, frontCollar, accessory, BackdropStart + selection.Backdrop);
    }

    public static string BodyLabel(PortraitBody body) => body == PortraitBody.Female ? "FEMALE" : "MALE";

    public static string UniformLabel(int uniform)
    {
        switch (Math.Clamp(uniform, 0, UniformCount - 1))
        {
            case 1: return "BDF COMMANDER";
            case 2: return "PALA PILOT";
            case 3: return "PALA COMMANDER";
            case 4: return "BDF SOLDIER";
            case 5: return "BDF CIVILIAN";
            case 6: return "PALA SOLDIER";
            case 7: return "PALA CIVILIAN";
            case 8: return "BDF LIGHT FLIGHT";
            case 9: return "BDF HEAVY FLIGHT";
            case 10: return "PALA DESERT FLIGHT";
            case 11: return "PALA HIGH-ALT FLIGHT";
            case 12: return "BDF FIELD COMMAND";
            case 13: return "PALA FIELD COMMAND";
            default: return "BDF PILOT";
        }
    }

    public static string AccessoryLabel(int accessory)
    {
        switch (Math.Clamp(accessory, 0, AccessoryCount - 1))
        {
            case 1: return "GLASSES";
            case 2: return "COMMS HEADSET";
            case 3: return "FIELD CAP";
            case 4: return "SERVICE CAP";
            case 5: return "FLIGHT HELMET";
            case 6: return "COMBAT HELMET";
            case 7: return "BERET";
            default: return "NONE";
        }
    }

    public static string BackdropLabel(int backdrop)
    {
        switch (Math.Clamp(backdrop, 0, BackdropCount - 1))
        {
            case 1: return "HANGAR";
            case 2: return "FLIGHT DECK";
            case 3: return "DESERT RAMP";
            case 4: return "OPERATIONS ROOM";
            case 5: return "COASTAL CITY";
            case 6: return "WOODLAND";
            case 7: return "NIGHT AIRFIELD";
            default: return "STUDIO SLATE";
        }
    }

    public static PortraitSelection Select(string identity, PortraitRole role, int faction = -1)
    {
        uint hash = Deterministic.HashString(identity ?? "WingCommand");
        var random = new Random(unchecked((int)hash));
        PortraitBody body = random.Next(2) == 0 ? PortraitBody.Male : PortraitBody.Female;
        int face = random.Next(FacesPerBody);
        int hair = random.Next(HairCount);
        int backdrop = random.Next(BackdropCount);
        int identityFaction = random.Next(2);
        int service = faction == 0 || faction == 1 ? faction : identityFaction;

        int variation = new Random(unchecked((int)(hash ^ 0x6D2B79F5u))).Next(role == PortraitRole.Commander ? 2 : 3);
        return new PortraitSelection(body, face, hair, UniformFor(role, service, variation), AccessoryFor(role, random.Next(4)), backdrop);
    }

    private static int AccessoryFor(PortraitRole role, int choice)
    {
        switch (role)
        {
            case PortraitRole.Commander: return choice == 2 ? 4 : choice == 3 ? 7 : choice;
            case PortraitRole.Soldier: return choice == 1 ? 2 : choice == 2 ? 3 : choice == 3 ? 6 : 0;
            case PortraitRole.Civilian: return choice;
            default: return choice == 3 ? 5 : choice;
        }
    }

    private static int UniformFor(PortraitRole role, int faction, int variation)
    {
        switch (role)
        {
            case PortraitRole.Commander: return variation == 0 ? (faction == 1 ? 3 : 1) : (faction == 1 ? 13 : 12);
            case PortraitRole.Soldier: return faction == 1 ? 6 : 4;
            case PortraitRole.Civilian: return faction == 1 ? 7 : 5;
            default: return variation == 0 ? (faction == 1 ? 2 : 0) : (faction == 1 ? 9 : 7) + variation;
        }
    }

    public static byte[] Compose(PortraitSelection selection, byte[] atlas) =>
        FinishDisplay(ComposeLayers(selection, atlas));

    internal static byte[] ComposeLayers(PortraitSelection selection, byte[] atlas)
    {
        if (atlas == null || atlas.Length != AtlasWidth * AtlasHeight * 4)
            throw new ArgumentException($"Expected a {AtlasWidth} x {AtlasHeight} RGBA portrait atlas.", nameof(atlas));
        ResolvedPortraitParts parts = Resolve(selection);
        var pixels = new byte[Width * Height * 4];
        for (int p = 3; p < pixels.Length; p += 4) pixels[p] = 255;
        Layer(pixels, atlas, parts.BackdropTile);
        Layer(pixels, atlas, parts.UniformTile);
        Layer(pixels, atlas, parts.FaceTile);
        int[] hairTop = selection.Accessory == 3 || selection.Accessory == 4 || selection.Accessory == 7
            ? CapUnderside(atlas, parts.AccessoryTile) : null;
        if (parts.HairTile >= 0) Layer(pixels, atlas, parts.HairTile, hairTop);
        Layer(pixels, atlas, parts.FrontCollarTile);
        if (parts.AccessoryTile >= 0)
        {
            int[] headsetRows = selection.Accessory == 2 && parts.HairTile < 0
                ? HeadsetBandRows(atlas, parts.FaceTile, parts.AccessoryTile) : null;
            Layer(pixels, atlas, parts.AccessoryTile, sourceTopRows: headsetRows);
        }
        return pixels;
    }

    internal static byte[] FinishDisplay(byte[] pixels)
    {
        var finished = new byte[pixels.Length];
        for (int y = 0; y < Height; y++)
        {
            int shade = (Height - 1 - y) % 4 == 2 ? 220 : 256;
            int lower = Math.Max(0, y - 1) * Width * 4;
            int upper = Math.Min(Height - 1, y + 1) * Width * 4;
            for (int x = 0; x < Width; x++)
            {
                int p = (y * Width + x) * 4;
                int left = (y * Width + Math.Max(0, x - 1)) * 4;
                int right = (y * Width + Math.Min(Width - 1, x + 1)) * 4;
                for (int c = 0; c < 3; c++)
                {
                    int soft = (pixels[p + c] * 8 + 2 * (pixels[left + c] + pixels[right + c] +
                        pixels[lower + x * 4 + c] + pixels[upper + x * 4 + c]) + 8) / 16;
                    finished[p + c] = (byte)((soft * shade + 128) / 256);
                }
                finished[p + 3] = pixels[p + 3];
            }
        }
        return finished;
    }

    private static int[] HeadsetBandRows(byte[] atlas, int faceTile, int equipmentTile)
    {
        int Alpha(int tile, int x, int top) => atlas[((AtlasHeight - (tile / AtlasColumns + 1) * Height + Height - 1 - top) *
            AtlasWidth + tile % AtlasColumns * Width + x) * 4 + 3];
        int crown = Height, bandBottom = -1;
        for (int top = 0; top < 80; top++)
        for (int x = 123; x <= 133; x++)
        {
            if (Alpha(faceTile, x, top) >= 230) crown = Math.Min(crown, top);
            if (Alpha(equipmentTile, x, top) >= 128) bandBottom = Math.Max(bandBottom, top);
        }
        if (crown >= 80 || bandBottom < 0 || crown == bandBottom) return null;
        const int join = 95;
        var rows = new int[Height];
        for (int top = 0; top < Height; top++)
            rows[top] = top >= join ? top : Math.Clamp((int)Math.Round(join + (top - join) *
                (join - bandBottom) / (double)(join - crown)), 0, Height - 1);
        rows[0] = 0;
        return rows;
    }

    private static int[] CapUnderside(byte[] atlas, int tile)
    {
        var minimumTop = new int[Width];
        int left = tile % AtlasColumns * Width;
        int bottom = AtlasHeight - (tile / AtlasColumns + 1) * Height;
        for (int x = 0; x < Width; x++)
        {
            int underside = -1;
            for (int top = 0; top < Height; top++)
                if (atlas[((bottom + Height - 1 - top) * AtlasWidth + left + x) * 4 + 3] >= 230) underside = top;
            minimumTop[x] = underside < 0 ? -1 : Math.Max(0, underside - 2);
        }
        int[] supported = (int[])minimumTop.Clone();
        for (int x = 0; x < Width; x++)
        {
            if (supported[x] >= 0) continue;
            minimumTop[x] = 0;
            for (int distance = 1; distance < Width; distance++)
            {
                int nearest = x - distance >= 0 && supported[x - distance] >= 0 ? x - distance :
                    x + distance < Width && supported[x + distance] >= 0 ? x + distance : -1;
                if (nearest < 0) continue;
                minimumTop[x] = supported[nearest];
                break;
            }
        }
        return minimumTop;
    }

    private static void Layer(byte[] pixels, byte[] atlas, int tile, int[] minimumTop = null, int[] sourceTopRows = null)
    {
        if (tile < 0 || tile >= AtlasTileCount) return;
        int left = tile % AtlasColumns * Width;
        int bottom = AtlasHeight - (tile / AtlasColumns + 1) * Height;
        for (int y = 0; y < Height; y++)
        {
            int sourceY = sourceTopRows == null ? y : Height - 1 - sourceTopRows[Height - 1 - y];
            for (int x = 0; x < Width; x++)
            {
                if (minimumTop != null && Height - 1 - y < minimumTop[x]) continue;
                int source = ((bottom + sourceY) * AtlasWidth + left + x) * 4;
                int target = (y * Width + x) * 4;
                int alpha = atlas[source + 3];
                if (alpha == 0) continue;
                if (alpha == 255)
                {
                    pixels[target] = atlas[source];
                    pixels[target + 1] = atlas[source + 1];
                    pixels[target + 2] = atlas[source + 2];
                    continue;
                }
                for (int c = 0; c < 3; c++)
                    pixels[target + c] = (byte)((atlas[source + c] * alpha + pixels[target + c] * (255 - alpha) + 127) / 255);
            }
        }
    }
}

internal enum LookLayer : byte { Body, Face, Hair, Suit, Scene, Accessory }

/// <summary>
/// Editing steps of the STUDIO page: next or random look per portrait layer, a fully random pilot, and whether a draft
/// differs from the saved record.
/// </summary>
internal static class PilotStudio
{
    public static int Count(LookLayer layer)
    {
        switch (layer)
        {
            case LookLayer.Body: return 2;
            case LookLayer.Face: return PilotPortraitGenerator.FacesPerBody;
            case LookLayer.Hair: return PilotPortraitGenerator.HairCount;
            case LookLayer.Suit: return PilotPortraitGenerator.UniformCount;
            case LookLayer.Accessory: return PilotPortraitGenerator.AccessoryCount;
            default: return PilotPortraitGenerator.BackdropCount;
        }
    }

    public static int Value(PortraitSelection s, LookLayer layer)
    {
        switch (layer)
        {
            case LookLayer.Body: return (int)s.Body;
            case LookLayer.Face: return s.Face;
            case LookLayer.Hair: return s.Hair;
            case LookLayer.Suit: return s.Uniform;
            case LookLayer.Accessory: return s.Accessory;
            default: return s.Backdrop;
        }
    }

    public static PortraitSelection Step(PortraitSelection s, LookLayer layer, int dir)
    {
        int n = Count(layer), v = ((Value(s, layer) + dir) % n + n) % n;
        return PilotPortraitGenerator.Normalize(new PortraitSelection(
            layer == LookLayer.Body ? (PortraitBody)v : s.Body,
            layer == LookLayer.Face ? v : s.Face,
            layer == LookLayer.Hair ? v : s.Hair,
            layer == LookLayer.Suit ? v : s.Uniform,
            layer == LookLayer.Accessory ? v : s.Accessory,
            layer == LookLayer.Scene ? v : s.Backdrop));
    }

    public static PortraitSelection RandomLook(Func<int, int> next) =>
        new PortraitSelection((PortraitBody)next(2), next(Count(LookLayer.Face)), next(Count(LookLayer.Hair)), next(Count(LookLayer.Suit)), next(Count(LookLayer.Accessory)),
            next(Count(LookLayer.Scene)));

    public static PortraitSelection Frozen(string name, string callsign, PortraitSelection? chosen, int faction = -1) =>
        chosen.HasValue ? PilotPortraitGenerator.Normalize(chosen.Value) : PilotPortraitGenerator.Select(name + "|" + callsign, PortraitRole.Pilot, faction);

    public static CustomPilotRecord DraftOf(CustomPilotRecord r) => r?.Clone();

    public static bool Same(CustomPilotRecord a, CustomPilotRecord b)
    {
        if (a == null || b == null) return ReferenceEquals(a, b);
        return a.Callsign == b.Callsign && a.Name == b.Name && a.ResolvedDialogueTag == b.ResolvedDialogueTag && a.Persona == b.Persona
            && (a.Background ?? "") == (b.Background ?? "") && a.HasCustomPortrait == b.HasCustomPortrait
            && (!a.HasCustomPortrait || a.Selection == b.Selection);
    }

    public static string TagAfterRename(string oldCallsign, string newCallsign, string tag) =>
        string.IsNullOrWhiteSpace(tag) || string.Equals(tag.Trim(), oldCallsign, StringComparison.OrdinalIgnoreCase) ? newCallsign : tag;

    public static CustomPilotRecord Generate(Func<int, int> next, Func<string, bool> taken)
    {
        var persona = (ChatterPersona)next(ChatterPersonas.Count);
        string callsign = PilotText.Callsign(PilotIdentity.Callsign(next, c => taken != null && taken(PilotText.Callsign(c))));
        var r = new CustomPilotRecord
        {
            Callsign = callsign, Name = PilotText.Name(PilotIdentity.Name(next)), DialogueTag = callsign, Persona = persona,
            Background = PilotText.Bio(PilotIdentity.Background(next, persona)),
        };
        r.ApplySelection(RandomLook(next));
        return r;
    }
}

/// <summary>The pilot a player flies as: what a host takes from a client, and which saved record is the one on screen.</summary>
internal static class PlayerPilot
{
    /// <summary>A saved pilot as a host takes it: name, callsign, voice and background, within the studio's limits.
    /// Experience, kills and skills are never taken: every war starts them fresh. Null when unusable.</summary>
    public static CustomPilotRecord Accept(string name, string callsign, int persona, string background)
    {
        var pilot = new CustomPilotRecord
        {
            Name = PilotText.Name(name), Callsign = PilotText.Callsign(callsign), Background = PilotText.Bio(background),
            Persona = persona >= 0 && persona < ChatterPersonas.Count ? (ChatterPersona)persona : ChatterPersona.Veteran,
        };
        return pilot.Name.Length == 0 || pilot.Callsign.Length == 0 ? null : pilot;
    }

    /// <summary><paramref name="callsign"/>, or the first numbered form of it ("DASH-2") nobody else flies under.</summary>
    public static string Free(string callsign, Func<string, bool> taken)
    {
        if (taken == null || !taken(callsign)) return callsign;
        for (int n = 2; n < 100; n++)
        {
            string numbered = PilotText.Numbered(callsign, n);
            if (!taken(numbered)) return numbered;
        }
        return callsign;
    }

    /// <summary>The saved record of the pilot shown as <paramref name="name"/> / <paramref name="callsign"/>: the exact one,
    /// else the same person under a numbered callsign. Null for an unsaved pilot.</summary>
    public static CustomPilotRecord Find(IReadOnlyList<CustomPilotRecord> records, string name, string callsign)
    {
        CustomPilotRecord numbered = null;
        for (int i = 0; i < records.Count; i++)
        {
            if (!Is(records[i], name, callsign)) continue;
            if (string.Equals(records[i].Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return records[i];
            numbered ??= records[i];
        }
        return numbered;
    }

    /// <summary>Whether <paramref name="saved"/> is the pilot shown as <paramref name="name"/> / <paramref name="callsign"/>:
    /// the same person, under one callsign or a numbered form of it (numbered at takeoff, or when saved).</summary>
    public static bool Is(CustomPilotRecord saved, string name, string callsign) =>
        saved != null && !string.IsNullOrEmpty(callsign) && string.Equals(saved.Name, name, StringComparison.Ordinal) &&
        (string.Equals(saved.Callsign, callsign, StringComparison.OrdinalIgnoreCase) ||
         NumberedFrom(callsign, saved.Callsign) || NumberedFrom(saved.Callsign, callsign));

    private static bool NumberedFrom(string numbered, string stem)
    {
        int dash = numbered.LastIndexOf('-');
        return dash > 0 && int.TryParse(numbered.Substring(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 1 &&
            string.Equals(PilotText.Numbered(stem, n), numbered, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The pilot in one player's seat this war. A random one until the player's saved pick takes it over.</summary>
internal class PilotSeat
{
    public string Name, Callsign, Background;
    public int Persona;
    /// <summary>Saved: the pilot is a saved one. Flown: they have taken a seat. Declared: this war's pick was taken.</summary>
    public bool Saved, Flown, Declared;

    /// <summary>The war's pick: taken once, and it takes the seat only before the first flight, so a pilot stays the same
    /// within a war and a successor after death stays random. A callsign someone else flies gets a number.</summary>
    public void Declare(CustomPilotRecord pick, Func<string, bool> taken)
    {
        if (pick == null || Declared) return;
        Declared = true;
        if (Flown) return;
        Name = pick.Name;
        Callsign = PlayerPilot.Free(pick.Callsign, taken);
        Background = pick.Background;
        Persona = (int)pick.Persona;
        Saved = true;
    }
}

/// <summary>
/// Cleans typed pilot texts: turns accents into plain letters, drops other symbols and cuts callsign, name, radio tag and
/// background to their maximum lengths.
/// </summary>
internal static class PilotText
{
    public const int CallsignChars = 14, NameChars = 24, TagChars = 24, BioChars = 280;

    public static string Numbered(string callsign, int n)
    {
        string stem = Callsign(callsign), suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
        if (stem.Length + suffix.Length > CallsignChars) stem = stem.Substring(0, CallsignChars - suffix.Length);
        return stem.TrimEnd(' ', '-') + suffix;
    }

    public static string Callsign(string s)
    {
        string ascii = Ascii(s, false).ToUpperInvariant();
        var sb = new StringBuilder(ascii.Length);
        foreach (char c in ascii)
        {
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-') sb.Append(c);
            else if (c == ' ' && sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
        }
        return Cap(sb.ToString(), CallsignChars).Trim(' ', '-');
    }

    public static string Name(string s) => Cap(Collapse(Ascii(s, false)), NameChars).Trim();
    public static string Tag(string s) => Cap(Collapse(Ascii(s, false)).ToUpperInvariant(), TagChars).Trim();
    public static string Bio(string s) => Cap(Ascii(s, true), BioChars).TrimEnd();

    private static string Ascii(string s, bool lines)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string d = s.Replace("\r\n", "\n").Replace('\r', '\n').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
        {
            if (c == '\n') sb.Append(lines ? '\n' : ' ');
            else if (c >= ' ' && c <= '~') sb.Append(c);
            else if (c < ' ' || c == '\u007f') sb.Append(' ');
            else if (c == '…') sb.Append("...");
            else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            else
            {
                string t = Table(c);
                if (t != null) sb.Append(t);
            }
        }
        return sb.ToString().Trim(' ');
    }

    private static string Table(char c)
    {
        switch (c)
        {
            case 'ł': return "l";
            case 'Ł': return "L";
            case 'ß': return "ss";
            case 'ø': return "o";
            case 'Ø': return "O";
            case 'đ': return "d";
            case 'Đ': return "D";
            case 'æ': return "ae";
            case 'Æ': return "AE";
            default: return null;
        }
    }

    private static string Collapse(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c == ' ' && (sb.Length == 0 || sb[sb.Length - 1] == ' ')) continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static string Cap(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
}

internal sealed class CustomPilotRecord
{
    public string Name { get; set; } = "UNKNOWN";
    public string Callsign { get; set; } = "PILOT";
    public string DialogueTag { get; set; }
    public ChatterPersona Persona { get; set; } = ChatterPersona.Veteran;
    public string Background { get; set; } = "";
    public int Xp { get; set; }
    public int Kills { get; set; }
    public int Sorties { get; set; }
    public int Missions { get; set; }
    /// <summary>The last war counted in <see cref="Missions"/> from the player's own flying, so a loaded battle does not count
    /// twice, and the experience earned in it so far (kept across a reconnect).</summary>
    public int War { get; set; }
    public int WarXp { get; set; }
    public int PortraitVersion { get; set; } = 3;
    public PortraitBody Body { get; set; } = PortraitBody.Male;
    public int Face { get; set; } = -1;
    public int Hair { get; set; }
    public int Uniform { get; set; }
    public int Accessory { get; set; }
    public int Backdrop { get; set; }

    public bool HasCustomPortrait => Face >= 0;

    public PortraitSelection Selection => PilotPortraitGenerator.Normalize(
        new PortraitSelection(Body, Face, Hair, Uniform, Accessory, Backdrop));

    public void ApplySelection(PortraitSelection selection)
    {
        selection = PilotPortraitGenerator.Normalize(selection);
        PortraitVersion = 3;
        Body = selection.Body;
        Face = selection.Face;
        Hair = selection.Hair;
        Uniform = selection.Uniform;
        Accessory = selection.Accessory;
        Backdrop = selection.Backdrop;
    }

    public string ResolvedDialogueTag =>
        !string.IsNullOrWhiteSpace(DialogueTag) ? DialogueTag.Trim().ToUpperInvariant() : Callsign.Trim().ToUpperInvariant();

    public CustomPilotRecord Clone(string newCallsign = null) =>
        new CustomPilotRecord
        {
            Name = Name, Callsign = newCallsign ?? Callsign, DialogueTag = DialogueTag,
            Persona = Persona, Background = Background, Xp = Xp, Kills = Kills, Sorties = Sorties,
            Missions = Missions, War = War, WarXp = WarXp, PortraitVersion = PortraitVersion, Body = Body, Face = Face,
            Hair = Hair, Uniform = Uniform, Accessory = Accessory, Backdrop = Backdrop,
        };
}

internal sealed class CustomPilotPayload
{
    public List<CustomPilotRecord> Pilots { get; } = new List<CustomPilotRecord>();
}

/// <summary>Reads and writes saved pilots as JSON for the pilot file, import and export; tolerates a single pilot, a bare list and missing fields.</summary>
internal static class CustomPilotCodec
{
    private static readonly JsonLoadSettings LoadSettings = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore };

    public static bool TryParseJson(string json, out JToken token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
            token = JToken.ReadFrom(reader, LoadSettings);
            while (reader.Read())
                if (reader.TokenType != JsonToken.Comment) return false;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static CustomPilotPayload Decode(string json)
    {
        var payload = new CustomPilotPayload();
        if (!TryParseJson(json, out JToken root)) return payload;

        if (root is JObject obj)
        {
            if (obj.TryGetValue("pilots", StringComparison.OrdinalIgnoreCase, out JToken listToken) && listToken is JArray pilotList)
            {
                foreach (JToken item in pilotList)
                    if (item is JObject pilotObj)
                    {
                        CustomPilotRecord record = ParsePilot(pilotObj);
                        if (record != null) payload.Pilots.Add(record);
                    }
            }
            else if (obj.ContainsKey("callsign") || obj.ContainsKey("name"))
            {
                CustomPilotRecord record = ParsePilot(obj);
                if (record != null) payload.Pilots.Add(record);
            }
        }
        else if (root is JArray array)
        {
            foreach (JToken item in array)
                if (item is JObject pilotObj)
                {
                    CustomPilotRecord record = ParsePilot(pilotObj);
                    if (record != null) payload.Pilots.Add(record);
                }
        }
        return payload;
    }

    private static CustomPilotRecord ParsePilot(JObject dict)
    {
        string callsign = Str(dict, "callsign");
        if (string.IsNullOrWhiteSpace(callsign)) return null;

        string name = Str(dict, "name");
        if (string.IsNullOrWhiteSpace(name)) name = callsign;

        string tag = Str(dict, "dialoguetag");
        if (string.IsNullOrWhiteSpace(tag)) tag = callsign.ToUpperInvariant();

        string personaStr = Str(dict, "persona");
        ChatterPersona persona = !string.IsNullOrWhiteSpace(personaStr) ? ChatterPersonas.Parse(personaStr) : ChatterPersona.Veteran;

        string background = Str(dict, "background") ?? "";
        int xp = Int(dict, "xp", 0);
        int kills = Int(dict, "kills", 0);
        int sorties = Int(dict, "sorties", 0);
        int missions = Int(dict, "missions", 0);

        int face = Int(dict, "face", -1);
        int hair = Int(dict, "hair", -1);
        int uniform = Int(dict, "uniform", -1);
        int accessory = Int(dict, "accessory", 0);
        int backdrop = Int(dict, "backdrop", -1);
        int portraitVersion = Int(dict, "portraitVersion", 0);
        PortraitBody body = string.Equals(Str(dict, "body"), "female", StringComparison.OrdinalIgnoreCase)
            ? PortraitBody.Female
            : PortraitBody.Male;

        var record = new CustomPilotRecord
        {
            Name = name.Trim(),
            Callsign = callsign.Trim().ToUpperInvariant(),
            DialogueTag = tag.Trim().ToUpperInvariant(),
            Persona = persona,
            Background = background.Trim(),
            Xp = Math.Max(0, xp),
            Kills = Math.Max(0, kills),
            Sorties = Math.Max(0, sorties),
            Missions = Math.Max(0, missions),
            War = Int(dict, "war", 0),
            WarXp = Math.Max(0, Int(dict, "warXp", 0)),
        };

        if (face >= 0)
            record.ApplySelection(new PortraitSelection(body, face, hair, uniform, portraitVersion >= 3 ? accessory : 0, backdrop));
        return record;
    }

    private static string Str(JObject obj, string key) =>
        obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken token) && token.Type != JTokenType.Null
            ? token.ToString()
            : null;

    private static int Int(JObject obj, string key, int fallback)
    {
        if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken token)) return fallback;
        if (token.Type == JTokenType.Integer) return token.Value<int>();
        if (token.Type == JTokenType.Float) return (int)token.Value<double>();
        return int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;
    }

    public static string Encode(IEnumerable<CustomPilotRecord> pilots)
    {
        var list = new JArray();
        if (pilots != null)
        {
            foreach (CustomPilotRecord p in pilots)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Callsign)) continue;
                var pilot = new JObject
                {
                    ["name"] = p.Name ?? "", ["callsign"] = p.Callsign, ["dialogueTag"] = p.ResolvedDialogueTag ?? "",
                    ["persona"] = p.Persona.ToString(), ["background"] = p.Background ?? "",
                    ["xp"] = p.Xp, ["kills"] = p.Kills, ["sorties"] = p.Sorties, ["missions"] = p.Missions, ["war"] = p.War, ["warXp"] = p.WarXp,
                };
                if (p.HasCustomPortrait)
                {
                    PortraitSelection selection = p.Selection;
                    pilot["portraitVersion"] = 3;
                    pilot["body"] = PilotPortraitGenerator.BodyLabel(selection.Body).ToLowerInvariant();
                    pilot["face"] = selection.Face;
                    pilot["hair"] = selection.Hair;
                    pilot["uniform"] = selection.Uniform;
                    pilot["accessory"] = selection.Accessory;
                    pilot["backdrop"] = selection.Backdrop;
                }
                list.Add(pilot);
            }
        }
        return new JObject { ["pilots"] = list }.ToString(Formatting.Indented) + Environment.NewLine;
    }
}

internal struct MissionLine
{
    public string Callsign;
    public bool Seated;
    public int Sorties, Kills, Xp;

    public static MissionLine Of(string callsign, bool seated, int sorties, int kills, int xp) =>
        new MissionLine { Callsign = callsign, Seated = seated, Sorties = sorties, Kills = kills, Xp = xp };
}

/// <summary>
/// The player's saved pilots in memory: save, rename, clone, delete and import with refusal reasons, and adding sorties,
/// kills and experience after flying.
/// </summary>
internal sealed class SavedPilotStore
{
    public const int Max = 24;

    private readonly List<CustomPilotRecord> records = new List<CustomPilotRecord>();

    public IReadOnlyList<CustomPilotRecord> Records => records;
    public int Version { get; private set; }

    public static bool Unreadable(string json) => !string.IsNullOrWhiteSpace(json) && !CustomPilotCodec.TryParseJson(json, out _);

    public static SavedPilotStore FromJson(string json, List<string> problems)
    {
        var store = new SavedPilotStore();
        if (string.IsNullOrWhiteSpace(json)) return store;
        if (Unreadable(json))
        {
            problems?.Add("not a pilots file (unreadable JSON); nothing loaded");
            return store;
        }
        foreach (CustomPilotRecord raw in CustomPilotCodec.Decode(json).Pilots)
        {
            CustomPilotRecord r = Clean(raw, keepRecord: true);
            if (r.Callsign.Length == 0) problems?.Add("a pilot with no usable callsign was skipped");
            else if (store.Find(r.Callsign) != null) problems?.Add("duplicate callsign " + r.Callsign + " loaded once");
            else if (store.records.Count >= Max)
            {
                problems?.Add("more than " + Max + " pilots: the rest were not loaded");
                break;
            }
            else store.records.Add(r);
        }
        return store;
    }

    public string ToJson() => CustomPilotCodec.Encode(records);

    public CustomPilotRecord Find(string callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign)) return null;
        string c = callsign.Trim();
        foreach (CustomPilotRecord r in records)
            if (string.Equals(r.Callsign, c, StringComparison.OrdinalIgnoreCase)) return r;
        return null;
    }

    public bool Save(CustomPilotRecord draft, string original, Func<string, bool> liveTaken, out string why)
    {
        why = null;
        if (draft == null)
        {
            why = "Nothing to save.";
            return false;
        }
        CustomPilotRecord clean = Clean(draft, keepRecord: false);
        CustomPilotRecord stored = Find(original);
        if (clean.Callsign.Length == 0) why = "A callsign needs a letter or a digit.";
        else
        {
            CustomPilotRecord other = Find(clean.Callsign);
            bool renamed = stored == null || !string.Equals(stored.Callsign, clean.Callsign, StringComparison.OrdinalIgnoreCase);
            if (other != null && !ReferenceEquals(other, stored)) why = clean.Callsign + " is already a saved pilot.";
            else if (renamed && liveTaken != null && liveTaken(clean.Callsign)) why = clean.Callsign + " is flying this mission unsaved.";
            else if (stored == null && records.Count >= Max) why = "The squadron keeps " + Max + " saved pilots at most.";
        }
        if (why != null) return false;
        if (stored == null) records.Add(clean);
        else
        {
            clean.Missions = stored.Missions;
            clean.Sorties = stored.Sorties;
            clean.Kills = stored.Kills;
            clean.Xp = stored.Xp;
            clean.War = stored.War;
            clean.WarXp = stored.WarXp;
            records[records.IndexOf(stored)] = clean;
        }
        Version++;
        return true;
    }

    public bool Remove(string callsign)
    {
        CustomPilotRecord r = Find(callsign);
        if (r == null) return false;
        records.Remove(r);
        Version++;
        return true;
    }

    public string CloneName(string callsign, Func<string, bool> liveTaken)
    {
        string stem = PilotText.Callsign(callsign);
        for (int n = 2; n < 100; n++)
        {
            string c = PilotText.Numbered(stem, n);
            if (Find(c) == null && (liveTaken == null || !liveTaken(c))) return c;
        }
        return stem;
    }

    /// <summary>Adds what the player newly flew in war <paramref name="war"/> to their saved pilot: the war counts once,
    /// sorties and kills add up, and the record keeps the experience of its best war. True when something changed.</summary>
    public bool Credit(string callsign, int war, int sorties, int kills, int xp)
    {
        CustomPilotRecord r = Find(callsign);
        if (r == null || (sorties <= 0 && kills <= 0 && xp <= 0)) return false;
        if (r.War != war) { r.War = war; r.WarXp = 0; if (war != 0) r.Missions++; }
        r.WarXp += Math.Max(0, xp);
        r.Sorties += Math.Max(0, sorties);
        r.Kills += Math.Max(0, kills);
        r.Xp = Math.Max(r.Xp, r.WarXp);
        Version++;
        return true;
    }

    public void Import(IEnumerable<CustomPilotRecord> incoming, Func<string, bool> liveTaken, out int added, out int skipped)
    {
        added = skipped = 0;
        if (incoming == null) return;
        foreach (CustomPilotRecord raw in incoming)
        {
            CustomPilotRecord r = raw != null ? Clean(raw, keepRecord: false) : null;
            if (r == null || r.Callsign.Length == 0 || Find(r.Callsign) != null || records.Count >= Max
                || (liveTaken != null && liveTaken(r.Callsign)))
            {
                skipped++;
                continue;
            }
            records.Add(r);
            added++;
        }
        if (added > 0) Version++;
    }

    public bool Tally(IReadOnlyList<MissionLine> lines)
    {
        bool changed = false;
        if (lines == null) return false;
        foreach (MissionLine l in lines)
        {
            if (!l.Seated) continue;
            CustomPilotRecord r = Find(l.Callsign);
            if (r == null) continue;
            r.Missions++;
            r.Sorties += Math.Max(0, l.Sorties);
            r.Kills += Math.Max(0, l.Kills);
            r.Xp = Math.Max(r.Xp, l.Xp);
            changed = true;
        }
        if (changed) Version++;
        return changed;
    }

    private static CustomPilotRecord Clean(CustomPilotRecord raw, bool keepRecord)
    {
        string callsign = PilotText.Callsign(raw.Callsign);
        string name = PilotText.Name(raw.Name);
        var r = new CustomPilotRecord
        {
            Callsign = callsign,
            Name = name.Length > 0 ? name : callsign,
            DialogueTag = PilotText.Tag(raw.DialogueTag),
            Persona = Enum.IsDefined(typeof(ChatterPersona), raw.Persona) ? raw.Persona : ChatterPersona.Veteran,
            Background = PilotText.Bio(raw.Background),
            Missions = keepRecord ? Math.Max(0, raw.Missions) : 0,
            Sorties = keepRecord ? Math.Max(0, raw.Sorties) : 0,
            Kills = keepRecord ? Math.Max(0, raw.Kills) : 0,
            Xp = keepRecord ? Math.Max(0, raw.Xp) : 0,
            War = keepRecord ? raw.War : 0,
            WarXp = keepRecord ? Math.Max(0, raw.WarXp) : 0,
        };
        if (r.DialogueTag.Length == 0) r.DialogueTag = callsign;
        r.ApplySelection(PilotStudio.Frozen(r.Name, r.Callsign, raw.HasCustomPortrait ? raw.Selection : (PortraitSelection?)null));
        return r;
    }
}

internal static class PersonnelFile
{
    public const int Bars = 28;

    public static string Number(string callsign, string name)
    {
        uint h = Hash(callsign, name);
        return "PF-" + (h % 10000u).ToString("0000", CultureInfo.InvariantCulture);
    }

    public static int Pattern(string callsign, string name, int[] into)
    {
        if (into == null) return 0;
        uint h = Hash(callsign, name);
        int n = into.Length < Bars ? into.Length : Bars;
        for (int i = 0; i < n; i++)
        {
            h = h * 1664525u + 1013904223u;
            into[i] = 1 + (int)((h >> 24) % 3u);
        }
        return n;
    }

    public static string Excerpt(string bio, int max)
    {
        if (string.IsNullOrWhiteSpace(bio) || max <= 0) return "";
        string s = bio.Trim().Replace('\r', ' ').Replace('\n', ' ');
        if (s.Length <= max) return s;
        int cut = s.LastIndexOf(' ', max);
        return (cut > max / 2 ? s.Substring(0, cut) : s.Substring(0, max)).TrimEnd(' ', ',', ';', '-');
    }

    private static uint Hash(string a, string b)
    {
        uint h = 2166136261u;
        h = Mix(h, a);
        h = (h ^ 0x1Fu) * 16777619u;
        return Mix(h, b);
    }

    private static uint Mix(uint h, string s)
    {
        if (s == null) return h;
        for (int i = 0; i < s.Length; i++) h = (h ^ char.ToUpperInvariant(s[i])) * 16777619u;
        return h;
    }
}

internal enum RibbonId : byte { Kills5, Kills10, Sorties5, Sorties20, Wingman, Veteran, Ace, Legend }

internal static class Ribbons
{
    public const int Max = 8;

    public static int For(int kills, int sorties, int rank, RibbonId[] into)
    {
        if (into == null) return 0;
        int n = 0;
        void Add(bool earned, RibbonId id)
        {
            if (earned && n < into.Length) into[n++] = id;
        }
        Add(kills >= 5, RibbonId.Kills5);
        Add(kills >= 10, RibbonId.Kills10);
        Add(sorties >= 5, RibbonId.Sorties5);
        Add(sorties >= 20, RibbonId.Sorties20);
        Add(rank >= 1, RibbonId.Wingman);
        Add(rank >= 2, RibbonId.Veteran);
        Add(rank >= 3, RibbonId.Ace);
        Add(rank >= 4, RibbonId.Legend);
        return n;
    }

    public static string Word(RibbonId id)
    {
        switch (id)
        {
            case RibbonId.Kills5: return "5 KILLS";
            case RibbonId.Kills10: return "10 KILLS";
            case RibbonId.Sorties5: return "5 SORTIES";
            case RibbonId.Sorties20: return "20 SORTIES";
            case RibbonId.Wingman: return "WINGMAN";
            case RibbonId.Veteran: return "VETERAN";
            case RibbonId.Ace: return "ACE";
            default: return "LEGEND";
        }
    }
}

internal struct PerkEffects
{
    public static float QuickDrawInterval = 0.6f, StandoffReach = 1.3f, SnapshotBoresight = 1.4f, HeadOnRange = 1.25f,
        HeadOnClosing = 350f, HeadOnConeDeg = 30f, ApexRange = 1.4f, ApexAltitude = 4000f, ApexMaxAspectDeg = 90f, TargetMasterKeep = 1.5f,
        TerrainHuggerClearance = -25f, EarlyWarningReaction = -1.5f, BreakTurnRange = 2500f;

    public float IntervalScale, ReachScale, BoresightScale, KeepScale, ClearanceDelta, ReactionDelta, BreakRange;
    public bool HeadOnJoust, ApexHunter;
    public int SplashShots;

    public static PerkEffects None => new PerkEffects
    {
        IntervalScale = 1f, ReachScale = 1f, BoresightScale = 1f, KeepScale = 1f, SplashShots = 1,
    };

    public static PerkEffects For(IList<PilotPerk> perks)
    {
        PerkEffects fx = None;
        if (perks == null) return fx;
        foreach (PilotPerk p in perks)
            switch (p)
            {
                case PilotPerk.QuickDraw: fx.IntervalScale = QuickDrawInterval; break;
                case PilotPerk.Standoff: fx.ReachScale = StandoffReach; break;
                case PilotPerk.Snapshot: fx.BoresightScale = SnapshotBoresight; break;
                case PilotPerk.HeadOnJoust: fx.HeadOnJoust = true; break;
                case PilotPerk.ApexHunter: fx.ApexHunter = true; break;
                case PilotPerk.SalvoSpecialist: fx.SplashShots = 2; break;
                case PilotPerk.TargetMaster: fx.KeepScale = TargetMasterKeep; break;
                case PilotPerk.TerrainHugger: fx.ClearanceDelta = TerrainHuggerClearance; break;
                case PilotPerk.EarlyWarning: fx.ReactionDelta = EarlyWarningReaction; break;
                case PilotPerk.BreakTurn: fx.BreakRange = BreakTurnRange; break;
            }
        return fx;
    }

    public float MaxRange(float maxRange, bool radar, float ownAltitude, float closingSpeed, float aspectDeg)
    {
        float scale = 1f;
        if (HeadOnJoust && closingSpeed > HeadOnClosing && aspectDeg < HeadOnConeDeg) scale *= HeadOnRange;
        if (ApexHunter && radar && ownAltitude > ApexAltitude && aspectDeg < ApexMaxAspectDeg) scale *= ApexRange;
        return maxRange * scale;
    }

    public float Boresight(float limit) => limit * BoresightScale;
}

internal static class PilotSkill
{
    public static float BasePrecision = 0.9f, PrecisionPerRank = 0.06f, MaxPrecision = 1.2f, InstinctPrecision = 0.05f;
    public static float BaseAggression = 0.4f, AggressionPerRank = 0.05f, MaxAggression = 0.8f;
    public static float EnergyFighterAggression = 0.1f, ApexHunterAggression = 0.05f;

    public static void For(WingRank rank, IReadOnlyList<PilotPerk> perks, float rankEffect, out float precision, out float aggression)
    {
        float steps = (int)rank * Scalar.Clamp(rankEffect, 0f, 2f);
        bool on = rankEffect > 0f;
        precision = BasePrecision + PrecisionPerRank * steps + (on && Has(perks, PilotPerk.WingmanInstinct) ? InstinctPrecision : 0f);
        aggression = BaseAggression + AggressionPerRank * steps +
                     (on && Has(perks, PilotPerk.EnergyFighter) ? EnergyFighterAggression : 0f) +
                     (on && Has(perks, PilotPerk.ApexHunter) ? ApexHunterAggression : 0f);
        precision = Math.Min(MaxPrecision, precision);
        aggression = Math.Min(MaxAggression, aggression);
    }

    private static bool Has(IReadOnlyList<PilotPerk> perks, PilotPerk perk)
    {
        if (perks == null) return false;
        for (int i = 0; i < perks.Count; i++)
            if (perks[i] == perk) return true;
        return false;
    }
}

internal static class PilotStatuses
{
    public static PilotStatus Of(bool lost, PilotRecoveryStatus recovery, bool flying, bool reserved, bool localSar, bool rescueGoing)
    {
        if (lost) return PilotStatus.Kia;
        if (recovery == PilotRecoveryStatus.Captured) return PilotStatus.Captured;
        if (localSar) return PilotStatus.LocalSar;
        if (recovery == PilotRecoveryStatus.Downed) return rescueGoing ? PilotStatus.Rescue : PilotStatus.Downed;
        if (recovery == PilotRecoveryStatus.Missing) return PilotStatus.Missing;
        if (flying) return PilotStatus.Flying;
        return reserved ? PilotStatus.Inbound : PilotStatus.Free;
    }
}
