using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Territory;

namespace BoscaliSummer.Features.Strategic.Runtime
{
    internal sealed class TerritoryControlView : MonoBehaviour, ISceneService, ITerritoryIngress
    {
        private sealed class Field
        {
            internal TacticalSectorGrid Grid;

            internal TacticalSectorGrid Back;
            internal Task Job;
            internal float Updated = -1;
            internal ulong Snapshot;
            internal bool Evaluated;
            internal bool SeaMasked;
            internal readonly List<Observation> Observations = new List<Observation>(4096);
        }

        private struct Observation
        {
            public float X;
            public float Z;
            public float Weight;
            public bool Hostile;
        }

        private readonly Dictionary<FactionHQ, Field> fields = new Dictionary<FactionHQ, Field>();
        private float cellSize;
        private ManualLogSource logger;

        private struct SharedObservation
        {
            public float X;
            public float Z;
            public float Weight;
            public int OwnerId;
        }

        private const int SharedScanCap = 4096;
        private static readonly SharedObservation[] sharedScan = new SharedObservation[SharedScanCap];
        private static int sharedScanCount;
        private static float sharedScanStamp = -1f;

        private static void ScanShared(float now)
        {
            if (sharedScanStamp >= 0f && now - sharedScanStamp < 0.5f) return;
            sharedScanStamp = now;
            sharedScanCount = 0;
            List<Unit> units = UnitRegistry.allUnits;
            int count = units != null ? Math.Min(units.Count, SharedScanCap) : 0;
            for (int i = 0; i < count; i++)
            {
                if (!TryGetGroundObservation(units[i], out Vector3 p,
                    out float weight, out FactionHQ owner) || owner == null) continue;
                sharedScan[sharedScanCount++] = new SharedObservation
                    { X = p.x, Z = p.z, Weight = weight, OwnerId = owner.GetInstanceID() };
            }
        }

        internal void Configure(float cellSizeMetres, ManualLogSource log) { cellSize = cellSizeMetres; logger = log; }

        public TacticalSectorGrid Read(FactionHQ hq)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            var map = level != null ? level.LoadedMapSettings : null;
            if (hq == null || map == null || FactionRegistry.airbaseLookup == null) return null;
            if (!fields.TryGetValue(hq, out Field field))
            {
                if (fields.Count >= 8) return null;

                field = new Field
                {
                    Grid = new TacticalSectorGrid(cellSize, map.MapSize.x, map.MapSize.y, map.OffsetX, map.OffsetY),
                    Back = new TacticalSectorGrid(cellSize, map.MapSize.x, map.MapSize.y, map.OffsetX, map.OffsetY)
                };
                fields.Add(hq, field);
            }

            if (field.Job != null)
            {
                if (!field.Job.IsCompleted) return field.Grid;
                Publish(field);
            }
            float now = Time.timeSinceLevelLoad;
            if (field.Updated >= 0 && now - field.Updated < 0.5f) return field.Grid;

            if (!field.SeaMasked && ModuleServices.TryGet(out IMapProjection projection) && projection.TryGetIsLand(out Func<float, float, bool> isLand))
            {
                field.SeaMasked = true;
                field.Back.SetSeaMask(isLand);
                field.Grid.SetSeaMask(isLand);
            }
            ReconcileMissionNodes(field.Grid, hq);
            ulong snapshot = field.Grid.ComputeNodeHash() ^ (field.SeaMasked ? 0x5EAUL : 0UL);
            field.Observations.Clear();
            ScanShared(now);
            int hqId = hq.GetInstanceID();
            for (int i = 0; i < sharedScanCount; i++)
            {
                SharedObservation shared = sharedScan[i];
                bool hostile = shared.OwnerId != hqId;
                field.Observations.Add(new Observation { X = shared.X, Z = shared.Z, Weight = shared.Weight, Hostile = hostile });
                snapshot = HashObservation(snapshot, shared.X, shared.Z, hostile, field.Grid.CellSize);
            }

            bool snapshotChanged = !field.Evaluated || snapshot != field.Snapshot;
            if (!ControlFieldCore.TryElapsed(now, field.Updated, field.Evaluated, snapshotChanged,
                out float elapsed, out float consumed))
                return field.Grid;
            field.Updated = consumed;

            field.Snapshot = snapshot;

