using System.Collections.Generic;

namespace BoscaliSummer.Features.Command.Domain
{
    internal sealed class StrOrdinals
    {
        public const int Max = 99;

        private readonly string[] tags = new string[Max + 1];
        private readonly Dictionary<string, int> byText = new Dictionary<string, int>();
        private readonly Dictionary<int, int> byNumber = new Dictionary<int, int>();
        private int next = 1;

        public StrOrdinals(string prefix)
        {
            tags[0] = "";
            for (int i = 1; i <= Max; i++) tags[i] = (prefix ?? "") + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public int Of(string key)
        {
            if (key == null) return 0;
            if (byText.TryGetValue(key, out int n)) return n;
            if (next > Max) return 0;
            byText[key] = next;
            return next++;
        }

        public int Of(int key)
        {
            if (byNumber.TryGetValue(key, out int n)) return n;
            if (next > Max) return 0;
            byNumber[key] = next;
            return next++;
        }

        public string Tag(int number) => number >= 0 && number <= Max ? tags[number] : "";

        public void Reset()
        {
            byText.Clear();
            byNumber.Clear();
            next = 1;
        }
    }
}
