using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.Fx
{
    internal static class FxRtPool
    {
        internal const long CapBytes = 24L * 1024 * 1024;
        private const int MaxEntries = 48;

        private static readonly Dictionary<RenderTexture, long> owned =
            new Dictionary<RenderTexture, long>(MaxEntries);
        private static long usedBytes;

        public static long UsedBytes => usedBytes;

        public static bool Own(RenderTexture target)
        {
            if (target == null) return false;
            long bytes = FxBudget.RtBytes(target.width, target.height,
                FxBudget.ColourBits(target.format.ToString()), target.depth);
            if (owned.ContainsKey(target)) return true;
            if (owned.Count >= MaxEntries || usedBytes + bytes > CapBytes) return false;
            owned[target] = bytes;
            usedBytes += bytes;
            return true;
        }

        public static void Disown(RenderTexture target)
        {
            if (target == null) return;
            if (owned.TryGetValue(target, out long bytes))
            {
                owned.Remove(target);
                usedBytes -= bytes;
                if (usedBytes < 0) usedBytes = 0;
            }
        }

        public static void Describe(IDictionary<string, object> state)
        {
            if (state == null) return;
            state["fxRtBytes"] = usedBytes;
            state["fxRtCount"] = owned.Count;
        }

        internal static void ReleaseAll()
        {
            foreach (RenderTexture target in owned.Keys)
                if (target != null) UnityEngine.Object.Destroy(target);
            owned.Clear();
            usedBytes = 0;
        }
    }
}
