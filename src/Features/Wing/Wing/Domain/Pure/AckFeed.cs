namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal struct AckLine
    {
        public float Time;
        public string Who, What, Reason;
        public bool Accepted;

        public string Chip() => Accepted
            ? (Who + " WILCO · " + (What ?? "")).Trim()
            : (Who + " UNABLE · " + (string.IsNullOrEmpty(Reason) ? "REFUSED" : Reason.ToUpperInvariant())).Trim();
    }

    internal sealed class AckFeed
    {
        public const int Capacity = 16, MaxChips = 2;
        public const float ChipSeconds = 3f;

        private readonly AckLine[] ring = new AckLine[Capacity];
        private int head, count;

        public int Count => count;

        public void Clear()
        {
            System.Array.Clear(ring, 0, Capacity);
            head = count = 0;
        }

        public void Push(float time, string who, string what, bool accepted, string reason)
        {
            ring[head] = new AckLine { Time = time, Who = who ?? "", What = what, Accepted = accepted, Reason = reason };
            head = (head + 1) % Capacity;
            if (count < Capacity) count++;
        }

        public AckLine Newest(int i) => i < 0 || i >= count ? default : ring[(head - 1 - i + Capacity * 2) % Capacity];

        public int Chips(float now, AckLine[] into)
        {
            if (into == null) return 0;
            int n = 0;
            for (int i = 0; i < count && n < into.Length && n < MaxChips; i++)
            {
                AckLine l = Newest(i);
                if (now - l.Time > ChipSeconds) break;
                into[n++] = l;
            }
            return n;
        }
    }

    internal static class AckWords
    {
        public static string Who(byte kind, int element, int firstNumber, int memberCount)
        {
            if (kind == 1 && element >= 0 && element < 4) return ((char)('A' + element)).ToString();
            if (kind != 2) return "WING";
            if (firstNumber <= 0) return memberCount + " AC";
            return "#" + firstNumber + (memberCount > 1 ? " +" + (memberCount - 1) : "");
        }
    }
}
