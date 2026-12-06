using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum PilotLifeMode { Respawning, OneLife }

internal enum HuntOutcome { Hunting, Defeated, TargetLost, Expired }

internal sealed class AceCareer
{
    private readonly HashSet<int> recordedDeaths = new HashSet<int>();
    private readonly Queue<int> deathOrder = new Queue<int>(16);
    public const int MaximumPlayers = 64, MaximumWings = 4, MaximumHistory = 32, MaximumBonus = 20;
    public const float GraceSeconds = 180f, LifetimeSeconds = 900f, CoolDelay = 60f, CoolSeconds = 480f, MaxShare = 0.4f;

    public int Generation { get; private set; }
    public int Deaths { get; private set; }
    public int Defeats { get; private set; }
    public int BonusPoints { get; private set; }
    public int ScoreOrigin { get; private set; }
    public float Heat { get; private set; }
    private float heatAt = float.NegativeInfinity, cooledAt;
    public float ReadyAt { get; private set; } = GraceSeconds;
    public bool Hunting { get; private set; }
    public bool ReplacementPending { get; private set; }
    public int Tier => Math.Min(5, 1 + Defeats);

    public AceCareer(int generation = 1, int scoreOrigin = 0)
    {
        Generation = Math.Max(1, generation);
        ScoreOrigin = Math.Max(0, scoreOrigin);
    }

    public float Threshold(float initial) => initial * Math.Min(5f, 1f + Defeats * 0.35f);

    public bool AddHeat(float amount, float now, float threshold)
    {
        if (!float.IsFinite(amount) || !float.IsFinite(now) || !float.IsFinite(threshold) || threshold <= 0f || amount <= 0f ||
            Hunting || ReplacementPending || now < ReadyAt) return false;
        Heat = Math.Min(threshold, Heat + Math.Min(amount, threshold * MaxShare));
        heatAt = now;
        return Heat >= threshold;
    }

    public void Cool(float now, float threshold)
    {
        if (!float.IsFinite(now)) return;
        float from = Math.Max(cooledAt, heatAt + CoolDelay);
        cooledAt = now;
        if (!float.IsFinite(threshold) || threshold <= 0f || Hunting || now <= from) return;
        Heat = Math.Max(0f, Heat - threshold * (now - from) / CoolSeconds);
    }

    public void Begin() { Hunting = true; Heat = 0f; }

    public void Finish(float now, float cooldown, bool credited)
    {
        if (!Hunting) return;
        Hunting = false;
        Heat = 0f;
        ReadyAt = now + cooldown;
        if (credited) CreditVictory();
    }

    public void CreditVictory()
    {
        Defeats = Math.Min(100, Defeats + 1);
        BonusPoints = Math.Min(MaximumBonus, BonusPoints + 1);
    }

    public void PilotDied(bool oneLife)
    {
        Deaths = Math.Min(10000, Deaths + 1);
        ReplacementPending |= oneLife;
    }

    public bool HasObservedDeath(int pilotId) => recordedDeaths.Contains(pilotId);

    public bool RecordDeath(int pilotId, bool oneLife)
    {
        if (!recordedDeaths.Add(pilotId)) return false;
        deathOrder.Enqueue(pilotId);
        if (deathOrder.Count > 16) recordedDeaths.Remove(deathOrder.Dequeue());
        PilotDied(oneLife);
        return true;
    }

    public bool Replace(int score)
    {
        if (!ReplacementPending) return false;
        Generation++;
        Defeats = BonusPoints = 0;
        ScoreOrigin = Math.Max(0, score);
        Heat = 0;
        ReplacementPending = false;
        return true;
    }

    public static int WingSize(int tier) => tier >= 5 ? 4 : tier >= 3 ? 3 : 2;

    public static int SpawnTier(int careerTier, int returningTier, int debugTier = 0)
    {
        if (debugTier < 0 || debugTier > 5) throw new ArgumentOutOfRangeException(nameof(debugTier));
        return debugTier != 0 ? debugTier : Math.Min(5, Math.Max(careerTier, returningTier + 1));
    }
}

internal struct SnapshotRevision
{
    private const uint Offset = 2166136261u, Prime = 16777619u;
    private uint state;

    public static SnapshotRevision Start() => new SnapshotRevision { state = Offset };
    public void Add(bool value) => Mix(value ? 1u : 0u);
    public void Add(int value) => Mix(unchecked((uint)value));
    public void Add(uint value) => Mix(value);

    public void Add(string value)
    {
        int length = value?.Length ?? 0;
        Mix((uint)length);
        for (int i = 0; i < length; i++) Mix(value[i]);
    }

    public uint Value
    {
        get
        {
            uint h = Deterministic.Avalanche(state ^ Offset);
            return h == 0u ? 1u : h;
        }
    }

    private void Mix(uint value)
    {
        unchecked { state = (((state ^ Offset) ^ value) * Prime) ^ Offset; }
    }
}

internal static class PlaneEngineMap
{
    internal const byte Stock = 0;
    internal const byte Range = 1;
    internal const float RangeFuelFactor = .90f;
    internal const float RangeThrottleCeiling = .85f;

    internal static bool IsDefined(byte mode) => mode == Stock || mode == Range;
    internal static float FuelFactor(byte mode) => mode == Range ? RangeFuelFactor : 1f;
    internal static float ThrottleCeiling(byte mode) => mode == Range ? RangeThrottleCeiling : 1f;
}

internal readonly struct PerkView
{
    public const byte NoPrerequisite = 255;
    public const byte BlockNone = 0;
    public const byte BlockGrade = 1;
    public const byte BlockCap = 2;
    public const byte BlockPoints = 3;

    public readonly byte Id;
    public readonly string Group;
    public readonly string Branch;
    public readonly string Name;
    public readonly string Description;
    public readonly byte Cost;
    public readonly byte Prerequisite;
    public readonly byte Block;
    public readonly bool Unlocked;
    public readonly bool Affordable;

    public PerkView(
        byte id, string group, string branch, string name, string description, byte cost,
        byte prerequisite, byte block, bool unlocked, bool affordable)
    {
        Id = id;
        Group = group;
        Branch = branch;
        Name = name;
        Description = description;
        Cost = cost;
        Prerequisite = prerequisite;
        Block = block;
        Unlocked = unlocked;
        Affordable = affordable;
    }
}

internal readonly struct PerkDefinition
{
    public const byte PickCost = 1;
    public readonly byte Id;
    public readonly string Lane;
    public readonly byte Grade;
    public readonly string Name;
    public readonly string Description;
    public readonly byte Cost;
    public readonly string Icon;

    public PerkDefinition(byte id, string lane, byte grade, string name, string description, string icon)
    {
        Id = id;
        Lane = lane;
        Grade = grade;
        Name = name;
        Description = description;
        Cost = grade == 1 ? (byte)0 : PickCost;
        Icon = icon;
    }
}

internal static class PerkCatalog
{
    public const string Qualifications = "OPS SKILLS";
    public const string Space = "SPACE";
    public const string Cyber = "CYBER";
    public const string Sof = "SOF";
    public static readonly string[] Lanes = { Space, Cyber, Sof };
    public const int MaximumDepth = 6;

