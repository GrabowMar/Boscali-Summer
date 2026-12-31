using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws the tab buttons under a panel header, puts the signs above the words and then wraps into rows when labels need room, can hide single tabs and slides
/// the underline to the one picked.
/// </summary>
public sealed class AvTabBar : AvPart
{
    public const int MaxPerRow = 6, MaxStacked = 8;
    public const float TabHeight = 44f;
    private readonly AvControl[] tabs;
    private readonly bool[] hidden;
    private readonly Image bottomRule;
    private readonly Action<int> onSelect;
    private AvSlot slot;
    private bool placed;

    private readonly Vector3[] spots;
    private AvTabGlide glide;
    internal event Action HeightChanged;

    public AvTabBar(RectTransform parent, (AvIcon icon, string label)[] items, Action<int> select)
    {
        Rect = AvLay.Child(parent, "Tabs");
        onSelect = select;
        bottomRule = AvLay.Solid(Rect, "Rule", Color.clear);
        tabs = new AvControl[items.Length];
        hidden = new bool[items.Length];
        spots = new Vector3[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            string caption = AvStyleHost.TabCaption(items[i].label);
            tabs[i] = AvControl.Make(Rect, new AvControl.Spec(caption, () => Select(index), AvButtonStyle.Tab, items[i].icon), "tab");
            tabs[i].SingleLine();
            tabs[i].Cue = AvUiCue.Navigate;
        }
        Selected = -1;
        Restyle();
    }

    public int Selected { get; private set; }

    public void SetTip(int index, string text)
    {
        if (index >= 0 && index < tabs.Length) AvTip.Set(tabs[index].Rect, text);
    }

    internal bool IsHidden(int index) => (uint)index < (uint)hidden.Length && hidden[index];

    public void Select(int index, bool notify = true)
    {
        if (index < 0 || index >= tabs.Length || hidden[index]) return;
        int from = Selected;
        Selected = index;
        for (int i = 0; i < tabs.Length; i++) tabs[i].Latched = i == index;
        if (placed && from >= 0 && from != index && !hidden[from]) Glide(from, index);
        if (notify) onSelect?.Invoke(index);
    }

    public void SetShown(int index, bool shown)
    {
        if (index < 0 || index >= tabs.Length || hidden[index] == !shown) return;
        int before = placed ? Rows(slot.W) : 0;
        hidden[index] = !shown;
        tabs[index].gameObject.SetActive(shown);
        if (placed) Place(slot);
        if (placed && before != Rows(slot.W)) HeightChanged?.Invoke();
    }

    private int Visible
    {
        get { int n = 0; foreach (bool h in hidden) if (!h) n++; return n; }
    }

    private int Rows(float width) => Rows(width, out _);

    // One row with the signs above the words beats two rows with them beside.
    private int Rows(float width, out bool stack)
    {
        int beside = RowsFor(width, false), above = beside > 1 ? RowsFor(width, true) : beside;
        stack = above < beside;
        return stack ? above : beside;
    }

    private int RowsFor(float width, bool stack)
    {
        int count = Visible;
        for (int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)(stack ? MaxStacked : MaxPerRow))); rows < count; rows++)
        {
            int perRow = (count + rows - 1) / rows, v = 0;
            if ((count + perRow - 1) / perRow != rows) continue;
            float used = 0f;
            bool fits = true;
            for (int i = 0; i < tabs.Length; i++)
            {
                if (hidden[i]) continue;
                if (v % perRow == 0) used = 0f;
                else used += 4f;
                used += Mathf.Max(48f, tabs[i].TabWidth(stack));
                if (used > width) { fits = false; break; }
                v++;
            }
            if (fits) return rows;
        }
        return Mathf.Max(1, count);
    }

    public override float Measure(float width)
    {
        int rows = Rows(width);
        return rows * TabHeight + (rows - 1) * 2f;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        slot = s;
        placed = true;
        AvLay.Place(bottomRule.rectTransform, 0f, s.H - 1f, s.W, 1f);
        int count = Visible;
        if (count == 0) return;
        int rows = Rows(s.W, out bool stack), perRow = (count + rows - 1) / rows;
        foreach (AvControl t in tabs) t.Stacked = stack;
        for (int row = 0, v = 0; row < rows; row++)
        {
            int inRow = Mathf.Min(perRow, count - row * perRow);
            float total = 0f, widest = 0f, x = 0f, avail = Mathf.Max(0f, s.W - (inRow - 1) * 4f);
            int start = v;
            for (int n = 0; n < inRow; v++)
            {
                if (hidden[v]) continue;
                float preferred = Mathf.Max(48f, tabs[v].TabWidth(stack));
                widest = Mathf.Max(widest, preferred);
                total += preferred;
                n++;
            }
            // Equal stations where possible. Give long translations their measured room first.
            float spare = Mathf.Max(0f, avail - total) / inRow;
            int end = v;
            for (int i = start; i < end; i++)
            {
                if (hidden[i]) continue;
                float share = widest * inRow <= avail ? avail / inRow : Mathf.Max(48f, tabs[i].TabWidth(stack)) + spare;
                float w = i == end - 1 ? Mathf.Max(0f, s.W - x) : Mathf.Floor(share);
                AvLay.Place(tabs[i].Rect, x, row * (TabHeight + 2f), w, TabHeight);
                spots[i] = new Vector3(x, row * (TabHeight + 2f), w);
                x += w + 4f;
            }
        }
    }

    private void Glide(int from, int to)
    {
        if (AvMotion.ReducedMotion) return;
        if (glide == null)
        {
            Image bar = AvLay.Solid(Rect, "Glide", Color.clear);
            bar.raycastTarget = false;
            AvLay.Nest((RectTransform)bar.transform, false, tmpChannels: false);
            glide = bar.gameObject.AddComponent<AvTabGlide>();
            glide.Bar = bar;
        }
        Transform rail = tabs[to].Rect.Find("Rail");
        var ink = rail != null ? rail.GetComponent<Image>() : null;
        glide.transform.SetAsLastSibling();
        glide.Run(spots[from], spots[to], ink != null ? ink.color : Color.white);
    }

    public override void Restyle()
    {
        bottomRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        foreach (AvControl t in tabs) t.Restyle();
    }
}

internal sealed class AvTabGlide : MonoBehaviour
{
    internal Image Bar;
    private Vector3 from, to;
    private float t = 1f;

    internal void Run(Vector3 a, Vector3 b, Color ink)
    {
        from = a; to = b; t = 0f;
        Bar.color = ink;
        Bar.enabled = true;
        enabled = true;
        Step();
    }

    private void Update()
    {
        if (AvMotion.ReducedMotion) { Stop(); return; }
        t += Time.unscaledDeltaTime / AvMotion.TabGlideSeconds;
        Step();
        if (t >= 1f) Stop();
    }

    private void OnDisable() { t = 1f; enabled = false; if (Bar != null) Bar.enabled = false; }

    private void Stop() { t = 1f; Bar.enabled = false; enabled = false; }

    private void Step() =>
        AvMotion.StepTabGlide((RectTransform)Bar.transform, from, to, t, AvTabBar.TabHeight);
}
