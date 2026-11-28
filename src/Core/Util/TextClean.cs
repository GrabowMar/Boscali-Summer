using System.Text;

namespace BoscaliSummer.Core.Util
{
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
    }
}