            field.Back.Clear();
            ReconcileMissionNodes(field.Back, hq);
            bool first = !field.Evaluated;
            field.Evaluated = true;
            if (first)
            {
                Evaluate(field, elapsed);
                field.Grid.CopyResultFrom(field.Back);
            }
            else field.Job = Task.Run(() => Evaluate(field, elapsed));
            return field.Grid;
        }

        private static void Evaluate(Field field, float elapsed)
        {
            TacticalSectorGrid grid = field.Back;
            for (int i = 0; i < field.Observations.Count; i++)
            {
                Observation observation = field.Observations[i];
                grid.AddTroopPresence(observation.X, observation.Z, observation.Weight, observation.Hostile);
            }
            grid.EvaluateSectors(elapsed);
            grid.Prewarm();
        }

        private void Publish(Field field)
        {
            Task job = field.Job;
            field.Job = null;
            if (job.IsFaulted)
            {
                logger?.LogWarning("[STRATEGIC] Territory evaluation failed: " + job.Exception?.GetBaseException().Message);
                field.Back.CopyResultFrom(field.Grid);
                return;
            }
            field.Grid.CopyResultFrom(field.Back);
        }

        private static void ReconcileMissionNodes(TacticalSectorGrid grid, FactionHQ playerHq)
        {
            if (grid == null || playerHq == null) return;
            int examined = 0;
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (++examined > TacticalSectorGrid.MaximumNodes) break;

                if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
                Vector3 pos = anchor.GlobalPosition().AsVector3();
                SectorControl faction = airbase.CurrentHQ == null ? SectorControl.Neutral
                    : airbase.CurrentHQ == playerHq ? SectorControl.Friendly : SectorControl.Hostile;
                grid.RegisterNode(airbase.GetInstanceID(), airbase.name, pos.x, pos.z, faction, 0f, true);
            }
        }

        private static bool TryGetGroundObservation(Unit unit, out Vector3 position, out float weight, out FactionHQ owner)
        {
            position = default;
            weight = 0f;
            owner = null;

            if (unit == null || unit.disabled || unit.NetworkHQ == null ||
                !(unit is GroundVehicle || unit is Building)) return false;
            owner = unit.NetworkHQ;

            position = unit.GlobalPosition().AsVector3();

            bool defensive = unit is Building &&
                unit.definition is BuildingDefinition building && building.buildingType == BuildingType.DEF;
            weight = TacticalSectorGrid.GroundObservationWeight(defensive);
            return true;
        }

        private static ulong HashObservation(ulong hash, float x, float z, bool hostile, float gridCellSize)
        {
            float cell = gridCellSize > 0f ? gridCellSize : TacticalSectorGrid.DefaultCellSize;
            long cellX = (long)Math.Floor(x / cell);
            long cellZ = (long)Math.Floor(z / cell);
            hash = (hash ^ (uint)cellX) * 1099511628211UL;
            hash = (hash ^ (uint)cellZ) * 1099511628211UL;
            hash = (hash ^ (hostile ? 1u : 0u)) * 1099511628211UL;
            return hash;
        }

        public bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z)
        {
            x = z = 0;
            int checkedHqs = 0;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (++checkedHqs > 8) break;
                if (hq == null || hq.GetInstanceID() != factionId) continue;
                TacticalSectorGrid grid = Read(hq);
                return grid != null && grid.TryNearestControlledEdge(playerX, playerZ, out x, out z);
            }
            return false;
        }
        private TacticalSectorGrid ReadFaction(int factionId)
        {
            int count = 0;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (++count > 8) break;
                if (hq != null && hq.GetInstanceID() == factionId) return Read(hq);
            }
            return null;
        }

        public int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure)
            => ReadFaction(factionId)?.CopyFrontlineTraces(points, lengths, pressure) ?? 0;

        public bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
        {
            hold = 0f;
            TacticalSectorGrid grid = ReadFaction(factionId);
            if (grid == null || !grid.WorldToCell(x, z, out int c, out int r)) return false;
            hold = grid.GetSectorHoldStrength(c, r);
            return float.IsFinite(hold);
        }

        public void ResetForScene()
        {
            fields.Clear();
            sharedScanStamp = -1f;
            TheaterFrame.Invalidate();
        }
        private void OnDestroy() => ResetForScene();
    }
}
