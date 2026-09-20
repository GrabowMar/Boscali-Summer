namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum ScopePage : byte { Threat, Shot, MissileCam, Approach, Wing, Strike, Dock, Objective, Systems, Cargo }

    internal static class CuePriority
    {
        public const int PageCount = 10;
        public static ushort Bit(ScopePage page) => (ushort)(1 << (int)page);
        public static bool Has(ushort mask, ScopePage page) => (mask & Bit(page)) != 0;
    }
}
