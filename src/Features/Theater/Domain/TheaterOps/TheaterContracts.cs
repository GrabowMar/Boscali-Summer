using System;

namespace BoscaliSummer.Features.Theater.Domain.TheaterOps;

internal struct WarPolicy
{
    public TheaterWarPosture Floor, Ceiling;
    public float Defence;
    public int Jets;
    public float Skill;

    public static WarPolicy Vanilla => new WarPolicy
    {
        Floor = TheaterWarPosture.Cautious,
        Ceiling = TheaterWarPosture.Bold,
        Defence = 1f,
        Skill = 1f,
    };
}

internal readonly struct OperationFocus
{
    public readonly int OperationId;
    public readonly FocusRole Role;
    public readonly string AnchorKey;
    public readonly string Label;
    public readonly float X, Z;
    public readonly float Radius;

    public OperationFocus(int operationId, FocusRole role, string anchorKey, string label, float x, float z, float radius)
    {
        OperationId = operationId;
        Role = role;
        AnchorKey = anchorKey ?? string.Empty;
        Label = label ?? string.Empty;
        X = x;
        Z = z;
        Radius = radius;
    }

    public bool IsLive => OperationId > 0;

    public bool Covers(int operationId, string anchorKey) =>
        OperationId > 0 && operationId > 0 &&
        (operationId == OperationId || (!string.IsNullOrEmpty(anchorKey) && string.Equals(anchorKey, AnchorKey, StringComparison.Ordinal)));
}

internal readonly struct SortieOutcome
{
    public readonly int FactionId;
    public readonly int ContractId;
    public readonly string Title;
    public readonly int OperationId;
    public readonly string AnchorKey;
    public readonly float X, Z;
    public readonly string Pilot;
    public readonly bool ByWing;

    public SortieOutcome(int factionId, int contractId, string title, int operationId, string anchorKey,
        float x, float z, string pilot, bool byWing)
    {
        FactionId = factionId;
        ContractId = contractId;
        Title = title ?? string.Empty;
        OperationId = operationId;
        AnchorKey = anchorKey ?? string.Empty;
        X = x;
        Z = z;
        Pilot = pilot ?? string.Empty;
        ByWing = byWing;
    }
}
