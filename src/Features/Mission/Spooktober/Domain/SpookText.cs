using System.Text;

namespace BoscaliSummer.Features.Spooktober.Domain
{
    internal static class SpookText
    {
        private const string Blocks = "##%:";

        public static string Glitch(string text, int seed, float amount)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                uint h = Hash(seed, i);
                bool swap = char.IsLetter(c) && (h % 1000u) / 1000f < amount;
                sb.Append(swap ? Blocks[(int)((h / 1000u) % (uint)Blocks.Length)] : c);
            }
            return sb.ToString();
        }

        private static uint Hash(int seed, int index)
        {
            unchecked
            {
                uint h = (uint)seed * 747796405u + (uint)index * 2891336453u + 12345u;
                h ^= h >> 15; h *= 2246822519u;
                h ^= h >> 13; h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }
    }
}
