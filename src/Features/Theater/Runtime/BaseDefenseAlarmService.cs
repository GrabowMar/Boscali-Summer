using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Warns the local player with BASE UNDER ATTACK when enemies near a friendly airbase, posts strongpoint and breach
/// notices, and sums up a zone's garrison for the HUD.
/// </summary>
internal sealed class BaseDefenseAlarmService : TheaterState.IUrbanSiegeHandler, ISceneService
{
    internal static BaseDefenseAlarmService Active { get; private set; }

    internal const float PollInterval = 2.0f;
    private const float AlertRadiusSq = 7500f * 7500f;
    private const float GroundAlertRadiusSq = 2500f * 2500f;
    private const float StrongpointRadiusSq = 7000f * 7000f;

    private static readonly List<Unit> scratchUnits = new List<Unit>(64);

    private readonly BaseAlarmMemory alarms = new BaseAlarmMemory();
    private bool hasApproachSummary;
    private UrbanZoneSummary approachSummary;
    private int lastTickerMode;
    private string lastTickerBaseName;
    private int lastTickerIntact = -1;
    private int lastTickerFloorPct = -1;
    private int lastTickerDefTenths = -1;

    public string ActiveAlertTicker { get; private set; } = string.Empty;
    public bool IsBaseUnderAttack { get; private set; }
    public event Action<UrbanSiegeEventKind, string, int, FactionHQ> OnSiegeEvent;

    internal void Bind()
    {
        Active = this;
        ZoneGarrisonManager.SiegeEvent += HandleSiegeEvent;
    }

    internal void Unbind()
    {
        ZoneGarrisonManager.SiegeEvent -= HandleSiegeEvent;
        ResetForScene();
        OnSiegeEvent = null;
        if (ReferenceEquals(Active, this)) Active = null;
    }

    private void HandleSiegeEvent(UrbanSiegeEventKind kind, string zoneName, int intact, FactionHQ defender)
    {
        OnSiegeEvent?.Invoke(kind, zoneName, intact, defender);
        // shortcut: two sides fight, so strongpoints that are not ours are the enemy's; a third faction needs the attacker too.
        if (Application.isBatchMode || !HudBus.Bound || !GameAccess.TryGetLocalFaction(out FactionHQ local)) return;
        bool ours = defender == local;
        string zone = MapName(zoneName);
        string left = ours
            ? intact > 0 ? intact + " OF OURS " + (intact == 1 ? "HOLDS" : "HOLD") : "NONE OF OURS LEFT"
            : intact > 0 ? intact + (intact == 1 ? " ENEMY NEST REMAINS" : " ENEMY NESTS REMAIN") : "ENEMY STRONGPOINTS CLEARED";
        HudTone tone = ours ? HudTone.Caution : HudTone.Info;
        switch (kind)
        {
            case UrbanSiegeEventKind.StrongpointCollapsed:
                HudBus.Notice("urban.siege", tone, zone + (ours ? ": OUR" : ": ENEMY") + " STRONGPOINT DESTROYED", left);
                break;
            case UrbanSiegeEventKind.BreachStarted:
                HudBus.Notice("urban.siege", tone, zone + (ours ? ": ENEMY BREACHING US" : ": OUR BREACH UNDERWAY"),
                    ours ? "ENEMY TEAM ON OUR ROOFTOP" : "OUR TEAM ON THE ROOFTOP");
                break;
            case UrbanSiegeEventKind.BreachCleared:
                HudBus.Notice("urban.siege", tone, zone + (ours ? ": WE LOST A STRONGPOINT" : ": ENEMY STRONGPOINT CAPTURED"), left);
                break;
            case UrbanSiegeEventKind.StrongpointSurrendered:
                HudBus.Notice("urban.siege", tone, zone + (ours ? ": OUR" : ": ENEMY") + " POCKET SURRENDERED", "GARRISON COLLAPSED");
                break;
            case UrbanSiegeEventKind.CityCleared:
                HudBus.Notice("urban.siege", tone, zone + (ours ? ": OUR STRONGPOINTS LOST" : ": SECTOR OPEN"),
                    ours ? "THE ENEMY CAN TAKE IT" : "ALL ENEMY STRONGPOINTS CLEARED");
                break;
        }
    }

