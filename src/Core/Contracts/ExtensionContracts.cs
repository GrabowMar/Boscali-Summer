using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Contracts;

internal interface IClientEffect
{
    string EffectId { get; }
    void ReleaseFx();
    void DescribeFx(IDictionary<string, object> state);
}

internal interface IMiscTab
{
    int Count { get; }
    AvIcon Icon(int tab);
    string Label(int tab);
    string Title(int tab);
    string Help(int tab);
    void Build(int tab, int page, AvFlow flow, AvConsole console);
}

internal interface IRadialMenuPage
{
    int EntryCount { get; }
    string EntryLabel(int index);
    bool EntryAllowed(int index);
    void InvokeEntry(int index);
}

// A page of the aircraft screen. A new one is made on its first opening in every visit, so nothing is kept between visits.
internal interface IHangarPage
{
    void Build(AvConsole console, AircraftSelectionMenu menu);
    // The page was opened, or the aircraft, its setup or the airfield changed.
    void Refresh();
    // The player left the page. Let go of anything heavy.
    void Close();
}

/// <summary>
/// The menu entry for one page of the aircraft selection screen (Weapons, Livery, Tuning): id, position, icon, help and how
/// to create the page.
/// </summary>
internal sealed class HangarPageEntry
{
    public readonly string Id, Label, Help;
    public readonly AvIcon Icon;
    public readonly int Order;
    public readonly Func<IHangarPage> Create;
    // Asked for every aircraft that is picked. Null for a page that every aircraft has.
    public readonly Func<bool> Offered;

    // Pages are sorted by order. The built-in ones are ten apart to leave room between them.
    public HangarPageEntry(string id, int order, AvIcon icon, string label, string help, Func<IHangarPage> create, Func<bool> offered = null)
    {
        Id = id; Order = order; Icon = icon; Label = label; Help = help; Create = create; Offered = offered;
    }
}

internal interface ICountermeasureCapacity
{
    int MaxAmmo { get; }
}

internal interface ICountermeasureActivity
{
    bool Engaged { get; }
}

internal static class MiscTabRegistry
{
    internal static readonly ExtensionRegistry<IMiscTab> Registry = new ExtensionRegistry<IMiscTab>();

    public static IReadOnlyList<IMiscTab> Tabs => Registry.Items;
    public static int Revision => Registry.Revision;

    internal static void Add(IMiscTab tab) => Registry.Add(tab);
    internal static void Remove(IMiscTab tab) => Registry.Remove(tab);
    internal static void Clear() => Registry.Clear();
}

internal static class RadialPageRegistry
{
    internal static readonly ExtensionRegistry<IRadialMenuPage> Registry = new ExtensionRegistry<IRadialMenuPage>();

    public static IReadOnlyList<IRadialMenuPage> Pages => Registry.Items;
    public static int Revision => Registry.Revision;

    internal static void Add(IRadialMenuPage page) => Registry.Add(page);
    internal static void Remove(IRadialMenuPage page) => Registry.Remove(page);
    internal static void Clear() => Registry.Clear();
}

internal static class HangarPageRegistry
{
    internal static readonly ExtensionRegistry<HangarPageEntry> Registry = new ExtensionRegistry<HangarPageEntry>(
        sameKey: (a, b) => string.Equals(a.Id, b.Id, StringComparison.Ordinal),
        order: (a, b) => a.Order.CompareTo(b.Order));

    public static IReadOnlyList<HangarPageEntry> Pages => Registry.Items;
    public static int Revision => Registry.Revision;

    internal static void Add(HangarPageEntry page) => Registry.Add(page);
    internal static void Remove(HangarPageEntry page) => Registry.Remove(page);
    internal static void Clear() => Registry.Clear();
}
