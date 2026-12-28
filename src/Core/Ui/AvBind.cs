using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Sets text, colour, opacity, visibility and order of screen elements only when the value really changed, so pages
/// refreshed often do not rebuild their canvas.
/// </summary>
public static class AvBind
{
    [ThreadStatic] private static char[] scratch;
    private static char[] Scratch => scratch ??= new char[64];

    public static bool Text(TMP_Text target, string value)
    {
        if (target == null) return false;
        string v = AvStyleHost.Wording(value ?? "");
        if (string.Equals(target.text, v, StringComparison.Ordinal)) return false;
        target.text = v;
        return true;
    }

    public static bool Chars(TMP_Text target, char[] buf, int len, ref ulong lastHash)
    {
        if (target == null) return false;
        int n = buf == null ? 0 : Mathf.Clamp(len, 0, buf.Length);
        ulong hash = AvBindMath.HashChars(buf, n);
        if (lastHash == hash && lastHash != 0UL) return false;
        lastHash = hash;
        target.SetCharArray(buf, 0, n);
        return true;
    }

    public static bool Int(TMP_Text target, int value, ref int lastValue)
    {
        if (target == null || value == lastValue) return false;
        lastValue = value;
        char[] buf = Scratch;
        int len = AvBindMath.FormatInt(buf, value);
        target.SetCharArray(buf, 0, len);
        return true;
    }

    public static bool Color(Graphic target, Color color)
    {
        if (target == null || target.color == color) return false;
        target.color = color;
        return true;
    }

    public static bool Alpha(Graphic target, float alpha)
    {
        if (target == null) return false;
        Color current = target.color;
        if (Mathf.Approximately(current.a, alpha)) return false;
        target.color = new Color(current.r, current.g, current.b, alpha);
        return true;
    }

    public static bool Alpha(CanvasGroup target, float alpha)
    {
        if (target == null || Mathf.Approximately(target.alpha, alpha)) return false;
        target.alpha = alpha;
        return true;
    }

    public static bool Active(Component target, bool active)
    {
        if (target == null || target.gameObject.activeSelf == active) return false;
        target.gameObject.SetActive(active);
        return true;
    }

    public static bool Active(GameObject target, bool active)
    {
        if (target == null || target.activeSelf == active) return false;
        target.SetActive(active);
        return true;
    }

    public static void SiblingFirst(Transform target)
    {
        if (target != null && target.GetSiblingIndex() != 0)
            target.SetAsFirstSibling();
    }

    /// <summary>Moves it down until at most <paramref name="under"/> siblings lie under it. One that is lower already stays, so layers that share a parent do not push each other every frame.</summary>
    public static void SiblingAtMost(Transform target, int under)
    {
        if (target != null && target.GetSiblingIndex() > under)
            target.SetSiblingIndex(under);
    }

    public static void SiblingLast(Transform target)
    {
        if (target == null || target.parent == null) return;
        int last = target.parent.childCount - 1;
        if (last >= 0 && target.GetSiblingIndex() != last)
            target.SetAsLastSibling();
    }

    public static void Place(RectTransform target, AvSlot slot) => Place(target, slot.X, slot.Y, slot.W, slot.H);

    public static void Place(RectTransform target, float x, float y, float w, float h) =>
        AvLay.Place(target, x, y, w, h);
}
