using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

using BoscaliSummer.Core.Ai.Flight.Ground;

namespace BoscaliSummer.Features.Wing.Domain;

internal struct AckLine
{
    public float Time;
    public string Who, What, Reason;
    public bool Accepted;

    public string Chip() => Accepted
        ? (Who + " WILCO · " + (What ?? "")).Trim()
        : (Who + " UNABLE · " + (string.IsNullOrEmpty(Reason) ? "REFUSED" : Reason.ToUpperInvariant())).Trim();
}

internal sealed class AckFeed
{
    public const int Capacity = 16, MaxChips = 2;
    public const float ChipSeconds = 3f;

    private readonly AckLine[] ring = new AckLine[Capacity];
    private int head, count;

    public int Count => count;

    public void Clear()
    {
        Array.Clear(ring, 0, Capacity);
        head = count = 0;
    }

    public void Push(float time, string who, string what, bool accepted, string reason)
    {
        ring[head] = new AckLine { Time = time, Who = who ?? "", What = what, Accepted = accepted, Reason = reason };
        head = (head + 1) % Capacity;
        if (count < Capacity) count++;
    }

    public AckLine Newest(int i) => i < 0 || i >= count ? default : ring[(head - 1 - i + Capacity * 2) % Capacity];

    public int Chips(float now, AckLine[] into)
    {
        if (into == null) return 0;
        int n = 0;
        for (int i = 0; i < count && n < into.Length && n < MaxChips; i++)
        {
            AckLine l = Newest(i);
            if (now - l.Time > ChipSeconds) break;
            into[n++] = l;
        }
        return n;
    }
}

internal static class AckWords
{
    public static string Who(byte kind, int element, int firstNumber, int memberCount)
    {
        if (kind == 1 && element >= 0 && element < 4) return ((char)('A' + element)).ToString();
        if (kind != 2) return "WING";
        if (firstNumber <= 0) return memberCount + " AC";
        return "#" + firstNumber + (memberCount > 1 ? " +" + (memberCount - 1) : "");
    }
}

internal enum ChordKind : byte { None, Stance, Order, Ladder }

internal struct Chord
{
    public ChordKind Kind;
    public int Index;
}

internal static class ChordResolver
{
    public const string OrderKeys = "QWERASDFZXCVTYUIGHJKBNM,";

    public static Chord Resolve(bool wingHeld, bool typing, bool ladderOpen, char key)
    {
        if (!wingHeld || typing) return default;
        if (key >= '0' && key <= '9')
        {
            if (ladderOpen) return new Chord { Kind = ChordKind.Ladder, Index = key - '0' };
            if (key >= '1' && key <= '6') return new Chord { Kind = ChordKind.Stance, Index = key - '1' };
            return default;
        }
        int i = OrderKeys.IndexOf(char.ToUpperInvariant(key));
        return i < 0 ? default : new Chord { Kind = ChordKind.Order, Index = i };
    }
}

internal enum LadderStep : byte { Who, Do, Where }
internal enum LadderKind : byte { None, Moved, Close, Send }

internal sealed class LadderState
{
    public const int MaxPerPage = 8, SinglePage = 9;

    public LadderStep Step { get; private set; }
    public int Who { get; private set; } = -1;
    public int Do { get; private set; } = -1;
    public int Where { get; private set; } = -1;
    private readonly int[] pages = new int[3];

    public int Page => pages[(int)Step];

    public void Reset()
    {
        Step = LadderStep.Who;
        Who = Do = Where = -1;
        Array.Clear(pages, 0, pages.Length);
    }

    public void OpenAt(int doIndex, int perPageOfDo)
    {
        Reset();
        Who = 0;
        Do = doIndex;
        Step = LadderStep.Where;
        pages[(int)LadderStep.Do] = perPageOfDo > 0 ? doIndex / perPageOfDo : 0;
    }

    public static int AutoPerPage(int total) => total <= SinglePage ? SinglePage : MaxPerPage;
    public static int PageCount(int total, int perPage) => total <= 0 || perPage <= 0 ? 1 : (total + perPage - 1) / perPage;

    public static int OnPage(int total, int perPage, int page)
    {
        int left = total - page * perPage;
        return left < 0 ? 0 : left < perPage ? left : perPage;
    }

    public static int MoreDigit(int total, int perPage) => PageCount(total, perPage) > 1 ? perPage + 1 : 0;

    public LadderKind Press(int digit, int total, int perPage, Func<int, bool> needsWhere)
    {
        if (digit < 0 || digit > 9) return LadderKind.None;
        if (digit == 0) return Back();
        int step = (int)Step;
        if (digit == MoreDigit(total, perPage))
        {
            pages[step] = (pages[step] + 1) % PageCount(total, perPage);
            return LadderKind.Moved;
        }
        if (digit > OnPage(total, perPage, pages[step])) return LadderKind.None;
        int index = pages[step] * perPage + digit - 1;
        switch (Step)
        {
            case LadderStep.Who:
                Who = index;
                Step = LadderStep.Do;
                return LadderKind.Moved;
            case LadderStep.Do:
                Do = index;
                if (needsWhere != null && needsWhere(index))
                {
                    Step = LadderStep.Where;
                    pages[(int)LadderStep.Where] = 0;
                    return LadderKind.Moved;
                }
                return LadderKind.Send;
            default:
                Where = index;
                return LadderKind.Send;
        }
    }

