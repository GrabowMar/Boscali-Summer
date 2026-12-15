using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

[NetworkMessage]
internal struct WeatherSyncMessage
{
    public byte Protocol;
    public float TargetConditions;
    public float TargetCloudHeight;
    public float TargetWindX;
    public float TargetWindZ;
    public float TargetTurbulence;
    public uint MissionTimeSeconds;
    public float ForcedRain;
    public uint FieldSeed;
    public byte FieldStory;
    public byte FieldSkyPin;
    public byte FieldSalt;
    public byte FieldMissionClass;
    public float FieldOpeningBase;
    public float FieldHeading;
    public float FieldEpoch;
    public float FieldOffset;
    public float FieldSystemSpeed;
    public bool FieldDynamic;
    public bool FieldManual;
    public byte FieldSets;
    public bool FieldHasAnchor;
    public float FieldAnchorX;
    public float FieldAnchorZ;
    public float FieldSetOriginSquall;
    public float FieldSetOriginSupercell;
    public float FieldSetOriginCell;
    public byte FieldClimate;
}

internal static class WeatherSyncKey
{
    // The local field advances on the mission clock. A later timestamp alone does not invalidate it.
    public static bool Repeats(in WeatherSyncMessage message, WeatherKey current, WeatherKey incoming,
        bool manual, float? forcedRain) =>
        current != null && current.Equals(incoming) && manual == message.FieldManual &&
        forcedRain == Rain(message);

    public static float? Rain(in WeatherSyncMessage message) =>
        message.ForcedRain >= 0f ? message.ForcedRain : (float?)null;

    public static WeatherKeyWire.Fields Read(in WeatherSyncMessage m) => new WeatherKeyWire.Fields
    {
        Seed = m.FieldSeed, Story = m.FieldStory, SkyPin = m.FieldSkyPin, LayoutSalt = m.FieldSalt,
        MissionClass = m.FieldMissionClass, OpeningBase = m.FieldOpeningBase, HeadingDeg = m.FieldHeading,
        Epoch = m.FieldEpoch, Offset = m.FieldOffset, SystemSpeed = m.FieldSystemSpeed, Dynamic = m.FieldDynamic,
        Sets = m.FieldSets, HasAnchor = m.FieldHasAnchor, AnchorX = m.FieldAnchorX, AnchorZ = m.FieldAnchorZ,
        SetOriginSquall = m.FieldSetOriginSquall, SetOriginSupercell = m.FieldSetOriginSupercell,
        SetOriginCell = m.FieldSetOriginCell, Climate = m.FieldClimate,
    };

    public static void Write(ref WeatherSyncMessage m, in WeatherKeyWire.Fields f)
    {
        m.FieldSeed = f.Seed;
        m.FieldStory = f.Story;
        m.FieldSkyPin = f.SkyPin;
        m.FieldSalt = f.LayoutSalt;
        m.FieldMissionClass = f.MissionClass;
        m.FieldOpeningBase = f.OpeningBase;
        m.FieldHeading = f.HeadingDeg;
        m.FieldEpoch = f.Epoch;
        m.FieldOffset = f.Offset;
        m.FieldSystemSpeed = f.SystemSpeed;
        m.FieldDynamic = f.Dynamic;
        m.FieldSets = f.Sets;
        m.FieldHasAnchor = f.HasAnchor;
        m.FieldAnchorX = f.AnchorX;
        m.FieldAnchorZ = f.AnchorZ;
        m.FieldSetOriginSquall = f.SetOriginSquall;
        m.FieldSetOriginSupercell = f.SetOriginSupercell;
        m.FieldSetOriginCell = f.SetOriginCell;
        m.FieldClimate = f.Climate;
    }
}

internal sealed class WeatherNet : MonoBehaviour
{
    public const byte ProtocolVersion = 9;

    private WeatherManager manager;
    private NetHub hub;
    private float nextPeerCheck;
    private int knownPeers;
    private float resyncAt;
    private int resyncsLeft;

    public void Configure(WeatherManager owner, NetHub netHub = null)
    {
        manager = owner;
        if (netHub != null && !ReferenceEquals(hub, netHub))
        {
            if (hub != null) hub.ClientAuthenticated -= OnPeerAuthenticated;
            hub = netHub;
            hub.ClientAuthenticated += OnPeerAuthenticated;
        }
    }

    private void OnDestroy()
    {
        if (hub != null) hub.ClientAuthenticated -= OnPeerAuthenticated;
        hub = null;
    }

    public void ArmResends()
    {
        resyncAt = Time.unscaledTime + 1f;
        resyncsLeft = 2;
    }

    public void ResetScene()
    {
        nextPeerCheck = 0f;
        knownPeers = 0;
        resyncsLeft = 0;
    }

    // NetHub waits for the map and character. A late join must not restart the lobby's heartbeat.
    private void OnPeerAuthenticated(INetworkPlayer peer)
    {
        if (hub == null || manager == null || peer == null || peer.IsHost ||
            !peer.IsConnected || !peer.IsAuthenticated || !peer.SceneIsReady || !peer.HasCharacter) return;
        if (manager.TryGetSnapshot(out WeatherSyncMessage message)) hub.SendTo(peer, message);
    }

