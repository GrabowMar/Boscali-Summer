using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed partial class UrbanBattleDirector
    {
        private readonly SmokeColumns smokeColumns = new SmokeColumns();
        private readonly FirefightAudio firefightAudio = new FirefightAudio();
        private readonly List<Building> smokeNestScratch = new List<Building>(SmokeColumns.MaxColumns);
        private readonly List<int> smokeStageScratch = new List<int>(SmokeColumns.MaxColumns);
        private float nextSmokeSyncAt;

        partial void ClearAudioAndSmoke()
        {
            smokeColumns.StopAll();
            firefightAudio.StopAll();
            smokeNestScratch.Clear();
            smokeStageScratch.Clear();
            nextSmokeSyncAt = 0f;
        }

        partial void ReleaseStage6()
        {
            smokeColumns.Release();
            firefightAudio.Release();
        }

        partial void TickAudioAndSmoke(float now, Vector3 camGlobal)
        {
            if (now >= nextSmokeSyncAt)
            {
                nextSmokeSyncAt = now + 1f;
                smokeNestScratch.Clear();
                smokeStageScratch.Clear();
                for (int zi = 0; zi < activeZones.Count && smokeNestScratch.Count < SmokeColumns.MaxColumns; zi++)
                {
                    ZoneState z = activeZones[zi];
                    for (int n = 0; n < z.Nests.Count && smokeNestScratch.Count < SmokeColumns.MaxColumns; n++)
                    {
                        Building nest = z.Nests[n];
                        if (nest == null || nest.disabled) continue;
                        if (nest.TryGetComponent(out OccupiedBuildingMarking mark) && mark.Stage >= 1)
                        {
                            smokeNestScratch.Add(nest);
                            smokeStageScratch.Add(mark.Stage);
                        }
                    }
                }
                smokeColumns.Sync(smokeNestScratch, smokeStageScratch);
                smokeNestScratch.Clear();
                smokeStageScratch.Clear();
            }

            Vector3 originShift = new GlobalPosition(0f, 0f, 0f).ToLocalPosition();
            bool audioOn = urban != null && urban.WarzoneAudio.Value;
            ZoneState z0 = activeZones.Count > 0 ? activeZones[0] : null;
            ZoneState z1 = activeZones.Count > 1 ? activeZones[1] : null;
            firefightAudio.Sync(
                audioOn,
                camGlobal,
                originShift,
                z0 != null ? z0.CenterGlobal : Vector3.zero, z0 != null ? z0.Heat : 0f, z0 != null ? z0.Stage : BattleStage.Quiet, z0 != null,
                z1 != null ? z1.CenterGlobal : Vector3.zero, z1 != null ? z1.Heat : 0f, z1 != null ? z1.Stage : BattleStage.Quiet, z1 != null);
        }
    }
}
