using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Scope gauges share a bounded set of lines. Some publishers hold their handle,
// others reacquire it on every update and let it expire when the source goes away.
internal sealed class VanguardHudLines
{
    internal const int Capacity = 32;
    private readonly List<Line> lines = new List<Line>(Capacity);
    private readonly Func<float> clock;

    internal VanguardHudLines(Func<float> clock) => this.clock = clock;

    internal HudLineHandle Acquire(string owner, string channel, string key, string label)
    {
        float now = clock();
        Line stale = null;
        foreach (Line line in lines)
        {
            if (line.Channel == channel && line.Owner == owner && line.Key == key) return line.Handle;
            if (!line.Live(now) && (stale == null || line.At < stale.At)) stale = line;
        }
        if (lines.Count >= Capacity)
        {
            if (stale == null) return null;
            stale.Handle.Release();
        }
        var created = new Line(this, owner, channel, key, label);
        lines.Add(created);
        return created.Handle;
    }

    internal Line Best(string channel)
    {
        float now = clock();
        Line best = null;
        foreach (Line line in lines)
            if (line.Channel == channel && line.Live(now) &&
                (best == null || line.Tone > best.Tone || line.Tone == best.Tone && line.At > best.At)) best = line;
        return best;
    }

    internal void Clear()
    {
        while (lines.Count > 0) lines[lines.Count - 1].Handle.Release();
    }

    internal sealed class Line
    {
        private readonly VanguardHudLines pool;
        private readonly string prefix;
        internal readonly HudLineHandle Handle;
        internal readonly string Owner, Channel, Key;
        internal string Text, Detail;
        internal HudTone Tone;
        internal float Bar, At = float.NegativeInfinity;
        private string sourceText, sourceDetail;

        internal Line(VanguardHudLines pool, string owner, string channel, string key, string label)
        {
            this.pool = pool;
            Owner = owner;
            Channel = channel;
            Key = key;
            prefix = label + " ";
            Handle = new HudLineHandle(Set, Release);
        }

        internal bool Live(float now) => now - At <= 2f;

        // A released HudLineHandle permanently ignores Set. Remove it from lookup immediately.
        private void Release() => pool.lines.Remove(this);

        private void Set(HudTone tone, string text, string detail, float bar)
        {
            Tone = tone;
            Bar = Math.Clamp(bar, 0f, 1f);
            At = pool.clock();
            if (sourceText != text)
            {
                sourceText = text;
                string value = text != null && text.StartsWith(prefix, StringComparison.Ordinal) ? text.Substring(prefix.Length).TrimStart() : text ?? "";
                Text = value.Length <= 14 ? value : value.Substring(0, 13) + "…";
            }
            if (sourceDetail != detail)
            {
                sourceDetail = detail;
                Detail = detail == null || detail.Length <= 16 ? detail : detail.Substring(0, 15) + "…";
            }
        }
    }
}
