using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

internal static class Credits
{
    public static string Text(float millions) => Number(millions) + " CR";

    public static string Price(float millions) => millions <= 0f ? "FREE" : Text(millions);

    public static string Number(float v) =>
        Math.Abs(v) < 100f && Math.Abs(v - (float)Math.Round(v)) > 0.001f
            ? v.ToString("0.#", CultureInfo.InvariantCulture)
            : v.ToString("N0", CultureInfo.InvariantCulture);
}

internal static class BaseName
{
    public const int Max = 20;

    private static readonly string[][] Short1 =
    {
        new[] { "General Aviation", "GA" }, new[] { "International", "Intl" }, new[] { "Airbase", "AB" },
        new[] { "Airfield", "AF" }, new[] { "Airport", "Apt" }, new[] { "Highway", "Hwy" },
    };

    public static string Of(string displayName, string uniqueName, string objectName) =>
        !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
        : MfdAirbaseFormatter.FormatRaw(!string.IsNullOrWhiteSpace(uniqueName) ? uniqueName : objectName);

    public static string Short(string name, int max = Max)
    {
        if (string.IsNullOrEmpty(name) || name.Length <= max) return name ?? "";
        string s = name;
        foreach (string[] pair in Short1)
            s = Replace(s, pair[0], pair[1]);
        if (s.Length <= max) return s;
        int cut = s.LastIndexOf(' ', max);
        return (cut > 0 ? s.Substring(0, cut) : s.Substring(0, max)).TrimEnd();
    }

    private static string Replace(string s, string word, string with)
    {
        int i = s.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + word.Length);
    }
}

internal struct CallQuote
{
    public bool Allowed;
    public float Charge;
    public bool TakeStock;
    public string Reason;
}

internal struct RefundPlan
{
    public bool Allocation, ReturnAircraft;
    public int StockByHand;
}

internal enum LaunchAirframe { Missing, Owned, Transferred, Lost, Returned }

internal sealed class LaunchCancellation
{
    private bool cancelled;
    private bool heldStock;
    public bool WaitingForHangar { get; private set; }

    public RefundPlan Cancel(LaunchAirframe state, bool mayStillSpawn, bool tookStock)
    {
        if (cancelled) return default;
        cancelled = true;
        WaitingForHangar = state == LaunchAirframe.Missing && mayStillSpawn;
        heldStock = WaitingForHangar && tookStock;
        return new RefundPlan
        {
            Allocation = true,
            ReturnAircraft = state == LaunchAirframe.Owned,
            StockByHand = state == LaunchAirframe.Missing && !WaitingForHangar && tookStock ? 1 : 0,
        };
    }

    public RefundPlan ArrivedAfterCancellation(LaunchAirframe state)
    {
        if (!WaitingForHangar || state == LaunchAirframe.Missing) return default;
        WaitingForHangar = false;
        heldStock = false;
        return new RefundPlan { ReturnAircraft = state == LaunchAirframe.Owned };
    }

    public RefundPlan ClosedWithoutDelivery()
    {
        if (!WaitingForHangar) return default;
        WaitingForHangar = false;
        return new RefundPlan { StockByHand = heldStock ? 1 : 0 };
    }
}

internal static class CallCost
{
    public static CallQuote Quote(float price, float allocation, int stock, bool sandbox, bool viaHangar)
    {
        if (sandbox) return new CallQuote { Allowed = true };
        if (stock <= 0) return new CallQuote { Reason = "none of that type in the faction's stock" };
        if (allocation < price)
            return new CallQuote { Reason = $"needs {Money(price)}, the allocation holds {Money(allocation)}" };
        return new CallQuote { Allowed = true, Charge = price, TakeStock = !viaHangar };
    }

    public static CallQuote Recruit(float value, float rate, float allocation, bool sandbox, bool paid)
    {
        float price = sandbox || paid ? 0f : value * Scalar.Clamp01(rate);
        if (allocation < price)
            return new CallQuote { Reason = $"needs {Money(price)}, the allocation holds {Money(allocation)}" };
        return new CallQuote { Allowed = true, Charge = price };
    }

    public static string Money(float value) => Credits.Text(value);
}

