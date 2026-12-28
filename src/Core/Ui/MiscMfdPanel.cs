using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The MISC page on the map's MFD rail, titled Extras: hosts the Help tab and the tabs that extensions add, such as ARES
/// spawn and cheats, and rebuilds itself when that set changes.
/// </summary>
internal sealed class MiscMfdPanel : MfdPage
{
    private int builtRevision = -1;
    private RectTransform registeredRoot;

    public MiscMfdPanel()
        : base(MfdSlots.Misc, MfdStrings.Extras.Title, "BoscaliMisc.Screen", false, MfdMount.Host | MfdMount.Wrap | MfdMount.Plate)
    {
        ShortName = "MISC";
        Rail = new MfdRailInfo(MfdStrings.Extras.Misc, AvIcon.Modules, MfdRailGroup.Aux, 1);
    }

    public override bool Enabled => MiscTabRegistry.Tabs.Count > 0;

    protected override void Poll()
    {
        if (Screen != null && builtRevision != MiscTabRegistry.Revision)
            Reset();
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        Console = MiscConsoleBuilder.Build(host, Key, height, finish: true);
        registeredRoot = Console.Root;
        MapControlRects.Register(registeredRoot);
        builtRevision = MiscTabRegistry.Revision;
        return null;
    }

    protected override void Clear()
    {
        MapControlRects.Unregister(registeredRoot);
        registeredRoot = null;
        builtRevision = -1;
    }
}

/// <summary>
/// Lays out the console with one tab per registered Extras tool, such as spawn, powers or cheats; both the MISC map page
/// and the separate MISC window are built with it.
/// </summary>
internal static class MiscConsoleBuilder
{
    private readonly struct Entry
    {
        public readonly IMiscTab Provider;
        public readonly int Tab;
        public readonly AvIcon Icon;
        public readonly string Label;
        public readonly string Title;
        public readonly string Help;

        public Entry(IMiscTab provider, int tab)
        {
            Provider = provider;
            Tab = tab;
            string label = provider.Label(tab) ?? "";
            AvIcon icon = provider.Icon(tab);
            Icon = icon != AvIcon.None ? icon : DefaultIconFor(label);
            Label = label;
            Title = provider.Title(tab) ?? Label;
            Help = provider.Help(tab);
        }

        private static AvIcon DefaultIconFor(string label)
        {
            if (string.Equals(label, "Spawn", StringComparison.OrdinalIgnoreCase)) return AvIcon.MapPin;
            if (string.Equals(label, "Powers", StringComparison.OrdinalIgnoreCase)) return AvIcon.Bolt;
            if (string.Equals(label, "Cheats", StringComparison.OrdinalIgnoreCase)) return AvIcon.Star;
            if (string.Equals(label, "Spooktober", StringComparison.OrdinalIgnoreCase)) return AvIcon.Skull;
            return AvIcon.ListDetails;
        }
    }

    public static AvConsole Build(RectTransform host, string id, float height, bool finish)
    {
        IReadOnlyList<IMiscTab> providers = MiscTabRegistry.Tabs;
        var entries = new List<Entry>(8);
        for (int i = 0; i < providers.Count; i++)
        {
            IMiscTab p = providers[i];
            if (p == null) continue;
            for (int t = 0; t < p.Count; t++) entries.Add(new Entry(p, t));
        }

        var tabItems = new (AvIcon icon, string label)[entries.Count];
        for (int i = 0; i < entries.Count; i++) tabItems[i] = (entries[i].Icon, entries[i].Label);

        AvConsole c = AvConsole.Build(host, id, MfdStrings.Extras.Title, System.Math.Max(1, entries.Count), AvTokens.PanelWidth, height);
        c.SetEyebrow(MfdStrings.Extras.MiscUpper);

        if (entries.Count > 1)
        {
            AvTabBar tabs = c.Tabs(tabItems);
            for (int i = 0; i < entries.Count; i++) tabs.SetTip(i, entries[i].Help);
        }

        for (int i = 0; i < entries.Count; i++)
            entries[i].Provider.Build(entries[i].Tab, i, c.Page(i), c);

        if (entries.Count == 0)
        {
            AvFlow flow = c.Page(0);
            flow.Section(AvIcon.Stack2, MfdStrings.Extras.Title, MfdStrings.Extras.NoPagesAvailable);
            flow.Add(new AvNote(flow.Content, MfdStrings.Extras.NoExtraToolsOrIncidentFilesAre));
        }
        else
        {
            c.PageChanged += page => c.SetTitle(entries[page].Title);
            c.SetTitle(entries[0].Title);
        }

        if (finish) c.Finish();
        return c;
    }
}
