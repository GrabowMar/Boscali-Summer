using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Creates the bare centre-anchored holders and click-through canvas groups that HUD elements hang their drawings on.</summary>
internal static class HudUi
{
    public static RectTransform CenterHolder(RectTransform parent, string name)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    public static CanvasGroup QuietGroup(GameObject go)
    {
        CanvasGroup group = go.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;
        return group;
    }
}

internal static class BufferGuard
{
    private static readonly HashSet<string> Warned = new HashSet<string>();

    public static void Check(AvQuadBuffer buffer, string surface)
    {
        if (buffer == null || !buffer.Overflowed || !Warned.Add(surface)) return;
        Plugin.Logger?.LogWarning("[Hud] " + surface + " vector buffer full (" + buffer.Capacity + " quads); some strokes were dropped.");
    }
}
