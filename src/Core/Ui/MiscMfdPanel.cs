using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class MiscMfdPanel : MfdPage
{
    private int builtRevision = -1;

    public MiscMfdPanel()
        : base(MfdSlots.Misc, "Extras", "BoscaliMisc.Screen", false, MfdMount.Wrap | MfdMount.Plate)
    {
        ShortName = "MISC";
        Rail = new MfdRailInfo("Misc", AvIcon.Skull, MfdRailGroup.Aux, 1);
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

        AvConsole c = AvConsole.Build(host, id, "Extras", System.Math.Max(1, entries.Count), AvTokens.PanelWidth, height);
        c.SetEyebrow("MISC");
        c.Chips(1)[0].Set("Cheating", AvState.Danger);
        c.HeaderBand(new MiscDangerBanner(c.Root));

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
            flow.Section(AvIcon.Stack2, "Extras", "no pages available");
            flow.Add(new AvNote(flow.Content, "No extra tools or incident files are enabled for this session."));
        }
        else
        {
            c.SetTitle("Extras");
        }

        if (finish) c.Finish();
        return c;
    }

    private sealed class MiscDangerBanner : AvPart
    {
        private const float H = 36f;
        private readonly AvFrame frame;
        private readonly TMP_Text icon, text;
        private int styledGen = -1;

        public MiscDangerBanner(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "DangerBanner");
            AvLay.Nest(Rect, false);
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 1f);
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);
            icon = AvIcons.Make(Rect, AvIcon.AlertTriangle, 16f, Color.white);
            text = AvText.Make(Rect, "Text", AvTextRole.Prose, "These actions alter the mission.", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(text, false);
            Restyle();
        }

        public override float Measure(float width) => H;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 12f, (s.H - 16f) * 0.5f, 16f, 16f);
            AvLay.Place(text.rectTransform, 36f, 0f, Mathf.Max(20f, s.W - 48f), s.H);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;
            Color danger = AvInk.State(AvState.Danger);
            frame.Paint(danger.WithAlpha(0.08f), danger.WithAlpha(0.50f));
            frame.SetBracket(3.5f, danger.WithAlpha(0.55f));
            icon.color = danger;
            text.color = AvInk.Ink;
        }
    }
}