internal static class CallWords
{
    public static string Launched(int n, string type, string field, string pilot, string cutShort) =>
        (n == 1 ? type : n.ToString(CultureInfo.InvariantCulture) + " × " + type) + " launching from " + field
        + (n == 1 && !string.IsNullOrEmpty(pilot) ? " · " + pilot : "")
        + (string.IsNullOrEmpty(cutShort) ? "" : " (then: " + cutShort + ")");

    public static string Refused(string type, string reason, string field = null) =>
        !string.IsNullOrEmpty(reason) ? "Cannot call " + type + ": " + reason : field + " could not launch " + type;
}

public enum InboundPhase : byte { Queued, Spawning, Taxiing, Departing, Joining }

internal static class InboundRules
{
    public const float MaxEtaSeconds = 99f * 60f;

    public static InboundPhase Phase(bool appeared, bool adopted, bool onGround, GroundPhase ground)
    {
        if (!appeared) return InboundPhase.Queued;
        if (!adopted) return InboundPhase.Spawning;
        if (!onGround) return InboundPhase.Joining;
        switch (ground)
        {
            case GroundPhase.Parked: return InboundPhase.Spawning;
            case GroundPhase.TaxiOut:
            case GroundPhase.HoldShort: return InboundPhase.Taxiing;
            default: return InboundPhase.Departing;
        }
    }

    public static bool StillInbound(bool alive, bool released, bool recovering, bool engaged, bool onGround, GroundPhase ground,
        BehaviourId behaviour)
    {
        if (!alive || released || recovering || engaged) return false;
        if (onGround) return ground != GroundPhase.Aborted;
        return behaviour == BehaviourId.Rejoin;
    }

    public static float Eta(InboundPhase phase, float interceptSeconds) =>
        phase == InboundPhase.Joining && interceptSeconds >= 0f && interceptSeconds < MaxEtaSeconds ? interceptSeconds : float.NaN;
}

internal static class InboundWords
{
    public static string Phase(InboundPhase p)
    {
        switch (p)
        {
            case InboundPhase.Queued: return "QUEUED";
            case InboundPhase.Spawning: return "SPAWNING";
            case InboundPhase.Taxiing: return "TAXIING";
            case InboundPhase.Departing: return "DEPARTING";
            default: return "JOINING";
        }
    }

    public static string More(int n) => "+" + n.ToString(CultureInfo.InvariantCulture) + " MORE";
}

public enum OverLimitMode : byte { Surcharge, MatchEnemy, RtbOne }
internal enum LaunchMode : byte { Nearest, Any }
internal enum WingBlock : byte { None, Client, NotFlying, NoFaction, WingFull, NoBaseOn, NotOffered, NoAiToSendHome }
internal enum TileBlock : byte { None, Rank, NoStock, NoBase, Funds }

internal struct ShopWing
{
    public bool Host, Flying, HasFaction, Sandbox;
    public int Members, Pending, MaxMembers;
    public float Funds;
    public int PlayerRank;
    public int FactionAi;
    public float FactionAiLimit;
    public OverLimitMode Mode;
    public int BasesOn;
    public bool RtbCandidate;
}

internal struct ShopAirframe
{
    public float Value;
    public int RankRequired;
    public bool Restricted, Vtol, Placeholder;
    public bool Jet;
    public bool Declared;
    public int FactionStock;
    public int BasesForClass;
}

internal struct ShopBase
{
    public bool On, Carrier, HangarReady, Picked, Here;
    public float DistSq;
}

internal struct ShopQuote
{
    public WingBlock Wing;
    public TileBlock Tile;
    public float Price;
    public bool OverLimit;
    public bool Allowed => Wing == WingBlock.None && Tile == TileBlock.None;
}

/// <summary>
/// Rules of the SUPPLY page for buying a wingman: price, blocked reasons (rank, stock, base, funds), the faction AI limit
/// and which base launches the aircraft; no game types.
/// </summary>
internal static class ShopRules
{
    public static float SurchargeMultiplier = 3f;

    public static bool Listed(in ShopAirframe a, bool sandbox) =>
        !a.Restricted && !a.Vtol && !a.Placeholder && (sandbox || a.Declared);

    public static bool OverCap(in ShopWing w) => w.FactionAi >= w.FactionAiLimit;

