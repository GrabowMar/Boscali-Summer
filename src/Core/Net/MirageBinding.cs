using System;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Core.Net
{
    internal static class MirageSerializers
    {
        internal static void Install<T>(Action<NetworkWriter, T> write, Func<NetworkReader, T> read)
        {
            Writer<T>.Write = write;
            Reader<T>.Read = read;
            MessagePacker.RegisterMessage<T>();
        }
    }

    internal sealed class HandlerSlot
    {
        private readonly Action<MessageHandler> register;
        private readonly Action<MessageHandler> unregister;

        private HandlerSlot(Action<MessageHandler> register, Action<MessageHandler> unregister)
        {
            this.register = register;
            this.unregister = unregister;
        }

        internal MessageHandler Current { get; private set; }

        internal static HandlerSlot Of<T>(Action<INetworkPlayer, T> receive) => new HandlerSlot(
            h => h.RegisterHandler<T>((p, m) => receive(p, m), false),
            h => h.UnregisterHandler<T>());

        internal static HandlerSlot Of<T1, T2>(Action<INetworkPlayer, T1> receive1, Action<INetworkPlayer, T2> receive2) =>
            new HandlerSlot(
                h => { h.RegisterHandler<T1>((p, m) => receive1(p, m), false); h.RegisterHandler<T2>((p, m) => receive2(p, m), false); },
                h => { h.UnregisterHandler<T1>(); h.UnregisterHandler<T2>(); });

        internal static HandlerSlot Of<T1, T2, T3>(Action<INetworkPlayer, T1> receive1,
            Action<INetworkPlayer, T2> receive2, Action<INetworkPlayer, T3> receive3) =>
            new HandlerSlot(
                h =>
                {
                    h.RegisterHandler<T1>((p, m) => receive1(p, m), false);
                    h.RegisterHandler<T2>((p, m) => receive2(p, m), false);
                    h.RegisterHandler<T3>((p, m) => receive3(p, m), false);
                },
                h => { h.UnregisterHandler<T1>(); h.UnregisterHandler<T2>(); h.UnregisterHandler<T3>(); });

        internal bool Swap(MessageHandler next)
        {
            if (next == Current) return false;
            if (Current != null) unregister(Current);
            Current = next;
            if (next != null) register(next);
            return true;
        }

        internal void Release() => Swap(null);
    }
}