    private LadderKind Back()
    {
        switch (Step)
        {
            case LadderStep.Where:
                Where = -1;
                Step = LadderStep.Do;
                return LadderKind.Moved;
            case LadderStep.Do:
                Do = -1;
                Step = LadderStep.Who;
                return LadderKind.Moved;
            default:
                Who = -1;
                return LadderKind.Close;
        }
    }
}

internal sealed class Stance
{
    public const int AxisCount = 8;
    public string Id = "";
    public string Name = "";
    public byte[] Axes = new byte[AxisCount];
    public bool BuiltIn;
    public sbyte FallBack = -1, Winchester = -1, Bingo = -1;

    public Stance Copy() => new Stance
    {
        Id = Id, Name = Name, Axes = (byte[])Axes.Clone(), BuiltIn = BuiltIn, FallBack = FallBack, Winchester = Winchester, Bingo = Bingo,
    };
}

internal sealed class StanceBook
{
    public const int Slots = 6, MaxStances = 24;
    private static readonly JsonLoadSettings LoadSettings = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore };

    private readonly List<Stance> all = new List<Stance>();
    private readonly string[] slots = new string[Slots];

    public IReadOnlyList<Stance> All => all;

    public Stance Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (Stance s in all) if (s.Id == id) return s;
        return null;
    }

    public Stance Slot(int i) => i < 0 || i >= Slots ? null : Find(slots[i]);

    public bool Assign(int slot, string id)
    {
        if (slot < 0 || slot >= Slots || Find(id) == null) return false;
        for (int i = 0; i < Slots; i++) if (slots[i] == id) slots[i] = null;
        slots[slot] = id;
        return true;
    }

    public bool Add(Stance s)
    {
        if (s == null || string.IsNullOrEmpty(s.Id) || s.Axes == null || s.Axes.Length != Stance.AxisCount) return false;
        if (all.Count >= MaxStances || Find(s.Id) != null) return false;
        all.Add(s);
        return true;
    }

    public bool Remove(string id)
    {
        Stance s = Find(id);
        if (s == null || s.BuiltIn) return false;
        all.Remove(s);
        for (int i = 0; i < Slots; i++) if (slots[i] == id) slots[i] = null;
        return true;
    }

    public string ToJson()
    {
        var stances = new JArray();
        foreach (Stance s in all)
        {
            if (s.BuiltIn) continue;
            var axes = new JArray();
            for (int i = 0; i < Stance.AxisCount; i++) axes.Add((int)s.Axes[i]);
            stances.Add(new JObject
            {
                ["id"] = s.Id, ["name"] = s.Name, ["axes"] = axes,
                ["fallBack"] = (int)s.FallBack, ["winchester"] = (int)s.Winchester, ["bingo"] = (int)s.Bingo,
            });
        }
        var slotArray = new JArray();
        for (int i = 0; i < Slots; i++)
            slotArray.Add(slots[i] == null ? JValue.CreateNull() : new JValue(slots[i]));
        return new JObject { ["stances"] = stances, ["slots"] = slotArray }.ToString(Formatting.None);
    }

    public static StanceBook FromJson(string json, IReadOnlyList<Stance> builtIns, List<string> errors)
    {
        var b = new StanceBook();
        int slot = 0;
        if (builtIns != null)
            foreach (Stance s in builtIns)
            {
                Stance c = s.Copy();
                c.BuiltIn = true;
                if (b.Add(c) && slot < Slots) b.slots[slot++] = c.Id;
            }
        if (string.IsNullOrWhiteSpace(json)) return b;
        if (!TryParseObject(json, out JObject root))
        {
            errors?.Add("the file is not a JSON object");
            return b;
        }
        if (root.TryGetValue("stances", StringComparison.Ordinal, out JToken st) && st is JArray list)
            foreach (JToken o in list)
            {
                if (!(o is JObject d)) continue;
                var s = new Stance
                {
                    Id = d.TryGetValue("id", out JToken id) && id.Type == JTokenType.String ? id.Value<string>() ?? "" : "",
                    Name = d.TryGetValue("name", out JToken nm) && nm.Type == JTokenType.String ? nm.Value<string>() ?? "" : "",
                    FallBack = SB(d, "fallBack"), Winchester = SB(d, "winchester"), Bingo = SB(d, "bingo"),
                };
                if (d.TryGetValue("axes", out JToken ax) && ax is JArray al && al.Count == Stance.AxisCount && AllNumbers(al))
                    for (int i = 0; i < Stance.AxisCount; i++) s.Axes[i] = (byte)Math.Max(0, Math.Min(255, al[i].Value<double>()));
                else { errors?.Add("stance " + s.Id + ": axes must be 8 numbers"); continue; }
                if (!b.Add(s)) errors?.Add("stance " + s.Id + ": duplicate, empty or over " + MaxStances);
            }
        if (root.TryGetValue("slots", StringComparison.Ordinal, out JToken sl) && sl is JArray sll)
        {
            var placed = new HashSet<string>();
            Array.Clear(b.slots, 0, Slots);
            for (int i = 0; i < Slots && i < sll.Count; i++)
                if (sll[i].Type == JTokenType.String && placed.Add(sll[i].Value<string>())) b.Assign(i, sll[i].Value<string>());
        }
        return b;
    }

    private static bool TryParseObject(string json, out JObject root)
    {
        root = null;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
            JToken token = JToken.ReadFrom(reader, LoadSettings);
            while (reader.Read())
                if (reader.TokenType != JsonToken.Comment) return false;
            root = token as JObject;
            return root != null;
        }
        catch (JsonException) { return false; }
    }

    private static bool AllNumbers(JArray al)
    {
        for (int i = 0; i < al.Count; i++)
            if (al[i].Type != JTokenType.Integer && al[i].Type != JTokenType.Float) return false;
        return true;
    }

    private static sbyte SB(JObject d, string key)
    {
        if (d.TryGetValue(key, out JToken v) && (v.Type == JTokenType.Integer || v.Type == JTokenType.Float))
            return (sbyte)Math.Max(-1, Math.Min(127, v.Value<double>()));
        return -1;
    }
}