    public static readonly PerkDefinition[] All =
    {
        new PerkDefinition(0, Space, 1, "RECON PASS", "OPTICAL: one sweep reveals your satellite's circle.", "Satellite"),
        new PerkDefinition(1, Space, 2, "SAT CAMERA", "OPTICAL: hold the camera on a target.", "Camera"),
        new PerkDefinition(2, Space, 3, "OVERWATCH", "RADAR: follow moving units for 60 s.", "Eye"),
        new PerkDefinition(3, Space, 4, "STARFALL", "KINETIC: 3-5 small rods walked in a line.", "Burst"),
        new PerkDefinition(4, Space, 5, "ORBITAL ROD", "KINETIC: one big rod, 420 m blast.", "Bomb"),
        new PerkDefinition(5, Space, 6, "4TH MODULE SLOT", "Capstone: carry every module at once.", "Settings"),

        new PerkDefinition(6, Cyber, 1, "ELINT SWEEP", "Reveal enemy radars in your truck's reach.", "RadarDish"),
        new PerkDefinition(7, Cyber, 2, "DECOY BARRAGE", "Flares meet missiles fired at you.", "Formation"),
        new PerkDefinition(8, Cyber, 3, "RADAR BLIND", "Jam one radar deep.", "EyeOff"),
        new PerkDefinition(9, Cyber, 4, "SIPHON", "Steal enemy front funds.", "Coins"),
        new PerkDefinition(10, Cyber, 5, "SAM NET DOWN", "A whole SAM net goes dark.", "WaveSine"),
        new PerkDefinition(11, Cyber, 6, "EMP", "Capstone: a high-altitude burst blinds radars wide.", "Broadcast"),

        new PerkDefinition(12, Sof, 1, "JTAC LASE", "Your team lases targets for your bombs.", "Crosshair"),
        new PerkDefinition(13, Sof, 2, "RECON TEAM", "Your team reveals what is around it.", "MapPin"),
        new PerkDefinition(14, Sof, 3, "FORTIFY", "Dig in a held town.", "Shield"),
        new PerkDefinition(15, Sof, 4, "SABOTAGE STRIKE", "Your team destroys a revealed site.", "Skull"),
        new PerkDefinition(16, Sof, 5, "DIRECT ACTION", "Raid a site from where the team stands.", "Building"),
        new PerkDefinition(17, Sof, 6, "TIER ONE", "Capstone: missions +20% odds, exposure rises at half rate.", "Territory")
    };

    public static byte PrerequisiteOf(byte id) =>
        IsDefined(id) && All[id].Grade > 1 ? (byte)(id - 1) : PerkView.NoPrerequisite;

    public static bool IsDefined(byte id) => id < All.Length;

    public static PerkDefinition Get(byte id)
    {
        if (!IsDefined(id)) throw new ArgumentOutOfRangeException(nameof(id));
        return All[id];
    }
}

internal static class PerkPoints
{
    public static int Earned(int score, int scorePerPoint, int maximumPoints)
    {
        int cap = Math.Min(Math.Max(0, maximumPoints), PerkCatalog.MaximumDepth);
        if (scorePerPoint <= 0 || cap <= 0) return 0;
        long remaining = Math.Max(0, score);
        long next = scorePerPoint;
        int picks = 0;
        while (picks < cap && remaining >= next)
        {
            remaining -= next;
            picks++;
            next += scorePerPoint;
        }
        return picks;
    }

    public static int EarnedForPilot(int score, int origin, int scorePerPoint, int maximumPoints, int bonus)
    {
        int pilotScore = Math.Max(0, Math.Max(0, score) - Math.Max(0, origin));
        int scorePoints = Earned(pilotScore, scorePerPoint, Math.Min(20, maximumPoints));
        return Math.Min(20, scorePoints + Math.Max(0, Math.Min(20, bonus)));
    }

    public static int RemainingToNext(int score, int scorePerPoint)
    {
        if (scorePerPoint <= 0) return -1;
        long remaining = Math.Max(0, score);
        long next = scorePerPoint;
        for (int grade = 0; grade < PerkCatalog.MaximumDepth; grade++)
        {
            if (remaining < next) return (int)Math.Min(int.MaxValue, next - remaining);
            remaining -= next;
            next += scorePerPoint;
        }
        return -1;
    }
}

internal sealed class PerkState
{
    public uint Mask { get; private set; }
    public PerkState(uint mask = 0u) => Mask = mask;

    public int SpentPoints
    {
        get
        {
            int spent = 0;
            for (int i = 0; i < PerkCatalog.All.Length; i++)
                if (Has(PerkCatalog.All[i].Id)) spent += PerkCatalog.All[i].Cost;
            return spent;
        }
    }

    public int AvailablePoints(int earnedPoints) => Math.Max(0, earnedPoints - SpentPoints);

    public bool Has(byte id) =>
        PerkCatalog.IsDefined(id) && (PerkCatalog.All[id].Grade == 1 || (Mask & (1u << id)) != 0u);

    public int GradeOf(string lane)
    {
        int grade = 0;
        for (int i = 0; i < PerkCatalog.All.Length; i++)
        {
            PerkDefinition definition = PerkCatalog.All[i];
            if (definition.Lane == lane && definition.Grade > grade && Has(definition.Id)) grade = definition.Grade;
        }
        return grade;
    }

    public bool PrerequisiteMet(byte id) =>
        PerkCatalog.IsDefined(id) &&
        (PerkCatalog.PrerequisiteOf(id) == PerkView.NoPrerequisite || Has(PerkCatalog.PrerequisiteOf(id)));

    public byte BlockOf(byte id, int earnedPoints)
    {
        if (!PerkCatalog.IsDefined(id) || Has(id)) return PerkView.BlockNone;
        PerkDefinition definition = PerkCatalog.Get(id);
        if (!PrerequisiteMet(id)) return PerkView.BlockGrade;
        return AvailablePoints(earnedPoints) >= definition.Cost ? PerkView.BlockNone : PerkView.BlockPoints;
    }

    public bool CanUnlock(byte id, int earnedPoints) =>
        PerkCatalog.IsDefined(id) && !Has(id) && BlockOf(id, earnedPoints) == PerkView.BlockNone;

    public bool TryUnlock(byte id, int earnedPoints)
    {
        if (!CanUnlock(id, earnedPoints)) return false;
        Mask |= 1u << id;
        return true;
    }

    public bool ForceUnlock(byte id)
    {
        if (!PerkCatalog.IsDefined(id) || Has(id)) return false;
        Mask |= 1u << id;
        return true;
    }
}

internal readonly struct AceSkillDefinition
{
    public readonly int Bit;
    public readonly string Code, Name, Description;

    public AceSkillDefinition(int bit, string code, string name, string description)
    {
        Bit = bit; Code = code; Name = name; Description = description;
    }
}

internal static class AceSkillCatalog
{
    public const int MaximumSkills = 4;
    public const int MaskWindow = 15;

    public static readonly AceSkillDefinition[] All =
    {
        new AceSkillDefinition(0, "TOUGH", "Toughness", "Reduced pilot damage while seated."),
        new AceSkillDefinition(1, "CM", "Countermeasures", "Faster flare bursts and stronger ECM."),
        new AceSkillDefinition(2, "NOTCH", "Notch Expert", "Radar-guided missiles lose track while beaming."),
        new AceSkillDefinition(3, "GHOST", "Ghost", "Guided missiles veer off at long range.")
    };

    public static bool IsDefined(int index) => index >= 0 && index < All.Length;
    public static bool Has(int abilityMask, int index) => IsDefined(index) && (abilityMask & (1 << All[index].Bit)) != 0;
}

internal enum EmblemLayer : byte { Shape, Division, Charge, Accent, Field, Second, Ink, Number }
internal enum EmblemFinish : byte { Colour, LowVis }
internal enum EmblemPaint : byte { Off, Colour, LowVis }