    public static WingBlock WingBlocker(in ShopWing w)
    {
        if (!w.Host) return WingBlock.Client;
        if (!w.Flying) return WingBlock.NotFlying;
        if (!w.HasFaction) return WingBlock.NoFaction;
        if (w.Members + w.Pending >= w.MaxMembers) return WingBlock.WingFull;
        if (w.BasesOn <= 0) return WingBlock.NoBaseOn;
        if (OverCap(w) && w.Mode == OverLimitMode.RtbOne && !w.RtbCandidate) return WingBlock.NoAiToSendHome;
        return WingBlock.None;
    }

    public static ShopQuote Quote(in ShopWing w, in ShopAirframe a)
    {
        var q = new ShopQuote { Wing = WingBlocker(w), OverLimit = OverCap(w) };
        if (q.Wing == WingBlock.None && !Listed(a, w.Sandbox)) q.Wing = WingBlock.NotOffered;
        q.Price = w.Sandbox ? 0f : a.Value * (q.OverLimit && w.Mode == OverLimitMode.Surcharge ? SurchargeMultiplier : 1f);
        if (a.RankRequired > w.PlayerRank) q.Tile = TileBlock.Rank;
        else if (!w.Sandbox && a.FactionStock <= 0) q.Tile = TileBlock.NoStock;
        else if (a.BasesForClass <= 0) q.Tile = TileBlock.NoBase;
        else if (w.Funds < q.Price) q.Tile = TileBlock.Funds;
        return q;
    }

    public static ShopWing After(in ShopWing w, int launched, float spent)
    {
        ShopWing next = w;
        next.FactionAi += launched;
        next.Pending += launched;
        next.Funds -= spent;
        return next;
    }

    public static int EnemyBonus(in ShopWing w, int n, int given)
    {
        int over = w.FactionAi + n - Limit(w);
        return over > given ? over - given : 0;
    }

    public static int PickBase(LaunchMode mode, bool jet, ShopBase[] bases, int count)
    {
        int nearest = -1, picked = -1, ready = -1, deck = -1;
        for (int i = 0; i < count; i++)
        {
            ShopBase b = bases[i];
            if (!b.On) continue;
            if (jet && b.Carrier)
            {
                int rank = DeckRank(b), best = deck < 0 ? -1 : DeckRank(bases[deck]);
                if (rank > best || (rank == best && b.DistSq < bases[deck].DistSq)) deck = i;
                continue;
            }
            if (nearest < 0 || b.DistSq < bases[nearest].DistSq) nearest = i;
            if (b.Picked) picked = i;
            if (b.HangarReady && (ready < 0 || b.DistSq < bases[ready].DistSq)) ready = i;
        }
        if (deck >= 0 && (bases[deck].Picked || (bases[deck].Here && picked < 0))) return deck;
        if (nearest < 0) return deck;
        if (mode == LaunchMode.Any && ready >= 0) return ready;
        return picked >= 0 ? picked : nearest;
    }

    private static int DeckRank(in ShopBase b) => b.Picked ? 2 : b.Here ? 1 : 0;

    public static string WingReason(WingBlock b, in ShopWing w)
    {
        switch (b)
        {
            case WingBlock.Client: return "HOST ONLY";
            case WingBlock.NotFlying: return "";
            case WingBlock.NoFaction: return "No faction";
            case WingBlock.WingFull:
                return "Wing is full (" + WmcText.N(w.Members) + "/" + WmcText.N(w.MaxMembers) +
                       (w.Pending > 0 ? " · " + WmcText.N(w.Pending) + " inbound" : "") + ")";
            case WingBlock.NoBaseOn: return "No launch base is ON";
            case WingBlock.NotOffered: return "Not offered here any more";
            case WingBlock.NoAiToSendHome: return "Faction AI limit (" + Cap(w) + ") · no AI can go home";
            default: return "";
        }
    }

    public static string TileFoot(in ShopQuote q, in ShopAirframe a, bool sandbox)
    {
        switch (q.Tile)
        {
            case TileBlock.Rank: return "RANK " + WmcText.N(a.RankRequired);
            case TileBlock.NoStock: return "NO STOCK";
            case TileBlock.NoBase: return "NO BASE";
            case TileBlock.Funds: return "NEED " + Credits.Text(q.Price);
            default: return sandbox ? "FREE · SANDBOX" : Credits.Price(q.Price) + " · " + WmcText.N(a.FactionStock) + " LEFT";
        }
    }

