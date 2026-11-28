namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal sealed class CapacitorTrend
    {
        public const float WindowS = 0.45f;
        private const int Size = 12;

        private readonly float[] time = new float[Size], kj = new float[Size];
        private int count, head;

        public void Reset() { count = head = 0; }

        public float Push(float now, float kJ)
        {
            if (count > 0 && now < time[(head + Size - 1) % Size]) Reset();
            time[head] = now;
            kj[head] = kJ;
            head = (head + 1) % Size;
            if (count < Size) count++;
            for (int back = 2; back <= count; back++)
            {
                int i = (head + Size - back) % Size;
                float age = now - time[i];
                if (age >= WindowS) return (kJ - kj[i]) / age;
            }
            return 0f;
        }
    }
}
