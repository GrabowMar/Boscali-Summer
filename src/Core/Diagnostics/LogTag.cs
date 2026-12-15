namespace BoscaliSummer.Core.Diagnostics;

// The one log line shape of the mod: "[module-id] message". Pure, so nomodkit can compile it by path.
internal static class LogTag
{
    public static string Format(string tag, string message)
    {
        if (string.IsNullOrWhiteSpace(tag)) tag = "Boscali Summer";
        if (message == null) message = "";
        if (message.Length > 2 && message[0] == '[')
        {
            int close = message.IndexOf(']');
            if (close > 1 && Same(tag, message, 1, close)) message = message.Substring(close + 1).TrimStart();
        }
        return "[" + tag + "] " + message;
    }

    private static bool Same(string tag, string text, int from, int to)
    {
        int a = 0, b = from;
        while (true)
        {
            while (a < tag.Length && !char.IsLetterOrDigit(tag[a])) a++;
            while (b < to && !char.IsLetterOrDigit(text[b])) b++;
            if (a == tag.Length || b == to) return a == tag.Length && b == to;
            if (char.ToLowerInvariant(tag[a++]) != char.ToLowerInvariant(text[b++])) return false;
        }
    }
}