internal readonly struct EmblemDesign : IEquatable<EmblemDesign>
{
    public const int ShapeCount = 11, DivisionCount = 10, ChargeCount = 48, AccentCount = 5, TinctureCount = 12, NumberCount = 100, LayerCount = 8;
    public const int AccentRing = 1, AccentStars = 2, AccentBars = 3, AccentLaurel = 4;
    public const float LegibleContrast = 0.32f;

    public static readonly string[] ShapeNames =
        { "SHIELD", "ROUNDEL", "DELTA", "BANNER", "HEX", "DIAMOND", "PATCH", "ARCH", "ARROWHEAD", "SAWBLADE", "COFFIN" };
    public static readonly string[] DivisionNames =
        { "PLAIN", "PALE", "FESS", "BEND", "QUARTERS", "CHEVRON", "CHIEF", "BARS", "RAYS", "CHECKS" };
    public static readonly string[] ChargeNames =
    {
        "REACTOR ROSE", "CASH BAG", "NIGHT VIXEN", "REACTOR CAT", "KESTREL", "CROWN", "SIREN", "JACKPOT",
        "RADAR RABBIT", "CRATER MOON", "LIGHTNING BOLT", "NUCLEAR TREFOIL", "DECK QUEEN", "PLAYING CARDS", "LITTLE GREMLIN", "MANTA",
        "MOURNING WOLF", "RED WIDOW", "EMBER", "COMET GIRL", "CIRCUIT HEART", "DEAD RECKONING", "LOADED DICE", "FIREFLY",
        "KINGFISHER", "DIAMONDBACK", "HORSESHOE", "BROKEN CHAIN", "ORBIT OWL", "RED TIDE", "DEAD MANS HAND", "ATOMIC WARHEAD",
        "ALL IN CHIPS", "LUCKY SEVEN", "CHUD INTERCEPTOR", "BOMB HEART", "DECK RACCOON", "ACE PIGEON", "CROSSED DAGGERS", "TARGET LOCK",
        "ROCKET RIDER", "HEATWAVE", "DEVIL DUCK", "FUEL VAMPIRE", "HANGAR GOBLIN", "CINDER DRAGON", "GHOST FLIGHT", "MISSILE MOTH",
    };

    private static readonly int[] Plural = { 13, 22, 32, 38 };
    private static readonly int[] HostileCharges = { 4, 5, 9, 10, 11, 14, 15, 16, 17, 21, 25, 28, 29, 30, 31, 38, 39, 45, 47 };
    private static readonly int[] AnyCharge = Sequence(ChargeCount);
    public static readonly string[] AccentNames = { "NONE", "RING", "STARS", "BARS", "LAUREL" };
    public static readonly string[] TinctureNames =
        { "WHITE", "GOLD", "RED", "BLUE", "GREEN", "BLACK", "ORANGE", "PURPLE", "SKY", "OLIVE", "STEEL", "MAROON" };
    private static readonly string[] TinctureBlazon =
        { "ARGENT", "OR", "GULES", "AZURE", "VERT", "SABLE", "TENNE", "PURPURE", "CELESTE", "OLIVE", "CENDREE", "SANGUINE" };
    private static readonly Rgba[] Tinctures =
    {
        new Rgba(0.93f, 0.93f, 0.90f), new Rgba(0.95f, 0.76f, 0.18f), new Rgba(0.72f, 0.10f, 0.10f),
        new Rgba(0.10f, 0.26f, 0.60f), new Rgba(0.10f, 0.42f, 0.22f), new Rgba(0.06f, 0.06f, 0.07f),
        new Rgba(0.88f, 0.42f, 0.08f), new Rgba(0.40f, 0.16f, 0.52f), new Rgba(0.36f, 0.62f, 0.86f),
        new Rgba(0.36f, 0.38f, 0.20f), new Rgba(0.42f, 0.46f, 0.50f), new Rgba(0.38f, 0.07f, 0.12f),
    };
    private static readonly int[] AnyTincture = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
    private static readonly int[] HostileField = { 2, 5, 11, 6 };
    private static readonly int[] HostileInk = { 0, 1, 5, 2, 6 };
    private const int LegacyShapeCount = 4, LegacyChargeCount = 5, LegacyPaletteCount = 6;
    private static readonly byte[] LegacyField = { 4, 3, 1, 2, 5, 5 };
    private static readonly byte[] LegacyInk = { 0, 0, 5, 0, 8, 1 };

    public readonly byte Shape, Division, Charge, Accent, Field, Second, Ink, Number;

    public EmblemDesign(int shape, int division, int charge, int accent, int field, int second, int ink, int number)
    {
        Shape = (byte)Wrap(shape, ShapeCount);
        Division = (byte)Wrap(division, DivisionCount);
        Charge = (byte)Wrap(charge, ChargeCount);
        Accent = (byte)Wrap(accent, AccentCount);
        Field = (byte)Wrap(field, TinctureCount);
        Second = (byte)Wrap(second, TinctureCount);
        Ink = (byte)Wrap(ink, TinctureCount);
        Number = (byte)Wrap(number, NumberCount);
    }

    public static EmblemDesign Default => new EmblemDesign(0, 0, 4, AccentRing, 3, 2, 0, 0);
    public static readonly string DefaultText = Default.Encode();

    public static int Count(EmblemLayer layer)
    {
        switch (layer)
        {
            case EmblemLayer.Shape: return ShapeCount;
            case EmblemLayer.Division: return DivisionCount;
            case EmblemLayer.Charge: return ChargeCount;
            case EmblemLayer.Accent: return AccentCount;
            case EmblemLayer.Number: return NumberCount;
            default: return TinctureCount;
        }
    }

    public int Value(EmblemLayer layer)
    {
        switch (layer)
        {
            case EmblemLayer.Shape: return Shape;
            case EmblemLayer.Division: return Division;
            case EmblemLayer.Charge: return Charge;
            case EmblemLayer.Accent: return Accent;
            case EmblemLayer.Field: return Field;
            case EmblemLayer.Second: return Second;
            case EmblemLayer.Ink: return Ink;
            default: return Number;
        }
    }

    public EmblemDesign With(EmblemLayer layer, int delta)
    {
        EmblemDesign d = this;
        int Step(EmblemLayer l) => d.Value(l) + (l == layer ? delta : 0);
        return new EmblemDesign(Step(EmblemLayer.Shape), Step(EmblemLayer.Division), Step(EmblemLayer.Charge),
            Step(EmblemLayer.Accent), Step(EmblemLayer.Field), Step(EmblemLayer.Second), Step(EmblemLayer.Ink),
            Step(EmblemLayer.Number));
    }

    public string Name(EmblemLayer layer)
    {
        switch (layer)
        {
            case EmblemLayer.Shape: return ShapeNames[Shape];
            case EmblemLayer.Division: return DivisionNames[Division];
            case EmblemLayer.Charge: return ChargeNames[Charge];
            case EmblemLayer.Accent: return AccentNames[Accent];
            case EmblemLayer.Field: return TinctureNames[Field];
            case EmblemLayer.Second: return TinctureNames[Second];
            case EmblemLayer.Ink: return TinctureNames[Ink];
            default: return Number == 0 ? "NONE" : "NO. " + Number.ToString(CultureInfo.InvariantCulture);
        }
    }

    public string Encode()
    {
        var text = new StringBuilder(24);
        for (int i = 0; i < LayerCount; i++)
        {
            if (i > 0) text.Append('.');
            text.Append(Value((EmblemLayer)i).ToString(CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    public static bool TryParse(string text, out EmblemDesign design)
    {
        design = default;
        if (string.IsNullOrEmpty(text)) return false;
        string[] parts = text.Split('.');
        if (parts.Length != LayerCount && parts.Length != 3) return false;
        var values = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!byte.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return false;

        if (parts.Length == 3)
        {
            if (values[0] >= LegacyShapeCount || values[1] >= LegacyChargeCount || values[2] >= LegacyPaletteCount)
                return false;
            byte field = LegacyField[values[2]];
            design = new EmblemDesign(values[0], 0, values[1], 0, field, field, LegacyInk[values[2]], 0);
            return true;
        }
        for (int i = 0; i < LayerCount; i++)
            if (values[i] >= Count((EmblemLayer)i)) return false;
        design = new EmblemDesign(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7]);
        return true;
    }

    public static EmblemDesign Parse(string text, EmblemDesign fallback) =>
        TryParse(text, out EmblemDesign design) ? design : fallback;

    public static EmblemDesign Random(int seed) => Roll(new Random(seed), AnyTincture, AnyTincture, AnyCharge);

    public static EmblemDesign Hostile(string identity) =>
        Roll(new Random((int)(Deterministic.HashString(identity) & 0x7FFFFFFF)), HostileField, HostileInk, HostileCharges);

    private static int[] Sequence(int count)
    {
        var all = new int[count];
        for (int i = 0; i < count; i++) all[i] = i;
        return all;
    }

    private static EmblemDesign Roll(Random random, int[] fields, int[] inks, int[] charges)
    {
        int shape = random.Next(ShapeCount);
        int division = random.Next(100) < 30 ? 0 : 1 + random.Next(DivisionCount - 1);
        int charge = charges[random.Next(charges.Length)];
        int accent = random.Next(100) < 35 ? 0 : 1 + random.Next(AccentCount - 1);
        int field = fields[random.Next(fields.Length)];
        int ink = Pick(random, inks, field, LegibleContrast, field, LegibleContrast);
        int second = Pick(random, fields, ink, LegibleContrast, field, 0.10f);
        if (Contrast(ink, second) < LegibleContrast) division = 0;
        int number = random.Next(100) < 40 ? 1 + random.Next(NumberCount - 1) : 0;
        return new EmblemDesign(shape, division, charge, accent, field, second, ink, number);
    }

    private static int Pick(Random random, int[] set, int a, float gapA, int b, float gapB)
    {
        int start = random.Next(set.Length), best = set[start];
        float bestClear = float.MinValue;
        for (int i = 0; i < set.Length; i++)
        {
            int candidate = set[(start + i) % set.Length];
            float clear = Math.Min(Contrast(candidate, a) - gapA, Contrast(candidate, b) - gapB);
            if (clear >= 0f) return candidate;
            if (clear > bestClear) { bestClear = clear; best = candidate; }
        }
        return best;
    }

    public bool Legible => Contrast(Ink, Field) >= LegibleContrast &&
        (Division == 0 || Contrast(Ink, Second) >= LegibleContrast);

    public static float Contrast(int a, int b) => Math.Abs(Luminance(Tinctures[a]) - Luminance(Tinctures[b]));
    public static float Luminance(Rgba c) => 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;

    public static Rgba Paint(int tincture, EmblemFinish finish)
    {
        Rgba c = Tinctures[Wrap(tincture, TinctureCount)];
        if (finish != EmblemFinish.LowVis) return c;
        float grey = 0.30f + 0.34f * Luminance(c);
        return new Rgba(grey, grey, grey);
    }

    public string Blazon()
    {
        string f = TinctureBlazon[Field], s = TinctureBlazon[Second];
        var text = new StringBuilder(96);
        switch (Division)
        {
            case 1: text.Append("PER PALE ").Append(f).Append(" AND ").Append(s); break;
            case 2: text.Append("PER FESS ").Append(f).Append(" AND ").Append(s); break;
            case 3: text.Append("PER BEND ").Append(f).Append(" AND ").Append(s); break;
            case 4: text.Append("QUARTERLY ").Append(f).Append(" AND ").Append(s); break;
            case 5: text.Append("PER CHEVRON ").Append(f).Append(" AND ").Append(s); break;
            case 6: text.Append(f).Append(", A CHIEF ").Append(s); break;
            case 7: text.Append("BARRY ").Append(f).Append(" AND ").Append(s); break;
            case 8: text.Append("GYRONNY ").Append(f).Append(" AND ").Append(s); break;
            case 9: text.Append("CHEQUY ").Append(f).Append(" AND ").Append(s); break;
            default: text.Append(f); break;
        }
        string charge = ChargeNames[Charge];
        bool plural = Array.IndexOf(Plural, Charge) >= 0;
        text.Append(plural ? ", " : "AEIOU".Contains(charge[0]) ? ", AN " : ", A ").Append(charge)
            .Append(' ').Append(TinctureBlazon[Ink]);
        switch (Accent)
        {
            case AccentRing: text.Append(" WITHIN AN ANNULET"); break;
            case AccentStars: text.Append(", IN CHIEF THREE MULLETS"); break;
            case AccentBars: text.Append(", IN BASE TWO BARS"); break;
            case AccentLaurel: text.Append(" WITHIN A WREATH"); break;
        }
        if (Number > 0) text.Append(" · NO. ").Append(Number.ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private static int Wrap(int value, int count) => ((value % count) + count) % count;

    public bool Equals(EmblemDesign other) =>
        Shape == other.Shape && Division == other.Division && Charge == other.Charge && Accent == other.Accent &&
        Field == other.Field && Second == other.Second && Ink == other.Ink && Number == other.Number;

    public override bool Equals(object obj) => obj is EmblemDesign other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = Shape;
            hash = hash * 31 + Division;
            hash = hash * 31 + Charge;
            hash = hash * 31 + Accent;
            hash = hash * 31 + Field;
            hash = hash * 31 + Second;
            hash = hash * 31 + Ink;
            return hash * 101 + Number;
        }
    }

    public static bool operator ==(EmblemDesign a, EmblemDesign b) => a.Equals(b);
    public static bool operator !=(EmblemDesign a, EmblemDesign b) => !a.Equals(b);
}

internal static class EmblemMarks
{
    public const float Far = 1e6f;
    private const int Header = 7, Held = 12;
    private static readonly object Gate = new object();
    private static byte[] packed;
    private static byte[][] planes;
    private static int[] order;
    private static int cells, plane, count = -1, held;
    private static float unit;

    public static void Sample(int mark, float x, float y, out float figure, out float gold, out float red, out float line)
    {
        figure = gold = red = line = Far;
        byte[] art = Planes(mark);
        if (art == null) return;
        float u = (x * 0.5f + 0.5f) * cells - 0.5f, v = (y * 0.5f + 0.5f) * cells - 0.5f;
        if (u < 0f || v < 0f || u > cells - 1 || v > cells - 1) return;
        int x0 = (int)u, y0 = (int)v, x1 = Math.Min(x0 + 1, cells - 1), y1 = Math.Min(y0 + 1, cells - 1);
        float fx = u - x0, fy = v - y0;
        int a = y0 * cells + x0, b = y0 * cells + x1, c = y1 * cells + x0, d = y1 * cells + x1;
        float wa = (1f - fx) * (1f - fy), wb = fx * (1f - fy), wc = (1f - fx) * fy, wd = fx * fy;
        figure = (128f - (art[a] * wa + art[b] * wb + art[c] * wc + art[d] * wd)) * unit;
        if (figure > unit * 32f) return;
        a += plane; b += plane; c += plane; d += plane;
        gold = (128f - (art[a] * wa + art[b] * wb + art[c] * wc + art[d] * wd)) * unit;
        a += plane; b += plane; c += plane; d += plane;
        red = (128f - (art[a] * wa + art[b] * wb + art[c] * wc + art[d] * wd)) * unit;
        a += plane; b += plane; c += plane; d += plane;
        line = (128f - (art[a] * wa + art[b] * wb + art[c] * wc + art[d] * wd)) * unit;
    }

    private static byte[] Planes(int mark)
    {
        if (count < 0) Open();
        if (mark < 0 || mark >= count) return null;
        byte[] ready = planes[mark];
        if (ready != null) return ready;

        lock (Gate)
        {
            if (planes[mark] != null) return planes[mark];
            try
            {
                int at = BitConverter.ToInt32(packed, Header + mark * 8), length = BitConverter.ToInt32(packed, Header + mark * 8 + 4);
                var art = new byte[plane * 4];
                using (var source = new MemoryStream(packed, at, length, false))
                using (var inflate = new DeflateStream(source, CompressionMode.Decompress))
                {
                    int read = 0, got;
                    while (read < art.Length && (got = inflate.Read(art, read, art.Length - read)) > 0) read += got;
                    if (read != art.Length) return null;
                }
                if (held == Held)
                {
                    planes[order[0]] = null;
                    Array.Copy(order, 1, order, 0, Held - 1);
                    held--;
                }
                order[held++] = mark;
                planes[mark] = art;
                return art;
            }
            catch (Exception) { return null; }
        }
    }

    private static void Open()
    {
        lock (Gate)
        {
            if (count >= 0) return;
            int found = 0;
            try
            {
                Assembly home = typeof(EmblemMarks).Assembly;
                foreach (string name in home.GetManifestResourceNames())
                {
                    if (!name.EndsWith("emblem-art.bin", StringComparison.Ordinal)) continue;
                    using (Stream stream = home.GetManifestResourceStream(name))
                    using (var buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        packed = buffer.ToArray();
                    }
                    break;
                }
                if (packed != null && packed.Length > Header && packed[0] == 'E' && packed[1] == 'A' && packed[2] == 'R' && packed[3] == '2')
                {
                    cells = packed[5] | packed[6] << 8;
                    if (cells >= 32 && packed.Length >= Header + packed[4] * 8)
                    {
                        found = packed[4];
                        plane = cells * cells;
                        unit = 2f / (cells * 16f);
                        planes = new byte[found][];
                        order = new int[Held];
                    }
                }
            }
            catch (Exception) { found = 0; }
            count = found;
        }
    }
}

internal static class EmblemRaster
{
    private const float RimKey = 0.036f, RimInk = 0.102f, RimInner = 0.132f;
    private const float Keyline = 0.030f;
    private const float Far = 1e6f;
    private const int GoldTincture = 1, RedTincture = 2;

    private readonly struct Layout
    {
        public readonly float Cy, Scale, StarY, StarSpread, BaseY;
        public Layout(float cy, float scale, float starY, float starSpread, float baseY)
        { Cy = cy; Scale = scale; StarY = starY; StarSpread = starSpread; BaseY = baseY; }
    }

    private static readonly Layout[] Layouts =
    {
        new Layout(0.10f, 0.55f, 0.54f, 0.40f, -0.50f),
        new Layout(0.00f, 0.60f, 0.58f, 0.32f, -0.60f),
        new Layout(0.26f, 0.41f, 0.56f, 0.46f, -0.32f),
        new Layout(0.18f, 0.49f, 0.64f, 0.32f, -0.30f),
        new Layout(0.00f, 0.58f, 0.56f, 0.34f, -0.58f),
        new Layout(0.00f, 0.45f, 0.46f, 0.17f, -0.50f),
        new Layout(0.00f, 0.60f, 0.60f, 0.40f, -0.62f),
        new Layout(-0.08f, 0.54f, 0.48f, 0.26f, -0.66f),
        new Layout(0.06f, 0.45f, 0.40f, 0.36f, -0.40f),
        new Layout(0.00f, 0.50f, 0.47f, 0.27f, -0.48f),
        new Layout(0.12f, 0.43f, 0.66f, 0.20f, -0.56f),
    };

    public static void Render(EmblemDesign design, EmblemFinish finish, int size, bool shaded, byte[] rgba)
    {
        if (rgba == null || size <= 0 || rgba.Length < size * size * 4) throw new ArgumentException("emblem buffer too small");
        float px = 2f / size;
        Layout layout = Layouts[design.Shape];
        bool numbered = design.Number > 0, bars = design.Accent == EmblemDesign.AccentBars;
        float cy = layout.Cy, scale = layout.Scale;

        if (numbered || bars) { cy += 0.20f * scale; scale *= 0.84f; }
        if (design.Accent == EmblemDesign.AccentStars) { cy -= 0.14f * scale; scale *= 0.86f; }
        if (design.Accent == EmblemDesign.AccentLaurel) scale *= 0.80f;
        float baseY = layout.BaseY + (design.Accent == EmblemDesign.AccentRing ? 0.11f : 0f);

        Rgba field = EmblemDesign.Paint(design.Field, finish);
        Rgba second = EmblemDesign.Paint(design.Second, finish);
        Rgba ink = EmblemDesign.Paint(design.Ink, finish);
        Rgba key = finish == EmblemFinish.LowVis ? new Rgba(0.22f, 0.22f, 0.22f) : new Rgba(0.05f, 0.05f, 0.06f);

        bool dark = EmblemDesign.Luminance(EmblemDesign.Paint(design.Ink, EmblemFinish.Colour)) < 0.25f;
        float lift = finish == EmblemFinish.LowVis ? 0.40f : 0.50f;
        Rgba ivory = dark ? new Rgba(ink.R * 0.45f + lift, ink.G * 0.45f + lift, ink.B * 0.45f + lift) : ink;
        Rgba gold = design.Ink != GoldTincture && design.Field != GoldTincture ? EmblemDesign.Paint(GoldTincture, finish)
            : new Rgba(ivory.R * 0.62f + key.R * 0.38f, ivory.G * 0.62f + key.G * 0.38f, ivory.B * 0.62f + key.B * 0.38f);
        Rgba red = design.Second != design.Field && design.Second != design.Ink ? second
            : design.Ink != RedTincture && design.Field != RedTincture ? EmblemDesign.Paint(RedTincture, finish)
            : new Rgba(ivory.R * 0.40f + key.R * 0.60f, ivory.G * 0.40f + key.G * 0.60f, ivory.B * 0.40f + key.B * 0.60f);

        scale *= 1.12f;
        int o = 0;
        for (int row = 0; row < size; row++)
        {
            float y = (row + 0.5f) * px - 1f;
            for (int col = 0; col < size; col++, o += 4)
            {
                float x = (col + 0.5f) * px - 1f;
                float edge = Shape(design.Shape, x, y);
                float alpha = Cover(edge, px);
                if (alpha <= 0f)
                {
                    rgba[o] = rgba[o + 1] = rgba[o + 2] = rgba[o + 3] = 0;
                    continue;
                }

                float r = field.R, g = field.G, b = field.B;
                if (design.Division != 0)
                    Mix(ref r, ref g, ref b, second, Cover(-Division(design.Division, x, y - layout.Cy), px));

                float figure = Far, goldEdge = Far, redEdge = Far, lineEdge = Far;
                float qx = x / scale, qy = (y - cy) / scale;
                if (qx > -1f && qx < 1f && qy > -1f && qy < 1f)
                {
                    EmblemMarks.Sample(design.Charge, qx, qy, out figure, out goldEdge, out redEdge, out lineEdge);
                    figure *= scale;
                    goldEdge = Math.Max(goldEdge * scale, figure); redEdge = Math.Max(redEdge * scale, figure);
                    lineEdge = Math.Max(lineEdge * scale, figure);
                }

                float trim = Accent(design, layout, x, y, cy, scale, edge);
                if (numbered) trim = Math.Min(trim, Digits(design.Number, x, y - baseY));
                Mix(ref r, ref g, ref b, key, Cover(Math.Min(trim - Keyline, figure - Keyline * 0.4f), px));
                Mix(ref r, ref g, ref b, ink, Cover(trim, px));
                Mix(ref r, ref g, ref b, ivory, Cover(figure, px));
                Mix(ref r, ref g, ref b, gold, Cover(goldEdge, px));
                Mix(ref r, ref g, ref b, red, Cover(redEdge, px));
                Mix(ref r, ref g, ref b, key, Cover(lineEdge, px));

                Mix(ref r, ref g, ref b, key, Cover(-(edge + RimInner), px));
                Mix(ref r, ref g, ref b, ink, Cover(-(edge + RimInk), px));
                Mix(ref r, ref g, ref b, key, Cover(-(edge + RimKey), px));

                if (shaded)
                {
                    float light = 1f + 0.10f * y;
                    r *= light; g *= light; b *= light;
                }
                rgba[o] = Byte(r); rgba[o + 1] = Byte(g); rgba[o + 2] = Byte(b); rgba[o + 3] = Byte(alpha);
            }
        }
    }

    private const float Corner = 0.012f;
    private static readonly float[] ShieldPoints = Mirror(new[]
        { 0f, 0.92f, 0.42f, 0.80f, 0.84f, 0.92f, 0.80f, 0.06f, 0.44f, -0.58f, 0f, -0.94f });
    private static readonly float[] DeltaPoints = { -0.93f, 0.82f, 0.93f, 0.82f, 0f, -0.93f };
    private static readonly float[] BannerPoints = { -0.69f, 0.91f, 0.69f, 0.91f, 0.69f, -0.91f, 0f, -0.52f, -0.69f, -0.91f };
    private static readonly float[] HexPoints =
        { 0f, 0.93f, 0.805f, 0.465f, 0.805f, -0.465f, 0f, -0.93f, -0.805f, -0.465f, -0.805f, 0.465f };
    private static readonly float[] DiamondPoints = { 0f, 0.95f, 0.83f, 0f, 0f, -0.95f, -0.83f, 0f };
    private static readonly float[] PatchPoints = Mirror(new[]
        { 0f, 0.88f, 0.64f, 0.88f, 0.88f, 0.64f, 0.88f, -0.64f, 0.64f, -0.88f, 0f, -0.88f });
    private static readonly float[] ArrowheadPoints = Mirror(new[]
        { 0f, 0.66f, 0.86f, 0.93f, 0.70f, 0.10f, 0f, -0.95f });
    private static readonly float[] CoffinPoints = Mirror(new[]
        { 0f, 0.93f, 0.44f, 0.93f, 0.72f, 0.42f, 0.42f, -0.93f, 0f, -0.93f });

    private static float Shape(int shape, float x, float y)
    {
        switch (shape)
        {
            case 1: return Len(x, y) - 0.93f;
            case 2: return Poly(DeltaPoints, x, y) - Corner;
            case 3: return Poly(BannerPoints, x, y) - Corner;
            case 4: return Poly(HexPoints, x, y) - Corner;
            case 5: return Poly(DiamondPoints, x, y) - Corner;
            case 6: return Poly(PatchPoints, x, y) - Corner;
            case 7: return Math.Max(y > -0.20f ? Len(Math.Abs(x) + 0.355f, y + 0.20f) - 1.175f : Math.Abs(x) - 0.82f, -0.90f - y);
            case 8: return Poly(ArrowheadPoints, x, y) - Corner;
            case 9:
            {
                const float tooth = (float)(Math.PI / 6.0);
                float turn = ((float)Math.Atan2(y, x) + (float)Math.PI) / tooth, disc = Len(x, y) - 0.77f;
                if (disc < 0f) return disc - RimKey * 0.5f;
                return Math.Max((disc - 0.20f * (turn - (float)Math.Floor(turn))) * 0.85f, -RimKey * 0.5f);
            }
            case 10: return Poly(CoffinPoints, x, y) - Corner;
            default: return Poly(ShieldPoints, x, y) - Corner;
        }
    }

    private static float Division(int division, float x, float y)
    {
        switch (division)
        {
            case 1: return x;
            case 2: return -y;
            case 3: return -(x + y) * 0.7071f;
            case 4: return Math.Min(Math.Abs(x), Math.Abs(y)) * (x * y < 0f ? 1f : -1f);
            case 5: return (0.22f - 0.85f * Math.Abs(x) - y) * 0.762f;
            case 6: return y - 0.36f;
            case 7: return Stripe(y + 1f, 0.36f);
            case 8:
            {
                const float sector = (float)(Math.PI / 6.0);
                float angle = (float)Math.Atan2(y, x) + (float)Math.PI;
                float turn = angle / sector, cell = (float)Math.Floor(turn), into = turn - cell;
                float span = Math.Min(into, 1f - into) * sector * Len(x, y);
                return ((int)cell & 1) == 1 ? span : -span;
            }
            case 9:
            {
                const float cell = 0.42f;
                float cx = (float)Math.Floor(x / cell), cyl = (float)Math.Floor(y / cell);
                float fx = x / cell - cx, fy = y / cell - cyl;
                float span = Math.Min(Math.Min(fx, 1f - fx), Math.Min(fy, 1f - fy)) * cell;
                return (((int)cx + (int)cyl) & 1) != 0 ? span : -span;
            }
            default: return -Far;
        }
    }

    private static float Stripe(float along, float pitch)
    {
        float turn = along / pitch, cell = (float)Math.Floor(turn), into = turn - cell;
        float span = Math.Min(into, 1f - into) * pitch;
        return ((int)cell & 1) == 1 ? span : -span;
    }

    private const int Leaves = 6;
    private static readonly float[] LeafCos = new float[Leaves], LeafSin = new float[Leaves], LeafAxisCos = new float[Leaves], LeafAxisSin = new float[Leaves];

    static EmblemRaster()
    {
        for (int k = 0; k < Leaves; k++)
        {
            double at = (-64.0 + 24.0 * k) * Math.PI / 180.0, axis = at + (90.0 - 24.0) * Math.PI / 180.0;
            LeafCos[k] = (float)Math.Cos(at); LeafSin[k] = (float)Math.Sin(at);
            LeafAxisCos[k] = (float)Math.Cos(axis); LeafAxisSin[k] = (float)Math.Sin(axis);
        }
    }

    private static float Accent(EmblemDesign design, Layout layout, float x, float y, float cy, float scale, float edge)
    {
        float ax = Math.Abs(x);
        switch (design.Accent)
        {
            case EmblemDesign.AccentRing:
                return Math.Abs(edge + 0.195f) - 0.022f;
            case EmblemDesign.AccentStars:
                return Math.Min(Star(x, y - layout.StarY, 0.095f, 0.44f),
                    Star(ax - layout.StarSpread, y - layout.StarY + 0.06f, 0.095f, 0.44f));
            case EmblemDesign.AccentBars:
                if (design.Number == 0)
                    return Math.Min(Box(x, y - layout.BaseY - 0.05f, 0.27f, 0.027f), Box(x, y - layout.BaseY + 0.05f, 0.17f, 0.027f));
                float reach = (design.Number >= 10 ? DigitWidth + DigitGap * 0.5f : DigitWidth * 0.5f) + 0.15f;
                return Box(ax - reach, y - layout.BaseY, 0.075f, 0.027f);
            case EmblemDesign.AccentLaurel:
            {
                float radius = scale * 1.30f, length = scale * 0.25f, width = scale * 0.085f, best = Far;
                for (int k = design.Number > 0 ? 1 : 0; k < Leaves; k++)
                {
                    float lx = ax - radius * LeafCos[k], ly = y - cy - radius * LeafSin[k];
                    float u = lx * LeafAxisCos[k] + ly * LeafAxisSin[k], v = -lx * LeafAxisSin[k] + ly * LeafAxisCos[k];
                    best = Math.Min(best, (Len(u / length, v / width) - 1f) * width);
                }
                return best;
            }
            default: return Far;
        }
    }

    private const float DigitWidth = 0.125f, DigitHeight = 0.270f, DigitGap = 0.080f, DigitStroke = 0.026f;
    private static readonly byte[] Segments = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };

    private static float Digits(int number, float x, float y)
    {
        if (Math.Abs(x) > 0.40f || Math.Abs(y) > 0.24f) return Far;
        if (number < 10) return Digit(number, x, y);
        float shift = (DigitWidth + DigitGap) * 0.5f;
        return Math.Min(Digit(number / 10, x + shift, y), Digit(number % 10, x - shift, y));
    }

    private static float Digit(int digit, float x, float y)
    {
        float w = DigitWidth * 0.5f, h = DigitHeight * 0.5f, best = Far;
        int lit = Segments[digit];
        if ((lit & 0x01) != 0) best = Math.Min(best, Stroke(x, y, -w, h, w, h));
        if ((lit & 0x02) != 0) best = Math.Min(best, Stroke(x, y, w, h, w, 0f));
        if ((lit & 0x04) != 0) best = Math.Min(best, Stroke(x, y, w, 0f, w, -h));
        if ((lit & 0x08) != 0) best = Math.Min(best, Stroke(x, y, -w, -h, w, -h));
        if ((lit & 0x10) != 0) best = Math.Min(best, Stroke(x, y, -w, 0f, -w, -h));
        if ((lit & 0x20) != 0) best = Math.Min(best, Stroke(x, y, -w, h, -w, 0f));
        if ((lit & 0x40) != 0) best = Math.Min(best, Stroke(x, y, -w, 0f, w, 0f));
        return best - DigitStroke;
    }

    private static float Len(float x, float y) => (float)Math.Sqrt(x * x + y * y);

    private static float Box(float x, float y, float halfX, float halfY)
    {
        float dx = Math.Abs(x) - halfX, dy = Math.Abs(y) - halfY;
        return Len(Math.Max(dx, 0f), Math.Max(dy, 0f)) + Math.Min(Math.Max(dx, dy), 0f);
    }

    private static float Stroke(float x, float y, float ax, float ay, float bx, float by)
    {
        float ex = bx - ax, ey = by - ay, wx = x - ax, wy = y - ay;
        float t = Scalar.Clamp01((wx * ex + wy * ey) / (ex * ex + ey * ey));
        return Len(wx - ex * t, wy - ey * t);
    }

    private static float Poly(float[] points, float x, float y)
    {
        int count = points.Length / 2;
        float wx0 = x - points[0], wy0 = y - points[1];
        float best = wx0 * wx0 + wy0 * wy0, sign = 1f;
        for (int i = 0, j = count - 1; i < count; j = i, i++)
        {
            float ix = points[i * 2], iy = points[i * 2 + 1], jx = points[j * 2], jy = points[j * 2 + 1];
            float ex = jx - ix, ey = jy - iy, wx = x - ix, wy = y - iy;
            float t = Scalar.Clamp01((wx * ex + wy * ey) / (ex * ex + ey * ey));
            float bx = wx - ex * t, by = wy - ey * t;
            best = Math.Min(best, bx * bx + by * by);
            bool above = y >= iy, below = y < jy, left = ex * wy > ey * wx;
            if ((above && below && left) || (!above && !below && !left)) sign = -sign;
        }
        return sign * (float)Math.Sqrt(best);
    }

    private static float Star(float x, float y, float radius, float inner)
    {
        const float kx = 0.809016994f, ky = -0.587785252f;
        x = Math.Abs(x);
        float fold = Math.Max(kx * x + ky * y, 0f);
        x -= 2f * fold * kx; y -= 2f * fold * ky;
        fold = Math.Max(-kx * x + ky * y, 0f);
        x += 2f * fold * kx; y -= 2f * fold * ky;
        x = Math.Abs(x);
        y -= radius;
        float bx = inner * -ky, by = inner * kx - 1f;
        float h = Math.Min(Math.Max((x * bx + y * by) / (bx * bx + by * by), 0f), radius);
        return Len(x - bx * h, y - by * h) * Math.Sign(y * bx - x * by);
    }

    private static float[] Mirror(float[] half)
    {
        int count = half.Length / 2;
        var full = new float[(count * 2 - 2) * 2];
        Array.Copy(half, full, half.Length);
        for (int i = count - 2, o = half.Length; i >= 1; i--, o += 2)
        {
            full[o] = -half[i * 2];
            full[o + 1] = half[i * 2 + 1];
        }
        return full;
    }

    private static float Cover(float distance, float pixel) => Scalar.Clamp01(0.5f - distance / pixel);

    private static void Mix(ref float r, ref float g, ref float b, Rgba paint, float amount)
    {
        if (amount <= 0f) return;
        r += (paint.R - r) * amount;
        g += (paint.G - g) * amount;
        b += (paint.B - b) * amount;
    }

    private static byte Byte(float value) => (byte)(Scalar.Clamp01(value) * 255f + 0.5f);
}

internal static class LiveryCodec
{
    public static int Size(int width, int height, bool alpha)
    {
        int total = 0, block = alpha ? 16 : 8;
        for (int w = width, h = height; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
        {
            total += Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * block;
            if (w == 1 && h == 1) return total;
        }
    }

    public static byte[] Encode(byte[] rgba, int width, int height, bool alpha)
    {
        if (rgba == null || width <= 0 || height <= 0 || rgba.Length < width * height * 4)
            throw new ArgumentException("livery pixels do not match their size");
        var packed = new byte[Size(width, height, alpha)];
        var r = new int[16]; var g = new int[16]; var b = new int[16]; var a = new int[16];
        byte[] level = rgba;
        int offset = 0;
        for (int w = width, h = height; ; )
        {
            for (int by = 0; by < h; by += 4)
                for (int bx = 0; bx < w; bx += 4)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        int x = Math.Min(bx + (i & 3), w - 1), y = Math.Min(by + (i >> 2), h - 1), p = (y * w + x) * 4;
                        r[i] = level[p]; g[i] = level[p + 1]; b[i] = level[p + 2]; a[i] = level[p + 3];
                    }
                    if (alpha) { AlphaBlock(a, packed, offset); offset += 8; }
                    ColourBlock(r, g, b, packed, offset);
                    offset += 8;
                }
            if (w == 1 && h == 1) return packed;
            level = Halve(level, w, h, out int nw, out int nh);
            w = nw; h = nh;
        }
    }

    private static byte[] Halve(byte[] level, int w, int h, out int nw, out int nh)
    {
        nw = Math.Max(1, w / 2); nh = Math.Max(1, h / 2);
        var half = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
        {
            int y0 = Math.Min(y * 2, h - 1), y1 = Math.Min(y * 2 + 1, h - 1);
            for (int x = 0; x < nw; x++)
            {
                int x0 = Math.Min(x * 2, w - 1), x1 = Math.Min(x * 2 + 1, w - 1);
                int p00 = (y0 * w + x0) * 4, p01 = (y0 * w + x1) * 4, p10 = (y1 * w + x0) * 4, p11 = (y1 * w + x1) * 4, o = (y * nw + x) * 4;
                for (int c = 0; c < 4; c++)
                    half[o + c] = (byte)((level[p00 + c] + level[p01 + c] + level[p10 + c] + level[p11 + c] + 2) >> 2);
            }
        }
        return half;
    }

    private static void ColourBlock(int[] r, int[] g, int[] b, byte[] packed, int o)
    {
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        for (int i = 0; i < 16; i++)
        {
            if (r[i] < minR) minR = r[i]; if (r[i] > maxR) maxR = r[i];
            if (g[i] < minG) minG = g[i]; if (g[i] > maxG) maxG = g[i];
            if (b[i] < minB) minB = b[i]; if (b[i] > maxB) maxB = b[i];
        }
        int midR = (minR + maxR) >> 1, midG = (minG + maxG) >> 1, midB = (minB + maxB) >> 1, withR = 0, withG = 0;
        for (int i = 0; i < 16; i++)
        {
            withR += (r[i] - midR) * (b[i] - midB);
            withG += (g[i] - midG) * (b[i] - midB);
        }
        if (withR < 0) { int t = minR; minR = maxR; maxR = t; }
        if (withG < 0) { int t = minG; minG = maxG; maxG = t; }
        int c0 = (To5(maxR) << 11) | (To6(maxG) << 5) | To5(maxB);
        int c1 = (To5(minR) << 11) | (To6(minG) << 5) | To5(minB);
        if (c0 < c1) { int t = c0; c0 = c1; c1 = t; }
        packed[o] = (byte)c0; packed[o + 1] = (byte)(c0 >> 8); packed[o + 2] = (byte)c1; packed[o + 3] = (byte)(c1 >> 8);
        uint indices = 0;
        if (c0 != c1)
        {
            int r0 = Expand5(c0 >> 11), g0 = Expand6(c0 >> 5 & 63), b0 = Expand5(c0 & 31);
            int r1 = Expand5(c1 >> 11), g1 = Expand6(c1 >> 5 & 63), b1 = Expand5(c1 & 31);
            int r2 = (2 * r0 + r1) / 3, g2 = (2 * g0 + g1) / 3, b2 = (2 * b0 + b1) / 3;
            int r3 = (r0 + 2 * r1) / 3, g3 = (g0 + 2 * g1) / 3, b3 = (b0 + 2 * b1) / 3;
            for (int i = 15; i >= 0; i--)
            {
                int d0 = Far(r[i] - r0, g[i] - g0, b[i] - b0), d1 = Far(r[i] - r1, g[i] - g1, b[i] - b1);
                int d2 = Far(r[i] - r2, g[i] - g2, b[i] - b2), d3 = Far(r[i] - r3, g[i] - g3, b[i] - b3);
                uint pick = d0 <= d1 && d0 <= d2 && d0 <= d3 ? 0u : d1 <= d2 && d1 <= d3 ? 1u : d2 <= d3 ? 2u : 3u;
                indices = indices << 2 | pick;
            }
        }
        packed[o + 4] = (byte)indices; packed[o + 5] = (byte)(indices >> 8);
        packed[o + 6] = (byte)(indices >> 16); packed[o + 7] = (byte)(indices >> 24);
    }

    private static void AlphaBlock(int[] a, byte[] packed, int o)
    {
        int min = 255, max = 0;
        for (int i = 0; i < 16; i++) { if (a[i] < min) min = a[i]; if (a[i] > max) max = a[i]; }
        packed[o] = (byte)max; packed[o + 1] = (byte)min;
        ulong indices = 0;
        if (max != min)
            for (int i = 15; i >= 0; i--)
            {
                int step = ((max - a[i]) * 7 + (max - min) / 2) / (max - min);
                indices = indices << 3 | (uint)(step == 0 ? 0 : step == 7 ? 1 : step + 1);
            }
        for (int k = 0; k < 6; k++) packed[o + 2 + k] = (byte)(indices >> (8 * k));
    }

    private static int To5(int v) => (v * 31 + 127) / 255;
    private static int To6(int v) => (v * 63 + 127) / 255;
    private static int Expand5(int v) => v << 3 | v >> 2;
    private static int Expand6(int v) => v << 2 | v >> 4;
    private static int Far(int dr, int dg, int db) => dr * dr + dg * dg + db * db;
}

internal sealed class CrestBoard
{
    public const int Capacity = 64;
    public const ulong NoOwner = 0ul;

    internal readonly struct Entry
    {
        public readonly EmblemDesign Design;
        public readonly EmblemPaint Paint;

        public Entry(EmblemDesign design, EmblemPaint paint) { Design = design; Paint = paint; }
    }

    private readonly Dictionary<ulong, Entry> entries = new Dictionary<ulong, Entry>(Capacity);

    public int Count => entries.Count;

    public bool Set(ulong owner, EmblemDesign design, EmblemPaint paint)
    {
        if (owner == NoOwner) return false;
        if (paint == EmblemPaint.Off) { entries.Remove(owner); return true; }
        if (entries.Count >= Capacity && !entries.ContainsKey(owner)) return false;
        entries[owner] = new Entry(design, paint);
        return true;
    }

    public void Clear() => entries.Clear();
    public bool TryGet(ulong owner, out Entry entry) => entries.TryGetValue(owner, out entry);

    public void CopyTo(List<KeyValuePair<ulong, Entry>> destination)
    {
        destination.Clear();
        foreach (KeyValuePair<ulong, Entry> pair in entries) destination.Add(pair);
    }

    public static bool TryDecode(byte shape, byte division, byte charge, byte accent, byte field, byte second,
        byte ink, byte number, byte paint, out EmblemDesign design, out EmblemPaint mode)
    {
        design = default;
        mode = EmblemPaint.Off;
        if (shape >= EmblemDesign.Count(EmblemLayer.Shape) || division >= EmblemDesign.Count(EmblemLayer.Division) ||
            charge >= EmblemDesign.Count(EmblemLayer.Charge) || accent >= EmblemDesign.Count(EmblemLayer.Accent) ||
            field >= EmblemDesign.Count(EmblemLayer.Field) || second >= EmblemDesign.Count(EmblemLayer.Second) ||
            ink >= EmblemDesign.Count(EmblemLayer.Ink) || number >= EmblemDesign.Count(EmblemLayer.Number) ||
            paint > (byte)EmblemPaint.LowVis)
            return false;
        design = new EmblemDesign(shape, division, charge, accent, field, second, ink, number);
        mode = (EmblemPaint)paint;
        return true;
    }
}

internal struct ContactSample
{
    public uint Id;
    public bool Air;
    public float Distance;
}

internal sealed class ContactWatch
{
    public static float AirRange = 40000f, GroundRange = 8000f, ForgetFactor = 1.25f, ForgetSeconds = 60f;
    public static int MaxPerUpdate = 1;
    public const int Capacity = 64;

    private readonly uint[] ids = new uint[Capacity];
    private readonly float[] lastSeen = new float[Capacity];
    private int known;

    public bool Ground;

    public void Clear() => known = 0;

    public void Forget(uint id)
    {
        int k = IndexOf(id);
        if (k >= 0) RemoveAt(k);
    }

    public bool Considers(bool air, float distance) =>
        (air || Ground) && distance <= (air ? AirRange : GroundRange) * ForgetFactor;

    public int Update(ContactSample[] samples, int count, float now, int[] report)
    {
        for (int i = 0; i < count; i++)
        {
            if (!Range(samples[i], out float range)) continue;
            int k = IndexOf(samples[i].Id);
            if (k < 0) continue;
            if (samples[i].Distance > range * ForgetFactor) RemoveAt(k);
            else lastSeen[k] = now;
        }
        for (int k = known - 1; k >= 0; k--)
            if (now - lastSeen[k] > ForgetSeconds) RemoveAt(k);
        int n = 0;
        int limit = Math.Min(MaxPerUpdate, report.Length);
        while (n < limit)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (!Range(samples[i], out float range) || samples[i].Distance > range || IndexOf(samples[i].Id) >= 0) continue;
                if (best < 0 || samples[i].Distance < samples[best].Distance) best = i;
            }
            if (best < 0) break;
            Remember(samples[best].Id, now);
            report[n++] = best;
        }
        return n;
    }

    private bool Range(in ContactSample s, out float range)
    {
        range = s.Air ? AirRange : GroundRange;
        return s.Air || Ground;
    }

    private int IndexOf(uint id)
    {
        for (int k = 0; k < known; k++)
            if (ids[k] == id) return k;
        return -1;
    }

    private void Remember(uint id, float now)
    {
        if (known == Capacity)
        {
            int oldest = 0;
            for (int k = 1; k < known; k++)
                if (lastSeen[k] < lastSeen[oldest]) oldest = k;
            RemoveAt(oldest);
        }
        ids[known] = id;
        lastSeen[known] = now;
        known++;
    }

    private void RemoveAt(int k)
    {
        known--;
        ids[k] = ids[known];
        lastSeen[k] = lastSeen[known];
    }
}