internal static class StanceDiff
{
    public static int Mask(byte[] live, byte[] stance)
    {
        if (live == null || stance == null || live.Length < Stance.AxisCount || stance.Length < Stance.AxisCount) return 0;
        int m = 0;
        for (int i = 0; i < Stance.AxisCount; i++) if (live[i] != stance[i]) m |= 1 << i;
        return m;
    }

    public static bool Changed(int mask, int axis) => axis >= 0 && axis < Stance.AxisCount && (mask & (1 << axis)) != 0;

    public static int Count(int mask)
    {
        int n = 0;
        for (int i = 0; i < Stance.AxisCount; i++) if ((mask & (1 << i)) != 0) n++;
        return n;
    }
}

internal static class StanceWords
{
    public const int Guard = 0, Response = 1, Interval = 2, Targets = 4, Reach = 5, Weapons = 6, Radar = 7;

    private static readonly string[] Names = { "MSL GUARD", "RESPONSE", "INTERVAL", "SPREAD", "TARGETS", "RANGE", "WEAPONS", "RADAR" };
    private static readonly string[][] Short =
    {
        new[] { "OFF", "ON", "ON", "ON" }, new[] { "BREAK", "PRESS" }, new[] { "CLOSE", "STD", "OPEN" }, new[] { "OFF", "ON" },
        new[] { "HOLD", "AIR", "GND", "BOTH", "COVER" }, new[] { "6 KM", "12 KM" }, new[] { "AUTO", "MSL", "GUN", "NO A-G" },
        new[] { "ON", "SILENT", "OFF" },
    };
    private static readonly string[] FallBackWords = { "never", "1.5 : 1", "2 : 1", "3 : 1" };

    public static string AxisWord(int axis, int value) =>
        axis >= 0 && axis < Short.Length && value >= 0 && value < Short[axis].Length ? Short[axis][value] : "?";

    public static string Brief(byte[] axes)
    {
        if (axes == null || axes.Length < 8) return "";
        return AxisWord(Targets, axes[Targets]) + " · " + AxisWord(Reach, axes[Reach]) + " · " + AxisWord(Radar, axes[Radar]);
    }

    public static string Says(byte[] axes, int fallBack, int winchester, int bingo)
    {
        if (axes == null || axes.Length < 8) return "";
        string reach = axes[Reach] == 1 ? "12 km" : "6 km";
        var sb = new StringBuilder();
        switch (axes[Targets])
        {
            case 0: sb.Append("Hold fire unless ordered"); break;
            case 1: sb.Append("Hunt enemy aircraft out to ").Append(reach); break;
            case 2: sb.Append("Hunt ground targets out to ").Append(reach); break;
            case 3: sb.Append("Hunt air and ground targets out to ").Append(reach); break;
            case 4: sb.Append("Cover the protected aircraft against the nearest air threat"); break;
            default: sb.Append("Fly the standing orders"); break;
        }
        if (axes[Targets] != 0)
            switch (axes[Weapons])
            {
                case 1: sb.Append(", missiles only"); break;
                case 2: sb.Append(", guns only"); break;
                case 3: sb.Append(", air targets only (no bombs)"); break;
            }
        switch (axes[Radar])
        {
            case 0: sb.Append(", radar on"); break;
            case 1: sb.Append(", radar silent until we engage"); break;
            default: sb.Append(", radar off"); break;
        }
        sb.Append('.');
        if (axes[Guard] == 0) sb.Append(" Hold the slot against missiles, countermeasures only.");
        else sb.Append(axes[Response] == 1 ? " Press on against radar missiles while ours fly." : " Break from missiles.");
        sb.Append(axes[Interval] == 0 ? " Fly close." : axes[Interval] == 2 ? " Fly open." : " Fly standard spacing.");
        if (fallBack >= 0 && fallBack < FallBackWords.Length)
            sb.Append(fallBack == 0 ? " Never fall back." : " Fall back at " + FallBackWords[fallBack] + ".");
        if (winchester == 0) sb.Append(" Rejoin at winchester.");
        else if (winchester == 1) sb.Append(" RTB at winchester.");
        else if (winchester == 2) sb.Append(" Refit at winchester.");
        if (bingo == 0) sb.Append(" RTB at bingo.");
        else if (bingo == 1) sb.Append(" Refit at bingo.");
        return sb.ToString();
    }

