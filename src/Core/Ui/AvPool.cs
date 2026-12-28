using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Reuses labels, icons and other screen elements from frame to frame: rent what this frame needs and the leftovers are
/// hidden instead of destroyed.
/// </summary>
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
        if (font == null) return new FontMetrics(0.6f, 0f);
        if (MetricsCache.TryGetValue(font, out FontMetrics cached)) return cached;

        var go = new GameObject("AvFontMetricProbe", typeof(RectTransform), typeof(TextMeshProUGUI));
        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.fontSize = 100f;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.richText = false;
        tmp.fontFeatures.Remove(UnityEngine.TextCore.OTL_FeatureTag.kern);
        const string Sample = "MMMMMMMMMMMMMMMMMMMM";
        float normal = tmp.GetPreferredValues(Sample, 0f, 0f).x / Sample.Length;
        tmp.fontStyle = FontStyles.Bold;
        float bold = tmp.GetPreferredValues(Sample, 0f, 0f).x / Sample.Length;
        UnityEngine.Object.Destroy(go);

        float advance = normal >= 1f ? normal / 100f : 0.6f;
        float boldDelta = Mathf.Clamp(normal - bold, -20f, 0f);
        var metrics = new FontMetrics(advance, boldDelta);
        if (normal >= 1f) MetricsCache[font] = metrics;
        return metrics;
    }

    public static void ClearCache() => MetricsCache.Clear();
}
