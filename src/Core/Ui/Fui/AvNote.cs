using System.Text;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a wrapped paragraph of plain text on a panel page, such as a hint or an empty-list message, that grows with its
/// text and can take no space when empty.
/// </summary>
public sealed class AvNote : AvPart
{
    private readonly TMP_Text text;
    private readonly bool emphasize;
    private AvState state = AvState.Inert;
    private char[] textBuffer;
    private ulong lastCharsHash;
    private bool hasChars;

    public float MinHeight;
    public bool CollapseEmpty;
    public bool StretchText;

    public AvNote(RectTransform parent, AvTextRole role = AvTextRole.ProseSmall, bool emphasize = false)
    {
        this.emphasize = emphasize;
        Rect = AvLay.Child(parent, "Note");
        text = AvText.Make(Rect, "Text", role, "", TextAlignmentOptions.TopLeft, true);
        Restyle();
    }

    public AvNote(RectTransform parent, string initial) : this(parent) => AvText.Set(text, initial);

    public string Text
    {
        get => text.text;
        set => Set(value);
    }

    public Color Color { set => AvBind.Color(text, value); }

    public void Set(string body) => Set(body, AvState.Inert);

    public void Set(string body, AvState tint)
    {
        bool wasCharArray = lastCharsHash != 0UL;
        lastCharsHash = 0UL;
        hasChars = false;
        if (wasCharArray && text != null)
        {
            string v = AvStyleHost.Wording(body ?? "");
            if (string.Equals(text.text, v, System.StringComparison.Ordinal))
                text.text = v.Length == 0 ? " " : string.Empty;
            text.text = v;
            Changed();
        }
        else if (AvText.Set(text, body))
        {
            Changed();
        }
        if (tint != state) { state = tint; Restyle(); }
    }

    public void Set(ref Utf16ValueStringBuilder body, AvState tint)
    {
        hasChars = body.Length > 0;
        if (AvZString.Set(text, ref body, ref lastCharsHash)) Changed();
        if (tint != state) { state = tint; Restyle(); }
    }

    public void Set(StringBuilder body, AvState tint)
    {
        if (body != null && text != null)
        {
            int len = body.Length;
            hasChars = len > 0;
            if (len == 0)
            {
                textBuffer ??= System.Array.Empty<char>();
            }
            else
            {
                if (textBuffer == null || textBuffer.Length < len) textBuffer = new char[System.Math.Max(96, len)];
                body.CopyTo(0, textBuffer, 0, len);
            }
            ulong hash = AvBindMath.HashChars(textBuffer, len);
            if (hash == 0UL) hash = 1UL;
            if (lastCharsHash != hash)
            {
                lastCharsHash = hash;
                text.SetCharArray(textBuffer, 0, len);
                Changed();
            }
        }
        if (tint != state) { state = tint; Restyle(); }
    }

    public override float Measure(float width)
    {
        bool charMode = lastCharsHash != 0UL;
        if (CollapseEmpty && (charMode ? !hasChars : text.text.Length == 0)) return 0f;
        float h = charMode
            ? (text == null ? 0f : Mathf.Ceil(text.GetPreferredValues(Mathf.Max(1f, width), 0f).y))
            : AvText.Height(text, width);
        return Mathf.Max(MinHeight, h);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        if (StretchText) AvLay.Fill(text.rectTransform);
        else AvLay.Place(text.rectTransform, 0f, 0f, s.W, s.H);
    }

    public override void Restyle()
    {
        text.color = state != AvState.Inert
            ? AvStyleHost.FuiInk("row-value", state, AvTheme.TextPrimary)
            : emphasize
                ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
                : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
    }
}
