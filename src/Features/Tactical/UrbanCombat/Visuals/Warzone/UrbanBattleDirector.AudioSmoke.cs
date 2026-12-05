using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed partial class UrbanBattleDirector
    {
        private readonly SmokeColumns smokeColumns = new SmokeColumns();
        private readonly FirefightAudio firefightAudio = new FirefightAudio();
        private readonly List<Vector3> smokePosScratch = new List<Vector3>(SmokeColumns.MaxColumns);
        private readonly List<int> smokeStageScratch = new List<int>(SmokeColumns.MaxColumns);
        private readonly List<int> smokeKeyScratch = new List<int>(SmokeColumns.MaxColumns);
        private readonly List<Vector3> wreckPosScratch = new List<Vector3>(64);
        private float nextSmokeSyncAt;

        partial void ClearAudioAndSmoke()
        {
            smokeColumns.StopAll();
            firefightAudio.StopAll();
            smokePosScratch.Clear();
            smokeStageScratch.Clear();
            smokeKeyScratch.Clear();
            wreckPosScratch.Clear();
            nextSmokeSyncAt = 0f;
        }

        partial void ReleaseStage6()
        {
            smokeColumns.Release();
            firefightAudio.Release();
        }

        partial void TickAudioAndSmoke(float now, Vector3 camGlobal)
        {
            Vector3 originShift = new GlobalPosition(0f, 0f, 0f).ToLocalPosition();

            if (now >= nextSmokeSyncAt)
            {
                nextSmokeSyncAt = now + 1f;
                smokePosScratch.Clear();
                smokeStageScratch.Clear();
                smokeKeyScratch.Clear();

                // Priority 1: damaged strongpoint nests.
                for (int zi = 0; zi < activeZones.Count && smokePosScratch.Count < SmokeColumns.MaxColumns; zi++)
                {
                    ZoneState z = activeZones[zi];
                    for (int n = 0; n < z.Nests.Count && smokePosScratch.Count < SmokeColumns.MaxColumns; n++)
                    {
                        Building nest = z.Nests[n];
                        if (nest == null || nest.disabled) continue;
                        if (nest.TryGetComponent(out OccupiedBuildingMarking mark) && mark.Stage >= 1)
                        {
                            smokePosScratch.Add(nest.GlobalPosition().AsVector3());
                            smokeStageScratch.Add(mark.Stage);
                            smokeKeyScratch.Add(nest.GetInstanceID());
                        }
                    }
                }

                // Priority 2: burning street wrecks & contested urban blocks spaced across the city skyline.
                if (smokePosScratch.Count < SmokeColumns.MaxColumns)
                {
                    wreckPosScratch.Clear();
                    WarzoneDressingService.CopyWreckPoints(wreckPosScratch);
                    for (int zi = 0; zi < activeZones.Count && smokePosScratch.Count < SmokeColumns.MaxColumns; zi++)
                    {
                        ZoneState z = activeZones[zi];
                        int want = UrbanFxPlan.BattleSmokePlumes(z.Stage, z.Tier);
                        if (want <= 0) continue;
                        int addedForZone = 0;
                        int stage = z.Stage >= BattleStage.Assault ? 2 : 1;
                        sampler.TryGetSamples(z.Key, out StreetSampler.ZoneSamples zSamples);

                        // First pass: street wrecks near actual city nests, spaced >= 65m apart so plumes spread across blocks.
                        for (int w = 0; w < wreckPosScratch.Count && addedForZone < want && smokePosScratch.Count < SmokeColumns.MaxColumns; w++)
                        {
                            Vector3 wp = wreckPosScratch[w];
                            if (!IsNearAnyNest(z, wp, 240f) || IsTooCloseToExistingSmoke(wp, 65f)) continue;
                            smokePosScratch.Add(wp);
                            smokeStageScratch.Add(stage);
                            smokeKeyScratch.Add(z.Key * 1000 + w + 17);
                            addedForZone++;
                        }

                        // Second pass: street door / base of distinct contested city blocks so the whole skyline smokes.
                        for (int n = 0; n < z.Nests.Count && addedForZone < want && smokePosScratch.Count < SmokeColumns.MaxColumns; n++)
                        {
                            Building nest = z.Nests[n];
                            if (nest == null || nest.disabled) continue;
                            int id = nest.GetInstanceID();
                            int key = -id;
                            if (smokeKeyScratch.Contains(id) || smokeKeyScratch.Contains(key)) continue;
                            Vector3 anchor = zSamples != null && zSamples.DoorPoints.TryGetValue(id, out Vector3 dp)
                                ? dp
                                : nest.GlobalPosition().AsVector3();
                            if (IsTooCloseToExistingSmoke(anchor, 55f)) continue;
                            smokePosScratch.Add(anchor);
                            smokeStageScratch.Add(stage);
                            smokeKeyScratch.Add(key);
                            addedForZone++;
                        }
                    }
                    wreckPosScratch.Clear();
                }

                smokeColumns.SyncPositions(smokePosScratch, smokeStageScratch, smokeKeyScratch, originShift);
                smokePosScratch.Clear();
                smokeStageScratch.Clear();
                smokeKeyScratch.Clear();
            }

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

        private bool IsTooCloseToExistingSmoke(Vector3 globalPos, float minDist)
        {
            float minSq = minDist * minDist;
            for (int i = 0; i < smokePosScratch.Count; i++)
                if (HorizontalDistSq(smokePosScratch[i], globalPos) < minSq)
                    return true;
            return false;
        }

        private static bool IsNearAnyNest(ZoneState z, Vector3 globalPos, float maxDist)
        {
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < z.Nests.Count; i++)
            {
                Building n = z.Nests[i];
                if (n != null && !n.disabled && HorizontalDistSq(n.GlobalPosition().AsVector3(), globalPos) <= maxSq)
                    return true;
            }
            return false;
        }
    }
}
