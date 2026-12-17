using System;
using HarmonyLib;
using NuclearOption.NetworkTransforms;
using UnityEngine;

namespace BoscaliSummer.Features.Multiplayer.Patches;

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
            if (!nowStationary || __instance == null || !__instance.IsClientOnly) return;
            var net = __instance.GetComponent<GroundVehicleNetworkTransform>();
            if (net == null || net.SnapshotBuffer.Count == 0) return;
            NetworkTransformBase.LocalSnapshot last = net.SnapshotBuffer.Get(net.SnapshotBuffer.Count - 1).Snapshot;
            if (!(last.rotation is Quaternion rotation)) return;
            Vector3 position = last.globalPos.ToLocalPosition();
            __instance.transform.SetPositionAndRotation(position, rotation);
            __instance.rb.position = position;
            __instance.rb.rotation = rotation;
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(ParkedVehiclePosePatch), error);
        }
    }
}
