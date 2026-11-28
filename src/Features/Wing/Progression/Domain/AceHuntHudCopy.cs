namespace BoscaliSummer.Features.Progression.Domain
{
    internal static class AceHuntHudCopy
    {
        public static string Flight(string wingName, int alive, int members)
        {
            string wing = string.IsNullOrEmpty(wingName) ? "" : wingName.ToUpperInvariant();
            string up = members > 0 ? alive + "/" + members : "";
            return wing.Length > 0 && up.Length > 0 ? wing + " · " + up : wing + up;
        }

        public static string Line(string flight, string range)
        {
            string line = flight ?? "";
            if (!string.IsNullOrEmpty(range)) line += (line.Length > 0 ? " · " : "") + range;
            return line;
        }
    }
}
