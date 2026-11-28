namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal readonly struct GroundOperation
    {
        internal readonly int Id;
        internal readonly string Key, Label;
        internal readonly BoscaliSummer.Core.Contracts.TheaterOpKind Kind;
        internal readonly float X, Z, StartedAt;
        internal GroundOperation(int id, string key, string label, BoscaliSummer.Core.Contracts.TheaterOpKind kind, float x, float z, float startedAt)
        { Id = id; Key = key; Label = label; Kind = kind; X = x; Z = z; StartedAt = startedAt; }
    }

    internal readonly struct GroundFront
    {
        internal readonly string Key, Label;
        internal readonly float X, Z;
        internal GroundFront(string key, string label, float x, float z) { Key = key; Label = label; X = x; Z = z; }
    }

    internal interface IGroundWarSource
    {
        bool TryGetOperation(FactionHQ hq, out GroundOperation operation);

        int CopyFronts(FactionHQ hq, System.Collections.Generic.List<GroundFront> into);
    }
}