internal readonly struct WingCue
{
    public readonly string Event;
    public readonly ChatterPriority Priority;
    public readonly string[] Facts;
    public readonly bool FactsAlways;
    public readonly bool WingWide;

    public WingCue(string evt, ChatterPriority priority, bool wingWide = false, bool factsAlways = true, params string[] facts)
    {
        Event = evt;
        Priority = priority;
        WingWide = wingWide;
        FactsAlways = factsAlways;
        Facts = facts ?? Array.Empty<string>();
    }
}

internal static class WingCues
{
    public const string Copy = "wing.copy", Unable = "wing.unable", TaskDone = "wing.taskdone",
        Taxiing = "wing.taxiing", HoldingShort = "wing.holdingshort", LiningUp = "wing.liningup", Rolling = "wing.rolling",
        Airborne = "wing.airborne", Down = "wing.down", GoAround = "wing.goaround",
        Engaging = "wing.engaging", Fox2 = "wing.fox2", Fox3 = "wing.fox3", Magnum = "wing.magnum", Rifle = "wing.rifle", Splash = "wing.splash",
        Bandit = "wing.bandit", Contact = "wing.contact", BogeyDope = "wing.bogeydope", Clean = "wing.clean",
        Panic = "wing.panic", DefensiveClear = "wing.defensiveclear", PullUp = "wing.pullup", BreakOff = "wing.breakoff",
        Maneuvering = "wing.maneuvering", ManeuverDone = "wing.maneuverdone", FallingBack = "wing.fallingback", Rejoining = "wing.rejoining",
        Winchester = "wing.winchester", OutOfAmmo = "wing.outofammo", Joker = "wing.joker", Bingo = "wing.bingo", FallingBehind = "wing.fallingbehind",
        Damaged = "wing.damaged", AirframeLost = "wing.airframelost", Ejected = "wing.ejected", EscortLost = "wing.escortlost";

