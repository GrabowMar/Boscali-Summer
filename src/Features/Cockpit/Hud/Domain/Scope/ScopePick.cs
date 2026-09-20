namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class ScopePick
    {
        public static bool RwrOpen(ushort liveMask, bool missileInbound) => missileInbound || CuePriority.Has(liveMask, ScopePage.Threat);

        public static bool Fires(ushort liveMask, out ScopePage host)
        {
            if (CuePriority.Has(liveMask, ScopePage.Shot)) host = ScopePage.Shot;
            else if (CuePriority.Has(liveMask, ScopePage.Strike)) host = ScopePage.Strike;
            else { host = ScopePage.Threat; return false; }
            return true;
        }

        public static bool Route(ushort liveMask, out ScopePage face)
        {
            if (CuePriority.Has(liveMask, ScopePage.Approach)) face = ScopePage.Approach;
            else if (CuePriority.Has(liveMask, ScopePage.Dock)) face = ScopePage.Dock;
            else if (CuePriority.Has(liveMask, ScopePage.Cargo)) face = ScopePage.Cargo;
            else if (CuePriority.Has(liveMask, ScopePage.Objective)) face = ScopePage.Objective;
            else { face = ScopePage.Threat; return false; }
            return true;
        }
    }
}
