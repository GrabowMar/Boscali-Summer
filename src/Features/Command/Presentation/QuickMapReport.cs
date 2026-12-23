using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>One line of an info card: a name on the left, a value on the right.</summary>
internal struct QuickRow
{
    public string Name, Value;
    public AvState State;
}

/// <summary>A card's lines, refilled in place so that an open map makes no garbage for the list itself.</summary>
internal sealed class QuickRows
{
    public const int Max = 8;
    public readonly QuickRow[] Items = new QuickRow[Max];
    public int Count { get; private set; }

    public void Clear() => Count = 0;

    public bool Full => Count >= Max;

    public void Add(string name, string value = "", AvState state = AvState.Inert)
    {
        if (Count < Max) Items[Count++] = new QuickRow { Name = name ?? "", Value = value ?? "", State = state };
    }
}

/// <summary>
/// What the quick map says beside the map. The runtime fills it from the game, the screen draws it; a field that is
/// left empty is not drawn.
/// </summary>
internal sealed class QuickMapReport
{
    // Header
    public string Facts;
    public bool NorthUp;

    // Left: not flying, or the aircraft
    public string SpawnNote;
    public bool CanChoose;
    public string AircraftName;
    public float Fuel, Airframe;
    public string Condition;
    public readonly QuickRows Loadout = new QuickRows();
    public readonly QuickRows Nav = new QuickRows();

    // Left: you and your wing
    public string Rank, Funds, Score;
    public readonly QuickRows Wing = new QuickRows();

    // Right: the war, both sides
    public string Side, Enemy, WarNote;
    public readonly string[] WarLabels = new string[5];
    public readonly string[] WarOurs = new string[5];
    public readonly string[] WarTheirs = new string[5];
    public int WarCount;

    // Right: the selection, orders and news
    public string Target;
    public readonly QuickRows TargetFacts = new QuickRows();
    public bool CanClear;
    public readonly QuickRows Orders = new QuickRows();
    public readonly QuickRows Events = new QuickRows();

    public void Clear()
    {
        Facts = SpawnNote = AircraftName = Condition = Rank = Funds = Score = Side = Enemy = WarNote = Target = null;
        NorthUp = CanChoose = CanClear = false;
        Fuel = Airframe = 0f;
        WarCount = 0;
        Loadout.Clear();
        Nav.Clear();
        Wing.Clear();
        TargetFacts.Clear();
        Orders.Clear();
        Events.Clear();
    }

    public void War(string label, string ours, string theirs)
    {
        if (WarCount >= WarLabels.Length) return;
        WarLabels[WarCount] = label;
        WarOurs[WarCount] = ours;
        WarTheirs[WarCount] = theirs;
        WarCount++;
    }
}