    public static string Blocker(in ShopQuote q, in ShopWing w, in ShopAirframe a)
    {
        if (q.Wing != WingBlock.None) { string why = WingReason(q.Wing, w); return why.Length > 0 ? "BLOCKED · " + why : null; }
        switch (q.Tile)
        {
            case TileBlock.Rank: return "BLOCKED · needs rank " + WmcText.N(a.RankRequired) + " (you are " + WmcText.N(w.PlayerRank) + ")";
            case TileBlock.NoStock: return "BLOCKED · none left in stock";
            case TileBlock.NoBase: return "BLOCKED · no ON base can launch it";
            case TileBlock.Funds: return "BLOCKED · needs " + Credits.Text(q.Price) + ", you have " + Credits.Text(w.Funds);
            default: return null;
        }
    }

    public static string State(in ShopQuote q, bool selected, int inbound, out string state)
    {
        if (!selected) { state = "inert"; return "NO AIRFRAME"; }
        if (!q.Allowed) { state = "warn"; return "BLOCKED"; }
        if (inbound > 0) { state = "info"; return "INBOUND " + WmcText.N(inbound); }
        state = "live";
        return "READY";
    }

    public static string DispatchLine(string pilot, string fit, int fuelPercent, string baseName) =>
        (string.IsNullOrEmpty(pilot) ? "NEW PILOT" : pilot) + " · FIT " + fit + " · FUEL " + WmcText.N(fuelPercent) + "% · "
        + (string.IsNullOrEmpty(baseName) ? "NO BASE" : "FROM " + baseName.ToUpperInvariant());

    public static string OverLimitNote(in ShopWing w)
    {
        if (!OverCap(w)) return "AI " + WmcText.N(w.FactionAi) + "/" + WmcText.N(Limit(w));
        switch (w.Mode)
        {
            case OverLimitMode.MatchEnemy: return "OVER LIMIT (" + Cap(w) + ") · ENEMY +1";
            case OverLimitMode.RtbOne: return "OVER LIMIT (" + Cap(w) + ") · 1 AI TO BASE";
            default:
                return "OVER LIMIT (" + Cap(w) + ") · " + (w.Sandbox ? "SANDBOX, NO ×" : "×")
                    + SurchargeMultiplier.ToString("0.#", CultureInfo.InvariantCulture) + (w.Sandbox ? "" : " COST");
        }
    }

    private static int Limit(in ShopWing w) => (int)Math.Ceiling(w.FactionAiLimit);
    private static string Cap(in ShopWing w) => WmcText.N(w.FactionAi) + "/" + WmcText.N(Limit(w));
}

internal static class AirframeCatalogPolicy
{
    public static bool IsHiddenFromPanels(string unitName, string code = null, string jsonKey = null) =>
        IsQuestionMarkPlaceholder(unitName) || IsQuestionMarkPlaceholder(code) || IsQuestionMarkPlaceholder(jsonKey)
        || string.Equals(jsonKey, "UFO", StringComparison.OrdinalIgnoreCase);

    public static bool IsQuestionMarkPlaceholder(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < value.Length; i++)
            if (value[i] != '?') return false;
        return true;
    }
}

internal enum StoreVerdict : byte
{
    Ok, Missing, NotOnStation, Disabled, EventOnly, Restricted, Blocked, NuclearNotYet, NuclearRank,
}

internal struct MountFacts
{
    public bool Known, OnStation;
    public bool Disabled, EventContent, Restricted, Blocked, Nuclear, Strategic;
}

internal struct MissionFacts
{
    public bool EventContent, TacticalOpen, StrategicOpen;
    public float TacticalMinRank, StrategicMinRank;
    public int Rank;
}

