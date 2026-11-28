using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal sealed class CommandLog
    {
        public const int Capacity = 6;
        public const int MaximumText = 96;

        private readonly CommandLogEntry[] entries = new CommandLogEntry[Capacity];
        private int head;
        private int count;

        public int Count => count < Capacity ? count : Capacity;

        public void Append(int targetId, CommanderLogTone tone, string text, float time)
        {
            entries[head] = new CommandLogEntry
            {
                TargetId = targetId,
                Tone = tone,
                Text = Bounded(text),
                Time = time,
            };
            head = (head + 1) % Capacity;
            if (count < Capacity) count++;
        }

        public CommandLogEntry this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) return default;
                int at = (head - 1 - index) % Capacity;
                return entries[at < 0 ? at + Capacity : at];
            }
        }

        public static string Bounded(string text) =>
            string.IsNullOrEmpty(text) ? ""
            : text.Length > MaximumText ? text.Substring(0, MaximumText)
            : text;
    }

    internal struct CommandLogEntry
    {
        public int TargetId;
        public CommanderLogTone Tone;
        public string Text;
        public float Time;
    }
}
