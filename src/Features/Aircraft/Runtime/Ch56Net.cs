using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Ch56Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct Ch56State
{
    public byte Protocol;
    public uint Aircraft;
    public byte Flags;
    public byte FarpFuelPct;
    public byte FarpSupplyPct;
    public byte DronesLeft;
    public byte Livery;
}

internal static class Ch56Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte KneelAction = 0;
    internal const byte RampDoorsAction = 1;
    internal const byte PodDeployAction = 2;
    internal const byte LiveryAction = 3;
    internal const byte EwLaunchAction = 4;

    private const byte FlagKneel = 1 << 0;
    private const byte FlagRampDoors = 1 << 1;
    private const byte FlagPodDeployed = 1 << 2;
    private const byte FlagFarpAuraActive = 1 << 3;

    private const float IntentInterval = 0.25f;

    internal static readonly List<Ch56PodController> Active = new List<Ch56PodController>();

    private static readonly AircraftSystemNet<Ch56PodController, Ch56Intent, Ch56State> Channel =
        new AircraftSystemNet<Ch56PodController, Ch56Intent, Ch56State>(
            Ch56Domain.Subsystem,
            ProtocolVersion,
            Active,
            pods => pods.Owner,
            Ch56Template.Is,
            ActionInterval,
            (protocol, action, value) => new Ch56Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            ApplyServerIntent,
            ApplyClientState);

    internal static void Register(ModuleContext ctx, int resetOrder = 86)
    {
        ctx.AddNetMessage<Ch56Intent>(WriteIntent, ReadIntent, onServer: ReceiveIntent);
        ctx.AddNetMessage<Ch56State>(WriteState, ReadState, onClient: ReceiveState);
        Channel.BindLifecycle(ctx, resetOrder);
    }

    internal static void ResetStatic() => Channel.ResetStatic();

    internal static void WriteIntent(NetworkWriter w, Ch56Intent v) =>
        AircraftSystemNet.WriteByteIntent(w, v.Protocol, v.Action, v.Value);

    internal static Ch56Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new Ch56Intent { Protocol = p },
            (p, a, v) => new Ch56Intent { Protocol = p, Action = a, Value = v });

    internal static void WriteState(NetworkWriter w, Ch56State v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.Flags);
        w.WriteByte(v.FarpFuelPct);
        w.WriteByte(v.FarpSupplyPct);
        w.WriteByte(v.DronesLeft);
        w.WriteByte(v.Livery);
    }

    internal static Ch56State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new Ch56State { Protocol = protocol };
        return new Ch56State
        {
            Protocol = protocol,
            Aircraft = r.ReadPackedUInt32(),
            Flags = r.ReadByte(),
            FarpFuelPct = r.ReadByte(),
            FarpSupplyPct = r.ReadByte(),
            DronesLeft = r.ReadByte(),
            Livery = r.ReadByte(),
        };
    }

    internal static void SendIntent(Aircraft aircraft, byte action, byte value) =>
        Channel.SendIntent(aircraft, action, value);

    internal static void Broadcast(Aircraft aircraft)
    {
        if (GameAccess.IsServer())
            Channel.Broadcast(aircraft);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player) =>
        Channel.OnClientAuthenticated(player);

    internal static void ReceiveIntent(INetworkPlayer sender, Ch56Intent message) =>
        Channel.ReceiveIntent(sender, message);

    internal static void ReceiveState(INetworkPlayer sender, Ch56State message) =>
        Channel.ReceiveState(sender, message);

    private static float ActionInterval(byte action, byte value) =>
        (action == KneelAction && value <= 1) ||
        (action == RampDoorsAction && value <= 1) ||
        (action == PodDeployAction && value <= 1) ||
        (action == LiveryAction && value < Ch56Domain.LiveryMaterialNames.Length) ||
        (action == EwLaunchAction && value == 1)
            ? IntentInterval
            : -1f;

    private static void UnpackIntent(Ch56Intent msg, out byte protocol, out byte action, out byte value)
    {
        protocol = msg.Protocol;
        action = msg.Action;
        value = msg.Value;
    }

    private static void UnpackStateHeader(Ch56State msg, out byte protocol, out uint aircraftId)
    {
        protocol = msg.Protocol;
        aircraftId = msg.Aircraft;
    }

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        if (!GameAccess.IsServer() || aircraft == null || aircraft.disabled || !Ch56Template.Is(aircraft)) return;

        if (action == KneelAction && value <= 1 && aircraft.TryGetComponent(out TandemRotorMixer mixer) && mixer != null)
            mixer.SetAuthoritativeKneel(value == 1);
        else if (action == RampDoorsAction && value <= 1 && aircraft.TryGetComponent(out Ch56PodController podsR) && podsR != null)
            podsR.SetAuthoritativeRampOrDoors(value == 1);
        else if (action == PodDeployAction && value <= 1 && aircraft.TryGetComponent(out Ch56PodController podsD) && podsD != null)
            podsD.SetAuthoritativePodDeploy(value == 1);
        else if (action == LiveryAction && value < Ch56Domain.LiveryMaterialNames.Length &&
                 aircraft.TryGetComponent(out Ch56LiverySwapper swapper) && swapper != null)
            swapper.Apply((Ch56LiveryKind)value);
        else if (action == EwLaunchAction && value == 1 && aircraft.TryGetComponent(out Ch56PodController podsE) && podsE != null)
            podsE.TriggerAuthoritativeEwLaunch();
        else
            return;

        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out Ch56State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        Ch56PodController pods = aircraft.GetComponent<Ch56PodController>();
        if (pods == null) return false;
        TandemRotorMixer mixer = aircraft.GetComponent<TandemRotorMixer>();
        Ch56LiverySwapper swapper = aircraft.GetComponent<Ch56LiverySwapper>();

        byte flags = 0;
        if (mixer != null && mixer.KneelRequested) flags |= FlagKneel;
        if (pods.RampOrDoorsOpen) flags |= FlagRampDoors;
        if (pods.PodSystemDeployed) flags |= FlagPodDeployed;
        if (pods.FarpAuraActive) flags |= FlagFarpAuraActive;

        state = new Ch56State
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            Flags = flags,
            FarpFuelPct = (byte)Mathf.Clamp(Mathf.RoundToInt(pods.FarpFuelFraction * 100f), 0, 100),
            FarpSupplyPct = (byte)Mathf.Clamp(Mathf.RoundToInt(pods.FarpSupplyFraction * 100f), 0, 100),
            DronesLeft = (byte)Mathf.Clamp(pods.EwDronesRemaining, 0, Ch56EwHiveMath.DroneTubeCount),
            Livery = (byte)(swapper != null ? swapper.Current : Ch56LiveryKind.BdfCoastalGrey),
        };
        return true;
    }

    private static void ApplyClientState(Aircraft aircraft, Ch56State message)
    {
        if (!Ch56Template.Is(aircraft)) return;

        if (aircraft.TryGetComponent(out TandemRotorMixer mixer) && mixer != null)
            mixer.ApplyRemoteKneel((message.Flags & FlagKneel) != 0);

        if (aircraft.TryGetComponent(out Ch56PodController pods) && pods != null)
        {
            pods.ApplyRemoteState(
                (message.Flags & FlagRampDoors) != 0,
                (message.Flags & FlagPodDeployed) != 0,
                (message.Flags & FlagFarpAuraActive) != 0,
                message.FarpFuelPct * 0.01f,
                message.FarpSupplyPct * 0.01f,
                message.DronesLeft);
        }

        if (message.Livery < Ch56Domain.LiveryMaterialNames.Length &&
            aircraft.TryGetComponent(out Ch56LiverySwapper swapper) && swapper != null)
        {
            swapper.Apply((Ch56LiveryKind)message.Livery);
        }
    }
}
