namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal enum CommanderStatus : byte
    {
        Active = 0,
        InTransit = 1,
        Disrupted = 2,
    }

    internal sealed class CommandSlot
    {
        public int Id;
        public int ParentId;
        public int Tier;
        public string Role;
        public string SiteName;
        public CommandPerson Person;
        public CommanderStatus Status;
        public float StatusUntil;

        public float AlertUntil = 0f;

        public CommandSlot(int id, int parentId, int tier, string role, string siteName)
        {
            Id = id; ParentId = parentId; Tier = tier; Role = role;
            SiteName = siteName ?? "FIELD HQ";
            StatusUntil = 0f;
        }
    }
}
