using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class MiscMfdPanel : MfdPage
{
    private int builtRevision = -1;

    public MiscMfdPanel()
        : base(MfdSlots.Misc, "EXTRAS", "BoscaliMisc.Screen", false, MfdMount.Wrap | MfdMount.Plate)
    {
        ShortName = "MISC";
        Rail = new MfdRailInfo("MISC", AvIcon.Skull, MfdRailGroup.Aux, 1);
    }

    public override bool Enabled => MiscTabRegistry.Tabs.Count > 0;

    protected override void Poll()
    {
        if (Screen != null && builtRevision != MiscTabRegistry.Revision)
            Reset();
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        AvConsole c = MiscConsoleBuilder.Build(host, Key, height, finish: true);
        builtRevision = MiscTabRegistry.Revision;
        return c.Root;
    }

    protected override void Clear() => builtRevision = -1;
}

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
            Icon = provider.Icon(tab);
            Label = provider.Label(tab) ?? "";
            Title = provider.Title(tab) ?? Label;
            Help = provider.Help(tab);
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

        AvConsole c = AvConsole.Build(host, id, "EXTRAS", System.Math.Max(1, entries.Count), AvTokens.PanelWidth, height);
        c.Chips(1)[0].Set("CHEATING · THESE ACTIONS ALTER THE MISSION", AvState.Caution);
        AvTabBar bar = entries.Count > 1 ? c.Tabs(tabItems) : null;

        for (int i = 0; i < entries.Count; i++)
            entries[i].Provider.Build(entries[i].Tab, i, c.Page(i), c);

        if (bar != null)
        {
            AvControl[] tabControls = bar.Rect.GetComponentsInChildren<AvControl>(true);
            for (int i = 0; i < tabControls.Length && i < entries.Count; i++)
            {
                tabControls[i].Bracket = 0f;
                tabControls[i].Help = entries[i].Help;
            }
        }

        if (entries.Count == 0)
        {
            AvFlow flow = c.Page(0);
            AvCard card = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, "EXTRAS"));
            card.Flow.Section(AvIcon.Stack2, "EXTRAS", "NO PAGES AVAILABLE");
            card.Flow.Add(new AvNote(card.Flow.Content, "No extra tools or incident files are enabled for this session."));
        }
        else
        {
            c.PageChanged += p =>
            {
                if (p >= 0 && p < entries.Count) c.SetTitle(entries[p].Title);
            };
            c.SetTitle(entries[0].Title);
        }

        if (finish) c.Finish();
        return c;
    }
}
