using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Game;
using UnityEngine;
using BoscaliSummer.Core.Territory;

namespace BoscaliSummer.Modules.Command.Runtime
{
    internal sealed class MissionMapCompatibilityEngine : MonoBehaviour, ISceneService
    {
        public void ResetForScene() => TheaterFrame.Invalidate();

        public void ReconcileMissionNodes(TacticalSectorGrid grid, FactionHQ playerHq)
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

        internal static bool TryGetGroundObservation(Unit unit, out Vector3 position, out float weight, out FactionHQ owner)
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
    }
}