internal static class StoreRules
{
    public static StoreVerdict Check(in MountFacts m, in MissionFacts mission)
    {
        if (!m.Known) return StoreVerdict.Missing;
        if (!m.OnStation) return StoreVerdict.NotOnStation;
        if (m.Disabled) return StoreVerdict.Disabled;
        if (m.EventContent && !mission.EventContent) return StoreVerdict.EventOnly;
        if (m.Restricted) return StoreVerdict.Restricted;
        if (m.Blocked) return StoreVerdict.Blocked;
        if (m.Nuclear)
        {
            if (!mission.TacticalOpen) return StoreVerdict.NuclearNotYet;
            if (mission.Rank < mission.TacticalMinRank) return StoreVerdict.NuclearRank;
            if (m.Strategic)
            {
                if (!mission.StrategicOpen) return StoreVerdict.NuclearNotYet;
                if (mission.Rank < mission.StrategicMinRank) return StoreVerdict.NuclearRank;
            }
        }
        return StoreVerdict.Ok;
    }

    public static bool Pickable(StoreVerdict v) =>
        v == StoreVerdict.Ok || v == StoreVerdict.NuclearNotYet || v == StoreVerdict.NuclearRank;

    public static bool Flies(StoreVerdict v) => v == StoreVerdict.Ok;
}

internal enum StoreKind : byte { None, AirToAir, AirToGround, Bomb, Ecm, Cargo, MissileDefence, Other }

internal struct StoreFacts
{
    public bool Known;
    public bool Refused;
    public StoreKind Kind;
    public float Mass;
    public int Ammo;
}

internal struct FitSummary
{
    public int Stations, Fitted, Blocked, Refused;
    public float Mass;
    public int Aam, Agm, Bombs, Ecm, Cargo, MslDef;
}

internal static class LoadoutSummary
{
    public static StoreKind KindOf(bool cargo, bool jammer, bool gun, bool bomb, float antiAir, float antiSurface, float antiMissile)
    {
        if (cargo) return StoreKind.Cargo;
        if (jammer) return StoreKind.Ecm;
        if (gun) return StoreKind.Other;
        if (antiMissile > Math.Max(antiAir, antiSurface)) return StoreKind.MissileDefence;
        if (bomb) return StoreKind.Bomb;
        if (antiAir > 0f && antiAir >= antiSurface) return StoreKind.AirToAir;
        if (antiSurface > 0f) return StoreKind.AirToGround;
        return StoreKind.Other;
    }

    public static FitSummary Of(StationLayout layout, StoreFacts[] facts)
    {
        int sets = layout.Sets;
        var fitted = new bool[sets];
        var cleared = new bool[sets];
        for (int s = 0; s < sets && s < facts.Length; s++) fitted[s] = facts[s].Known && !facts[s].Refused;
        layout.WillClear(fitted, cleared);
        var sum = new FitSummary { Stations = layout.Stations };
        for (int st = 0; st < layout.Stations; st++)
        {
            if (st >= facts.Length || !facts[st].Known) continue;
            StoreFacts f = facts[st];
            if (f.Refused) sum.Refused++;
            else if (cleared[st]) sum.Blocked++;
            else
            {
                int pylons = layout.PylonsAt(st);
                sum.Fitted++;
                sum.Mass += f.Mass * pylons;
                Add(ref sum, f.Kind, f.Ammo * pylons);
            }
        }
        return sum;
    }

    private static void Add(ref FitSummary s, StoreKind kind, int rounds)
    {
        switch (kind)
        {
            case StoreKind.AirToAir: s.Aam += rounds; break;
            case StoreKind.AirToGround: s.Agm += rounds; break;
            case StoreKind.Bomb: s.Bombs += rounds; break;
            case StoreKind.Ecm: s.Ecm += rounds; break;
            case StoreKind.Cargo: s.Cargo += rounds; break;
            case StoreKind.MissileDefence: s.MslDef += rounds; break;
        }
    }
}

/// <summary>
/// One airframe's hardpoint sets as the loadout editor sees them: names, left and right pairs, and which store empties or
/// blocks another station.
/// </summary>
internal sealed class StationLayout
{
    private readonly string[] names;
    private readonly bool[] withPrev;
    private readonly int[] pylons;
    private readonly int[][] precludes;

    public StationLayout(string[] names, bool[] withPrev, int[] pylons, int[][] precludes)
    {
        Sets = names?.Length ?? 0;
        this.names = names ?? Array.Empty<string>();
        this.withPrev = withPrev ?? new bool[Sets];
        this.pylons = pylons ?? new int[Sets];
        this.precludes = precludes ?? new int[Sets][];
    }

