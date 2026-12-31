using System;
using Cysharp.Text;
using TMPro;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Applies a <see cref="Utf16ValueStringBuilder"/> directly to a TMP label via <c>SetCharArray</c> with hash
/// deduplication and a non-zero sentinel, avoiding intermediate <see cref="string"/> allocations.
/// </summary>
public static class AvZString
{
    public static ulong Hash(ref Utf16ValueStringBuilder sb)
    {
        ArraySegment<char> seg = sb.AsArraySegment();
        ulong hash = AvBindMath.HashChars(seg.Array, seg.Offset, seg.Count);
        return hash == 0UL ? 1UL : hash;
    }

    public static bool Set(TMP_Text label, ref Utf16ValueStringBuilder sb, ref ulong lastHash) =>
        Set(label, sb.AsArraySegment(), ref lastHash);

    public static bool Set(TMP_Text label, ArraySegment<char> seg, ref ulong lastHash)
    {
        if (label == null) return false;
        ulong hash = AvBindMath.HashChars(seg.Array, seg.Offset, seg.Count);
        if (hash == 0UL) hash = 1UL;
        if (lastHash == hash) return false;
        lastHash = hash;
        char[] array = seg.Array ?? Array.Empty<char>();
        label.SetCharArray(array, seg.Offset, seg.Count);
        return true;
    }

    public static bool SetAndClear(TMP_Text label, ref Utf16ValueStringBuilder sb, ref ulong lastHash)
    {
        bool changed = Set(label, ref sb, ref lastHash);
        sb.Clear();
        return changed;
    }
}