    public static Stance Closest(IReadOnlyList<Stance> all, byte[] live, out int mask)
    {
        mask = 0;
        Stance best = null;
        int bestCount = int.MaxValue;
        if (all == null) return null;
        foreach (Stance s in all)
        {
            int m = StanceDiff.Mask(live, s.Axes);
            int n = StanceDiff.Count(m);
            if (n >= bestCount) continue;
            best = s;
            bestCount = n;
            mask = m;
        }
        return best;
    }

    public static string ChangedWords(int mask, byte[] live)
    {
        if (live == null || live.Length < 8) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            if (!StanceDiff.Changed(mask, i)) continue;
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(Names[i]).Append(' ').Append(AxisWord(i, live[i]));
        }
        return sb.ToString();
    }
}

internal enum StationPhase : byte { Cutoff, PreSlot, InSlot, Behind }

internal struct ClosureSample
{
    public float Error, At, Closure;
    public bool Any;
}

internal static class StationMath
{
    public const float InSlotMetres = 15f;

    public static StationPhase Phase(float sigma, bool fallingBehind, float errorM)
    {
        if (fallingBehind) return StationPhase.Behind;
        if (sigma >= 0.999f && errorM <= InSlotMetres) return StationPhase.InSlot;
        return sigma < 0.34f ? StationPhase.Cutoff : StationPhase.PreSlot;
    }

    public static float Closure(float prevErrorM, float errorM, float dtSeconds) =>
        dtSeconds <= 0f ? 0f : (prevErrorM - errorM) / dtSeconds;

    public static float Sample(ref ClosureSample s, float errorM, float now, float minSeconds = 0.25f)
    {
        if (!s.Any)
        {
            s = new ClosureSample { Error = errorM, At = now, Any = true };
            return 0f;
        }
        if (now - s.At < minSeconds) return s.Closure;
        s.Closure = Closure(s.Error, errorM, now - s.At);
        s.Error = errorM;
        s.At = now;
        return s.Closure;
    }

    public static byte QuantiseError(float m) => float.IsNaN(m) ? (byte)0 : (byte)Math.Max(0, Math.Min(255, Math.Round(m / 10f)));
    public static float Error(byte q) => q * 10f;
    public static sbyte QuantiseClosure(float mps) => float.IsNaN(mps) ? (sbyte)0 : (sbyte)Math.Max(-127, Math.Min(127, Math.Round(mps)));

    public static string Word(StationPhase p) =>
        p == StationPhase.InSlot ? "IN SLOT" : p == StationPhase.PreSlot ? "PRE-SLOT" : p == StationPhase.Behind ? "BEHIND" : "CUTOFF";
}

internal static class StationBoard
{
    public static string ErrorText(float metres) => metres >= 1000f
        ? WmcText.Km(metres)
        : ((int)Math.Round(metres)).ToString(CultureInfo.InvariantCulture) + " m";
}

internal static class StationMapMath
{
    public struct Spot
    {
        public int Station;
        public float X, Y;
    }

    public static int Spots(int[] pylons, float halfW, float halfH, float minDist, Spot[] into, bool[] withPrev = null)
    {
        if (pylons == null || into == null) return 0;
        int wings = 0, centre = 0;
        for (int s = 0; s < pylons.Length; s++)
        {
            if (Mirrors(withPrev, s)) continue;
            if (pylons[s] >= 2 || Mirrors(withPrev, s + 1)) wings++;
            else centre++;
        }
        int n = 0, k = 0, j = 0;
        for (int s = 0; s < pylons.Length && n < into.Length; s++)
        {
            bool splitPair = Mirrors(withPrev, s + 1);
            if (pylons[s] >= 2 || splitPair)
            {
                float t = wings == 1 ? 0.5f : k / (float)(wings - 1);
                k++;
                float x = halfW * (0.30f + 0.62f * t), y = halfH * (0.02f + 0.26f * t);
                y = Clear(into, n, x, y, halfH, minDist);
                if (n + 1 >= into.Length) break;
                into[n++] = new Spot { Station = s, X = splitPair ? -x : x, Y = y };
                into[n++] = new Spot { Station = splitPair ? s + 1 : s, X = splitPair ? x : -x, Y = y };
                if (splitPair) s++;
            }
            else
            {
                float t = centre == 1 ? 0.5f : j / (float)(centre - 1);
                j++;
                float y = Clear(into, n, 0f, halfH * (-0.68f + 1.5f * t), halfH, minDist);
                into[n++] = new Spot { Station = s, X = 0f, Y = y };
            }
        }
        return n;
    }

