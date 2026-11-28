using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.Str
{
    internal sealed class StrControls
    {
        internal readonly struct PressResult
        {
            public readonly bool Ok;
            public readonly StrAct Act;
            public PressResult(bool ok, StrAct act) { Ok = ok; Act = act; }
        }

        private sealed class Entry
        {
            public Func<StrAct> Gate, Press;
        }

        private readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(64);

        internal int Collisions { get; private set; }

        internal void Register(string id, Func<StrAct> gate, Func<StrAct> press)
        {
            if (string.IsNullOrEmpty(id) || press == null) return;
            if (map.ContainsKey(id)) Collisions++;
            map[id] = new Entry { Gate = gate, Press = press };
        }

        internal void Remove(string id)
        {
            if (id != null) map.Remove(id);
        }

        internal int Count => map.Count;

        internal PressResult Press(string id)
        {
            if (id == null || !map.TryGetValue(id, out Entry e)) return new PressResult(false, Unknown(id));
            StrAct gate = e.Gate != null ? e.Gate() : new StrAct(StrWhy.None, "");
            if (!gate.Allowed) return new PressResult(false, gate);
            StrAct done = e.Press();
            return new PressResult(done.Allowed, done);
        }

        internal void Clear()
        {
            map.Clear();
            Collisions = 0;
        }

        private static StrAct Unknown(string id) =>
            new StrAct(StrWhy.NoBoard, "NO CONTROL NAMED " + (string.IsNullOrEmpty(id) ? "NOTHING" : id.ToUpperInvariant()) + " ON THIS PAGE");
    }
}