    public void ResetForScene()
    {
        scratchUnits.Clear();
        ActiveAlertTicker = string.Empty;
        IsBaseUnderAttack = false;
        hasApproachSummary = false;
        approachSummary = default;
        lastTickerMode = 0;
        lastTickerBaseName = null;
        lastTickerIntact = -1;
        lastTickerFloorPct = -1;
        lastTickerDefTenths = -1;
        alarms.Reset();
    }

    public bool TryGetApproachStatus(out UrbanZoneSummary summary)
    {
        summary = approachSummary;
        return hasApproachSummary && MissionProfile.AllowsModule("urban-combat");
    }

    public bool TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary)
    {
        summary = default;
        if (!MissionProfile.AllowsModule("urban-combat") ||
            FactionRegistry.airbaseLookup == null || FactionRegistry.airbaseLookup.Count == 0) return false;
        Vector3 local = point.ToLocalPosition();
        Airbase best = null;
        float bestSq = float.MaxValue;
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || ab.AttachedAirbase) continue;
            Vector3 c = ab.center != null ? ab.center.position : ab.transform.position;
            float r = Mathf.Max(((ICapturable)ab).CaptureRange, 1200f);
            Vector3 d = c - local;
            d.y = 0f;
            if (d.sqrMagnitude <= r * r && d.sqrMagnitude < bestSq)
            {
                bestSq = d.sqrMagnitude;
                best = ab;
            }
        }
        if (best == null) return false;
        summary = BuildSummary(best, viewer);
        return true;
    }

    public void CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer)
    {
        if (MissionProfile.AllowsModule("urban-combat"))
            ZoneGarrisonManager.CopyStrongpointPips(viewer, buffer);
    }

    private static UrbanZoneSummary BuildSummary(Airbase ab, FactionHQ viewer)
    {
        int tier = ZoneGarrisonManager.TierFor(ab);
        int intact = ZoneGarrisonManager.IntactNestsFor(ab);
        int initial = ZoneGarrisonManager.InitialNestsFor(ab);
        float scale = ZoneGarrisonManager.SiegeScale;
        float floor = ab.CurrentHQ != null ? SiegeMath.SiegeFloor(tier, intact, initial, scale) : 0f;
        float def = ab.CurrentHQ != null ? SiegeMath.DefenseMultiplier(tier, intact, scale) : 1f;
        float armor = ZoneGarrisonManager.ArmorActive ? SiegeMath.ArmorMultiplier(tier, scale) : 1f;
        int breaches = ZoneGarrisonManager.ActiveBreachesFor(ab);
        bool hostile = viewer != null && ab.CurrentHQ != null && ab.CurrentHQ != viewer;
        bool contested = ab.capture != null && ab.capture.controlBalance < 0.99f;
        return new UrbanZoneSummary(MapName(ab), tier, intact, initial,
            floor, def, armor, breaches, hostile, contested);
    }

    private static string MapName(Airbase field) => MfdAirbaseFormatter.Format(field).ToUpperInvariant();

    // Siege events carry the airfield's internal name.
    private static string MapName(string key) => key != null && FactionRegistry.airbaseLookup != null && FactionRegistry.airbaseLookup.TryGetValue(key, out Airbase field)
        ? MapName(field) : MfdAirbaseFormatter.FormatRaw(key).ToUpperInvariant();

    internal void Poll()
    {
        if (!MissionProfile.AllowsModule("urban-combat"))
        {
            if (IsBaseUnderAttack || hasApproachSummary || ActiveAlertTicker.Length > 0) ResetForScene();
            return;
        }
        EvaluateThreats();
    }

    private void EvaluateThreats()
    {
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft local, allowEjected: true) || local.NetworkHQ == null)
        {
            ActiveAlertTicker = string.Empty;
            lastTickerMode = 0;
            IsBaseUnderAttack = false;
            hasApproachSummary = false;
            return;
        }

        if (FactionRegistry.airbaseLookup.Count == 0)
        {
            ActiveAlertTicker = string.Empty;
            lastTickerMode = 0;
            IsBaseUnderAttack = false;
            hasApproachSummary = false;
            return;
        }

        FactionHQ friendlyHq = local.NetworkHQ;
        Airbase threatenedBase = null;

        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.CurrentHQ != friendlyHq) continue;

            Vector3 basePos = airbase.center != null ? airbase.center.position : airbase.transform.position;
            GlobalPosition baseGlobal = basePos.ToGlobalPosition();

            bool threatened = false;
            scratchUnits.Clear();
            BattlefieldGrid.GetUnitsInRangeNonAlloc(baseGlobal, 7500f, scratchUnits);

            for (int u = 0; u < scratchUnits.Count; u++)
            {
                Unit craft = scratchUnits[u];
                if (craft == null || craft.disabled || craft.NetworkHQ == null || craft.NetworkHQ == friendlyHq)
                    continue;

                if (craft is Aircraft || craft is Missile)
                {
                    float distSq = (craft.transform.position - basePos).sqrMagnitude;
                    if (distSq <= AlertRadiusSq)
                    {
                        threatened = true;
                        break;
                    }
                }
                else if (craft is GroundVehicle)
                {
                    float distSq = (craft.transform.position - basePos).sqrMagnitude;
                    if (distSq <= GroundAlertRadiusSq)
                    {
                        threatened = true;
                        break;
                    }
                }
            }

            if (!threatened) continue;
            if (threatenedBase == null) threatenedBase = airbase;
            if (alarms.Threatened(airbase.name, Time.timeSinceLevelLoad) && HudBus.Bound)
                HudBus.Notice("base", HudTone.Warning, "BASE UNDER ATTACK · " + MapName(airbase), "SCRAMBLE SQUADRON");
        }

        // Always compute nearest garrisoned enemy/contested urban zone independently of friendly base alarms.
        Airbase strongpointBase = null;
        float bestStrongpointSq = StrongpointRadiusSq;
        Vector3 localPos = local.transform.position;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.AttachedAirbase || airbase.CurrentHQ == null) continue;
            bool hostile = airbase.CurrentHQ != friendlyHq;
            bool contested = airbase.capture != null && airbase.capture.controlBalance < 0.99f;
            if (!hostile && !contested) continue;

            Vector3 basePos = airbase.center != null ? airbase.center.position : airbase.transform.position;
            Vector3 d = localPos - basePos;
            d.y = 0f;
            if (d.sqrMagnitude > bestStrongpointSq) continue;
            int tier = ZoneGarrisonManager.TierFor(airbase);
            int nests = ZoneGarrisonManager.IntactNestsFor(airbase);
            if (nests < 1) continue;
            bestStrongpointSq = d.sqrMagnitude;
            strongpointBase = airbase;
        }

        if (strongpointBase != null)
        {
            approachSummary = BuildSummary(strongpointBase, friendlyHq);
            hasApproachSummary = true;
        }
        else
        {
            hasApproachSummary = false;
            approachSummary = default;
        }

        if (threatenedBase != null)
        {
            string baseName = MapName(threatenedBase);
            if (lastTickerMode != 1 || !string.Equals(lastTickerBaseName, baseName, StringComparison.Ordinal))
            {
                lastTickerMode = 1;
                lastTickerBaseName = baseName;
                ActiveAlertTicker = $"[BASE ALERT // {baseName} UNDER INGRESS THREAT · SCRAMBLE SQUADRON]";
            }
            IsBaseUnderAttack = true;
            return;
        }

        if (hasApproachSummary)
        {
            int floorPct = Mathf.RoundToInt(approachSummary.SiegeFloor * 100f);
            int defTenths = Mathf.RoundToInt(approachSummary.DefenseMultiplier * 10f);
            if (lastTickerMode != 2 ||
                !string.Equals(lastTickerBaseName, approachSummary.AirbaseName, StringComparison.Ordinal) ||
                lastTickerIntact != approachSummary.IntactStrongpoints ||
                lastTickerFloorPct != floorPct ||
                lastTickerDefTenths != defTenths)
            {
                lastTickerMode = 2;
                lastTickerBaseName = approachSummary.AirbaseName;
                lastTickerIntact = approachSummary.IntactStrongpoints;
                lastTickerFloorPct = floorPct;
                lastTickerDefTenths = defTenths;
                string hold = approachSummary.IntactStrongpoints == 1 ? "NEST HOLDS" : "NESTS HOLD";
                ActiveAlertTicker = $"[STRONGPOINTS // {approachSummary.AirbaseName} GARRISONED · {approachSummary.IntactStrongpoints} {hold} {approachSummary.SiegeFloor * 100f:0}% · DEF x{approachSummary.DefenseMultiplier:0.#}]";
            }
            IsBaseUnderAttack = false;
        }
        else
        {
            if (lastTickerMode != 0)
            {
                lastTickerMode = 0;
                ActiveAlertTicker = string.Empty;
            }
            IsBaseUnderAttack = false;
        }
    }
}
