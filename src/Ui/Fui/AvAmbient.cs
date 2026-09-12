using System;

namespace BoscaliSummer.Ui.Fui
{
    public static class AvAmbient
    {
        public const int Lines = 3;

        public static Func<int, string> Status;

        internal static string Line(int index)
        {
            if (Status == null) return "";
            try { return Status(index) ?? ""; }
            catch (Exception) { Status = null; return ""; }
        }
    }
}
