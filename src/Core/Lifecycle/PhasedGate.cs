namespace BoscaliSummer.Core.Lifecycle
{
    internal struct PhasedGate
    {
        private float next;
        private bool armed;

        public bool Due(float now, float period, float offset, float align = 0f)
        {
            float step = align > 0f ? align : period;
            if (!armed || next > now + period) { armed = true; next = NextSlot(now, step, offset); }
            if (now < next) return false;
            next += period;
            if (next <= now) next = NextSlot(now, step, offset);
            return true;
        }

        public void Reset() { armed = false; next = 0f; }

        private static float NextSlot(float now, float step, float offset) =>
            offset + (float)System.Math.Ceiling((now - offset) / step) * step;
    }
}