    private static bool Mirrors(bool[] withPrev, int s) => withPrev != null && s > 0 && s < withPrev.Length && withPrev[s];

    private static float Clear(Spot[] placed, int count, float x, float y, float halfH, float minDist)
    {
        for (int guard = 0; guard < 64; guard++)
        {
            bool clash = false;
            for (int i = 0; i < count && !clash; i++)
            {
                float dx = placed[i].X - x, dy = placed[i].Y - y;
                clash = dx * dx + dy * dy < minDist * minDist;
            }
            if (!clash || y + minDist * 0.5f > halfH) return Math.Min(y, halfH);
            y += minDist * 0.5f;
        }
        return Math.Min(y, halfH);
    }
}

internal enum SortieAction : byte { None, Attack, Cap, Scout }

internal static class WingSortieRules
{
    public const float CoverRadius = 15000f;
    public const float ReachShare = 0.9f;

    public const string HostOnly = "Wing orders are host-only: ask the host to send theirs, or fly this sortie yourself.";
    public const string NoTask = "No wing task fits this sortie: fly it yourself.";
    public const string NotReady = "Wing Command is not ready: wait for the mission to start.";
    public const string NotFlying = "You are not flying: the wing follows your aircraft.";
    public const string NoWing = "No wing: recruit wingmen first (C-key, WING).";
    public const string NoneFlying = "Your wingmen are on the ground or going home: take off or rejoin first.";
    public const string NotAccepted = "Accept this sortie first: the wing counts only on a sortie you hold.";
    public const string NoPosition = "This sortie has no marked position (contact lost): get eyes on it first.";
    public const string TargetDown = "Its target is already down.";
    public const string NotHostile = "Its target is not hostile any more: the card will end.";
    public const string NoWeapon = "No wingman has a weapon that fits it from here: check the wing's stores and doctrine.";
    public const string NotTracked = "NOT TRACKED YET - WING SCOUTING. SEND AGAIN WHEN IT SHOWS.";

    private const float MaximumKm = 99999f;

    public static SortieAction ActionFor(WingSortieIntent intent, bool targetTracked)
    {
        switch (intent)
        {
            case WingSortieIntent.Destroy: return targetTracked ? SortieAction.Attack : SortieAction.Scout;
            case WingSortieIntent.Cover: return SortieAction.Cap;
            case WingSortieIntent.Observe: return SortieAction.Scout;
            default: return SortieAction.None;
        }
    }

    public static float AttackReach(float leashMetres) =>
        float.IsFinite(leashMetres) && leashMetres > 0f ? ReachShare * leashMetres : 0f;

    public static string TooFar(float distanceMetres, float reachMetres) =>
        "Target is " + Km(distanceMetres) + " km away: the wing will not follow past " + Km(reachMetres) + " km. Close in first.";

    private static string Km(float metres) =>
        !float.IsFinite(metres) || metres < 0f ? "-" :
        ((int)Math.Round(Math.Min(metres / 1000f, MaximumKm), MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);

    public static string Words(WingSortieState state, WingSortieIntent intent, int wingmen)
    {
        string flying = wingmen < 0 ? "" : " · " + wingmen.ToString(CultureInfo.InvariantCulture) + " FLYING";
        switch (state)
        {
            case WingSortieState.Tasked: return "WING TASKED" + flying;
            case WingSortieState.OnStation: return intent == WingSortieIntent.Destroy ? "WING ATTACKING · TARGET STILL UP" : "WING ON STATION" + flying;
            case WingSortieState.Done: return intent == WingSortieIntent.Destroy ? "WING: TARGET DOWN · FORMING UP" : "WING: SORTIE OVER · FORMING UP";
            case WingSortieState.Failed: return "WING: NONE LEFT FLYING THIS";
            case WingSortieState.Recalled: return "WING RECALLED";
            default: return "";
        }
    }
}

internal sealed class WingSortieTally
{
    private float deadline;

    public bool Active { get; private set; }
    public int SortieId { get; private set; }
    public WingSortieIntent Intent { get; private set; }
    public WingSortieState State { get; private set; }
    public bool TargetDown { get; private set; }
    public int Wingmen { get; private set; }
    public bool Ended { get; private set; }

    public void Begin(int sortieId, WingSortieIntent intent, float deadline)
    {
        Active = true; SortieId = sortieId; Intent = intent; State = WingSortieState.Tasked;
        TargetDown = false; Ended = false; Wingmen = -1;
        this.deadline = deadline > 0f ? deadline : 0f;
    }

