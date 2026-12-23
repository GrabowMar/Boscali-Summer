using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.NetworkTransforms;
using UnityEngine;

namespace BoscaliSummer.Features.Multiplayer.Patches;

/// <summary>What keeps a joined game's copy of a parked vehicle on the pose the host parked it in.</summary>
internal static class ParkedVehiclePose
{
    /// <summary>Host: when each vehicle parked. It keeps sending for a while, as the last packets can be lost.</summary>
    internal static readonly ConditionalWeakTable<GroundVehicleNetworkTransform, StrongBox<float>> ParkedAt =
        new ConditionalWeakTable<GroundVehicleNetworkTransform, StrongBox<float>>();

    internal static void StandOnLast(GroundVehicleNetworkTransform net)
    {
        if (net.SnapshotBuffer.Count == 0) return;
        NetworkTransformBase.LocalSnapshot last = net.SnapshotBuffer.Get(net.SnapshotBuffer.Count - 1).Snapshot;
        if (!(last.rotation is Quaternion rotation)) return;
        GroundVehicle vehicle = net.GroundVehicle;
        Vector3 position = last.globalPos.ToLocalPosition();
        vehicle.transform.SetPositionAndRotation(position, rotation);
        vehicle.rb.position = position;
        vehicle.rb.rotation = rotation;
    }
}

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
            if (__instance.IsServer) ParkedVehiclePose.ParkedAt.GetOrCreateValue(net).Value = Time.unscaledTime;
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
    private const float SecondsAfterParking = 2f;

    private static void Postfix(GroundVehicleNetworkTransform __instance, ref bool __result)
    {
        try
        {
            if (!__result && ParkedVehiclePose.ParkedAt.TryGetValue(__instance, out StrongBox<float> parked) &&
                Time.unscaledTime - parked.Value < SecondsAfterParking) __result = true;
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
            GroundVehicle vehicle = __instance.GroundVehicle;
            if (vehicle != null && vehicle.IsClientOnly && vehicle.rb.isKinematic) ParkedVehiclePose.StandOnLast(__instance);
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(ParkedVehicleLatePosePatch), error);
        }
    }
}
