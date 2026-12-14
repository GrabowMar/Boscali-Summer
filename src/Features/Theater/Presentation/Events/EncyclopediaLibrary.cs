using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

internal static class EncyclopediaShelf
{
    public const int Aircraft = 0;
    public const int Ground = 1;
    public const int Naval = 2;
    public const int Structures = 3;
    public const int Ordnance = 4;
    public const int Events = 5;
    public const int World = 6;
    public const int Manual = 7;
    public const int Count = 8;
    public const int Units = 5;

    public static readonly string[] Names =
    {
        "AIRCRAFT", "GROUND", "NAVAL", "STRUCTURES", "ORDNANCE", "EVENTS", "WORLD", "MANUAL",
    };

    public static readonly string[] ShortNames =
    {
        "AIR", "GND", "NAV", "BLD", "ORD", "EVN", "WORLD", "GUIDE",
    };

    public static readonly AvIcon[] Icons =
    {
        AvIcon.Plane, AvIcon.Tank, AvIcon.Ship, AvIcon.BuildingBank,
        AvIcon.Rocket, AvIcon.Broadcast, AvIcon.World, AvIcon.Bookmark,
    };

    public static IEnumerable<UnitDefinition> Source(int shelf)
    {
        Encyclopedia book = Encyclopedia.i;
        if (book == null) return null;
        return shelf switch
        {
            Aircraft => book.aircraft,
            Ground => book.vehicles,
            Naval => book.ships,
            Structures => book.buildings,
            Ordnance => book.missiles,
            _ => null,
        };
    }

    public static bool Held(UnitDefinition def) =>
        def != null && def.unitPrefab != null && def.IsAllowed(false);
}

internal readonly struct EncyclopediaFigure
{
    public readonly string Label;
    public readonly string Text;
    public readonly string Unit;
    public readonly float Value;

    public EncyclopediaFigure(string label, float value, string text, string unit)
    {
        Label = label;
        bool known = value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        Value = known ? value : 0f;
        Text = known ? text : "—";
        Unit = known ? unit : string.Empty;
    }

    public bool Known => Value > 0f;
}

internal sealed class EncyclopediaUnitRecord
{
    public string Code = string.Empty;
    public string Name = string.Empty;
    public string Key = string.Empty;
    public string Reported = string.Empty;
    public string Notes = string.Empty;
    public string Detail = string.Empty;
    public string Brief = string.Empty;
    public float Length, Span, Height;
    public float CostValue, LeadValue;
    public float[] Weights = Array.Empty<float>();
    public int Role = -1;
    public int Order;
    public EncyclopediaFigure[] Figures = Array.Empty<EncyclopediaFigure>();
    public GameObject Prefab;
    public Sprite MapIcon;
}

internal enum EncyclopediaSort : byte
{
    Default = 0,
    LeadMetric = 1,
    Cost = 2,
}

/// <summary>
/// Shared live Encyclopedia catalog covering all 5 Nuclear Option unit shelves + Events + World + Manual.
/// Supports shelf-relative bar shares, rankings, live substring filtering, and sorting.
/// </summary>
internal sealed class EncyclopediaLibrary
{
    public const int ShelfLimit = 180;

    public static readonly string[] RoleNames = { "ANTI-SURFACE", "ANTI-AIR", "ANTI-MISSILE", "ANTI-RADAR" };
    public static readonly string[] RoleShort = { "A/S", "A/A", "A/M", "SEAD" };

    public static readonly EncyclopediaLibrary Shared = new EncyclopediaLibrary();

    private readonly List<EncyclopediaUnitRecord>[] cards = new List<EncyclopediaUnitRecord>[EncyclopediaShelf.Units];
    private readonly float[][] largest = new float[EncyclopediaShelf.Units][];
    private bool loaded;
    private int loadedCount;

    public EncyclopediaLibrary()
    {
        for (int i = 0; i < cards.Length; i++)
            cards[i] = new List<EncyclopediaUnitRecord>(64);
    }

    public void Clear()
    {
        for (int i = 0; i < cards.Length; i++) cards[i].Clear();
        loaded = false;
        loadedCount = 0;
    }

    public void EnsureLoaded()
    {
        Encyclopedia book = Encyclopedia.i;
        int probe = book != null && book.aircraft != null ? book.aircraft.Count : 0;
        if (loaded && probe == loadedCount && probe > 0) return;
        Load();
        loaded = probe > 0;
        loadedCount = probe;
    }

