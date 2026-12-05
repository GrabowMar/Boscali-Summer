using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Networking;

namespace BoscaliSummer.Features.Wing.Domain;

internal static class WmcText
{
    public const string Unknown = "—";

    public static string Clock(float seconds)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return Unknown;
        int s = Math.Max(0, (int)seconds);
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", s / 60, s % 60);
    }

    public static string N(int v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Km(float metres) =>
        (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";

    public static string Percent(float fraction) =>
        float.IsNaN(fraction) ? Unknown : ((int)Math.Round(fraction * 100f)).ToString(CultureInfo.InvariantCulture) + "%";

    public static string Cut(string s, int max)
    {
        if (string.IsNullOrEmpty(s) || max <= 0) return "";
        if (s.Length <= max) return s;
        int cut = s.LastIndexOf(' ', max);
        string t = cut > 0 ? s.Substring(0, cut) : s.Substring(0, max);
        int open = t.LastIndexOf('(');
        if (open > 0 && t.IndexOf(')', open) < 0) t = t.Substring(0, open);
        return t.TrimEnd(' ', '·');
    }
}

internal static class WmcTabs
{
    public const int Orders = 0, Formation = 1, Route = 2, Behaviour = 3, Supply = 4;
    public static readonly string[] Labels = { "ORDERS", "FORMATION", "ROUTE", "BEHAVIOUR", "SUPPLY" };
}

internal static class WmcWords
{
    public static string ScopeText(string label, int members)
    {
        string n = members.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(label) || label == "WING") return "WING · " + n;
        if (label.StartsWith("ELEMENT", StringComparison.Ordinal)) return label + " · " + n;
        int numbers = 0;
        foreach (char ch in label)
            if (ch == '#') numbers++;
        return numbers > 3 ? n + " AIRCRAFT" : label;
    }

    public static string Cue(MapMode mode)
    {
        switch (mode)
        {
            case MapMode.Off: return null;
            case MapMode.Attack: return "RIGHT-CLICK AN ENEMY · SHIFT ADDS";
            case MapMode.Route: return "RIGHT-CLICK TO ADD POINTS";
            default: return "RIGHT-CLICK A POINT";
        }
    }

    public static string Banner(MapMode mode) => mode == MapMode.Off ? null : "ARMED " + MapOrders.Label(mode) + " · " + Cue(mode);

    private static readonly Dictionary<string, string> shapeCodes = new Dictionary<string, string>
    {
        { "echelon-right", "ECH R" }, { "echelon-left", "ECH L" }, { "line-abreast", "ABREAST" }, { "trail", "TRAIL" },
        { "vic", "VIC" }, { "finger-four-right", "FNGR R" }, { "finger-four-left", "FNGR L" }, { "diamond", "DIAMOND" },
        { "box", "BOX" }, { "ladder", "LADDER" }, { "combat-spread", "SPREAD" }, { "fluid-four", "FLUID 4" },
        { "wall", "WALL" }, { "offset-box", "OFF BOX" }, { "card", "CARD" }, { "staggered-trail", "STG TRL" },
        { "echelon-staggered", "ECH STG" }, { "heavy-stream", "STREAM" }, { "high-cover", "HI COVER" },
        { "low-cover", "LO COVER" }, { "sweep-ahead", "SWEEP" }, { "close-escort", "CLOSE" },
    };

    public static string Shape(string id, string name)
    {
        if (id != null && shapeCodes.TryGetValue(id, out string code)) return code;
        if (string.IsNullOrEmpty(name)) return WmcText.Unknown;
        int bracket = name.IndexOf('(');
        string plain = (bracket > 0 ? name.Substring(0, bracket) : name).Trim().ToUpperInvariant();
        return plain.Length <= 8 ? plain : plain.Substring(0, 8).TrimEnd();
    }

    public static string Altitude(float metres) =>
        float.IsNaN(metres) || float.IsInfinity(metres) ? WmcText.Unknown
            : Math.Round(metres).ToString("#,##0", CultureInfo.InvariantCulture) + " m";

    public static string Speed(float metresPerSecond) =>
        float.IsNaN(metresPerSecond) || float.IsInfinity(metresPerSecond) ? WmcText.Unknown
            : Math.Round(metresPerSecond * 3.6f).ToString("0", CultureInfo.InvariantCulture) + " km/h";
}

internal enum AlertKind : byte { Missile, Lost, Damaged, Bingo, Winchester, Joker, Behind }

internal struct Alert
{
    public AlertKind Kind;
    public uint Id;
    public int Slot;
    public TransitionReason Why;
}

internal static class AlertList
{
    public const int Max = 8;
    public const float LostSeconds = 20f;

    public static int Fill(SnapshotMember[] rows, int count, WingEventRing events, float now, Alert[] into)
    {
        int n = 0;
        for (int i = 0; i < count; i++)
        {
            SnapshotMember m = rows[i];
            var f = (SnapshotFlags)m.Flags;
            if ((MemberDuty)m.Duty == MemberDuty.Defending) Insert(into, ref n, AlertKind.Missile, m.Id, m.Slot, TransitionReason.None);
            if ((f & SnapshotFlags.Damaged) != 0) Insert(into, ref n, AlertKind.Damaged, m.Id, m.Slot, TransitionReason.None);
            if ((f & SnapshotFlags.Bingo) != 0) Insert(into, ref n, AlertKind.Bingo, m.Id, m.Slot, TransitionReason.None);
            else if ((f & SnapshotFlags.Joker) != 0) Insert(into, ref n, AlertKind.Joker, m.Id, m.Slot, TransitionReason.None);
            if ((f & SnapshotFlags.Winchester) != 0) Insert(into, ref n, AlertKind.Winchester, m.Id, m.Slot, TransitionReason.None);
            if ((f & SnapshotFlags.FallingBehind) != 0) Insert(into, ref n, AlertKind.Behind, m.Id, m.Slot, TransitionReason.None);
        }
        if (events != null)
            for (int i = events.Count - 1; i >= 0; i--)
            {
                WingEvent e = events[i];
                if (e.Time < now - LostSeconds) break;
                if (e.Kind != WingEventKind.MemberLost || !MemberLoss.IsLoss(e.Reason)) continue;
                if (e.Id != 0u && WingRows.IndexOf(rows, count, e.Id) >= 0) continue;
                Insert(into, ref n, AlertKind.Lost, e.Id, e.Member, e.Reason);
            }
        return n;
    }

