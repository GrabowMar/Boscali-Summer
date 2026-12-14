using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

public sealed class AvPool<T> where T : class
{
    private readonly Func<T> create;
    private readonly Action<T, bool> toggle;
    private readonly List<T> items;
    private readonly int maxCapacity;
    private int activeCount;

    public AvPool(Func<T> create, Action<T, bool> toggle = null, int initialCapacity = 8, int maxCapacity = 512)
    {
        this.create = create ?? throw new ArgumentNullException(nameof(create));
        this.toggle = toggle ?? DefaultToggle;
        this.maxCapacity = Mathf.Max(1, maxCapacity);
        items = new List<T>(Mathf.Clamp(initialCapacity, 0, this.maxCapacity));
    }

    public int ActiveCount => activeCount;
    public int PooledCount => items.Count;

    public void BeginFrame() => activeCount = 0;

    public T Rent()
    {
        T item;
        if (activeCount < items.Count)
        {
            item = items[activeCount];
            if (item == null || (item is UnityEngine.Object uo && uo == null))
            {
                item = create();
                items[activeCount] = item;
            }
        }
        else
        {
            if (items.Count >= maxCapacity) return null;
            item = create();
            if (item == null) return null;
            items.Add(item);
        }

        activeCount++;
        toggle?.Invoke(item, true);
        return item;
    }

    public void EndFrame()
    {
        for (int i = activeCount; i < items.Count; i++)
        {
            T item = items[i];
            if (item != null && (!(item is UnityEngine.Object uo) || uo != null))
                toggle?.Invoke(item, false);
        }
    }

    public void HideAll()
    {
        activeCount = 0;
        EndFrame();
    }

    public void Clear()
    {
        items.Clear();
        activeCount = 0;
    }

    private static void DefaultToggle(T item, bool active)
    {
        if (item is Component c) AvBind.Active(c, active);
        else if (item is GameObject go) AvBind.Active(go, active);
        else if (item is AvPart part) part.SetShown(active);
    }
}

public readonly struct FontMetrics
{
    public readonly float Advance;
    public readonly float BoldSpacing;

    public FontMetrics(float advance, float boldSpacing)
    {
        Advance = advance;
        BoldSpacing = boldSpacing;
    }
}

public static class AvLabelPool
{
    private static readonly Dictionary<TMP_FontAsset, FontMetrics> MetricsCache =
        new Dictionary<TMP_FontAsset, FontMetrics>(8);

    public static FontMetrics MeasureFont(TMP_FontAsset font)
    {
        if (font == null) return new FontMetrics(0.65f, 0f);
        if (MetricsCache.TryGetValue(font, out FontMetrics cached)) return cached;

        var go = new GameObject("AvFontMetricProbe", typeof(RectTransform), typeof(TextMeshProUGUI));
        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = 100f;
        tmp.enableWordWrapping = false;
        tmp.richText = false;
        tmp.enableKerning = false;
        const string Sample = "MMMMMMMMMMMMMMMMMMMM";
        float normal = tmp.GetPreferredValues(Sample, 0f, 0f).x / Sample.Length;
        tmp.fontStyle = FontStyles.Bold;
        float bold = tmp.GetPreferredValues(Sample, 0f, 0f).x / Sample.Length;
        UnityEngine.Object.Destroy(go);

        float rawAdvance = normal >= 1f ? normal / 100f : 0.65f;
        float advance = Mathf.Max(0.65f, rawAdvance);
        float boldDelta = Mathf.Clamp(normal - bold, -20f, 0f);
        var metrics = new FontMetrics(advance, boldDelta);
        if (normal >= 1f) MetricsCache[font] = metrics;
        return metrics;
    }

    public static AvPool<TextMeshProUGUI> Create(
        RectTransform parent,
        TMP_FontAsset font,
        Material material = null,
        int maxCapacity = 256)
    {
        return new AvPool<TextMeshProUGUI>(() =>
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            if (material != null) tmp.fontSharedMaterial = material;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = false;
            tmp.raycastTarget = false;
            tmp.enableAutoSizing = false;
            tmp.enableKerning = false;
            tmp.isTextObjectScaleStatic = true;
            return tmp;
        }, maxCapacity: maxCapacity);
    }

    public static void ClearCache() => MetricsCache.Clear();
}
