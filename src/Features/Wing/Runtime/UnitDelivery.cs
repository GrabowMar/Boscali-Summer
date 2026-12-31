using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Sells a player a vehicle or ship at an airfield. The host decides, spawns it and takes the money, in that order, so a
/// unit that finds no room costs nothing. Vehicles roll out of the depot, ships lie on the nearest open water.
/// </summary>
internal static class UnitDelivery
{
    // Out to here a ship may lie away from the airfield it was bought at.
    private const float FarthestSea = 40000f, SeaStep = 500f, FarthestField = 3000f, FieldStep = 100f;
    private const int Bearings = 16;

    public static UnitOrderProblem Check(UnitDefinition unit, Airbase at, Player player, UnitControlSettings settings)
    {
        bool ship = unit is ShipDefinition;
        bool allowed = settings != null && settings.Enabled.Value &&
            (ship ? settings.AllowNavalShips.Value : settings.AllowGroundVehicles.Value);
        bool ownField = player != null && player.HQ != null && at != null && at.CurrentHQ == player.HQ;
        bool depot = unit != null && !ship && UnitDeliveryRules.FromDepot(unit.length);
        return UnitDeliveryRules.Check(Offered(unit), allowed, ownField, depot, depot && ownField && WorkingDepot(at) != null,
            unit != null ? unit.value : 0f, player != null ? player.Allocation : 0f);
    }

    // What drives or sails under its own power. A radar trailer would only block the gate, an oil rig is a ship to the game.
    private static bool Offered(UnitDefinition unit)
    {
        if (unit == null || unit.unitPrefab == null || !unit.ShowInEncyclopedia || !unit.IsAllowed(MissionManager.AllowEventContent)) return false;
        if (unit is ShipDefinition ship) return ship.shipInfo != null && ship.shipInfo.topSpeed > 1f;
        return unit is VehicleDefinition && unit.unitPrefab.TryGetComponent(out GroundVehicle vehicle) &&
            !GroundVehicleDriver.IsStaticTrailerOrEmplacement(vehicle);
    }

    public static UnitOrderProblem Buy(UnitDefinition unit, Airbase at, Player player, UnitControlSettings settings, out Unit bought)
    {
        bought = null;
        UnitOrderProblem problem = Check(unit, at, player, settings);
        if (problem != UnitOrderProblem.None) return problem;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (!GameAccess.IsServer() || spawner == null) return UnitOrderProblem.NotHere;
        problem = unit is ShipDefinition ? Launch(spawner, unit, at, player, out bought)
            : UnitDeliveryRules.FromDepot(unit.length) ? RollOut(spawner, unit, at, player, out bought)
            : SetDown(spawner, unit, at, player, out bought);
        if (problem == UnitOrderProblem.None && bought == null) problem = UnitOrderProblem.NotHere;
        if (problem == UnitOrderProblem.None) player.AddAllocation(-unit.value);
        return problem;
    }

    private static VehicleDepot WorkingDepot(Airbase at)
    {
        foreach (VehicleDepot depot in at.depots)
            if (depot != null && depot.attachedUnit != null && depot.spawnTransform != null && !depot.Disabled) return depot;
        return null;
    }

    // As VehicleDepot.TrySpawnVehicle, which does not say what it spawned.
    private static UnitOrderProblem RollOut(Spawner spawner, UnitDefinition unit, Airbase at, Player player, out Unit bought)
    {
        bought = null;
        bool busy = false;
        foreach (VehicleDepot depot in at.depots)
        {
            if (depot == null || depot.attachedUnit == null || depot.spawnTransform == null || depot.Disabled) continue;
            Transform gate = depot.spawnTransform;
            if (Time.timeSinceLevelLoad - depot.lastSpawnedTime < depot.spawnCooldown || Occupied(gate.position, unit.length * 0.5f + 6f))
            {
                busy = true;
                continue;
            }
            depot.lastSpawnedTime = Time.timeSinceLevelLoad;
            GroundVehicle vehicle = spawner.SpawnVehicle(unit.unitPrefab, gate.GlobalPosition() + Vector3.up * unit.spawnOffset.y,
                gate.rotation, Vector3.zero, player.HQ, null, 1f, holdPosition: false, player);
            depot.MoveVehicleFromDepot(vehicle).Forget();
            vehicle.MoveFromDepot();
            bought = vehicle;
            return UnitOrderProblem.None;
        }
        return busy ? UnitOrderProblem.DepotBusy : UnitOrderProblem.NoDepot;
    }

