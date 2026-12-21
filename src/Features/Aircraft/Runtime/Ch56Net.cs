using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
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

internal sealed class Ch56Net : MonoBehaviour, ISceneService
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
    private const float ResendInterval = 4f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static NetHub netHub;
    private static Ch56Net instance;
    private float nextResend;

    internal static readonly List<Ch56PodController> Active = new List<Ch56PodController>();

    internal static void Configure(NetHub hub) => netHub = hub;

    private void Awake() => instance = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        nextResend = 0f;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            if (Active[i] == null) Active.RemoveAt(i);
        }
    }

    internal static void ResetStatic()
    {
        Active.Clear();
        Throttle.Clear();
        netHub = null;
    }

    internal static void WriteIntent(NetworkWriter w, Ch56Intent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static Ch56Intent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion
            ? new Ch56Intent { Protocol = protocol }
            : new Ch56Intent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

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

    internal static void SendIntent(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null || !MissionProfile.AllowsModule(Ch56Domain.Subsystem)) return;
        if (GameAccess.IsServer())
        {
            ApplyServerIntent(aircraft, action, value);
            return;
        }
        NetHub hub = netHub != null ? netHub : NetHub.Live;
        if (hub != null && GameManager.IsLocalAircraft(aircraft))
        {
            hub.SendToServer(new Ch56Intent
            {
                Protocol = ProtocolVersion,
                Action = action,
                Value = value,
            });
        }
    }

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        if (!GameAccess.IsServer() || aircraft == null || aircraft.disabled || !Ch56Template.Is(aircraft)) return;

        if (action == KneelAction && value <= 1 && aircraft.TryGetComponent(out TandemRotorMixer mixer) && mixer != null)
        {
            mixer.SetAuthoritativeKneel(value == 1);
        }
        else if (action == RampDoorsAction && value <= 1 && aircraft.TryGetComponent(out Ch56PodController podsR) && podsR != null)
        {
            podsR.SetAuthoritativeRampOrDoors(value == 1);
        }
        else if (action == PodDeployAction && value <= 1 && aircraft.TryGetComponent(out Ch56PodController podsD) && podsD != null)
        {
            podsD.SetAuthoritativePodDeploy(value == 1);
        }
        else if (action == LiveryAction && value < Ch56Domain.LiveryMaterialNames.Length &&
                 aircraft.TryGetComponent(out Ch56LiverySwapper swapper) && swapper != null)
        {
            swapper.Apply((Ch56LiveryKind)value);
        }
        else if (action == EwLaunchAction && value == 1 && aircraft.TryGetComponent(out Ch56PodController podsE) && podsE != null)
        {
            podsE.TriggerAuthoritativeEwLaunch();
        }
        else
        {
            return;
        }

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

    internal static void Broadcast(Aircraft aircraft)
    {
        if (!GameAccess.IsServer()) return;
        NetHub hub = netHub != null ? netHub : NetHub.Live;
        if (hub != null && BuildState(aircraft, out Ch56State state))
            hub.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule(Ch56Domain.Subsystem)) return;
        NetHub hub = netHub != null ? netHub : NetHub.Live;
        if (hub == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;

        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Ch56PodController pods = Active[i];
            if (pods == null) { Active.RemoveAt(i); continue; }
            if (BuildState(pods.Owner, out Ch56State state)) hub.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule(Ch56Domain.Subsystem) || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Ch56PodController pods = Active[i];
            if (pods == null) { Active.RemoveAt(i); continue; }
            if (pods.Owner != null) Broadcast(pods.Owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, Ch56Intent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(Ch56Domain.Subsystem) ||
            message.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

        bool valid =
            (message.Action == KneelAction && message.Value <= 1) ||
            (message.Action == RampDoorsAction && message.Value <= 1) ||
            (message.Action == PodDeployAction && message.Value <= 1) ||
            (message.Action == LiveryAction && message.Value < Ch56Domain.LiveryMaterialNames.Length) ||
            (message.Action == EwLaunchAction && message.Value == 1);
        if (!valid) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || !Ch56Template.Is(aircraft)) return;

        ulong throttleKey = ((ulong)aircraft.persistentID.Id << 8) | message.Action;
        if (!Throttle.Allow(throttleKey, Time.unscaledTime, IntentInterval)) return;
        ApplyServerIntent(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, Ch56State message)
    {
        if (!MissionProfile.AllowsModule(Ch56Domain.Subsystem) || message.Protocol != ProtocolVersion || GameAccess.IsServer())
            return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft))
            return;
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
