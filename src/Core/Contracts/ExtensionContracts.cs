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
    string Title { get; }
    int EntryCount { get; }
    string EntryLabel(int index);
    bool EntryAllowed(int index);
    void InvokeEntry(int index);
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
