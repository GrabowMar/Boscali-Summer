using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

/// <summary>
/// Full contract of the strategic war engine: read the war snapshot, take the commander seat, order groups, air packages
/// and production, and accept contracts.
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
    bool TryGetPool(byte side, out WarPoolView pool);
    void ResetScene();
    bool IsClusteredGroundUnit(uint persistentId);

    byte LocalSide { get; }
    WarSeatView GetSeat(byte side);
    WarOrderResult TakeSeat();
    WarOrderResult ReleaseSeat();
    WarOrderResult AppointSeat(ulong playerId);
    WarOrderResult SetSeatLocked(bool locked);
    WarOrderPreview PreviewOrder(WarOrder order);
    WarOrderResult SubmitOrder(WarOrder order);

    WarStockpileUnitView[] ReadStockpile(byte side);
    WarBrigadeTemplateStatusView[] ReadBrigadeTemplates(byte side);
    WarGeneralView[] ReadGenerals(byte side);
    WarIntelFowView ReadIntelFow(byte side);
    WarOrderResult DeployBrigade(WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy);
    WarOrderResult CommandBrigade(int brigadeId, WarBrigadeMission mission, int targetId, WarBrigadeStance stance, float microX, float microZ, int focusUnitId);
    WarOrderResult RejoinFront(int brigadeId);
    WarOrderResult DrawFrontLine(int frontIdOrZero, bool isFallback, WarPoint[] points);
    WarOrderResult DeleteFrontLine(int frontId);
    WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId);
    WarOrderResult FortifyZone(int zoneId);

    WarGroupTemplateStatusView[] ReadGroupTemplates(byte side);
    WarOrderResult DeployGroup(WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy);
    WarOrderResult CommandGroups(int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance);
    WarAirDoctrineView ReadAirDoctrine(byte side);
    WarOrderResult LaunchAirPackage(WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size);
    WarOrderResult SetAirDoctrine(byte side, WarAirPriority priority, WarFormationSize size);
    WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset);

    WarCategoryProductionView ReadCategoryProduction(byte side);
    WarOrderResult AdjustCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints);
    WarEconomyTelemetryView ReadEconomyTelemetry(byte side);
    WarFocusTreeView ReadFocusTree(byte side);
    WarOrderResult StartFocus(byte side, int focusId);

    float GetMorale(byte side);
    WarDoctrine GetDoctrine(byte side);
    WarOrderResult SetDoctrine(byte side, WarDoctrine doctrine);
    float GetOpsCostFactor(byte side);
    WarOrderResult AcceptContract(int contractId);
    WarOrderResult CancelContract(int contractId);
}

internal interface IWarOpsPort
{
    IReadOnlyList<WarOpsSiteView> OpsSites { get; }
    IReadOnlyList<WarOpsBaseView> OpsBases { get; }
    int OpsRevision { get; }
    IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(byte side, int zoneId, int linkId, int unitId, float x, float z);
    WarOpsResult CallOpsAction(byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z);
    void PlanAiOps(byte side, int frontId, int targetZoneId);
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