    private const ChatterPriority Amb = ChatterPriority.Ambient, Sta = ChatterPriority.Status, Tac = ChatterPriority.Tactical, Emg = ChatterPriority.Emergency;

    public static readonly WingCue[] All =
    {
        new WingCue(Copy, Sta, wingWide: true), new WingCue(Unable, Sta, wingWide: true), new WingCue(TaskDone, Sta, wingWide: true),
        new WingCue(Taxiing, Amb), new WingCue(HoldingShort, Amb), new WingCue(LiningUp, Amb), new WingCue(Rolling, Sta),
        new WingCue(Airborne, Sta), new WingCue(Down, Amb), new WingCue(GoAround, Sta),
        new WingCue(Engaging, Tac, wingWide: true),
        new WingCue(Fox2, Tac, false, false, "target"), new WingCue(Fox3, Tac, false, false, "target"),
        new WingCue(Magnum, Tac, false, false, "target"), new WingCue(Rifle, Tac, false, false, "target"), new WingCue(Splash, Tac, false, false, "target"),
        new WingCue(Bandit, Tac, false, true, "bra", "type"), new WingCue(Contact, Sta, false, true, "bra", "type"),
        new WingCue(BogeyDope, Tac, false, true, "bra", "type"), new WingCue(Clean, Tac),
        new WingCue(Panic, Emg), new WingCue(DefensiveClear, Tac), new WingCue(PullUp, Emg), new WingCue(BreakOff, Emg),
        new WingCue(Maneuvering, Tac, true, true, "detail"), new WingCue(ManeuverDone, Sta),
        new WingCue(FallingBack, Tac, wingWide: true), new WingCue(Rejoining, Sta, wingWide: true),
        new WingCue(Winchester, Sta), new WingCue(OutOfAmmo, Sta), new WingCue(Joker, Sta, false, true, "n"), new WingCue(Bingo, Sta), new WingCue(FallingBehind, Sta),
        new WingCue(Damaged, Tac), new WingCue(AirframeLost, Tac, false, true, "n"), new WingCue(Ejected, Emg, false, true, "n"), new WingCue(EscortLost, Tac, wingWide: true),
    };

    public static bool WingWide(string evt)
    {
        foreach (WingCue cue in All) if (cue.Event == evt) return cue.WingWide;
        return false;
    }

    public static bool Launch(string evt) => evt == Taxiing || evt == HoldingShort || evt == LiningUp;
    public static string Shot(bool air, bool infrared, bool antiRadar) => air ? (infrared ? Fox2 : Fox3) : antiRadar ? Magnum : Rifle;
}
