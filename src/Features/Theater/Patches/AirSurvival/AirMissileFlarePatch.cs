using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Domain.AirSurvival;

namespace BoscaliSummer.Features.Theater.Patches.AirSurvival;

[HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.FixedUpdateState))]
internal static class AirMissileFlarePatch
{
    private sealed class FlareState
    {
        internal float NextCheck;
        internal float LastSeen;
        internal float LastFlare = -100f;
        internal readonly int[] RecentMissiles = new int[AirFlarePolicy.MaximumMissilesPerCheck];
        internal int RecentCount;
        internal int RecentCursor;
    }

    private static readonly Dictionary<int, FlareState> aircraftStates =
        new Dictionary<int, FlareState>(AirFlarePolicy.MaximumTrackedAircraft);
    private static float lastNow;

    internal static void Reset() { aircraftStates.Clear(); lastNow = 0f; }

    [HarmonyPostfix]
    private static void Postfix(Pilot pilot)
    {
        try
        {
            if (!MissionProfile.AllowsModule("air-survival")) return;
            Aircraft aircraft = pilot != null ? pilot.aircraft : null;
            if (aircraft == null || aircraft.Player != null || pilot.dead || pilot.playerControlled ||
                !aircraft.IsServer || !aircraft.LocalSim || aircraft.disabled ||
                pilot.currentState is not AIPilotCombatModes || !GameAccess.IsServer())
                return;

            float now = Time.timeSinceLevelLoad;
            if (now < lastNow) aircraftStates.Clear();
            lastNow = now;
            int id = aircraft.persistentID.GetHashCode();
            if (!aircraftStates.TryGetValue(id, out FlareState state))
            {
                if (aircraftStates.Count >= AirFlarePolicy.MaximumTrackedAircraft)
                {
                    int? stale = null;
                    foreach (KeyValuePair<int, FlareState> entry in aircraftStates)
                        if (now - entry.Value.LastSeen > 10f) { stale = entry.Key; break; }
                    if (stale.HasValue) aircraftStates.Remove(stale.Value);
                    if (aircraftStates.Count >= AirFlarePolicy.MaximumTrackedAircraft) return;
                }
                state = new FlareState();
                aircraftStates.Add(id, state);
            }
            state.LastSeen = now;
            if (now < state.NextCheck) return;
            state.NextCheck = now + AirFlarePolicy.CheckSeconds;

            if (!WingRosterState.TryIsMember(id, out bool isWingMember) || isWingMember ||
                WingRosterState.IsTaskExcluded(id) ||
                aircraft.countermeasureTrigger || aircraft.countermeasureManager == null)
                return;
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            List<Missile> missiles = warning != null ? warning.knownMissiles : null;
            if (missiles == null) return;
            if (missiles.Count == 0) { state.RecentCount = 0; return; }

            int count = Math.Min(missiles.Count, AirFlarePolicy.MaximumMissilesPerCheck);
            for (int i = 0; i < count; i++)
            {
                Missile missile = missiles[i];
                if (missile == null || missile.disabled || missile.targetID != aircraft.persistentID ||
                    missile.GetSeekerType() != "IR" || missile.rb == null || aircraft.rb == null)
                    continue;
                int missileId = missile.persistentID.GetHashCode();
                bool alreadyFlared = false;
                for (int j = 0; j < state.RecentCount; j++)
                    if (state.RecentMissiles[j] == missileId) { alreadyFlared = true; break; }
                if (alreadyFlared) continue;
                Vector3 relative = missile.transform.position - aircraft.transform.position;
                float distance = relative.magnitude;
                if (distance <= 0f) continue;
                float closing = -Vector3.Dot(relative / distance,
                    missile.rb.linearVelocity - aircraft.rb.linearVelocity);
                if (!AirFlarePolicy.ShouldPop(distance, closing,
                    aircraft.countermeasureManager.GetFlareAmmoProportion(),
                    aircraft.countermeasureTrigger, now - state.LastFlare)) continue;

                state.RecentMissiles[state.RecentCursor] = missileId;
                if (state.RecentCount < state.RecentMissiles.Length) state.RecentCount++;
                state.RecentCursor = (state.RecentCursor + 1) % state.RecentMissiles.Length;
                state.LastFlare = now;
                aircraft.countermeasureManager.PopFlares();
                return;
            }
        }
        catch (Exception e) { PatchGuard.Report("AirSurvival.Flare", e); }
    }
}
