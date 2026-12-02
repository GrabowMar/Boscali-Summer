namespace BoscaliSummer.Core.Diagnostics
{
    // The one log line shape of the mod: "[module-id] message". Pure, so nomodkit can compile it by path.
    internal static class LogTag
    {
        public static string Format(string tag, string message)
        {
            if (message == null) message = "";
            // A hand-written "[TRENCHES] " / "[Theater Ops] " that only repeats the module is dropped; sub-tags stay.
            if (message.Length > 2 && message[0] == '[')
            {
                int close = message.IndexOf(']');
                if (close > 1 && Same(tag, message, 1, close)) message = message.Substring(close + 1).TrimStart();
            }
            return "[" + tag + "] " + message;
        }

        // Letters and digits only, case-insensitive: "theater-ops" == "THEATER OPS" == "TheaterOps".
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
}
