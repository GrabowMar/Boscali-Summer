namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal sealed class LampChange
    {
        public const float Seconds = 2.5f;
        private const int Slots = 16;

        private readonly LampState[] last = new LampState[Slots];
        private readonly float[] changedAt = new float[Slots];
        private readonly bool[] seen = new bool[Slots];

        public bool Recent(int index, LampState state, float now)
        {
            if ((uint)index >= Slots) return false;
            if (!seen[index]) { seen[index] = true; last[index] = state; changedAt[index] = float.NegativeInfinity; return false; }
            if (last[index] != state) { last[index] = state; changedAt[index] = now; }
            return now - changedAt[index] < Seconds;
        }

        public void Forget(int index)
        {
            if ((uint)index < Slots) seen[index] = false;
        }

        public void Reset() => System.Array.Clear(seen, 0, Slots);
    }
}
