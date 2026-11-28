using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts.Scope
{
    internal delegate bool ScopeProvider<T>(out T data) where T : struct;

    internal static class ScopeFeeds
    {
        private static class Slot<T> where T : struct
        {
            public static ScopeProvider<T> Provider;
            public static bool Tracked;
        }

        private static readonly List<Action> Resets = new List<Action>();

        public static Action<string, Exception> OnError;

        public static void Register<T>(ScopeProvider<T> provider) where T : struct
        {
            if (provider == null) return;
            if (!Slot<T>.Tracked)
            {
                Slot<T>.Tracked = true;
                Resets.Add(() => Slot<T>.Provider = null);
            }
            Slot<T>.Provider = provider;
        }

        public static void Unregister<T>(ScopeProvider<T> provider) where T : struct
        {
            if (provider != null && Slot<T>.Provider == provider) Slot<T>.Provider = null;
        }

        public static bool TryRead<T>(out T data) where T : struct
        {
            ScopeProvider<T> provider = Slot<T>.Provider;
            if (provider != null)
            {
                try { if (provider(out data)) return true; }
                catch (Exception e) { OnError?.Invoke("ScopeFeed." + typeof(T).Name, e); }
            }
            data = default;
            return false;
        }
    }
}
