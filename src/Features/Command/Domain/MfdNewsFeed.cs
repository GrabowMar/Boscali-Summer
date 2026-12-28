using BoscaliSummer.Core.Ui;
using System;
using System.Collections.Generic;
using System.Text;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>
/// Writes and queues the headlines of the THEATER WIRE above the map: turns kill feed lines, base captures and theatre
/// status into news, with filler bulletins in between; draws nothing.
/// </summary>
internal sealed class MfdNewsFeed
{
    internal enum Priority
    {
        Notable = 0,
        Major = 1,
        Critical = 2,
    }

    internal sealed class HeadlineItem
    {
        public string Tag { get; }
        public string ColorHex { get; }
        public string Text { get; }
        public Priority Priority { get; }
        public bool IsLarp { get; }
        public bool IsUrgent => Priority >= Priority.Major;

        public HeadlineItem(string tag, string colorHex, string text, bool isUrgent = false)
            : this(tag, colorHex, text, isUrgent ? Priority.Major : Priority.Notable)
        {
        }

        public HeadlineItem(string tag, string colorHex, string text, Priority priority, bool isLarp = false)
        {
            Tag = tag ?? "WIRE";
            ColorHex = colorHex ?? "#00FFA3";
            Text = MfdStrings.Show(text ?? "");
            Priority = priority;
            IsLarp = isLarp;
        }

        public string FormattedText => IsUrgent
            ? $"<b><mark=#243B48AA><color={ColorHex}> [{MfdStrings.News.DeskCaption(Tag)}] </color></mark> {Text}</b>"
            : $"<mark=#243B48AA><color={ColorHex}> [{MfdStrings.News.DeskCaption(Tag)}] </color></mark> {Text}";
    }

    public const string Separator = "  <color=#00F0FF>+++</color>  ";

    private const int MaxActiveQueue = 16;
    private const int MaxHistory = 96;
    private const int LarpKeepAfterCycle = 7;
    private const float LogisticsThrottleSeconds = 30f;

    private const float TheaterHeadlineSeconds = 90f;
    private const float ReactionSeconds = 25f;