    public void Load()
    {
        for (int shelf = 0; shelf < cards.Length; shelf++)
        {
            List<EncyclopediaUnitRecord> into = cards[shelf];
            into.Clear();
            IEnumerable<UnitDefinition> source = EncyclopediaShelf.Source(shelf);
            if (source != null)
            {
                foreach (UnitDefinition def in source)
                {
                    if (!EncyclopediaShelf.Held(def) || into.Count >= ShelfLimit) continue;
                    try { into.Add(BuildCard(def, shelf)); }
                    catch (Exception e) { ModLog.WarnOnce("EncyclopediaLibrary.BuildCard", e); }
                }
            }

            bool byClass = shelf != EncyclopediaShelf.Aircraft;
            into.Sort((a, b) =>
            {
                int ord = a.Order.CompareTo(b.Order);
                if (ord == 0 && byClass) ord = string.Compare(a.Code, b.Code, StringComparison.OrdinalIgnoreCase);
                return ord != 0 ? ord : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            int figCount = into.Count > 0 ? into[0].Figures.Length : 0;
            largest[shelf] = new float[figCount];
            for (int c = 0; c < into.Count; c++)
            {
                EncyclopediaFigure[] figs = into[c].Figures;
                for (int f = 0; f < figCount && f < figs.Length; f++)
                    largest[shelf][f] = Mathf.Max(largest[shelf][f], figs[f].Value);
            }
        }
    }

    public int Count(int shelf) => shelf switch
    {
        >= 0 and < EncyclopediaShelf.Units => cards[shelf].Count,
        EncyclopediaShelf.Events => WarEventCatalog.All.Length,
        EncyclopediaShelf.World => EncyclopediaDocs.World.Length,
        EncyclopediaShelf.Manual => EncyclopediaDocs.Manual.Length,
        _ => 0,
    };

    public EncyclopediaUnitRecord Unit(int shelf, int index) =>
        shelf >= 0 && shelf < cards.Length && index >= 0 && index < cards[shelf].Count ? cards[shelf][index] : null;

    public float Share(int shelf, int figure, float value) =>
        shelf >= 0 && shelf < largest.Length && largest[shelf] != null && figure >= 0 && figure < largest[shelf].Length &&
        value > 0f && largest[shelf][figure] > 0f
            ? Mathf.Clamp01(value / largest[shelf][figure])
            : 0f;

    public string Rank(int shelf, int figure, float value)
    {
        if (shelf < 0 || shelf >= cards.Length || value <= 0f) return string.Empty;
        int ahead = 0, known = 0;
        List<EncyclopediaUnitRecord> list = cards[shelf];
        for (int i = 0; i < list.Count; i++)
        {
            if (figure >= list[i].Figures.Length) continue;
            float other = list[i].Figures[figure].Value;
            if (other > 0f) known++;
            if (other > value) ahead++;
        }
        return "#" + (ahead + 1).ToString(CultureInfo.InvariantCulture) + "/" + known.ToString(CultureInfo.InvariantCulture);
    }

    public static string RoleName(int role) => role >= 0 && role < RoleNames.Length ? RoleNames[role] : "SUPPORT";

    public void Filter(int shelf, string query, EncyclopediaSort sort, List<int> into)
    {
        EnsureLoaded();
        into.Clear();
        string q = (query ?? string.Empty).Trim();
        bool hasQuery = q.Length > 0;
        int total = Count(shelf);

        for (int i = 0; i < total; i++)
        {
            if (!hasQuery || Matches(shelf, i, q))
                into.Add(i);
        }

        if (shelf < EncyclopediaShelf.Units && sort != EncyclopediaSort.Default && into.Count > 1)
        {
            List<EncyclopediaUnitRecord> list = cards[shelf];
            into.Sort((ia, ib) =>
            {
                EncyclopediaUnitRecord a = list[ia], b = list[ib];
                int cmp = sort == EncyclopediaSort.Cost
                    ? b.CostValue.CompareTo(a.CostValue)
                    : b.LeadValue.CompareTo(a.LeadValue);
                return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }
    }

    private bool Matches(int shelf, int index, string q)
    {
        if (shelf < EncyclopediaShelf.Units)
        {
            EncyclopediaUnitRecord u = cards[shelf][index];
            return Contains(u.Name, q) || Contains(u.Code, q) || Contains(u.Reported, q) ||
                   Contains(u.Detail, q) || Contains(RoleName(u.Role), q) || Contains(u.Notes, q);
        }
        if (shelf == EncyclopediaShelf.Events)
        {
            WarEventDef ev = WarEventCatalog.All[index];
            return Contains(ev.Title, q) || Contains(ev.Id, q) || Contains(ev.Briefing, q) ||
                   Contains(WarEventCatalog.TierLabel(ev.Tier), q) || Contains(WarEventCatalog.CategoryLabel(ev.Category), q);
        }
        EncyclopediaDocEntry[] docs = shelf == EncyclopediaShelf.World ? EncyclopediaDocs.World : EncyclopediaDocs.Manual;
        EncyclopediaDocEntry d = docs[index];
        return Contains(d.Title, q) || Contains(d.Code, q) || Contains(d.Body, q);
    }

    private static bool Contains(string haystack, string needle) =>
        !string.IsNullOrEmpty(haystack) && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static EncyclopediaUnitRecord BuildCard(UnitDefinition d, int shelf)
    {
        var card = new EncyclopediaUnitRecord
        {
            Code = Clean(d.code),
            Name = Clean(d.unitName),
            Key = d.jsonKey ?? string.Empty,
            Reported = (d.bogeyName ?? string.Empty).Trim(),
            Notes = (d.description ?? string.Empty).Trim(),
            Length = d.length,
            Span = d.width,
            Height = d.height,
            Prefab = d.unitPrefab,
            MapIcon = d.mapIcon,
            Weights = new[] { d.roleIdentity.antiSurface, d.roleIdentity.antiAir, d.roleIdentity.antiMissile, d.roleIdentity.antiRadar },
        };
        for (int i = 0; i < card.Weights.Length; i++)
            if (card.Weights[i] > 0f && (card.Role < 0 || card.Weights[i] > card.Weights[card.Role]))
                card.Role = i;

        switch (shelf)
        {
            case EncyclopediaShelf.Aircraft:
            {
                AircraftInfo info = d is AircraftDefinition aircraft ? aircraft.aircraftInfo : null;
                card.Figures = new[]
                {
                    Kmh("MAX SPEED", info != null ? info.maxSpeed : 0f),
                    Kmh("STALL SPEED", info != null ? info.stallSpeed : 0f),
                    Plain("MANOEUVRE", info != null ? info.maneuverability : 0f, "G"),
                    Kg("EMPTY WT", d.mass),
                    Kg("MAX WEIGHT", info != null ? info.maxWeight : 0f),
                    Plain("RCS", d.radarSize, ""),
                    Km("VISUAL RNG", d.visibleRange),
                    Cost("UNIT COST", d.value),
                };
                break;
            }
            case EncyclopediaShelf.Ground:
            {
                card.Figures = new[]
                {
                    Kmh("TOP SPEED", SafeRead(() => d.unitPrefab.GetComponent<GroundVehicle>().GetTopSpeed())),
                    Kg("MASS", d.mass),
                    Plain("ARMOUR", d.armorTier, ""),
                    Plain("DAMAGE TOL", d.damageTolerance, ""),
                    Plain("MANPOWER", d.manpower, ""),
                    Plain("CAPTURE", d.captureStrength, ""),
                    Km("VISUAL RNG", d.visibleRange),
                    Cost("UNIT COST", d.value),
                };
                break;
            }
            case EncyclopediaShelf.Naval:
            {
                var ship = d as ShipDefinition;
                if (ship != null)
                {
                    card.Code = Enum.IsDefined(typeof(ShipType), ship.shipType)
                        ? ship.shipType.ToString().ToUpperInvariant()
                        : string.IsNullOrWhiteSpace(d.bogeyName) ? Clean(d.code) : d.bogeyName.ToUpperInvariant();
                    card.Order = (int)ship.shipType;
                }
                card.Figures = new[]
                {
                    Kmh("TOP SPEED", ship != null && ship.shipInfo != null ? ship.shipInfo.topSpeed : 0f),
                    Kg("DISPLACE.", d.mass),
                    Plain("ARMOUR", d.armorTier, ""),
                    Plain("DAMAGE TOL", d.damageTolerance, ""),
                    Plain("MANPOWER", d.manpower, ""),
                    Plain("CAPTURE", d.captureStrength, ""),
                    Km("VISUAL RNG", d.visibleRange),
                    Cost("UNIT COST", d.value),
                };
                break;
            }
            case EncyclopediaShelf.Structures:
            {
                card.Figures = new[]
                {
                    Plain("ARMOUR", d.armorTier, ""),
                    Plain("DAMAGE TOL", d.damageTolerance, ""),
                    Plain("MANPOWER", d.manpower, ""),
                    Plain("CAPTURE STR", d.captureStrength, ""),
                    Plain("CAPTURE DEF", d.captureDefense, ""),
                    Plain("CAPTURE CAP", d.captureCapacity, ""),
                    Km("VISUAL RNG", d.visibleRange),
                    Cost("UNIT COST", d.value),
                };
                break;
            }
            default:
            {
                Missile round = null;
                try { round = d.unitPrefab.GetComponentInChildren<Missile>(); }
                catch (Exception e) { ModLog.WarnOnce("EncyclopediaLibrary.Round", e); }
                WeaponInfo weapon = null;
                if (round != null)
                {
                    try { weapon = round.GetWeaponInfo(); }
                    catch (Exception e) { ModLog.WarnOnce("EncyclopediaLibrary.WeaponInfo", e); }
                    try
                    {
                        if (round.TryGetComponent<MissileSeeker>(out var seeker))
                            card.Detail = (seeker.GetSeekerType() ?? string.Empty).Trim().ToUpperInvariant();
                    }
                    catch (Exception e) { ModLog.WarnOnce("EncyclopediaLibrary.Seeker", e); }
                }
                bool powered = round != null && SafeRead(() => round.CalcDeltaV()) > 0f;
                card.Figures = new[]
                {
                    Kg("MASS", SafeRead(() => d is MissileDefinition missile ? missile.GetMass() : d.mass)),
                    Km("MAX RANGE", powered && weapon != null ? weapon.targetRequirements.maxRange : 0f),
                    Yield("YIELD", round != null ? SafeRead(() => round.GetYield()) : 0f),
                    Plain("BURN TIME", round != null ? SafeRead(() => round.GetTotalBurnTime()) : 0f, "S"),
                    Plain("RCS", d.radarSize, ""),
                    Cost("ROUND COST", weapon != null ? weapon.costPerRound : d.value),
                };
                break;
            }
        }

        int leadIdx = shelf == EncyclopediaShelf.Aircraft || shelf == EncyclopediaShelf.Structures || shelf == EncyclopediaShelf.Ordnance ? 0 : 1;
        EncyclopediaFigure lead = card.Figures[leadIdx];
        EncyclopediaFigure last = card.Figures[card.Figures.Length - 1];
        card.LeadValue = lead.Value;
        card.CostValue = last.Value;
        card.Brief = JoinBrief(lead, last);
        return card;
    }

    private static string JoinBrief(EncyclopediaFigure a, EncyclopediaFigure b)
    {
        string first = a.Known ? (a.Unit.Length > 0 ? a.Text + " " + a.Unit : a.Label + " " + a.Text) : string.Empty;
        string second = b.Known ? b.Text + (b.Unit.Length > 0 ? " " + b.Unit : "") : string.Empty;
        if (first.Length > 0 && second.Length > 0) return first + " · " + second;
        return first.Length > 0 ? first : second;
    }

    private static string Clean(string text)
    {
        string t = (text ?? string.Empty).Trim();
        return t.Length > 0 ? t : "—";
    }

    private static float SafeRead(Func<float> fn)
    {
        try
        {
            float v = fn();
            return float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
        }
        catch (Exception) { return 0f; }
    }

    private static string Num(double v)
    {
        if (v >= 100.0) return AvNum.Thousands(v);
        if (v < 0.001) return "<0.001";
        string text = AvNum.Fixed(v, v >= 10.0 ? 1 : v >= 0.1 ? 2 : 3);
        return text.IndexOf('.') < 0 ? text : text.TrimEnd('0').TrimEnd('.');
    }

    private static EncyclopediaFigure Plain(string label, float v, string unit) => new EncyclopediaFigure(label, v, Num(v), unit);
    private static EncyclopediaFigure Kmh(string label, float kmh) => new EncyclopediaFigure(label, kmh, AvNum.Thousands(kmh), "KM/H");

    private static EncyclopediaFigure Km(string label, float m) =>
        m >= 1000f
            ? new EncyclopediaFigure(label, m, Num(m / 1000.0), "KM")
            : new EncyclopediaFigure(label, m, AvNum.Fixed(m, 0), "M");

    private static EncyclopediaFigure Kg(string label, float kg) =>
        kg >= 10000f
            ? new EncyclopediaFigure(label, kg, Num(kg / 1000.0), "T")
            : new EncyclopediaFigure(label, kg, AvNum.Thousands(kg), "KG");

    private static EncyclopediaFigure Cost(string label, float millions) =>
        millions >= 1000f ? new EncyclopediaFigure(label, millions, "$" + AvNum.Fixed(millions / 1000.0, 2), "B")
        : millions >= 1f ? new EncyclopediaFigure(label, millions, "$" + Num(millions), "M")
        : new EncyclopediaFigure(label, millions, "$" + Num(millions * 1000.0), "K");

    private static EncyclopediaFigure Yield(string label, float kg) =>
        kg >= 1e6f ? new EncyclopediaFigure(label, kg, Num(kg / 1e6), "KT")
        : new EncyclopediaFigure(label, kg, AvNum.Thousands(kg), "KG");
}