    private static bool Occupied(Vector3 at, float radius)
    {
        foreach (Unit other in UnitRegistry.allUnits)
            if (other is GroundVehicle && !other.disabled && (other.transform.position - at).sqrMagnitude < radius * radius) return true;
        return false;
    }

    private static UnitOrderProblem SetDown(Spawner spawner, UnitDefinition unit, Airbase at, Player player, out Unit bought)
    {
        bought = null;
        Vector3 center = at.center.position;
        for (float r = FieldStep * 2f; r <= FarthestField; r += FieldStep)
            for (int i = 0; i < Bearings; i++)
            {
                Vector3 outward = Bearing(i);
                if (!GroundPlacement.TryStand(unit, center + outward * r, outward, out Vector3 spot, out Quaternion facing)) continue;
                bought = spawner.SpawnVehicle(unit.unitPrefab, spot.ToGlobalPosition(), facing, Vector3.zero, player.HQ, null, 1f,
                    holdPosition: false, player);
                return UnitOrderProblem.None;
            }
        return UnitOrderProblem.NoRoom;
    }

    // shortcut: takes the nearest deep basin, even a lake with no way out; follow the sea lanes if a map gets such a lake.
    private static UnitOrderProblem Launch(Spawner spawner, UnitDefinition unit, Airbase at, Player player, out Unit bought)
    {
        bought = null;
        Vector3 center = at.center.position;
        float depth = UnitDeliveryRules.ShipDepth(unit.length), room = UnitDeliveryRules.ShipRoom(unit.length);
        for (float r = SeaStep; r <= FarthestSea; r += SeaStep)
            for (int i = 0; i < Bearings; i++)
            {
                Vector3 outward = Bearing(i), spot = center + outward * r;
                spot.y = Datum.LocalSeaY;
                if (!DeepWater(spot, depth)) continue;
                bool open = true;
                for (int k = 0; k < Bearings && open; k += 2) open = DeepWater(spot + Bearing(k) * room, depth);
                if (!open || !ClearOfShips(spot, room)) continue;
                spot.y += unit.spawnOffset.y;
                bought = spawner.SpawnShip(unit.unitPrefab, spot.ToGlobalPosition(), Quaternion.LookRotation(outward), player.HQ, null, 1f,
                    holdPosition: false);
                Physics.SyncTransforms();
                return UnitOrderProblem.None;
            }
        return UnitOrderProblem.NoWater;
    }

    private static Vector3 Bearing(int i) => Quaternion.Euler(0f, i * 360f / Bearings, 0f) * Vector3.forward;

    private static bool DeepWater(Vector3 local, float depth)
    {
        Vector2 size = TheaterFrame.Resolve();
        GlobalPosition global = local.ToGlobalPosition();
        if (Mathf.Abs(global.x) > size.x * 0.5f - 1000f || Mathf.Abs(global.z) > size.y * 0.5f - 1000f) return false;
        var from = new Vector3(local.x, Datum.LocalSeaY + 6000f, local.z);
        return !Physics.Raycast(from, Vector3.down, out RaycastHit hit, 7000f, PhysicsLayers.StaticsMask) || hit.point.y < Datum.LocalSeaY - depth;
    }

    private static bool ClearOfShips(Vector3 spot, float room)
    {
        foreach (Unit other in UnitRegistry.allUnits)
            if (other is Ship && !other.disabled && (other.transform.position - spot).sqrMagnitude < (room + other.maxRadius) * (room + other.maxRadius))
                return false;
        return true;
    }
}