    public WingSortieState Step(float now, int wingmen, bool targetGone, bool onStation)
    {
        if (!Active || Ended) return State;
        Wingmen = wingmen < 0 ? 0 : wingmen;
        if (Intent == WingSortieIntent.Destroy && targetGone) { TargetDown = true; return Finish(WingSortieState.Done); }
        if (deadline > 0f && now >= deadline) return Finish(WingSortieState.Done);
        if (Wingmen == 0) return Finish(WingSortieState.Failed);
        State = onStation ? WingSortieState.OnStation : WingSortieState.Tasked;
        return State;
    }

    public bool End(WingSortieState final)
    {
        if (!Active || Ended) return false;
        if (final != WingSortieState.Done && final != WingSortieState.Failed && final != WingSortieState.Recalled) return false;
        Finish(final);
        return true;
    }

    public void Clear()
    {
        Active = false; SortieId = 0; Intent = WingSortieIntent.None; State = WingSortieState.None;
        TargetDown = false; Ended = false; Wingmen = 0; deadline = 0f;
    }

    private WingSortieState Finish(WingSortieState final)
    {
        State = final;
        Ended = true;
        return final;
    }
}

internal static class GlyphKnockout
{
    public const float OpaqueCornerAlpha = 0.12f;
    private const float HardDistance = 0.16f;
    private const float SoftDistance = 0.32f;
    private const float DarkBackgroundLuminance = 0.35f;

    public static bool NeedsKnockout(float[] rgba, int width, int height)
    {
        if (!Valid(rgba, width, height)) return false;
        CornerAlpha(rgba, width, height, out float a00, out float a10, out float a01, out float a11);
        return a00 > OpaqueCornerAlpha || a10 > OpaqueCornerAlpha || a01 > OpaqueCornerAlpha || a11 > OpaqueCornerAlpha;
    }

    public static void Apply(float[] rgba, int width, int height)
    {
        if (!NeedsKnockout(rgba, width, height)) return;
        SampleEdgeBackground(rgba, width, height, out float br, out float bg, out float bb, out float bLum);
        Flood(rgba, width, height, br, bg, bb);
        SoftenAndFlatten(rgba, width, height, br, bg, bb, bLum);
    }

    private static bool Valid(float[] rgba, int width, int height) =>
        rgba != null && width > 0 && height > 0 && rgba.Length >= width * height * 4;

    private static void CornerAlpha(float[] rgba, int width, int height,
        out float a00, out float a10, out float a01, out float a11)
    {
        a00 = rgba[3];
        a10 = rgba[(width - 1) * 4 + 3];
        a01 = rgba[(height - 1) * width * 4 + 3];
        a11 = rgba[(((height - 1) * width) + (width - 1)) * 4 + 3];
    }

    private static void SampleEdgeBackground(float[] rgba, int width, int height,
        out float r, out float g, out float b, out float lum)
    {
        float sr = 0f, sg = 0f, sb = 0f;
        int samples = 0, yLast = height - 1, xLast = width - 1;
        int yInner = height > 1 ? height - 2 : 0, xInner = width > 1 ? width - 2 : 0;
        for (int x = 0; x < width; x++)
        {
            Acc(rgba, width, x, 0, ref sr, ref sg, ref sb, ref samples);
            Acc(rgba, width, x, yLast, ref sr, ref sg, ref sb, ref samples);
            if (height > 2)
            {
                Acc(rgba, width, x, 1, ref sr, ref sg, ref sb, ref samples);
                Acc(rgba, width, x, yInner, ref sr, ref sg, ref sb, ref samples);
            }
        }
        for (int y = 1; y < yLast; y++)
        {
            Acc(rgba, width, 0, y, ref sr, ref sg, ref sb, ref samples);
            Acc(rgba, width, xLast, y, ref sr, ref sg, ref sb, ref samples);
            if (width > 2)
            {
                Acc(rgba, width, 1, y, ref sr, ref sg, ref sb, ref samples);
                Acc(rgba, width, xInner, y, ref sr, ref sg, ref sb, ref samples);
            }
        }
        if (samples == 0) { r = g = b = lum = 0f; return; }
        float inv = 1f / samples;
        r = sr * inv; g = sg * inv; b = sb * inv;
        lum = Luminance(r, g, b);
    }

    private static void Acc(float[] rgba, int width, int x, int y,
        ref float sr, ref float sg, ref float sb, ref int samples)
    {
        int o = (y * width + x) * 4;
        if (rgba[o + 3] < OpaqueCornerAlpha) return;
        sr += rgba[o]; sg += rgba[o + 1]; sb += rgba[o + 2];
        samples++;
    }

