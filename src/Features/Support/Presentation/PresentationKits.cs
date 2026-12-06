using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.C2;

namespace BoscaliSummer.Features.Support.Presentation;

internal static class C2Kit
{
    public static TMP_Text Mono(RectTransform parent, string name, float size, TextAlignmentOptions align, bool strong = false, float tracking = 0f)
    {
        TMP_Text t = AvText.Make(parent, name, strong ? AvTextRole.DataStrong : AvTextRole.DataSmall, "", align, false);
        AvText.Size(t, size);
        t.characterSpacing = tracking;
        t.richText = true;
        return t;
    }

    public static TMP_Text Cond(RectTransform parent, string name, AvTextRole role, float size, TextAlignmentOptions align)
    {
        TMP_Text t = AvText.Make(parent, name, role, "", align, false);
        AvText.Size(t, size);
        t.richText = true;
        return t;
    }

    public static float Width(TMP_Text t, string s) =>
        string.IsNullOrEmpty(s) ? 0f : Mathf.Ceil(t.GetPreferredValues(s, 100000f, 100f).x);

    public static string FitTo(TMP_Text t, string s, float width)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (width <= 0f) return "";
        if (Width(t, s) <= width) return s;
        int lo = 0, hi = s.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Width(t, s.Substring(0, mid) + "\u2026") <= width) lo = mid; else hi = mid - 1;
        }
        return lo <= 0 ? "\u2026" : s.Substring(0, lo) + "\u2026";
    }

    public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

    public static string Tint(string text, Color c) => "<color=" + Hex(c) + ">" + text + "</color>";

    public static Color SlabInk => AvStyleHost.FuiInk("slab", Color.black);

    public static AvState StateOf(C2Tone tone) =>
        tone == C2Tone.Danger ? AvState.Danger : tone == C2Tone.Warn ? AvState.Caution : AvState.Ready;
}

internal static class OpsKit
{
    public static string Grid(float x, float z)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && map.gridLabels != null)
        {
            try { return map.gridLabels.GetGridPosition(new GlobalPosition(x, 0f, z)).ToUpperInvariant(); }
            catch (Exception ex) { ModLog.WarnOnce("Support.OpsKit.Grid", ex); }
        }
        return FallbackGrid(x, z);
    }

    internal static Func<float, float, string> FallbackGrid = (x, z) => TheaterGrid.Kilometres(x, z);

    public static AvControl.Spec Spec(string label, Action click, AvButtonStyle style = AvButtonStyle.Default, AvIcon icon = AvIcon.None) =>
        new AvControl.Spec(label, click, style, icon);

    public static void Enable(AvControl c, bool on) { if (c != null && c.Interactable != on) c.Interactable = on; }
    public static void Label(AvControl c, string text) { if (c != null && c.Label != text) c.Label = text; }
}
