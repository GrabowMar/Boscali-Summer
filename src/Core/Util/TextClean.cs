using System.Text;

namespace BoscaliSummer.Core.Util;

/// <summary>
/// Strips rich-text tags, control characters and extra spaces from text for logs and HUD lines, cuts strings to a length
/// and checks lowercase ids.
/// </summary>
internal static class TextClean
{
    public static string Plain(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder(text.Length);
        bool gap = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '<')
            {
                int close = text.IndexOf('>', i + 1);
                if (close >= 0) { i = close; continue; }
            }
            if (char.IsWhiteSpace(c)) { gap = builder.Length > 0; continue; }
            if (char.IsControl(c)) continue;
            if (gap) { builder.Append(' '); gap = false; }
            builder.Append(c);
        }
        return builder.ToString();
    }

    public static string Clip(string value, int max) =>
        max <= 0 || string.IsNullOrEmpty(value) ? "" : value.Length > max ? value.Substring(0, max) : value;

    public static bool IsValidSlug(string id, int maxLength = 48, bool allowUnderscore = false)
    {
        if (string.IsNullOrEmpty(id) || id.Length > maxLength) return false;
        if (!allowUnderscore && (id[0] == '-' || id[id.Length - 1] == '-')) return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) continue;
            if (allowUnderscore && (c == '-' || c == '_')) continue;
            if (!allowUnderscore && c == '-' && i > 0 && id[i - 1] != '-') continue;
            return false;
        }
        return true;
    }
}
