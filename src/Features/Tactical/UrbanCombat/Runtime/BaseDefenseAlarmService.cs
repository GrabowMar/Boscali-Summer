using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal sealed class BaseDefenseAlarmService : MonoBehaviour, IBaseDefenseAlarmService, IUrbanSiegeView, ISceneService
    {
        private const float PollInterval = 2.0f;
        private const float AlertRadiusSq = 7500f * 7500f;
        private const float GroundAlertRadiusSq = 2500f * 2500f;
        private const float StrongpointRadiusSq = 7000f * 7000f;

        private float nextPoll;

        private static readonly List<Unit> scratchUnits = new List<Unit>(64);

        private string announcedBase;
        private bool hasApproachSummary;
        private UrbanZoneSummary approachSummary;

        public string ActiveAlertTicker { get; private set; } = string.Empty;
        public bool IsBaseUnderAttack { get; private set; }
        public event Action<UrbanSiegeEventKind, string, int> OnSiegeEvent;

        private void OnEnable() => ZoneGarrisonManager.SiegeEvent += HandleSiegeEvent;
        private void OnDisable() => ZoneGarrisonManager.SiegeEvent -= HandleSiegeEvent;

        private void HandleSiegeEvent(UrbanSiegeEventKind kind, string zoneName, int intact)
        {
            OnSiegeEvent?.Invoke(kind, zoneName, intact);
            if (!Application.isBatchMode && ModuleServices.TryGet(out IHudBoard board))
            {
                string zone = CleanName(zoneName);
                switch (kind)
                {
                    case UrbanSiegeEventKind.StrongpointCollapsed:
                        board.Notice("urban.siege", HudTone.Info, zone + " STRONGPOINT DESTROYED",
                            intact > 0 ? intact + (intact == 1 ? " NEST REMAINS" : " NESTS REMAIN") : "STRONGPOINTS CLEARED");
                        break;
                    case UrbanSiegeEventKind.BreachStarted:
                        board.Notice("urban.siege", HudTone.Info, zone + " BREACH UNDERWAY", "ASSAULT TEAM ON ROOFTOP");
                        break;
                    case UrbanSiegeEventKind.BreachCleared:
                        board.Notice("urban.siege", HudTone.Info, zone + " STRONGPOINT CAPTURED",
                            intact > 0 ? intact + " ENEMY REMAINING" : "CITY STRONGPOINTS CLEARED");
                        break;
                    case UrbanSiegeEventKind.StrongpointSurrendered:
                        board.Notice("urban.siege", HudTone.Info, zone + " POCKET SURRENDERED", "GARRISON COLLAPSED");
                        break;
                    case UrbanSiegeEventKind.CityCleared:
                        board.Notice("urban.siege", HudTone.Info, zone + " SECTOR OPEN", "ALL URBAN STRONGPOINTS CLEARED");
                        break;
                }
            }
        }

        public void ResetForScene()
        {
            nextPoll = 0f;
            scratchUnits.Clear();
            ActiveAlertTicker = string.Empty;
            IsBaseUnderAttack = false;
            hasApproachSummary = false;
            approachSummary = default;
            announcedBase = null;
        }

        bool IUrbanSiegeView.TryGetApproachStatus(out UrbanZoneSummary summary)
        {
            summary = approachSummary;
            return hasApproachSummary;
        }

        bool IUrbanSiegeView.TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary)
        {
            summary = default;
            if (FactionRegistry.airbaseLookup == null || FactionRegistry.airbaseLookup.Count == 0) return false;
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

        void IUrbanSiegeView.CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer) =>
            ZoneGarrisonManager.CopyStrongpointPips(viewer, buffer);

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
            return new UrbanZoneSummary(CleanName(ab.NetworknetworkUniqueName ?? ab.name), tier, intact, initial,
                floor, def, armor, breaches, hostile, contested);
        }

        private static string CleanName(string raw) =>
            string.IsNullOrEmpty(raw) ? "AIRFIELD" : raw.Replace("(Clone)", "").Trim().ToUpperInvariant();

        private void Update()
        {
            float now = Time.timeSinceLevelLoad;
            if (now < nextPoll) return;
            nextPoll = now + PollInterval;

            EvaluateThreats();
        }

        private void EvaluateThreats()
        {
            if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.NetworkHQ == null)
            {
                ActiveAlertTicker = string.Empty;
                IsBaseUnderAttack = false;
                hasApproachSummary = false;
                return;
            }

            if (FactionRegistry.airbaseLookup.Count == 0)
            {
                ActiveAlertTicker = string.Empty;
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
                            threatenedBase = airbase;
                            break;
                        }
                    }
                    else if (craft is GroundVehicle)
                    {
                        float distSq = (craft.transform.position - basePos).sqrMagnitude;
                        if (distSq <= GroundAlertRadiusSq)
                        {
                            threatenedBase = airbase;
                            break;
                        }
                    }
                }

                if (threatenedBase != null) break;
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
                if (tier < 1 && nests < 1) continue;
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
                string baseName = CleanName(threatenedBase.name);
                ActiveAlertTicker = $"[BASE ALERT // {baseName} UNDER INGRESS THREAT · SCRAMBLE SQUADRON]";

                if (!IsBaseUnderAttack || announcedBase != baseName)
                {
                    announcedBase = baseName;
                    if (ModuleServices.TryGet(out IHudBoard board)) board.Notice("base", HudTone.Warning, "BASE UNDER ATTACK - " + baseName, "SCRAMBLE SQUADRON");
                }
                IsBaseUnderAttack = true;
                return;
            }

            if (hasApproachSummary)
            {
                string hold = approachSummary.IntactStrongpoints == 1 ? "NEST HOLDS" : "NESTS HOLD";
                ActiveAlertTicker = $"[STRONGPOINTS // {approachSummary.AirbaseName} GARRISONED - {approachSummary.IntactStrongpoints} {hold} {approachSummary.SiegeFloor * 100f:0}% · DEF x{approachSummary.DefenseMultiplier:0.#}]";
                IsBaseUnderAttack = false;
            }
            else
            {
                ActiveAlertTicker = string.Empty;
                IsBaseUnderAttack = false;
            }
        }
    }
}