    private void Update()
    {
        // Only a standalone manager lacks the loaded-peer callback.
        if (hub == null && Time.unscaledTime >= nextPeerCheck)
        {
            nextPeerCheck = Time.unscaledTime + 1.0f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            NetworkServer server = network != null ? network.Server : null;
            int peers = server != null && server.Active ? server.AuthenticatedPlayers?.Count ?? 0 : 0;
            if (peers > knownPeers) ArmResends();
            knownPeers = peers;
        }
        if (resyncsLeft > 0 && Time.unscaledTime >= resyncAt)
        {
            resyncsLeft--;
            resyncAt = Time.unscaledTime + 3f;
            if (manager != null) manager.ResendSync();
        }
    }

    public void Broadcast(WeatherSyncMessage message)
    {
        if (!GameAccess.IsServer()) return;
        message.Protocol = ProtocolVersion;
        if (hub != null)
        {
            hub.Broadcast(message, excludeLocalPlayer: true);
            return;
        }
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server != null && server.Active)
            server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    internal void ReceiveWeatherSync(INetworkPlayer sender, WeatherSyncMessage message)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule("weather") || message.Protocol != ProtocolVersion ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected)
            return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (client == null || !client.Active || !client.IsConnected || !ReferenceEquals(sender, client.Player))
            return;
        if (!ValidSyncFloats(message)) return;
        if (manager != null) manager.ApplyNetworkSync(message);
    }

    private static bool ValidSyncFloats(in WeatherSyncMessage m) =>
        float.IsFinite(m.TargetConditions) && float.IsFinite(m.TargetCloudHeight) &&
        float.IsFinite(m.TargetWindX) && float.IsFinite(m.TargetWindZ) &&
        float.IsFinite(m.TargetTurbulence) && float.IsFinite(m.ForcedRain) &&
        float.IsFinite(m.FieldOpeningBase) && float.IsFinite(m.FieldHeading) &&
        float.IsFinite(m.FieldEpoch) && float.IsFinite(m.FieldOffset) &&
        float.IsFinite(m.FieldSystemSpeed) && float.IsFinite(m.FieldAnchorX) &&
        float.IsFinite(m.FieldAnchorZ) && float.IsFinite(m.FieldSetOriginSquall) &&
        float.IsFinite(m.FieldSetOriginSupercell) && float.IsFinite(m.FieldSetOriginCell);

    internal static void Write(NetworkWriter w, WeatherSyncMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WriteSingle(v.TargetConditions);
        w.WriteSingle(v.TargetCloudHeight);
        w.WriteSingle(v.TargetWindX);
        w.WriteSingle(v.TargetWindZ);
        w.WriteSingle(v.TargetTurbulence);
        w.WritePackedUInt32(v.MissionTimeSeconds);
        w.WriteSingle(v.ForcedRain);
        w.WritePackedUInt32(v.FieldSeed);
        w.WriteByte(v.FieldStory);
        w.WriteByte(v.FieldSkyPin);
        w.WriteByte(v.FieldSalt);
        w.WriteByte(v.FieldMissionClass);
        w.WriteSingle(v.FieldOpeningBase);
        w.WriteSingle(v.FieldHeading);
        w.WriteSingle(v.FieldEpoch);
        w.WriteSingle(v.FieldOffset);
        w.WriteSingle(v.FieldSystemSpeed);
        w.WriteByte((byte)(v.FieldDynamic ? 1 : 0));
        w.WriteByte((byte)(v.FieldManual ? 1 : 0));
        w.WriteByte(v.FieldSets);
        w.WriteByte((byte)(v.FieldHasAnchor ? 1 : 0));
        w.WriteSingle(v.FieldAnchorX);
        w.WriteSingle(v.FieldAnchorZ);
        w.WriteSingle(v.FieldSetOriginSquall);
        w.WriteSingle(v.FieldSetOriginSupercell);
        w.WriteSingle(v.FieldSetOriginCell);
        w.WriteByte(v.FieldClimate);
    }

    internal static WeatherSyncMessage Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var message = new WeatherSyncMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return message;

        message.TargetConditions = r.ReadSingle();
        message.TargetCloudHeight = r.ReadSingle();
        message.TargetWindX = r.ReadSingle();
        message.TargetWindZ = r.ReadSingle();
        message.TargetTurbulence = r.ReadSingle();
        message.MissionTimeSeconds = r.ReadPackedUInt32();
        message.ForcedRain = r.ReadSingle();
        message.FieldSeed = r.ReadPackedUInt32();
        message.FieldStory = r.ReadByte();
        message.FieldSkyPin = r.ReadByte();
        message.FieldSalt = r.ReadByte();
        message.FieldMissionClass = r.ReadByte();
        message.FieldOpeningBase = r.ReadSingle();
        message.FieldHeading = r.ReadSingle();
        message.FieldEpoch = r.ReadSingle();
        message.FieldOffset = r.ReadSingle();
        message.FieldSystemSpeed = r.ReadSingle();
        message.FieldDynamic = r.ReadByte() != 0;
        message.FieldManual = r.ReadByte() != 0;
        message.FieldSets = r.ReadByte();
        message.FieldHasAnchor = r.ReadByte() != 0;
        message.FieldAnchorX = r.ReadSingle();
        message.FieldAnchorZ = r.ReadSingle();
        message.FieldSetOriginSquall = r.ReadSingle();
        message.FieldSetOriginSupercell = r.ReadSingle();
        message.FieldSetOriginCell = r.ReadSingle();
        message.FieldClimate = r.ReadByte();
        return message;
    }
}