    private static void Insert(Alert[] into, ref int n, AlertKind kind, uint id, int slot, TransitionReason why)
    {
        int cap = into.Length < Max ? into.Length : Max;
        int at = n;
        while (at > 0 && (into[at - 1].Kind > kind || (into[at - 1].Kind == kind && into[at - 1].Slot > slot))) at--;
        if (at >= cap) return;
        int last = n < cap ? n : cap - 1;
        for (int j = last; j > at; j--) into[j] = into[j - 1];
        into[at] = new Alert { Kind = kind, Id = id, Slot = slot, Why = why };
        if (n < cap) n++;
    }

    public static string Word(AlertKind k)
    {
        switch (k)
        {
            case AlertKind.Missile: return "MISSILE";
            case AlertKind.Lost: return "LOST";
            case AlertKind.Damaged: return "DAMAGED";
            case AlertKind.Bingo: return "BINGO";
            case AlertKind.Winchester: return "WINCHESTER";
            case AlertKind.Joker: return "JOKER";
            default: return "BEHIND";
        }
    }

    public static string Detail(AlertKind k)
    {
        switch (k)
        {
            case AlertKind.Missile: return "defending";
            case AlertKind.Lost: return "lost";
            case AlertKind.Damaged: return "hit";
            case AlertKind.Bingo: return "bingo fuel";
            case AlertKind.Winchester: return "out of weapons";
            case AlertKind.Joker: return "joker fuel";
            default: return "falling behind";
        }
    }

    public static string Detail(in Alert a) => a.Kind == AlertKind.Lost ? LossWords(a.Why) : Detail(a.Kind);

    public static string LossWords(TransitionReason why)
    {
        switch (why)
        {
            case TransitionReason.Killed: return "shot down";
            case TransitionReason.Ejected: return "ejected";
            case TransitionReason.Released: return "left the wing";
            default: return "lost";
        }
    }
}

internal static class BezelLayout
{
    public const int BaseRows = 3;
    public const int InboundMax = 4;
    public const float PopupRowPitch = 32f, PopupPad = 8f;
    public const int PopupMaxRows = 7;

    public static float PopupHeight(int entries) =>
        PopupRowPitch * (entries <= 0 ? 1 : entries > PopupMaxRows ? PopupMaxRows : entries) + PopupPad;

    public static float PopupPlace(float rowDepth, float rowH, float popupH, float bodyH, float maxScroll, out float scroll,
        float backScroll = 0f)
    {
        scroll = 0f;
        if (rowDepth + rowH + popupH <= bodyH) return rowDepth + rowH;
        if (rowDepth - popupH >= 0f) return rowDepth - popupH;
        float need = rowDepth + rowH + popupH - bodyH;
        if (need <= maxScroll && rowH + popupH <= bodyH)
        {
            scroll = need;
            return rowDepth - need + rowH;
        }
        float back = popupH - rowDepth;
        if (back <= backScroll && popupH + rowH <= bodyH)
        {
            scroll = -back;
            return 0f;
        }
        float room = bodyH - (rowDepth + rowH) >= rowDepth ? rowDepth + rowH : rowDepth - popupH;
        return Math.Max(0f, Math.Min(room, bodyH - popupH));
    }

    public static int InboundRows(int inbound) => inbound <= 0 ? 0 : inbound > InboundMax ? InboundMax : inbound;
}

internal sealed class ConfirmGate
{
    public const float Window = 3f;
    private string armed;
    private float until = float.NegativeInfinity;

    public bool Press(string target, float now)
    {
        if (armed != null && armed == target && now <= until)
        {
            armed = null;
            until = float.NegativeInfinity;
            return true;
        }
        armed = target;
        until = now + Window;
        return false;
    }

    public bool IsArmed(string target, float now) => armed != null && armed == target && now <= until;
}

internal sealed class KeyHold
{
    public const int Field = 0, Map = 1;
    private int owners, releaseAt = -1;

    public void Set(int owner, bool on, int frame, bool now = false)
    {
        int bit = 1 << owner;
        if (on) { owners |= bit; releaseAt = -1; return; }
        if ((owners & bit) == 0) return;
        owners &= ~bit;
        if (owners == 0) releaseAt = now ? frame : frame + 1;
    }

    public void Clear() { owners = 0; releaseAt = -1; }
    public bool Held(int frame) => owners != 0 || (releaseAt >= 0 && frame < releaseAt);
}

internal struct MapBox
{
    private float minX, maxX, minZ, maxZ;
    public bool Any { get; private set; }

    public void Add(float x, float z)
    {
        if (float.IsNaN(x) || float.IsNaN(z)) return;
        if (!Any) { minX = maxX = x; minZ = maxZ = z; Any = true; return; }
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (z < minZ) minZ = z;
        if (z > maxZ) maxZ = z;
    }

    public float CenterX => (minX + maxX) * 0.5f;
    public float CenterZ => (minZ + maxZ) * 0.5f;
    public float Span => Math.Max(maxX - minX, maxZ - minZ);
}

internal static class MapFit
{
    public const float Margin = 0.15f, MinSpan = 8000f, MinZoom = 1f, MaxZoom = 40f;

    public static float Zoom(float spanM, float visiblePx, float pxPerMetreAtZoom1)
    {
        if (float.IsNaN(spanM) || visiblePx <= 0f || pxPerMetreAtZoom1 <= 0f || float.IsNaN(pxPerMetreAtZoom1)) return MinZoom;
        float span = Math.Max(spanM, MinSpan) * (1f + Margin);
        float z = visiblePx / (span * pxPerMetreAtZoom1);
        return z < MinZoom ? MinZoom : z > MaxZoom ? MaxZoom : z;
    }

    public static (float X, float Y) Offset(float x, float z, float displayFactor, float stationaryX, float stationaryY) =>
        (x * displayFactor - stationaryX, z * displayFactor - stationaryY);
}

