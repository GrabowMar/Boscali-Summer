using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

internal readonly struct OpsActionContext
{
    public readonly OpsService Service;
    public readonly byte Side;
    public readonly FactionHQ OwnerHq;
    public readonly OpsActionDef Def;
    public readonly OpsSiteRecord Site;
    public readonly Unit SiteUnit;
    public readonly int ZoneId;
    public readonly int LinkId;
    public readonly int UnitId;
    public readonly float TargetX;
    public readonly float TargetZ;
    public readonly float TargetRadiusM;
    public readonly string TargetName;
    public readonly float GameTime;
    public readonly float Now;
    public readonly bool IsAi;
    public readonly string SourceId;

    public OpsActionContext(
        OpsService service,
        byte side,
        FactionHQ ownerHq,
        in OpsActionDef def,
        OpsSiteRecord site,
        Unit siteUnit,
        int zoneId,
        int linkId,
        int unitId,
        float targetX,
        float targetZ,
        float targetRadiusM,
        string targetName,
        float gameTime,
        float now,
        bool isAi,
        string sourceId)
    {
        Service = service;
        Side = side;
        OwnerHq = ownerHq;
        Def = def;
        Site = site;
        SiteUnit = siteUnit;
        ZoneId = zoneId;
        LinkId = linkId;
        UnitId = unitId;
        TargetX = targetX;
        TargetZ = targetZ;
        TargetRadiusM = targetRadiusM;
        TargetName = targetName ?? string.Empty;
        GameTime = gameTime;
        Now = now;
        IsAi = isAi;
        SourceId = sourceId ?? string.Empty;
    }
}

/// <summary>
/// What each OPS branch (Fires, Space, Cyber, SOF) implements to run its missions: start one, tick, reset, and react when
/// the site running it is lost.
/// </summary>
internal interface IOpsFamilyHandler
{
    WarOpsFamily Family { get; }
    void Initialize(OpsService ops);
    void Tick(float dt, float now);
    void Reset();
    bool TryExecute(OpsActionContext ctx, out string causalSentence);
    void OnSiteDestroyed(int siteId);
}
