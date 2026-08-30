namespace BoscaliSummer.Core.Contracts
{
    internal enum CommanderLogTone : byte
    {
        Staff = 0,
        Economy = 1,
        Order = 2,
        Contact = 3,
        Loss = 4,
        Alert = 5,
    }

    internal sealed class CommanderLogLine
    {
        public int TargetId { get; }
        public CommanderLogTone Tone { get; }
        public string Text { get; }
        public float Age { get; }

        public CommanderLogLine(int targetId, CommanderLogTone tone, string text, float age)
        {
            TargetId = targetId;
            Tone = tone;
            Text = text ?? "";
            Age = age;
        }
    }
}