    private static void Flood(float[] rgba, int width, int height, float br, float bg, float bb)
    {
        int n = width * height;
        var visited = new bool[n];
        var stack = new int[n];
        int sp = 0;

        void TryPush(int x, int y)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)height) return;
            int i = y * width + x;
            if (visited[i]) return;
            int o = i * 4;
            if (rgba[o + 3] <= 0.001f) { visited[i] = true; return; }
            if (DistanceSq(rgba[o], rgba[o + 1], rgba[o + 2], br, bg, bb) > HardDistance * HardDistance) return;
            visited[i] = true;
            stack[sp++] = i;
        }

        for (int x = 0; x < width; x++) { TryPush(x, 0); TryPush(x, height - 1); }
        for (int y = 1; y < height - 1; y++) { TryPush(0, y); TryPush(width - 1, y); }

        while (sp > 0)
        {
            int i = stack[--sp], x = i % width, y = i / width;
            rgba[i * 4 + 3] = 0f;
            TryPush(x - 1, y); TryPush(x + 1, y); TryPush(x, y - 1); TryPush(x, y + 1);
        }
    }

    private static void SoftenAndFlatten(float[] rgba, int width, int height,
        float br, float bg, float bb, float bLum)
    {
        int n = width * height;
        bool darkField = bLum < DarkBackgroundLuminance;
        float hardSq = HardDistance * HardDistance, softSq = SoftDistance * SoftDistance;
        float span = Math.Max(0.0001f, softSq - hardSq);
        for (int i = 0; i < n; i++)
        {
            int o = i * 4;
            float a = rgba[o + 3];
            if (a <= 0.001f) continue;
            float distSq = DistanceSq(rgba[o], rgba[o + 1], rgba[o + 2], br, bg, bb);
            if (distSq < softSq)
            {
                float t = Math.Max(0f, Math.Min(1f, (distSq - hardSq) / span));
                a *= t;
                rgba[o + 3] = a;
                if (a <= 0.001f) continue;
            }
            float lum = Luminance(rgba[o], rgba[o + 1], rgba[o + 2]);
            rgba[o] = 1f; rgba[o + 1] = 1f; rgba[o + 2] = 1f;
            if (darkField) rgba[o + 3] = a * Math.Max(0f, Math.Min(1f, lum));
        }
    }

    private static float DistanceSq(float r0, float g0, float b0, float r1, float g1, float b1)
    {
        float dr = r0 - r1, dg = g0 - g1, db = b0 - b1;
        return dr * dr + dg * dg + db * db;
    }

    private static float Luminance(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;
}

internal struct HotasBinding
{
    public string Device;
    public int Button;

    public static bool IsUnbound(string text) => string.IsNullOrWhiteSpace(text);

    public static bool TryParse(string text, out HotasBinding binding)
    {
        binding = default;
        if (IsUnbound(text)) return false;
        int colon = text.LastIndexOf(':');
        if (colon <= 0 || colon == text.Length - 1) return false;
        string device = text.Substring(0, colon).Trim();
        if (device.Length == 0) return false;
        if (!int.TryParse(text.Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int button) || button < 1)
            return false;
        binding = new HotasBinding
        {
            Device = string.Equals(device, "any", StringComparison.OrdinalIgnoreCase) ? null : device,
            Button = button,
        };
        return true;
    }

    public bool Matches(string deviceName) =>
        Device == null || (deviceName != null && deviceName.Contains(Device, StringComparison.OrdinalIgnoreCase));
}

internal sealed class MapGesture
{
    public const float ClickSlopPixels = 8f;
    private float pressX = float.NaN, pressY = float.NaN;

    public void NotePointerDown(float screenX, float screenY) { pressX = screenX; pressY = screenY; }

    public bool ReleasedAsClick(float screenX, float screenY, float slopPixels = ClickSlopPixels)
    {
        if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
        float dx = screenX - pressX, dy = screenY - pressY;
        Clear();
        return dx * dx + dy * dy <= slopPixels * slopPixels;
    }

    public bool Moved(float screenX, float screenY, float slopPixels = ClickSlopPixels)
    {
        if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
        float dx = screenX - pressX, dy = screenY - pressY;
        return dx * dx + dy * dy > slopPixels * slopPixels;
    }

    public void Clear() { pressX = float.NaN; pressY = float.NaN; }
}

internal static class MapSelectionPolicy
{
    public static bool IsBehindMap(int sortPriority, int renderPriority, int mapSortPriority, int mapRenderPriority) =>
        sortPriority < mapSortPriority || (sortPriority == mapSortPriority && renderPriority < mapRenderPriority);

    public static bool DeferToMouseClick(bool controllerSource, bool mouseGestureActive, bool pointerOverIcon) =>
        controllerSource && mouseGestureActive && pointerOverIcon;

    public static bool IconReceivesPointer(bool isPlayerAircraft, bool nativeSelected, bool isWingMember, bool tacticalCommandsActive)
    {
        if (isPlayerAircraft) return false;
        return !nativeSelected || (isWingMember && tacticalCommandsActive);
    }
}

public static class PilotSelectionPolicy
{
    public static int NextIndex(int startIndex, int totalCount, Func<int, bool> isFree)
    {
        if (totalCount <= 0) return -1;
        if (startIndex < 0 || startIndex >= totalCount) startIndex = 0;
        for (int i = 1; i <= totalCount; i++)
        {
            int candidate = (startIndex + i) % totalCount;
            if (isFree != null && isFree(candidate)) return candidate;
        }
        return (startIndex + 1) % totalCount;
    }
}

