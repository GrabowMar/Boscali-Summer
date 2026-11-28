using System.Text;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class LogRows
    {
        internal static string Words(string pascal)
        {
            var sb = new StringBuilder(pascal.Length + 4);
            for (int i = 0; i < pascal.Length; i++)
            {
                char c = pascal[i];
                if (char.IsUpper(c) && i > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
