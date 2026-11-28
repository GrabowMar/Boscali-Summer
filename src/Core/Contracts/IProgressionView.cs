namespace BoscaliSummer.Core.Contracts
{
    internal readonly struct PerkView
    {
        public const byte NoPrerequisite = 255;

        public const byte BlockNone = 0;

        public const byte BlockGrade = 1;

        public const byte BlockCap = 2;

        public const byte BlockPoints = 3;

        public readonly byte Id;

        public readonly string Group;

        public readonly string Branch;

        public readonly string Name;
        public readonly string Description;
        public readonly byte Cost;

        public readonly byte Prerequisite;

        public readonly byte Block;

        public readonly bool Unlocked;

        public readonly bool Affordable;

        public PerkView(
            byte id, string group, string branch, string name, string description, byte cost,
            byte prerequisite, byte block, bool unlocked, bool affordable)
        {
            Id = id;
            Group = group;
            Branch = branch;
            Name = name;
            Description = description;
            Cost = cost;
            Prerequisite = prerequisite;
            Block = block;
            Unlocked = unlocked;
            Affordable = affordable;
        }
    }

    internal interface IProgressionView
    {
        int Rank { get; }
        int Score { get; }
        int EarnedPoints { get; }
        int AvailablePoints { get; }

        int MaximumPoints { get; }
        bool UnlockPending { get; }

        int ScorePerPoint { get; }
        PerkView[] GetPerks();
        void RequestUnlock(byte perkId);

        int Grade(string lane);

        void SetViewOpen(bool open);
    }
}