    private static readonly Dictionary<string, string> Reactions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "FLASH", MfdStrings.News.CapturedFacilityReaction },
        { "CRITICAL ALERT", MfdStrings.News.LaunchReaction },
        { "AIR SUPREMACY", MfdStrings.News.AceLossReaction },
        { "CRITICAL KILL", MfdStrings.News.ShipLossReaction },
        { "BASE DEFENSE", MfdStrings.News.BaseDefenseReaction },
        { "POW", MfdStrings.News.CapturedPilotReaction },
    };

    private static readonly string[] HeadlineTriggers =
    {
        "has been captured by", "nuclear weapon launched", "exclusion zone", "ace",
        " was rescued by ", " was captured by ", "warhead", "destroyed at ",
        " sank ", " demolished ", " intercepted ", " destroyed ",
        " donated ", " provisioned ",
    };

    private readonly List<HeadlineItem> activeQueue = new List<HeadlineItem>(MaxActiveQueue);
    private readonly HashSet<string> seenEvents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> seenOrder = new Queue<string>(MaxHistory);

    private int larpPoolIndex;
    private int theaterIndex;
    private bool alertHigh;
    private float lastTheaterHeadlineTime = -60f;
    private float lastUrgentTime = -60f;
    private float lastLogisticsTime = -60f;
    private float lastReactionTime = -60f;

    public MfdNewsFeed(int seed = 42)
    {
        larpPoolIndex = Math.Abs(seed) % MfdStrings.News.Bulletins.Length;
        SeedInitialQueue();
    }

    public float LastUrgentTime => lastUrgentTime;

    private void SeedInitialQueue()
    {
        Enqueue(new HeadlineItem("WARNET", "#44EEFF",
            MfdStrings.News.UplinkEstablished, Priority.Notable));
        for (int i = 0; i < 5; i++)
        {
            PushLarpHeadline();
        }
    }

    public void PushLarpHeadline()
    {
        (string tag, string headline) = MfdStrings.News.Bulletins[larpPoolIndex % MfdStrings.News.Bulletins.Length];
        larpPoolIndex++;
        string color = tag switch
        {
            "DISPATCH" or "HOME FRONT" => "#88FFAA",
            "MET" => "#66CCFF",
            "DOCTRINE" or "ECONOMY" => "#EEDD55",
            "RUMOR" => "#CC99FF",
            "INTEL" => "#FFAA33",
            _ => "#44EE88",
        };
        Append(new HeadlineItem(tag, color, headline, Priority.Notable, isLarp: true));
    }

    public bool IngestGameEvent(string rawLine, float now)
    {
        if (string.IsNullOrWhiteSpace(rawLine)) return false;

        if (!MightCarryHeadline(rawLine)) return false;

        string clean = TextClean.Plain(rawLine).Trim();
        if (clean.Length == 0) return false;

        HeadlineItem parsed = ParseEvent(clean);
        if (parsed == null) return false;

        if (parsed.Tag == "LOGISTICS" && now - lastLogisticsTime < LogisticsThrottleSeconds)
        {
            return false;
        }

        if (seenEvents.Contains(clean)) return false;
        seenEvents.Add(clean);
        seenOrder.Enqueue(clean);
        while (seenOrder.Count > MaxHistory)
        {
            seenEvents.Remove(seenOrder.Dequeue());
        }

        if (parsed.Priority == Priority.Notable)
        {
            if (parsed.Tag == "LOGISTICS") lastLogisticsTime = now;
            Enqueue(parsed);
            return true;
        }

        MaybeReact(parsed, now);
        PushUrgent(parsed, now);
        return true;
    }

    public void Enqueue(HeadlineItem item)
    {
        if (item == null) return;
        activeQueue.RemoveAll(existing => existing.Tag == item.Tag && existing.Text == item.Text);
        activeQueue.Insert(0, item);
        while (activeQueue.Count > MaxActiveQueue)
        {
            activeQueue.RemoveAt(activeQueue.Count - 1);
        }
    }

    public static HeadlineItem ParseEvent(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;

        int capturedIdx = line.IndexOf("has been captured by", StringComparison.OrdinalIgnoreCase);
        if (capturedIdx > 0)
        {
            string baseName = line.Substring(0, capturedIdx).Trim();
            string faction = line.Substring(capturedIdx + "has been captured by".Length).Trim();
            return new HeadlineItem(
                "FLASH",
                "#FF4444",
                MfdStrings.News.BaseCaptured(baseName, faction),
                Priority.Critical);
        }

        if (Contains(line, "Nuclear weapon launched") ||
            Contains(line, "exclusion zone"))
        {
            return new HeadlineItem(
                "CRITICAL ALERT",
                "#FF2222",
                MfdStrings.News.LaunchDetected,
                Priority.Critical);
        }

        if (Contains(line, "ace defeated") ||
            (Contains(line, "ace") && Contains(line, "defeated")))
        {
            return new HeadlineItem(
                "AIR SUPREMACY",
                "#FF9900",
                MfdStrings.News.AceDefeated,
                Priority.Critical);
        }

        if (TrySplit(line, " was rescued by ", out string rescuer, out string rescued))
        {
            return new HeadlineItem(
                "CSAR",
                "#44EEFF",
                MfdStrings.News.PilotRecovered(rescued, rescuer),
                Priority.Major);
        }
        if (TrySplit(line, " was captured by ", out string captor, out string captive))
        {
            return new HeadlineItem(
                "POW",
                "#FFAA33",
                MfdStrings.News.PilotCaptured(captive, captor),
                Priority.Major);
        }

        if (Contains(line, "warhead") && Contains(line, "destroyed at "))
        {
            int at = line.IndexOf(" at ", StringComparison.OrdinalIgnoreCase);
            string where = at > 0 ? line.Substring(at + " at ".Length).Trim() : MfdStrings.News.UnknownBase;
            return new HeadlineItem(
                "BASE DEFENSE",
                "#44FF88",
                MfdStrings.News.WarheadIntercepted(where),
                Priority.Major);
        }

        if (TrySplit(line, " sank ", out string raider, out string sunk) && IsCapitalShip(sunk))
        {
            return new HeadlineItem(
                "CRITICAL KILL",
                "#FF4444",
                MfdStrings.News.ShipSunk(sunk, raider),
                Priority.Critical);
        }

        if (TrySplit(line, " demolished ", out string demolitionist, out string structure) &&
            IsStrategicTarget(structure))
        {
            return new HeadlineItem(
                "DEMOLITION",
                "#FFAA33",
                MfdStrings.News.StructureDestroyed(structure, demolitionist),
                Priority.Major);
        }

        if (TrySplit(line, " intercepted ", out string defender, out string ordnance) &&
            (Contains(ordnance, "nuclear") || Contains(ordnance, "nuke")))
        {
            return new HeadlineItem(
                "CRITICAL ALERT",
                "#FF2222",
                MfdStrings.News.WeaponIntercepted(defender, ordnance),
                Priority.Critical);
        }

        if (TrySplit(line, " destroyed ", out string attacker, out string victim) &&
            IsStrategicTarget(victim))
        {
            return new HeadlineItem(
                "CRITICAL KILL",
                "#FF4444",
                MfdStrings.News.StrategicUnitDestroyed(victim, attacker),
                Priority.Critical);
        }

        int donatedIdx = line.IndexOf(" donated ", StringComparison.OrdinalIgnoreCase);
        int provisionedIdx = line.IndexOf(" provisioned ", StringComparison.OrdinalIgnoreCase);
        if (donatedIdx > 0 || provisionedIdx > 0)
        {
            int split = donatedIdx > 0 ? donatedIdx : provisionedIdx;
            string who = line.Substring(0, split).Trim();
            string dedicated = who.Length > 0
                ? MfdStrings.News.SupplyDelivered(who)
                : MfdStrings.News.VolunteerShipment;
            return new HeadlineItem("LOGISTICS", "#FFAA22", dedicated, Priority.Notable);
        }

        return null;
    }

    public HeadlineItem UpdateTheaterStatus(
        float now,
        int defcon,
        float territoryRatio,
        float airSuperiorityRatio,
        int activeClashes,
        int contestedAirbases)
    {
        if (now - lastTheaterHeadlineTime < TheaterHeadlineSeconds) return null;
        lastTheaterHeadlineTime = now;

        // The alert is news when it goes up, not for as long as it holds.
        bool high = defcon >= 1 && defcon <= 2;
        bool raised = high && !alertHigh;
        alertHigh = high;

        if (contestedAirbases > 0 || raised)
        {
            HeadlineItem breaking = contestedAirbases > 0
                ? new HeadlineItem("SITREP", "#FF5533",
                    MfdStrings.News.BaseContested, Priority.Major)
                : new HeadlineItem("DEFCON ALERT", "#FF2222",
                    MfdStrings.News.AlertRaised, Priority.Major);
            PushUrgent(breaking, now);
            return breaking;
        }

        if (activeClashes > 3)
        {
            Enqueue(new HeadlineItem("HOT ZONE", "#FFAA22",
                MfdStrings.News.FrontsEngaged));
            return null;
        }

        if (!float.IsNaN(territoryRatio) && territoryRatio > 0.65f)
        {
            Enqueue(new HeadlineItem("FRONT ADVANCE", "#44EE88",
                MfdStrings.News.AlliedAdvance));
            return null;
        }

        if (!float.IsNaN(territoryRatio) && territoryRatio < 0.35f)
        {
            Enqueue(new HeadlineItem("DEFENSE ALERT", "#FF6644",
                MfdStrings.News.AlliedRetreat));
            return null;
        }

        switch (theaterIndex++ % 3)
        {
            case 0:
                if (float.IsNaN(airSuperiorityRatio))
                {
                    Enqueue(new HeadlineItem("PATROL", "#88FFAA",
                        MfdStrings.News.PatrolUpdate));
                }
                else
                {
                    Enqueue(new HeadlineItem("SITREP", "#66CCFF",
                        MfdStrings.News.ContestedSkies));
                }
                break;
            case 1:
                Enqueue(new HeadlineItem("LOGISTICS", "#FFAA22",
                    MfdStrings.News.ConvoyUpdate));
                break;
            default:
                Enqueue(new HeadlineItem("PATROL", "#88FFAA",
                    MfdStrings.News.PatrolUpdate));
                break;
        }
        return null;
    }

    public string BuildMarqueeText(int minItems = 5)
    {
        while (activeQueue.Count < minItems)
        {
            PushLarpHeadline();
        }

        var sb = new StringBuilder();
        for (int i = 0; i < activeQueue.Count; i++)
        {
            if (i > 0) sb.Append(Separator);
            sb.Append(activeQueue[i].FormattedText);
        }
        sb.Append(Separator);
        return sb.ToString();
    }

    public void OnMarqueeCycleComplete()
    {
        activeQueue.RemoveAll(h => !h.IsLarp);
        while (activeQueue.Count > LarpKeepAfterCycle)
        {
            activeQueue.RemoveAt(0);
        }
        PushLarpHeadline();
    }

    public void Clear()
    {
        activeQueue.Clear();
        seenEvents.Clear();
        seenOrder.Clear();
        larpPoolIndex = 42 % MfdStrings.News.Bulletins.Length;
        theaterIndex = 0;
        alertHigh = false;
        lastTheaterHeadlineTime = -60f;
        lastUrgentTime = -60f;
        lastLogisticsTime = -60f;
        lastReactionTime = -60f;
        SeedInitialQueue();
    }

    private void Append(HeadlineItem item)
    {
        if (item == null) return;
        activeQueue.Add(item);
        while (activeQueue.Count > MaxActiveQueue)
        {
            activeQueue.RemoveAt(0);
        }
    }

    private void PushUrgent(HeadlineItem item, float now)
    {
        if (item == null) return;
        lastUrgentTime = now;
        Enqueue(item);
    }

    private void MaybeReact(HeadlineItem item, float now)
    {
        if (item == null || now - lastReactionTime < ReactionSeconds) return;
        if (!Reactions.TryGetValue(item.Tag, out string text)) return;
        lastReactionTime = now;
        Enqueue(new HeadlineItem("WIRE FOLLOW-UP", "#88C0AA", text));
    }

    private static bool TrySplit(string line, string verb, out string first, out string second)
    {
        int idx = line.IndexOf(verb, StringComparison.OrdinalIgnoreCase);
        if (idx <= 0)
        {
            first = second = null;
            return false;
        }

        first = line.Substring(0, idx).Trim();
        second = line.Substring(idx + verb.Length).Trim();
        return first.Length > 0 && second.Length > 0;
    }

    private static bool IsCapitalShip(string name) =>
        Contains(name, "Carrier") ||
        Contains(name, "Cruiser") ||
        Contains(name, "Corvette") ||
        Contains(name, "Destroyer") ||
        Contains(name, "Battleship") ||
        Contains(name, "Frigate");

    private static bool IsStrategicTarget(string name) =>
        IsCapitalShip(name) ||
        Contains(name, "Radar") ||
        Contains(name, "Factory") ||
        Contains(name, "Depot") ||
        Contains(name, "Command") ||
        Contains(name, "Refinery");

    private static bool Contains(string haystack, string needle) =>
        haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static bool MightCarryHeadline(string line)
    {
        for (int i = 0; i < HeadlineTriggers.Length; i++)
        {
            if (line.Contains(HeadlineTriggers[i], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

}