internal enum MapMode : byte { Off, Move, Route, Orbit, Hold, Attack, Cargo, Land, Cap, Sweep }
internal enum MapPointer : byte { Empty, Enemy, Other }
internal enum MapClick : byte { None, Move, AddPoint, Orbit, Hold, Attack, AddTarget, Cargo, NeedEnemy, Land, Cap, Sweep }

internal static class MapOrders
{
    public static string Label(MapMode m) => m == MapMode.Off ? "OFF" : m.ToString().ToUpperInvariant();
    public static bool Consumes(bool armed, bool selection, bool otherOwner) => !otherOwner && (armed || selection);
    public static bool IsArea(MapMode mode) => mode == MapMode.Cap || mode == MapMode.Sweep;

    public static float DragRadius(float pressX, float pressZ, float releaseX, float releaseZ)
    {
        float dx = releaseX - pressX, dz = releaseZ - pressZ;
        return AreaGuard.Clamp((float)Math.Sqrt(dx * dx + dz * dz));
    }

    public static MapClick Resolve(MapMode mode, bool selection, MapPointer pointer, bool shift)
    {
        switch (mode)
        {
            case MapMode.Off: return selection ? MapClick.Move : MapClick.None;
            case MapMode.Move: return MapClick.Move;
            case MapMode.Route: return MapClick.AddPoint;
            case MapMode.Orbit: return MapClick.Orbit;
            case MapMode.Hold: return MapClick.Hold;
            case MapMode.Cargo: return MapClick.Cargo;
            case MapMode.Land: return MapClick.Land;
            case MapMode.Cap: return MapClick.Cap;
            case MapMode.Sweep: return MapClick.Sweep;
            case MapMode.Attack: return pointer != MapPointer.Enemy ? MapClick.NeedEnemy : shift ? MapClick.AddTarget : MapClick.Attack;
            default: return MapClick.None;
        }
    }

    public static string Prompt(MapMode mode, string scope)
    {
        switch (mode)
        {
            case MapMode.Off: return null;
            case MapMode.Attack: return "ATTACK · " + scope + " · RIGHT-CLICK AN ENEMY (SHIFT ADDS)";
            case MapMode.Route: return "ROUTE · " + scope + " · RIGHT-CLICK TO ADD POINTS, THEN SEND";
            default: return Label(mode) + " · " + scope + " · RIGHT-CLICK THE MAP";
        }
    }
}

internal enum GridOrder : byte
{
    Attack, Splash, Engage, Sweep, Scout, Move, Orbit, Cap, Hold, Break, FormUp, Ecm, Detach, Rtb, Refit, Land, Cargo, TakeOff, Rescue, Maneuver,
    MyTarget, ClearSix, Patrol, Escort, Call, Bogey, Dismiss,
}

internal enum GridInput : byte { Now, Point, Target, Area }

internal readonly struct GridCell
{
    public readonly GridOrder Order;
    public readonly string Id, Label, Tip, Pending;
    public readonly GridInput Input;
    public readonly MapMode Map;
    public readonly int Number;

    public GridCell(GridOrder order, string key, string label, GridInput input, MapMode map, string tip, string pending = null,
        string prefix = "tac.orders.", int number = 0)
    {
        Order = order; Number = number; Id = prefix + key; Label = label;
        Input = input; Map = map; Tip = tip; Pending = pending;
    }

    public bool Built => Pending == null;
}

internal static class OrderGrid
{
    public const int Rows = 6, Columns = 4;
    public static readonly string[] RowLabels = { "OFFENSE", "DEFENSE", "MOVE", "AREA", "SUPPORT", "WING" };
    private static readonly string[] rowRails = { "danger", "warn", "info", "info", "live", "inert" };
    public const string ReactLabel = "REACT", ReactRail = "armed";

    public static string RowRail(int row) => row >= 0 && row < rowRails.Length ? rowRails[row] : "info";

    public static readonly GridCell[] React =
    {
        new GridCell(GridOrder.Maneuver, "brkl", "BRK L", GridInput.Now, MapMode.Off, "Hard turn 90° left, then back to the slot.", null, "tac.react.", 0),
        new GridCell(GridOrder.Maneuver, "brkr", "BRK R", GridInput.Now, MapMode.Off, "Hard turn 90° right, then back to the slot.", null, "tac.react.", 1),
        new GridCell(GridOrder.Maneuver, "pullup", "PULL UP", GridInput.Now, MapMode.Off, "Climb 500 m straight on, then back to the slot.", null, "tac.react.", 2),
        new GridCell(GridOrder.Maneuver, "split", "SPLIT", GridInput.Now, MapMode.Off, "Turn 60° apart: a pair splits, one aircraft turns away from the lead.", null, "tac.react.", 3),
        new GridCell(GridOrder.Maneuver, "beam", "BEAM", GridInput.Now, MapMode.Off, "Turn across the nearest air threat's line of sight (from the wing's tracks), then back to the slot.", null, "tac.react.", 4),
    };