internal static class WingHudText
{
    public static float BingoShowSeconds = 600f;

    public static string Phase(BehaviourId behaviour, bool fallingBehind)
    {
        if (fallingBehind && behaviour != BehaviourId.Defend && behaviour != BehaviourId.React) return "BEHIND";
        switch (behaviour)
        {
            case BehaviourId.StationKeep: return "SLOT";
            case BehaviourId.HoldOverhead: return "HOLD";
            case BehaviourId.Trail: return "TRAIL";
            case BehaviourId.Defend: return "DEFEND";
            case BehaviourId.React: return "MNVR";
            default: return "JOIN";
        }
    }

    public static string Binding(in BindingReport r)
    {
        if (r.GcasActive) return "GCAS";
        if (r.CollisionActive) return "COLL";
        if (r.BankBy != ConstraintId.None) return "BANK " + Short(r.BankBy);
        if (r.NzBy != ConstraintId.None) return "NZ " + Short(r.NzBy);
        if (r.VerticalBy != ConstraintId.None) return "VERT " + Short(r.VerticalBy);
        if (r.SpeedBy != ConstraintId.None) return "SPD " + Short(r.SpeedBy);
        return "";
    }

    public static string Settle(SettlePhase phase) =>
        phase == SettlePhase.Approach || phase == SettlePhase.Descend ? "LAND"
        : phase == SettlePhase.Down ? "DOWN"
        : phase == SettlePhase.LiftOff ? "LIFT"
        : null;

    public static string Duty(bool engaged, bool recovering, RecoveryIntent intent) =>
        engaged ? "FIGHT" : recovering ? (intent == RecoveryIntent.Refit ? "REFIT" : "RTB") : null;

    public static string BingoTime(float seconds)
    {
        if (!(seconds < BingoShowSeconds)) return "";
        int s = Math.Max(0, (int)seconds);
        return string.Format(CultureInfo.InvariantCulture, "B {0}:{1:00}", s / 60, s % 60);
    }

    public static string Member(int slot, string phase, float slotErrorM, string binding, string bingo) =>
        Member(slot, phase, slotErrorM, string.IsNullOrEmpty(bingo) ? binding : string.IsNullOrEmpty(binding) ? bingo : bingo + " " + binding);

    public static string Member(int slot, string phase, float slotErrorM, string binding) =>
        string.Format(CultureInfo.InvariantCulture, "{0}  {1,-6} {2,5:0}m  {3}", slot + 2, phase, slotErrorM, binding).TrimEnd();

    private static string Short(ConstraintId id)
    {
        switch (id)
        {
            case ConstraintId.Collision: return "COLL";
            case ConstraintId.Terrain: return "TERR";
            case ConstraintId.Envelope: return "ENV";
            case ConstraintId.Gcas: return "GCAS";
            case ConstraintId.Authority: return "AUTH";
            default: return "";
        }
    }
}

internal readonly struct WingMapBadgeGeometry
{
    public const float StrokePixels = 1f;
    public const float FeatherPixels = 0.6f;
    public const float IconGapPixels = 2.5f;

    public float InnerRadiusPixels { get; }
    public float OuterRadiusPixels => InnerRadiusPixels + StrokePixels;
    public float CommandHalfExtentPixels => OuterRadiusPixels + 3f;

    private WingMapBadgeGeometry(float innerRadiusPixels) => InnerRadiusPixels = innerRadiusPixels;

    public static WingMapBadgeGeometry ForIcon(float widthPixels, float heightPixels)
    {
        float width = FiniteSize(widthPixels), height = FiniteSize(heightPixels);
        float halfDiagonal = (float)Math.Sqrt(width * width + height * height) * 0.5f;
        return new WingMapBadgeGeometry(Math.Max(8.5f, halfDiagonal + IconGapPixels));
    }

    private static float FiniteSize(float value) =>
        float.IsNaN(value) || float.IsInfinity(value) ? 0f : Math.Abs(value);
}

internal readonly struct WingMapPresentation
{
    public enum OutlineKind { None, Member, Target, Downed }
    public OutlineKind Outline { get; }
    public bool CommandBrackets { get; }

    private WingMapPresentation(OutlineKind outline, bool commandBrackets)
    {
        Outline = outline;
        CommandBrackets = commandBrackets;
    }

    public static WingMapPresentation Resolve(bool isWingMember, bool isWingTarget,
        bool highlightWing, bool highlightTargets, bool tacticalActive, bool commandSelected,
        bool isDowned = false)
    {
        OutlineKind outline = isDowned
            ? OutlineKind.Downed
            : isWingMember
            ? (highlightWing ? OutlineKind.Member : OutlineKind.None)
            : (isWingTarget && highlightTargets ? OutlineKind.Target : OutlineKind.None);
        return new WingMapPresentation(outline, isWingMember && tacticalActive && commandSelected);
    }
}
