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

    /// <summary>Breaks a text between words into lines of at most this many characters and returns how many it needed. What does not fit ends in two dots.</summary>
    public static int Wrap(string text, int width, string[] lines)
    {
        int n = 0, at = 0;
        while (text != null && n < lines.Length && width > 2)
        {
            while (at < text.Length && text[at] == ' ') at++;
            if (at >= text.Length) break;
            bool more = text.Length - at > width, last = n == lines.Length - 1;
            int cut = text.Length;
            if (more)
            {
                int limit = at + (last ? width - 2 : width), space = text.LastIndexOf(' ', limit, limit - at + 1);
                cut = space > at ? space : limit;
            }
            lines[n++] = more && last ? text.Substring(at, cut - at) + ".." : text.Substring(at, cut - at);
            at = cut;
        }
        return n;
    }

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