    public int Sets { get; }
    public int Stations => Sets;

    public bool MirrorsPrevious(int st) => st > 0 && st < withPrev.Length && withPrev[st];
    public int Partner(int st) => MirrorsPrevious(st) ? st - 1 : MirrorsPrevious(st + 1) ? st + 1 : -1;
    public int PylonsAt(int set) => set < pylons.Length ? Math.Max(0, pylons[set]) : 0;

    public string Name(int st)
    {
        string n = (Get(names, st) ?? "").Trim();
        return n.Length > 0 ? n : "STATION " + (st + 1);
    }

    public string KeyOf(IReadOnlyList<string> keys, int st) => keys != null && st < keys.Count ? keys[st] : null;

    public int Pick(List<string> keys, int st, string key, IReadOnlyList<string> known = null)
    {
        Normalize(keys);
        if (BlockedBy(known ?? keys, st) >= 0) return -1;
        keys[st] = key;
        if (string.IsNullOrEmpty(key)) return 0;
        int emptied = 0;
        for (int o = 0; o < Stations; o++)
        {
            if (o == st || string.IsNullOrEmpty(KeyOf(keys, o)) || !Precludes(o, st)) continue;
            Clear(keys, o);
            emptied++;
        }
        return emptied;
    }

    public void Clear(List<string> keys, int st)
    {
        Normalize(keys);
        keys[st] = null;
    }

    public int BlockedBy(IReadOnlyList<string> keys, int st)
    {
        int[] p = keys != null ? Get(precludes, st) : null;
        if (p == null) return -1;
        foreach (int j in p)
            if (j >= 0 && j < keys.Count && j < Sets && j != st && !string.IsNullOrEmpty(keys[j])) return j;
        return -1;
    }

    public void Normalize(List<string> keys)
    {
        while (keys.Count < Sets) keys.Add(null);
    }

    public int WillClear(bool[] fitted, bool[] cleared)
    {
        var live = (bool[])fitted.Clone();
        Array.Clear(cleared, 0, cleared.Length);
        int n = 0;
        bool changed;
        do
        {
            changed = false;
            for (int s = 0; s < Sets && s < live.Length; s++)
            {
                if (!live[s]) continue;
                int[] p = Get(precludes, s);
                if (p == null) continue;
                foreach (int j in p)
                {
                    if (j < 0 || j >= live.Length || !live[j]) continue;
                    live[s] = false;
                    cleared[s] = true;
                    n++;
                    changed = true;
                    break;
                }
            }
        }
        while (changed);
        return n;
    }

    private bool Precludes(int blocked, int by)
    {
        int[] p = Get(precludes, blocked);
        if (p == null) return false;
        foreach (int j in p)
            if (j == by && j >= 0 && j < Sets) return true;
        return false;
    }

    private static T Get<T>(T[] a, int i) => a != null && i < a.Length ? a[i] : default;
}

internal sealed class LoadoutTemplateRecord
{
    public string Id;
    public string AirframeKey;
    public string Name;
    public readonly List<string> MountKeys = new List<string>();

    public LoadoutTemplateRecord() { }

    public LoadoutTemplateRecord(string id, string airframeKey, string name, IEnumerable<string> mountKeys)
    {
        Id = id;
        AirframeKey = airframeKey;
        Name = name;
        if (mountKeys != null) MountKeys.AddRange(mountKeys);
    }

    public string KeyAt(int index) =>
        index >= 0 && index < MountKeys.Count ? MountKeys[index] : null;
}

/// <summary>
/// Packs the player's saved wingman loadouts into one config text and reads them back, escaping the separator characters
/// and skipping broken records.
/// </summary>
internal static class LoadoutTemplateCodec
{
    private const char RecordSeparator = ';';
    private const char FieldSeparator = '|';
    private const char KeySeparator = ',';
    private const int FieldCount = 4;

