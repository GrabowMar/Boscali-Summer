using System;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvTabs
{
    private readonly Action<int> onChanged;
    private int selected;

    public AvTabBar Bar { get; }
    public AvSegmented SegmentedBar { get; }
    public AvCard[] Cards { get; }
    public RectTransform[] Pages { get; }
    public int Selected => selected;
    public int Count => Cards != null ? Cards.Length : Pages != null ? Pages.Length : 0;

    public event Action<int> PageChanged;

    public AvTabs(
        AvFlow flow,
        (AvIcon icon, string label)[] items,
        Action<int> onChanged = null,
        string[] helpHints = null,
        bool brackets = true,
        string cardVariant = null)
    {
        this.onChanged = onChanged;
        int n = items != null ? items.Length : 0;
        Cards = new AvCard[n];
        if (n > 0)
        {
            Bar = flow.Add(new AvTabBar(flow.Content, items, Select));
            if (helpHints != null) TabHelp.Apply(Bar, helpHints);
            for (int i = 0; i < n; i++)
                Cards[i] = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, brackets: brackets, variant: cardVariant));
            ApplyVisibility(0);
            Bar.Select(0, false);
        }
    }

    public AvTabs(
        RectTransform barParent,
        (AvIcon icon, string label)[] items,
        RectTransform[] pages,
        Action<int> onChanged = null,
        string[] helpHints = null)
    {
        this.onChanged = onChanged;
        Pages = pages ?? Array.Empty<RectTransform>();
        if (items != null && items.Length > 0)
        {
            Bar = new AvTabBar(barParent, items, Select);
            if (helpHints != null) TabHelp.Apply(Bar, helpHints);
            ApplyVisibility(0);
            Bar.Select(0, false);
        }
    }

    public AvTabs(AvTabBar bar, params AvCard[] cards)
    {
        Bar = bar;
        Cards = cards ?? Array.Empty<AvCard>();
        ApplyVisibility(0);
        if (Bar != null) Bar.Select(0, false);
    }

    public AvTabs(AvTabBar bar, params RectTransform[] pages)
    {
        Bar = bar;
        Pages = pages ?? Array.Empty<RectTransform>();
        ApplyVisibility(0);
        if (Bar != null) Bar.Select(0, false);
    }

    private AvTabs(
        AvFlow flow,
        string[] names,
        Action<int> onChanged,
        string[] helpHints,
        bool brackets,
        string cardVariant)
    {
        this.onChanged = onChanged;
        int n = names != null ? names.Length : 0;
        Cards = new AvCard[n];
        if (n > 0)
        {
            SegmentedBar = flow.Add(AvSegmented.Strip(flow.Content, names, () => selected, Select));
            if (helpHints != null)
            {
                for (int i = 0; i < SegmentedBar.Options.Length && i < helpHints.Length; i++)
                    if (helpHints[i] != null) SegmentedBar.Options[i].Help = helpHints[i];
            }
            for (int i = 0; i < n; i++)
                Cards[i] = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, brackets: brackets, variant: cardVariant));
            ApplyVisibility(0);
            SegmentedBar.Refresh();
        }
    }

    public static AvTabs Segmented(
        AvFlow flow,
        string[] names,
        Action<int> onChanged = null,
        string[] helpHints = null,
        bool brackets = true,
        string cardVariant = null) =>
        new AvTabs(flow, names, onChanged, helpHints, brackets, cardVariant);

    public AvFlow Page(int index) =>
        Cards != null && index >= 0 && index < Cards.Length ? Cards[index].Flow : null;

    public void SetHelp(params string[] hints)
    {
        if (Bar != null) TabHelp.Apply(Bar, hints);
        if (SegmentedBar != null && hints != null)
        {
            for (int i = 0; i < SegmentedBar.Options.Length && i < hints.Length; i++)
                if (hints[i] != null) SegmentedBar.Options[i].Help = hints[i];
        }
    }

    public void Select(int index)
    {
        int count = Count;
        if (count == 0) return;
        index = Mathf.Clamp(index, 0, count - 1);
        ApplyVisibility(index);
        if (Bar != null && Bar.Selected != index) Bar.Select(index, false);
        SegmentedBar?.Refresh();
        onChanged?.Invoke(index);
        PageChanged?.Invoke(index);
    }

    public void Refresh()
    {
        Bar?.Restyle();
        SegmentedBar?.Refresh();
    }

    private void ApplyVisibility(int active)
    {
        selected = active;
        if (Cards != null)
        {
            for (int i = 0; i < Cards.Length; i++)
                Cards[i].SetShown(i == active);
        }
        if (Pages != null)
        {
            for (int i = 0; i < Pages.Length; i++)
                if (Pages[i] != null) Pages[i].gameObject.SetActive(i == active);
        }
    }
}
