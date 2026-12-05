using System.Collections;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fire;

[NetworkMessage]
internal struct FireIgnitedMessage
{
    public float X;
    public float Y;
    public float Z;
    public float RemainingLifetime;
    public float ClusterScale;
    public bool Forest;
}

[NetworkMessage]
internal struct RuinCreatedMessage
{
    public float X;
    public float Y;
    public float Z;
    public float HalfX;
    public float HalfZ;
    public float AgeSeconds;
}

internal static class FireNet
{
    private static FireAndDestructionSettings fire;

    internal static void Register(ModuleContext ctx, FireAndDestructionSettings settings)
    {
        fire = settings;
        ctx.AddNetMessage<FireIgnitedMessage>(WriteFire, ReadFire, onClient: ReceiveFire);
        ctx.AddNetMessage<RuinCreatedMessage>(WriteRuin, ReadRuin, onClient: ReceiveRuin);
        NetHub hub = ctx.Net;
        if (hub != null)
        {
            hub.ClientAuthenticated += OnServerAuthenticated;
            ctx.OnTeardown(() => { hub.ClientAuthenticated -= OnServerAuthenticated; fire = null; });
        }
    }

    public static void BroadcastFire(
        GlobalPosition position, float remainingLifetime, bool forest, float clusterScale)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(ToFireMessage(position, remainingLifetime, forest, clusterScale));
    }

    public static void SendFire(
        INetworkPlayer player, GlobalPosition position, float remainingLifetime, bool forest, float clusterScale)
    {
        if (!GameAccess.IsServer() || player == null || NetHub.Live == null) return;
        NetHub.Live.SendTo(player, ToFireMessage(position, remainingLifetime, forest, clusterScale));
    }

    public static void BroadcastRuin(GlobalPosition position, Vector2 halfExtents)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(ToRuinMessage(position, halfExtents, 0f));
    }

    public static void SendRuin(
        INetworkPlayer player, GlobalPosition position, Vector2 halfExtents, float ageSeconds)
    {
        if (!GameAccess.IsServer() || player == null || NetHub.Live == null) return;
        NetHub.Live.SendTo(player, ToRuinMessage(position, halfExtents, ageSeconds));
    }

    private static void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || WorldFireService.Active == null) return;
        WorldFireService.Active.StartCoroutine(SendLateJoinSnapshot(player));
    }

    private static IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(3f);
        SendSnapshot(player);
        yield return new WaitForSecondsRealtime(6f);
        SendSnapshot(player);
    }

    private static void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || !player.IsAuthenticated) return;
        if (WorldFireService.Active != null) WorldFireService.Active.SendSnapshot(player);
        if (RuinLedger.Active != null) RuinLedger.Active.SendSnapshot(player);
    }

    private static void ReceiveFire(INetworkPlayer player, FireIgnitedMessage message)
    {
        if (!float.IsFinite(message.X) || !float.IsFinite(message.Y) || !float.IsFinite(message.Z) ||
            !float.IsFinite(message.RemainingLifetime) || message.RemainingLifetime <= 0f ||
            !float.IsFinite(message.ClusterScale) || message.ClusterScale <= 0f)
            return;
        if (fire != null && FireVisualsManager.Active != null)
            FireVisualsManager.Active.ShowFire(new GlobalPosition(message.X, message.Y, message.Z),
                message.RemainingLifetime, fire.FireLifetime, message.Forest, message.ClusterScale);
    }

    private static void ReceiveRuin(INetworkPlayer player, RuinCreatedMessage message)
    {
        if (!float.IsFinite(message.X) || !float.IsFinite(message.Y) || !float.IsFinite(message.Z) ||
            !float.IsFinite(message.HalfX) || !float.IsFinite(message.HalfZ) ||
            message.HalfX <= 0f || message.HalfZ <= 0f ||
            !float.IsFinite(message.AgeSeconds) || message.AgeSeconds < 0f)
            return;
        if (FireVisualsManager.Active != null)
            FireVisualsManager.Active.ShowRuin(new GlobalPosition(message.X, message.Y, message.Z),
                new Vector2(message.HalfX, message.HalfZ), message.AgeSeconds);
    }

    private static void WriteFire(NetworkWriter writer, FireIgnitedMessage message)
    {
        writer.WriteSingle(message.X); writer.WriteSingle(message.Y); writer.WriteSingle(message.Z);
        writer.WriteSingle(message.RemainingLifetime);
        writer.WriteSingle(message.ClusterScale);
        writer.WriteBooleanExtension(message.Forest);
    }

    private static FireIgnitedMessage ReadFire(NetworkReader reader) => new FireIgnitedMessage
    {
        X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
        RemainingLifetime = reader.ReadSingle(), ClusterScale = reader.ReadSingle(),
        Forest = reader.ReadBooleanExtension()
    };

    private static void WriteRuin(NetworkWriter writer, RuinCreatedMessage message)
    {
        writer.WriteSingle(message.X); writer.WriteSingle(message.Y); writer.WriteSingle(message.Z);
        writer.WriteSingle(message.HalfX); writer.WriteSingle(message.HalfZ);
        writer.WriteSingle(message.AgeSeconds);
    }

    private static RuinCreatedMessage ReadRuin(NetworkReader reader) => new RuinCreatedMessage
    {
        X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
        HalfX = reader.ReadSingle(), HalfZ = reader.ReadSingle(),
        AgeSeconds = reader.ReadSingle()
    };

    private static FireIgnitedMessage ToFireMessage(
        GlobalPosition position, float lifetime, bool forest, float clusterScale) => new FireIgnitedMessage
    {
        X = position.x, Y = position.y, Z = position.z, RemainingLifetime = lifetime,
        Forest = forest, ClusterScale = clusterScale
    };

    private static RuinCreatedMessage ToRuinMessage(
        GlobalPosition position, Vector2 halfExtents, float ageSeconds) => new RuinCreatedMessage
    {
        X = position.x, Y = position.y, Z = position.z,
        HalfX = halfExtents.x, HalfZ = halfExtents.y,
        AgeSeconds = ageSeconds
    };
}
