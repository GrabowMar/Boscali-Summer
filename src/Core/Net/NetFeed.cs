using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Core.Net
{
    internal static class NetFeed
    {
        internal static void Poll(HandlerSlot slot, ref float next)
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            slot.Swap(network != null && network.Client != null ? network.Client.MessageHandler : null);
        }

        internal static bool Poll(HandlerSlot server, HandlerSlot client, ref float next)
        {
            if (Time.unscaledTime < next) return false;
            next = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            server.Swap(network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null);
            client.Swap(network != null && network.Client != null ? network.Client.MessageHandler : null);
            return true;
        }

        internal static void Broadcast<T>(T message)
        {
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            NetworkServer server = network != null ? network.Server : null;
            if (server != null && server.Active) server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: true);
        }
    }

    internal abstract class ClientFeed<T> : MonoBehaviour, ISceneService
    {
        private HandlerSlot slot;
        protected float nextRegistration;
        private HandlerSlot Handlers => slot ??= HandlerSlot.Of<T>(Receive);

        public virtual void ResetForScene() { }

        protected virtual void Update() => NetFeed.Poll(Handlers, ref nextRegistration);

        protected virtual void OnDestroy() => Handlers.Release();

        protected abstract void Receive(INetworkPlayer sender, T message);
    }
}
