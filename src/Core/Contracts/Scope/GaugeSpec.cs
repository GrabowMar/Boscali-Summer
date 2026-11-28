using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts.Scope
{
    internal enum ScopeTone : byte { Ink, Hi, Dim, Faint, Amber, Red, Plate, Bg, White }

    internal enum GaugeKind : byte { Arc, Ring, Bars, Bar, Needle, Mode }

    internal struct GaugeSpec
    {
        public string Id;
        public string Label, Text, Sub;

        public string Inner;
        public GaugeKind Kind;

        public float Value;

        public float Angle;
        public ScopeTone Tone;
        public bool Flash, Ready;

        public int Rank;

        public float[] Ticks;
        public int TickCount;
        public ScopeTone TickTone;
    }

    internal delegate bool GaugeProvider(out GaugeSpec spec);

    internal static class ScopeGauges
    {
        private static readonly List<string> Ids = new List<string>(8);
        private static readonly List<GaugeProvider> Providers = new List<GaugeProvider>(8);

        public static int Count => Ids.Count;

        public static void Register(string id, GaugeProvider provider)
        {
            if (string.IsNullOrEmpty(id) || provider == null) return;
            int at = Ids.IndexOf(id);
            if (at >= 0) { Providers[at] = provider; return; }
            Ids.Add(id);
            Providers.Add(provider);
        }

        public static void Unregister(string id, GaugeProvider provider)
        {
            int at = Ids.IndexOf(id);
            if (at < 0 || Providers[at] != provider) return;
            Ids.RemoveAt(at);
            Providers.RemoveAt(at);
        }

        public static bool TryRead(string id, out GaugeSpec spec) => TryRead(Ids.IndexOf(id), out spec);

        public static bool TryRead(int index, out GaugeSpec spec)
        {
            spec = default;
            if (index < 0 || index >= Providers.Count) return false;
            try
            {
                if (!Providers[index](out spec)) return false;
            }
            catch (Exception e)
            {
                ScopeFeeds.OnError?.Invoke("ScopeGauge." + Ids[index], e);
                return false;
            }
            if (string.IsNullOrEmpty(spec.Id)) spec.Id = Ids[index];
            return true;
        }
    }
}
