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
            slot.Swap(GameAccess.NetworkManagerOrNull?.Client?.MessageHandler);
        }

        internal static bool Poll(HandlerSlot server, HandlerSlot client, ref float next)
        {
            if (Time.unscaledTime < next) return false;
            next = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            server.Swap(network?.Server != null && network.Server.Active ? network.Server.MessageHandler : null);
            client.Swap(network?.Client?.MessageHandler);
            return true;
        }

        internal static void Broadcast<T>(T message)
        {
            NetworkServer server = GameAccess.NetworkManagerOrNull?.Server;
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
