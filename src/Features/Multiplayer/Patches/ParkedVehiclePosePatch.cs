using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.NetworkTransforms;
using UnityEngine;

namespace BoscaliSummer.Features.Multiplayer.Patches;

/// <summary>What keeps a joined game's copy of a parked vehicle on the pose the host parked it in.</summary>
internal static class ParkedVehiclePose
{
    // A count, not a time: a vehicle far from every player is sent only about once a second. On a very shaky line three
    // poses in four never count, as the game drops every message that a later one overtook.
    internal const int PosesAfterParking = 20;

    /// <summary>Host: how often each parked vehicle's pose is still to be sent, as the last ones before it can be lost.</summary>
    internal static readonly ConditionalWeakTable<GroundVehicleNetworkTransform, StrongBox<int>> Owed =
        new ConditionalWeakTable<GroundVehicleNetworkTransform, StrongBox<int>>();

    internal static void StandOnLast(GroundVehicleNetworkTransform net)
    {
        if (net == null || net.SnapshotBuffer == null || net.SnapshotBuffer.Count == 0) return;
        NetworkTransformBase.LocalSnapshot last = net.SnapshotBuffer.Get(net.SnapshotBuffer.Count - 1).Snapshot;
        if (!(last.rotation is Quaternion rotation)) return;
        GroundVehicle vehicle = net.GroundVehicle;
        if (vehicle == null || vehicle.rb == null) return;
        Vector3 position = last.globalPos.ToLocalPosition();
        vehicle.transform.SetPositionAndRotation(position, rotation);
        vehicle.rb.position = position;
        vehicle.rb.rotation = rotation;
    }
}

/// <summary>
/// When a ground vehicle parks, snaps the client's copy to the last pose the host sent and has the host send a few more, so
/// trucks do not stand at a wrong angle.
/// </summary>
[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.OnStationaryChanged))]
internal static class ParkedVehiclePosePatch
{
    private static void Postfix(GroundVehicle __instance, bool nowStationary)
    {
        try
        {
            // The host parks a vehicle after 5 s without forward speed, even one still turning on the spot, and stops
            // sending its pose. A client draws the rotation ~0.4 s late and would keep it while the vehicle stands
            // (28 degrees off for a truck turning at 73 deg/s). Stand the client copy on the last pose the host sent.
            if (!nowStationary || __instance == null) return;
            var net = __instance.GetComponent<GroundVehicleNetworkTransform>();
            if (net == null) return;
            if (__instance.IsServer) ParkedVehiclePose.Owed.GetOrCreateValue(net).Value = ParkedVehiclePose.PosesAfterParking;
            if (__instance.IsClientOnly) ParkedVehiclePose.StandOnLast(net);
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(ParkedVehiclePosePatch), error);
        }
    }
}

[HarmonyPatch(typeof(GroundVehicleNetworkTransform), nameof(GroundVehicleNetworkTransform.ShouldSend))]
internal static class ParkedVehicleSendPatch
{
    // The game asks once for each pose it is about to send.
    private static void Postfix(GroundVehicleNetworkTransform __instance, ref bool __result)
    {
        try
        {
            if (__result || !ParkedVehiclePose.Owed.TryGetValue(__instance, out StrongBox<int> owed) || owed.Value <= 0) return;
            owed.Value--;
            __result = true;
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(ParkedVehicleSendPatch), error);
        }
    }
}

// A pose that arrives after the client's copy stopped is otherwise kept in the buffer and never drawn.
[HarmonyPatch(typeof(GroundVehicleNetworkTransform), nameof(GroundVehicleNetworkTransform.Receive))]
internal static class ParkedVehicleLatePosePatch
{
    private static void Postfix(GroundVehicleNetworkTransform __instance)
    {
        try
        {
            if (__instance == null) return;
            GroundVehicle vehicle = __instance.GroundVehicle;
            if (vehicle != null && vehicle.rb != null && vehicle.IsClientOnly && vehicle.rb.isKinematic) ParkedVehiclePose.StandOnLast(__instance);
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(ParkedVehicleLatePosePatch), error);
        }
    }
}
