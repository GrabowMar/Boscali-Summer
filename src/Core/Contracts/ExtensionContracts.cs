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

internal sealed class HangarPageEntry
{
    public readonly string Id, Label, Help;
    public readonly AvIcon Icon;
    public readonly int Order;
    public readonly Func<IHangarPage> Create;

    // Pages are sorted by order. The built-in ones are ten apart to leave room between them.
    public HangarPageEntry(string id, int order, AvIcon icon, string label, string help, Func<IHangarPage> create)
    {
        Id = id; Order = order; Icon = icon; Label = label; Help = help; Create = create;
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
    private static readonly List<IMiscTab> tabs = new List<IMiscTab>();

    public static IReadOnlyList<IMiscTab> Tabs => tabs;
    public static int Revision { get; private set; }

    internal static void Add(IMiscTab tab)
    {
        if (tab == null || tabs.Contains(tab)) return;
        tabs.Add(tab);
        Revision++;
    }

    internal static void Remove(IMiscTab tab)
    {
        if (tab != null && tabs.Remove(tab)) Revision++;
    }

    internal static void Clear()
    {
        if (tabs.Count == 0) return;
        tabs.Clear();
        Revision++;
    }
}

internal static class RadialPageRegistry
{
    private static readonly List<IRadialMenuPage> pages = new List<IRadialMenuPage>();

    public static IReadOnlyList<IRadialMenuPage> Pages => pages;
    public static int Revision { get; private set; }

    internal static void Add(IRadialMenuPage page)
    {
        if (page == null || pages.Contains(page)) return;
        pages.Add(page);
        Revision++;
    }

    internal static void Remove(IRadialMenuPage page)
    {
        if (page != null && pages.Remove(page)) Revision++;
    }

    internal static void Clear()
    {
        if (pages.Count == 0) return;
        pages.Clear();
        Revision++;
    }
}

internal static class HangarPageRegistry
{
    private static readonly List<HangarPageEntry> pages = new List<HangarPageEntry>();

    public static IReadOnlyList<HangarPageEntry> Pages => pages;

    internal static void Add(HangarPageEntry page)
    {
        if (page == null || pages.Exists(other => other.Id == page.Id)) return;
        int at = pages.FindIndex(other => other.Order > page.Order);
        pages.Insert(at < 0 ? pages.Count : at, page);
    }

    internal static void Remove(HangarPageEntry page) => pages.Remove(page);

    internal static void Clear() => pages.Clear();
}
