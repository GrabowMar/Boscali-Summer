using System;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvTabs
{
    private readonly Action<int> onChanged;
    private int selected;

    public AvSegmented SegmentedBar { get; }
    public AvCard[] Cards { get; }
    public int Selected => selected;
    public int Count => Cards != null ? Cards.Length : 0;

    public event Action<int> PageChanged;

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
        if (SegmentedBar != null && hints != null)
        {
            for (int i = 0; i < SegmentedBar.Options.Length && i < hints.Length; i++)
                if (hints[i] != null) SegmentedBar.Options[i].Help = hints[i];
        }
    }

    public void Select(int index)
    {
        if (Cards == null || Cards.Length == 0) return;
        index = Mathf.Clamp(index, 0, Cards.Length - 1);
        ApplyVisibility(index);
        SegmentedBar?.Refresh();
        onChanged?.Invoke(index);
        PageChanged?.Invoke(index);
    }

    public void Refresh() => SegmentedBar?.Refresh();

    private void ApplyVisibility(int active)
    {
        selected = active;
        if (Cards == null) return;
        for (int i = 0; i < Cards.Length; i++)
            Cards[i].SetShown(i == active);
    }
}