    private static readonly GridCell Attack = new GridCell(GridOrder.Attack, "attack", "ATTACK", GridInput.Target, MapMode.Attack, "Right-click an enemy on the map to attack it; shift-click adds targets.");
    private static readonly GridCell Splash = new GridCell(GridOrder.Splash, "splash", "SPLASH", GridInput.Now, MapMode.Off, "One missile at the nearest enemy aircraft.");
    private static readonly GridCell Engage = new GridCell(GridOrder.Engage, "engage", "ENGAGE", GridInput.Now, MapMode.Off, "Fight the enemies in reach, then come back.");
    private static readonly GridCell Sweep = new GridCell(GridOrder.Sweep, "sweep", "SWEEP", GridInput.Area, MapMode.Sweep, "Right-click the map: loop round a 12 km area there and fight hostile aircraft found in it; right-drag sets the radius.");
    private static readonly GridCell Move = new GridCell(GridOrder.Move, "move", "MOVE", GridInput.Point, MapMode.Move, "Right-click the map to fly there and orbit.");
    private static readonly GridCell Orbit = new GridCell(GridOrder.Orbit, "orbit", "ORBIT", GridInput.Point, MapMode.Orbit, "Right-click the map to orbit there, or use ORBIT HERE.");
    private static readonly GridCell Cap = new GridCell(GridOrder.Cap, "cap", "CAP", GridInput.Area, MapMode.Cap, "Right-click the map: orbit there and intercept hostile aircraft within 15 km; right-drag sets the radius.");
    private static readonly GridCell Hold = new GridCell(GridOrder.Hold, "hold", "HOLD", GridInput.Point, MapMode.Hold, "Right-click the map to hold station there.");
    private static readonly GridCell Break = new GridCell(GridOrder.Break, "break", "BREAK", GridInput.Now, MapMode.Off, "Break off the attack and come back.");
    private static readonly GridCell FormUp = new GridCell(GridOrder.FormUp, "formup", "FORM UP", GridInput.Now, MapMode.Off, "Drop the task and reform on the flight.");
    private static readonly GridCell Ecm = new GridCell(GridOrder.Ecm, "ecm", "ECM", GridInput.Now, MapMode.Off, "Turn jammer pods on now.");
    private static readonly GridCell Detach = new GridCell(GridOrder.Detach, "detach", "DETACH", GridInput.Now, MapMode.Off, "Split the selected wingmen into a new element, or rejoin.");
    private static readonly GridCell Rtb = new GridCell(GridOrder.Rtb, "rtb", "RTB", GridInput.Now, MapMode.Off, "Return to base and land.");
    private static readonly GridCell Refit = new GridCell(GridOrder.Refit, "refit", "REFIT", GridInput.Now, MapMode.Off, "Land, rearm and refuel, then rejoin.");
    private static readonly GridCell Land = new GridCell(GridOrder.Land, "land", "LAND", GridInput.Point, MapMode.Land, "Right-click the map to land a helicopter there.");
    private static readonly GridCell Cargo = new GridCell(GridOrder.Cargo, "cargo", "CARGO", GridInput.Point, MapMode.Cargo, "Right-click the map to land a helicopter there and unload its cargo.");
    private static readonly GridCell TakeOff = new GridCell(GridOrder.TakeOff, "takeoff", "TAKE OFF", GridInput.Now, MapMode.Off, "Lift off from a settle and rejoin.");
    private static readonly GridCell Rescue = new GridCell(GridOrder.Rescue, "rescue", "RESCUE", GridInput.Now, MapMode.Off, "Send a helicopter to pick up a downed pilot.");
    private static readonly GridCell MyTarget = new GridCell(GridOrder.MyTarget, "mytarget", "MY TARGET", GridInput.Now, MapMode.Off, "Attack the targets you have locked (your own target list), split across the scope.");
    private static readonly GridCell ClearSix = new GridCell(GridOrder.ClearSix, "clearsix", "CLEAR 6", GridInput.Now, MapMode.Off, "A wingman engages the air threat on your six.");
    private static readonly GridCell Patrol = new GridCell(GridOrder.Patrol, "patrol", "PATROL", GridInput.Now, MapMode.Off, "Patrol back and forth 10 km either side of you, along your heading.");
    private static readonly GridCell Escort = new GridCell(GridOrder.Escort, "escort", "ESCORT", GridInput.Now, MapMode.Off, "The wing escorts you: close cover, engaging what threatens you.");
    private static readonly GridCell Call = new GridCell(GridOrder.Call, "call", "CALL", GridInput.Now, MapMode.Off, "Call one more wingman (your type, or Wing/CallAirframe); SUPPLY picks pilot, airframe and base.");
    private static readonly GridCell Bogey = new GridCell(GridOrder.Bogey, "bogey", "BOGEY", GridInput.Now, MapMode.Off, "Bogey dope: the wing calls the nearest air threat's bearing, range and altitude.");
    private static readonly GridCell Dismiss = new GridCell(GridOrder.Dismiss, "dismiss", "DISMISS", GridInput.Now, MapMode.Off, "Release every wingman to the game's AI (press twice).");
    private static readonly GridCell Scout = new GridCell(GridOrder.Scout, "scout", "SCOUT", GridInput.Now, MapMode.Off, "A low route 20 km ahead, reporting contacts.");

    private static readonly GridCell[] Jets =
    {
        Attack, MyTarget, Splash, Engage, Break, ClearSix, Ecm, FormUp, Move, Orbit, Hold, Patrol,
        Cap, Sweep, Scout, Escort, Rtb, Refit, Land, Cargo, Detach, Call, Bogey, Dismiss,
    };

    private static readonly GridCell[] Helos =
    {
        Attack, MyTarget, Splash, Engage, Break, ClearSix, Ecm, FormUp, Move, Orbit, Hold, Patrol,
        Cap, Sweep, Scout, Escort, TakeOff, Rescue, Land, Cargo, Detach, Call, Bogey, Dismiss,
    };

    public static GridCell At(int row, int column, bool helos) => (helos ? Helos : Jets)[row * Columns + column];

    public static string Why(in GridCell cell, bool canOrder, int members, bool scoped, bool helos = true)
    {
        if (!cell.Built) return cell.Pending;
        if (!canOrder) return "Orders are host only for now";
        if (members == 0 && cell.Order != GridOrder.Call) return "No wingmen: call or recruit some first";
        if (cell.Order == GridOrder.Detach && !scoped) return "Select the wingmen to detach";
        if ((cell.Order == GridOrder.Land || cell.Order == GridOrder.Cargo) && !helos) return "No helicopters in scope";
        return null;
    }

    public static bool HasHere(GridOrder order) => order == GridOrder.Orbit || order == GridOrder.Hold;
}

internal static class Pages
{
    public static int Count(int items, int perPage) => items <= 0 || perPage <= 0 ? 1 : (items + perPage - 1) / perPage;

    public static int Clamp(int page, int items, int perPage)
    {
        int last = Count(items, perPage) - 1;
        return page < 0 ? 0 : page > last ? last : page;
    }

    public static int First(int page, int perPage) => page * perPage;
    public static int Of(int index, int perPage) => index <= 0 || perPage <= 0 ? 0 : index / perPage;
    public static int Turn(int page, int dir, int items, int perPage) => Clamp(page + dir, items, perPage);