    public static string Encode(IEnumerable<LoadoutTemplateRecord> records)
    {
        if (records == null) return "";
        var sb = new StringBuilder();
        foreach (LoadoutTemplateRecord record in records)
        {
            if (record == null || string.IsNullOrEmpty(record.Id) || string.IsNullOrEmpty(record.AirframeKey))
                continue;
            if (sb.Length > 0) sb.Append(RecordSeparator);
            sb.Append(Escape(record.AirframeKey)).Append(FieldSeparator);
            sb.Append(Escape(record.Id)).Append(FieldSeparator);
            sb.Append(Escape(record.Name ?? "")).Append(FieldSeparator);
            for (int i = 0; i < record.MountKeys.Count; i++)
            {
                if (i > 0) sb.Append(KeySeparator);
                sb.Append(Escape(record.MountKeys[i] ?? ""));
            }
        }
        return sb.ToString();
    }

    public static List<LoadoutTemplateRecord> Decode(string encoded)
    {
        var records = new List<LoadoutTemplateRecord>();
        if (string.IsNullOrEmpty(encoded)) return records;
        string[] chunks = encoded.Split(RecordSeparator);
        for (int i = 0; i < chunks.Length; i++)
        {
            LoadoutTemplateRecord record = DecodeRecord(chunks[i]);
            if (record != null) records.Add(record);
        }
        return records;
    }

    private static LoadoutTemplateRecord DecodeRecord(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return null;
        string[] fields = chunk.Split(new[] { FieldSeparator }, FieldCount);
        if (fields.Length != FieldCount) return null;
        string airframe = Unescape(fields[0]);
        string id = Unescape(fields[1]);
        if (string.IsNullOrEmpty(airframe) || string.IsNullOrEmpty(id)) return null;

        var record = new LoadoutTemplateRecord { AirframeKey = airframe, Id = id, Name = Unescape(fields[2]) };
        if (fields[3].Length > 0)
        {
            string[] keys = fields[3].Split(KeySeparator);
            for (int i = 0; i < keys.Length; i++)
            {
                string key = Unescape(keys[i]);
                record.MountKeys.Add(key.Length == 0 ? null : key);
            }
        }
        return record;
    }

    internal static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.IndexOf('%') < 0 && value.IndexOf(RecordSeparator) < 0 &&
            value.IndexOf(FieldSeparator) < 0 && value.IndexOf(KeySeparator) < 0)
            return value;
        return value.Replace("%", "%25").Replace(";", "%3B").Replace("|", "%7C").Replace(",", "%2C");
    }

    internal static string Unescape(string value)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOf('%') < 0) return value ?? "";
        return value.Replace("%2C", ",").Replace("%7C", "|").Replace("%3B", ";").Replace("%25", "%");
    }
}

internal enum LiveryKind : byte { Builtin, AppData, Workshop }

internal static class LiveryChoice
{
    public static string Token(LiveryKind kind, int index, string name)
    {
        switch (kind)
        {
            case LiveryKind.AppData: return "A" + name;
            case LiveryKind.Workshop: return "W" + name;
            default: return "B" + index.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static int IndexOf(IReadOnlyList<string> offered, string saved)
    {
        if (string.IsNullOrEmpty(saved) || offered == null) return 0;
        for (int i = 1; i < offered.Count; i++)
            if (offered[i] == saved) return i;
        return 0;
    }

    public static int Step(int i, int n, int dir) => n <= 0 ? 0 : ((i + dir) % n + n) % n;

    public static string Encode(IReadOnlyDictionary<string, string> map)
    {
        var sb = new StringBuilder();
        if (map == null) return "";
        foreach (KeyValuePair<string, string> kv in map)
        {
            if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
            if (sb.Length > 0) sb.Append(';');
            sb.Append(LoadoutTemplateCodec.Escape(kv.Key)).Append('|').Append(LoadoutTemplateCodec.Escape(kv.Value));
        }
        return sb.ToString();
    }

    public static Dictionary<string, string> Decode(string encoded)
    {
        var map = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(encoded)) return map;
        foreach (string record in encoded.Split(';'))
        {
            int bar = record.IndexOf('|');
            if (bar <= 0 || bar == record.Length - 1) continue;
            map[LoadoutTemplateCodec.Unescape(record.Substring(0, bar))] = LoadoutTemplateCodec.Unescape(record.Substring(bar + 1));
        }
        return map;
    }
}
