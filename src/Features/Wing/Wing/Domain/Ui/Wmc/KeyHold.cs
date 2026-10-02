namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal sealed class KeyHold
    {
        public const int Field = 0, Map = 1;

        private int owners, releaseAt = -1;

        public void Set(int owner, bool on, int frame, bool now = false)
        {
            int bit = 1 << owner;
            if (on)
            {
                owners |= bit;
                releaseAt = -1;
                return;
            }
            if ((owners & bit) == 0) return;
            owners &= ~bit;
            if (owners == 0) releaseAt = now ? frame : frame + 1;
        }

        public void Clear()
        {
            owners = 0;
            releaseAt = -1;
        }

        public bool Held(int frame) => owners != 0 || (releaseAt >= 0 && frame < releaseAt);
    }
}