    public static string Label(int page, int pages) =>
        (page + 1).ToString(CultureInfo.InvariantCulture) + " / " + pages.ToString(CultureInfo.InvariantCulture);
}

internal struct PerkCard
{
    public string Title, Line, Tip;
    public bool Owned, Locked;
}

internal static class PerkCards
{
    public const int LineChars = 64, Slots = 4;

    public static string Short(PilotPerk p)
    {
        string d = PilotPerks.Description(p);
        int end = d.IndexOf(". ", StringComparison.Ordinal);
        if (end < 0 && d.EndsWith('.')) end = d.Length - 1;
        string first = end > 0 ? d.Substring(0, end) : d;
        return WmcText.Cut(first, LineChars);
    }

    public static string Badge(string line, int max)
    {
        if (string.IsNullOrEmpty(line) || line.Length <= max) return line ?? "";
        int stop = line.LastIndexOfAny(new[] { ';', ',', '.' }, max - 1);
        return stop > max / 3 ? line.Substring(0, stop).TrimEnd() : WmcText.Cut(line, max);
    }

    public static PerkCard For(int slot, IReadOnlyList<PilotPerk> owned)
    {
        int count = owned != null ? owned.Count : 0;
        if (count > Slots && slot == Slots - 1)
        {
            var names = new StringBuilder();
            for (int i = Slots - 1; i < count; i++) names.Append(i > Slots - 1 ? ", " : "").Append(PilotPerks.Name(owned[i]));
            return new PerkCard
            {
                Title = "+" + WmcText.N(count - (Slots - 1)) + " MORE", Line = WmcText.Cut(names.ToString(), LineChars), Tip = names.ToString(), Owned = true,
            };
        }
        if (slot < count)
        {
            PilotPerk p = owned[slot];
            return new PerkCard
            {
                Title = PilotPerks.Name(p).ToUpperInvariant(), Line = Short(p), Tip = PilotPerks.Description(p), Owned = true,
            };
        }
        bool talented = owned != null && Contains(owned, PilotPerk.Talented);
        int at = Math.Max(0, slot + 1 - (talented ? 3 : 0));
        if (at > (int)WingRank.Legend) at = (int)WingRank.Legend;
        var earn = (WingRank)at;
        return new PerkCard
        {
            Title = "SLOT " + WmcText.N(slot + 1) + " · " + PilotPerks.RankName(earn),
            Line = "EARNED AT " + PilotPerks.XpForRank(earn).ToString("N0", CultureInfo.InvariantCulture) + " XP",
            Tip = "A perk comes with each rank; this slot opens at " + PilotPerks.RankName(earn) + ".",
            Locked = true,
        };
    }

    public static string Head(int owned, WingRank rank, bool kia, bool off)
    {
        if (off) return "OFF IN SETTINGS";
        if (kia) return "RECORD CLOSED";
        string head = WmcText.N(owned) + " OF " + WmcText.N(Math.Max(Slots, owned));
        return rank >= WingRank.Legend ? head
            : head + " · NEXT AT " + PilotPerks.XpForRank(rank + 1).ToString("N0", CultureInfo.InvariantCulture) + " XP";
    }

    private static bool Contains(IReadOnlyList<PilotPerk> owned, PilotPerk p)
    {
        for (int i = 0; i < owned.Count; i++) if (owned[i] == p) return true;
        return false;
    }
}

internal enum PilotStatus : byte { Free, Inbound, Flying, Downed, Rescue, Missing, LocalSar, Captured, Kia }

internal static class PilotPick
{
    public const int CallsignChars = 14, LineChars = 34;

    public static int Index(int selected, int free) => free <= 0 ? -1 : selected < 0 || selected >= free ? 0 : selected;
    public static int Step(int i, int n, int dir) => n <= 0 ? -1 : ((i + dir) % n + n) % n;

    public static string NameLine(string callsign, string name)
    {
        if (string.IsNullOrEmpty(callsign)) return "NEW PILOT";
        string c = WmcText.Cut(callsign, CallsignChars);
        if (string.IsNullOrEmpty(name)) return c;
        string n = WmcText.Cut(name, LineChars - c.Length - 3);
        return n.Length == 0 ? c : c + " · " + n;
    }

    public static string RankLine(string rank, int xp) =>
        WmcText.Cut(string.IsNullOrEmpty(rank) ? "ROOKIE" : rank.ToUpperInvariant(), 20) + " · XP " + WmcText.N(xp);

    public static string Status(bool hasPilot) => hasPilot ? "READY" : "DRAFTED AT LAUNCH";
}

internal static class PilotXp
{
    public static float Fill(int xp)
    {
        if (xp <= 0) return 0f;
        WingRank rank = PilotPerks.RankFor(xp);
        if (rank == WingRank.Legend) return 1f;
        int lo = PilotPerks.XpForRank(rank), hi = PilotPerks.XpForRank(rank + 1);
        float within = hi > lo ? (float)(xp - lo) / (hi - lo) : 0f;
        return ((int)rank + within) / 5f;
    }

    public static float Tick(int rank) => rank / 5f;

    public static string RankLine(int xp)
    {
        WingRank rank = PilotPerks.RankFor(xp);
        string head = PilotPerks.RankName(rank) + " · XP " + (xp < 0 ? 0 : xp).ToString("N0", CultureInfo.InvariantCulture);
        if (rank == WingRank.Legend) return head + " · TOP RANK";
        return head + " / " + PilotPerks.XpForRank(rank + 1).ToString("N0", CultureInfo.InvariantCulture) + " · NEXT " + PilotPerks.RankName(rank + 1);
    }
}

internal enum RouteLoop : byte { Once, Loop, PingPong }

internal sealed class RouteDraft
{
    public const int MaxPoints = WingPlanner.MaxPoints;
    public const float OrbitSeconds = 120f;
    public static readonly float[] Altitudes = { float.NaN, 150f, 300f, 600f, 1000f, 1500f, 2000f, 3000f, 4500f, 6000f, 8000f, 10000f };
    public static readonly float[] Speeds = { float.NaN, 60f, 80f, 100f, 125f, 150f, 175f, 200f, 250f, 300f };

