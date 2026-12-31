using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

/// <summary>
/// Full contract of the strategic sector war engine: read the war snapshot, manage the commander seat,
/// deploy and command army groups across sectors, assign generals, fortify sectors, manage production,
/// and accept sortie contracts.
/// </summary>
internal interface IWarCommandPort
{
    bool Available { get; }
    int Revision { get; }
    int TopologyRevision { get; }
    int CountersRevision { get; }
    float GameTime { get; }
    WarSnapshotView Snapshot { get; }
    WarSnapshotView ViewerSnapshot { get; }
    bool TryGetZone(int zoneId, out WarZoneView zone);
    bool TryGetSector(int sectorId, out WarSectorView sector);
    bool TryGetSectorOfZone(int zoneId, out WarSectorView sector);
    bool TryGetPool(byte side, out WarPoolView pool);
    void ResetScene();
    bool IsClusteredGroundUnit(uint persistentId);

    byte LocalSide { get; }
    WarSeatView GetSeat(byte side);
    WarOrderResult TakeSeat();
    WarOrderResult ReleaseSeat();
    WarOrderResult AppointSeat(ulong playerId);
    WarOrderResult LockSeat(bool locked);

    WarStockpileUnitView[] ReadStockpile(byte side);
    WarGeneralView[] ReadGenerals(byte side);
    WarGroupTemplateStatusView[] ReadGroupTemplates(byte side);
    WarCategoryProductionView ReadCategoryProduction(byte side);
    WarEconomyTelemetryView ReadEconomyTelemetry(byte side);
    float GetOpsCostFactor(byte side);

    WarOrderResult DeployGroupInSector(WarGroupTemplate template, int sectorId, bool allowEmergencyBuy);
    WarOrderResult CommandGroupsToSector(int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance);
    WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId);
    WarOrderResult FortifySector(int sectorId);
    WarOrderResult AcceptContract(int contractId);
    WarOrderResult CancelContract(int contractId);
    WarOrderResult AdjustProduction(byte side, string outputKey, int delta);
    WarOrderResult SetCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints);
    WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset);
    void RequestResync();
}

internal interface IWarOpsPort
{
    IReadOnlyList<WarOpsSiteView> OpsSites { get; }
    IReadOnlyList<WarOpsBaseView> OpsBases { get; }
    int OpsRevision { get; }
    IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(byte side, int zoneId, int linkId, int unitId, float x, float z);
    WarOpsResult CallOpsAction(byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z);
    void PlanAiOps(byte side, int targetZoneId);
    bool TryGetOpsPoints(byte side, ulong playerId, out WarOpsOpView view);
    void OnContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind);
}

internal interface IWarOpsHostPort
{
    bool TrySpendPool(byte side, float cost);
    void AddOrUpdateEffect(WarEffectSpec spec);
    int RemoveEffectsBySource(string sourceId);
    void EmitOpsContract(byte side, int zoneId, string sourceLabel, float x, float z);
}