    private readonly List<Waypoint> points = new List<Waypoint>(MaxPoints);

    public int Count => points.Count;
    public Waypoint this[int i] => points[i];
    public int Selected { get; private set; } = -1;
    public RouteLoop Loop { get; private set; }
    public float Altitude { get; private set; } = float.NaN;
    public float Speed { get; private set; } = float.NaN;

    public bool Add(float x, float z)
    {
        if (points.Count >= MaxPoints) return false;
        Waypoint p = Waypoint.At(x, z);
        p.Altitude = Altitude;
        p.Speed = Speed;
        points.Add(p);
        Selected = points.Count - 1;
        return true;
    }

    public void Undo() { if (points.Count == 0) return; points.RemoveAt(points.Count - 1); Selected = points.Count - 1; }
    public void Clear() { points.Clear(); Selected = -1; Loop = RouteLoop.Once; }
    public void Select(int i) => Selected = i == Selected || i < 0 || i >= points.Count ? -1 : i;
    public void RemoveSelected() { if (Selected < 0) return; points.RemoveAt(Selected); Selected = -1; }

    public void StepAltitude(int dir)
    {
        if (Selected < 0) { Altitude = Step(Altitudes, Altitude, dir); return; }
        Waypoint p = points[Selected]; p.Altitude = Step(Altitudes, p.Altitude, dir); points[Selected] = p;
    }

    public void StepSpeed(int dir)
    {
        if (Selected < 0) { Speed = Step(Speeds, Speed, dir); return; }
        Waypoint p = points[Selected]; p.Speed = Step(Speeds, p.Speed, dir); points[Selected] = p;
    }

    public void CycleAction()
    {
        if (Selected < 0) return;
        Waypoint p = points[Selected];
        p.Action = p.Action == ArrivalAction.Cargo ? ArrivalAction.None : p.Action + 1;
        p.Seconds = p.Action == ArrivalAction.Orbit ? OrbitSeconds : 0f;
        points[Selected] = p;
    }

    public void CycleLoop() => Loop = Loop == RouteLoop.PingPong ? RouteLoop.Once : Loop + 1;

    public bool TryTask(out WingTask task, out string reason)
    {
        task = null; reason = null;
        if (points.Count == 0) { reason = "Add points on the map first"; return false; }
        if (Loop != RouteLoop.Once && points.Count < 2) { reason = "A patrol needs two points"; return false; }
        Waypoint[] p = points.ToArray();
        task = Loop != RouteLoop.Once ? WingTask.Patrol(Loop == RouteLoop.Loop, p) : p.Length == 1 ? WingTask.Move(p[0]) : WingTask.Route(p);
        return true;
    }

    public static float Step(float[] ladder, float value, int dir)
    {
        if (float.IsNaN(value)) return dir > 0 ? ladder[1] : ladder[0];
        if (dir > 0)
        {
            for (int i = 1; i < ladder.Length; i++) if (ladder[i] > value) return ladder[i];
            return ladder[ladder.Length - 1];
        }
        for (int i = ladder.Length - 1; i >= 1; i--) if (ladder[i] < value) return ladder[i];
        return ladder[0];
    }

    public static string AltitudeText(float m) => float.IsNaN(m) ? "AUTO" : m.ToString("0", CultureInfo.InvariantCulture) + " m";
    public static string SpeedText(float mps) => float.IsNaN(mps) ? "AUTO" : (mps * 3.6f).ToString("0", CultureInfo.InvariantCulture) + " km/h";

    public static string ActionText(in Waypoint p)
    {
        switch (p.Action)
        {
            case ArrivalAction.Orbit: return "ORBIT " + ((int)(p.Seconds / 60f)).ToString(CultureInfo.InvariantCulture) + " MIN";
            case ArrivalAction.Land: return "LAND";
            case ArrivalAction.Cargo: return "CARGO";
            default: return "—";
        }
    }

    public static string LoopText(RouteLoop l) => l == RouteLoop.PingPong ? "PING-PONG" : l == RouteLoop.Loop ? "LOOP" : "ONCE";
}

internal struct RouteLeg
{
    public float FromX, FromZ, ToX, ToZ;
    public int Number;
    public float Km, Eta;
    public ArrivalAction Action;
    public bool Closing;
    public string Text;
    public bool Wide;
}

internal struct RouteRing
{
    public float X, Z, Radius;
}

internal static class RouteView
{
    public static void Task(WingTask task, int leg, Vec3 lead, float speed, List<RouteLeg> legs, List<RouteRing> rings)
    {
        if (task == null || task.Points == null || task.Points.Length == 0) return;
        Waypoint[] p = task.Points;
        if (task.GuardRadius > 0f) rings.Add(new RouteRing { X = task.Center.X, Z = task.Center.Z, Radius = task.GuardRadius });
        switch (task.Kind)
        {
            case TaskKind.Move:
            case TaskKind.Route:
            {
                float km = 0f, x = lead.X, z = lead.Z;
                for (int i = Math.Max(0, leg); i < p.Length; i++)
                {
                    km += Scalar.Distance2D(x, z, p[i].X, p[i].Z) / 1000f;
                    legs.Add(new RouteLeg { FromX = x, FromZ = z, ToX = p[i].X, ToZ = p[i].Z, Number = i + 1, Km = km, Eta = Eta(km, speed), Action = p[i].Action });
                    if (p[i].Action == ArrivalAction.Orbit) rings.Add(new RouteRing { X = p[i].X, Z = p[i].Z, Radius = TaskLead.OrbitRadius(speed) });
                    x = p[i].X; z = p[i].Z;
                }
                return;
            }
            case TaskKind.Patrol:
            {
                float km = 0f, x = lead.X, z = lead.Z;
                int n = p.Length, at = Math.Max(0, leg);
                for (int k = 0; k < n; k++)
                {
                    int i = (at + k) % n;
                    km += Scalar.Distance2D(x, z, p[i].X, p[i].Z) / 1000f;
                    legs.Add(new RouteLeg { FromX = x, FromZ = z, ToX = p[i].X, ToZ = p[i].Z, Number = i + 1, Km = km, Eta = Eta(km, speed) });
                    x = p[i].X; z = p[i].Z;
                }
                if (task.Loop && n > 1)
                    legs.Add(new RouteLeg { FromX = p[n - 1].X, FromZ = p[n - 1].Z, ToX = p[0].X, ToZ = p[0].Z, Km = float.NaN, Eta = float.NaN, Closing = true });
                return;
            }
            default:
            {
                float km = Scalar.Distance2D(lead.X, lead.Z, p[0].X, p[0].Z) / 1000f;
                legs.Add(new RouteLeg { FromX = lead.X, FromZ = lead.Z, ToX = p[0].X, ToZ = p[0].Z, Number = 1, Km = km, Eta = Eta(km, speed), Closing = true });
                if (task.Kind == TaskKind.Orbit) rings.Add(new RouteRing { X = p[0].X, Z = p[0].Z, Radius = TaskLead.OrbitRadius(speed) });
                return;
            }
        }
    }

    public static void Draft(RouteDraft d, Vec3 from, float speed, List<RouteLeg> legs)
    {
        float km = 0f, x = from.X, z = from.Z;
        for (int i = 0; i < d.Count; i++)
        {
            Waypoint p = d[i];
            km += Scalar.Distance2D(x, z, p.X, p.Z) / 1000f;
            legs.Add(new RouteLeg { FromX = x, FromZ = z, ToX = p.X, ToZ = p.Z, Number = i + 1, Km = km, Eta = Eta(km, speed), Action = p.Action });
            x = p.X; z = p.Z;
        }
        if (d.Loop == RouteLoop.Loop && d.Count > 2)
            legs.Add(new RouteLeg { FromX = x, FromZ = z, ToX = d[0].X, ToZ = d[0].Z, Km = float.NaN, Eta = float.NaN, Closing = true });
    }

    public static string Label(in RouteLeg l)
    {
        if (l.Number <= 0) return "";
        string s = l.Number.ToString(CultureInfo.InvariantCulture) + " · " + WmcText.Km(l.Km * 1000f);
        return float.IsNaN(l.Eta) ? s : s + " · " + WmcText.Clock(l.Eta);
    }

    private static float Eta(float km, float speed) => speed > 1f ? km * 1000f / speed : float.NaN;
}

internal static class TaskCard
{
    public static string Short(WingTask task, int leg, Vec3 lead, float leadSpeed)
    {
        if (task == null || task.Kind == TaskKind.Form) return "FORM";
        string kind = AreaGuard.Word(task) ?? task.Kind.ToString().ToUpperInvariant();
        int n = task.Points?.Length ?? 0;
        if (n == 0) return kind;
        bool path = task.Kind == TaskKind.Move || task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol;
        int i = path ? Math.Max(0, Math.Min(n - 1, leg)) : 0;
        Waypoint p = task.Points[i];
        float d = (new Vec3(p.X, 0f, p.Z) - lead.Horizontal).Length;
        string eta = "ETA " + (leadSpeed > 1f ? WmcText.Clock(d / leadSpeed) : WmcText.Unknown);
        if (path) return n > 1 ? kind + " · LEG " + (i + 1) + "/" + n + " · " + eta : kind + " · " + eta;
        return d <= WingPlanner.ArriveRadius ? kind + " · ON STATION" : kind + " · " + eta;
    }
}

internal enum ThreatKind : byte { Air, AirDefence }

internal struct ThreatRow
{
    public uint Id;
    public ThreatKind Kind;
    public string Code;
    public float RangeM, BearingDeg;
    public bool Hot;
}

internal static class WingThreatList
{
    public const int Max = 12;
    public const float RadiusMetres = 60000f, HotDeg = 60f;

    public static void Insert(ThreatRow[] into, ref int n, in ThreatRow r)
    {
        int cap = into.Length < Max ? into.Length : Max;
        int at = n;
        while (at > 0 && (into[at - 1].RangeM > r.RangeM || (into[at - 1].RangeM == r.RangeM && into[at - 1].Id > r.Id))) at--;
        if (at >= cap) return;
        int last = n < cap ? n : cap - 1;
        for (int j = last; j > at; j--) into[j] = into[j - 1];
        into[at] = r;
        if (n < cap) n++;
    }

    public static float Bearing(float dx, float dz) => Vec3.HeadingDeg(new Vec3(dx, 0f, dz));

    public static bool Hot(float headingDeg, float bearingToUsDeg)
    {
        float d = Math.Abs(((headingDeg - bearingToUsDeg) % 360f + 540f) % 360f - 180f);
        return d <= HotDeg;
    }

    public static string Text(in ThreatRow r)
    {
        string code = string.IsNullOrEmpty(r.Code) ? WmcText.Unknown : r.Code;
        int km = (int)Math.Round(r.RangeM / 1000f);
        int brg = (int)Math.Round(r.BearingDeg) % 360;
        string s = code + " · " + km.ToString(CultureInfo.InvariantCulture) + " KM · " + brg.ToString("000", CultureInfo.InvariantCulture);
        return r.Kind == ThreatKind.Air ? s + (r.Hot ? " · HOT" : " · COLD") : s;
    }
}

internal static class WingRows
{
    public static string Number(int slot) => "#" + (slot + 2).ToString(CultureInfo.InvariantCulture);

    public static string State(in SnapshotMember m)
    {
        switch ((MemberDuty)m.Duty)
        {
            case MemberDuty.Engaged: return "FIGHT";
            case MemberDuty.Recovering: return "RTB";
            case MemberDuty.Defending: return "DEFEND";
            case MemberDuty.Grounded: return "GROUND";
            case MemberDuty.Settled: return "LANDED";
            default:
                return WingHudText.Phase((BehaviourId)m.Behaviour, (m.Flags & (byte)SnapshotFlags.FallingBehind) != 0);
        }
    }

    public static float Fraction(byte b) => b / 255f;

    public static int IndexOf(SnapshotMember[] rows, int count, uint id)
    {
        if (id == 0u) return -1;
        for (int i = 0; i < count; i++)
            if (rows[i].Id == id) return i;
        return -1;
    }
}

internal struct WingVitals
{
    public int Count;
    public float MinFuel, MinAmmo;
    public int BingoSlot, JokerSlot, WinchesterSlot, DefendingSlot;

    public static WingVitals Of(SnapshotMember[] rows, int count)
    {
        var v = new WingVitals
        {
            Count = count, MinFuel = float.NaN, MinAmmo = float.NaN,
            BingoSlot = -1, JokerSlot = -1, WinchesterSlot = -1, DefendingSlot = -1,
        };
        for (int i = 0; i < count; i++)
        {
            SnapshotMember m = rows[i];
            float fuel = WingRows.Fraction(m.Fuel), ammo = WingRows.Fraction(m.Ammo);
            if (float.IsNaN(v.MinFuel) || fuel < v.MinFuel) v.MinFuel = fuel;
            if (float.IsNaN(v.MinAmmo) || ammo < v.MinAmmo) v.MinAmmo = ammo;
            var flags = (SnapshotFlags)m.Flags;
            if ((flags & SnapshotFlags.Bingo) != 0 && v.BingoSlot < 0) v.BingoSlot = m.Slot;
            if ((flags & SnapshotFlags.Joker) != 0 && v.JokerSlot < 0) v.JokerSlot = m.Slot;
            if ((flags & SnapshotFlags.Winchester) != 0 && v.WinchesterSlot < 0) v.WinchesterSlot = m.Slot;
            if ((MemberDuty)m.Duty == MemberDuty.Defending && v.DefendingSlot < 0) v.DefendingSlot = m.Slot;
        }
        return v;
    }
}

internal static class WmcHeader
{
    public const string None = "—";

    public static string Title(int count, int max, int airborne, int inbound, bool client, bool stale, out string state)
    {
        string wing = "WING " + WmcText.N(count) + (client ? "" : "/" + WmcText.N(max));
        if (client)
        {
            state = stale ? "danger" : "info";
            return stale ? "LINK LOST · " + wing : "CLIENT · HOST'S " + wing;
        }
        if (count <= 0 && inbound <= 0)
        {
            state = "inert";
            return "NO WING";
        }
        state = "live";
        string up = count > 0 ? " · " + (airborne > 0 ? WmcText.N(airborne) : "NONE") + " AIRBORNE" : "";
        string down = inbound > 0 ? " · " + WmcText.N(inbound) + " INBOUND" : "";
        if ((wing + up + down).Length > 24) down = "";
        if ((wing + up).Length > 24) up = "";
        return wing + up + down;
    }

    public static string Fuel(in WingVitals v, out string state)
    {
        if (v.Count <= 0 || float.IsNaN(v.MinFuel)) { state = "inert"; return "FUEL " + None; }
        if (v.BingoSlot >= 0) { state = "danger"; return "BINGO " + WingRows.Number(v.BingoSlot); }
        if (v.JokerSlot >= 0) { state = "warn"; return "JOKER " + WingRows.Number(v.JokerSlot); }
        state = "live";
        return "FUEL MIN " + WmcText.Percent(v.MinFuel);
    }

    public static string Ammo(in WingVitals v, out string state)
    {
        if (v.Count <= 0 || float.IsNaN(v.MinAmmo)) { state = "inert"; return "AMMO " + None; }
        if (v.WinchesterSlot >= 0) { state = "warn"; return "WINCHESTER " + WingRows.Number(v.WinchesterSlot); }
        state = "live";
        return "AMMO MIN " + WmcText.Percent(v.MinAmmo);
    }

    public static string Threat(in WingVitals v, int hostiles, out string state)
    {
        if (v.DefendingSlot >= 0) { state = "danger"; return "MISSILE " + WingRows.Number(v.DefendingSlot); }
        if (hostiles < 0) { state = "inert"; return "THREAT " + None; }
        if (hostiles == 0) { state = "live"; return "THREAT CLEAR"; }
        state = "warn";
        return "THREAT " + (hostiles > 99 ? "99+" : WmcText.N(hostiles)) + " AIR";
    }
}

internal sealed class WmcSelection
{
    private readonly List<uint> ids = new List<uint>();
    private int element = -1;

    public int Count => ids.Count;
    public bool Contains(uint id) => ids.Contains(id);
    public uint Single => ids.Count == 1 ? ids[0] : 0u;
    public uint Inspected { get; private set; }

    public void Toggle(uint id)
    {
        element = -1;
        Inspected = 0u;
        if (!ids.Remove(id)) ids.Add(id);
    }

    public void SelectOnly(uint id)
    {
        ids.Clear();
        ids.Add(id);
        element = -1;
        Inspected = 0u;
    }

    public void SelectElement(int e, IReadOnlyList<uint> members)
    {
        ids.Clear();
        foreach (uint id in members) ids.Add(id);
        element = e;
        Inspected = 0u;
    }

    public void Clear()
    {
        ids.Clear();
        element = -1;
        Inspected = 0u;
    }

    public void Prune(SnapshotMember[] rows, int count)
    {
        for (int i = ids.Count - 1; i >= 0; i--)
        {
            int k = WingRows.IndexOf(rows, count, ids[i]);
            if (k < 0) ids.RemoveAt(i);
            else if (element >= 0 && rows[k].Element != element) element = -1;
        }
        if (ids.Count == 0) element = -1;
        if (Inspected != 0u && WingRows.IndexOf(rows, count, Inspected) < 0) Inspected = 0u;
    }

    public WingScope Scope(int count)
    {
        if (ids.Count == 0 || ids.Count >= count) return WingScope.Wing;
        if (element >= 0) return WingScope.OfElement(element);
        return WingScope.OfMembers(ids.ToArray());
    }

    public string Label(SnapshotMember[] rows, int count)
    {
        WingScope s = Scope(count);
        if (s.Kind == ScopeKind.Wing) return "WING";
        if (s.Kind == ScopeKind.Element) return "ELEMENT " + ElementRoster.Letter(s.Element);
        var sb = new StringBuilder();
        foreach (uint id in ids)
        {
            int i = WingRows.IndexOf(rows, count, id);
            if (i < 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(WingRows.Number(rows[i].Slot));
        }
        return sb.ToString();
    }
}
