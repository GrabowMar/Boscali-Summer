using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

public enum HudTone : byte
{
    Info = 0,
    Ready = 1,
    Caution = 2,
    Warning = 3
}

internal sealed class HudLineHandle
{
    private readonly Action<HudTone, string, string, float> set;
    private readonly Action release;
    private bool released;

    internal HudLineHandle(Action<HudTone, string, string, float> set, Action release)
    {
        this.set = set;
        this.release = release;
    }

    public void Set(string text, HudTone tone = HudTone.Info) => Set(tone, text, null, -1f);

    public void Set(HudTone tone, string text, string detail = null, float bar = -1f)
    {
        if (!released) set?.Invoke(tone, text, detail, bar);
    }

    public void Clear() => Set(HudTone.Info, string.Empty, null, -1f);

    public void Release()
    {
        if (released) return;
        released = true;
        release?.Invoke();
    }
}

/// <summary>Where any feature posts a HUD notice or reserves a HUD line; notices sent before the HUD board exists are queued and shown once it binds.</summary>
internal static class HudBus
{
    public delegate bool ScreenBoxReader(out float left, out float top, out float right, out float bottom);
    public delegate HudLineHandle LineAcquirer(string owner, string channel, string key);

    private readonly struct PendingNotice
    {
        public readonly string Channel;
        public readonly HudTone Tone;
        public readonly string Text;
        public readonly string Detail;

        public PendingNotice(string channel, HudTone tone, string text, string detail)
        {
            Channel = channel;
            Tone = tone;
            Text = text;
            Detail = detail;
        }
    }

    /// <summary>The channel for the answer to a key the pilot just pressed: one line at a time, ahead of every other notice.</summary>
    public const string Prompt = "prompt";

    private const int MaxPending = 16;
    private static readonly Queue<PendingNotice> pending = new Queue<PendingNotice>(MaxPending);

    private static LineAcquirer acquirer;
    private static Action<string, HudTone, string, string> noticeSink;
    private static ScreenBoxReader screenBoxReader;
    private static Func<bool> showsWingReader, showsNoticesReader;

    public static bool Bound => noticeSink != null || acquirer != null;

    public static bool ShowsWing => showsWingReader != null && showsWingReader();

    /// <summary>Whether the mod's HUD has its notice line up. Otherwise the game's own report line has the word.</summary>
    public static bool ShowsNotices => showsNoticesReader != null && showsNoticesReader();

    public static void Bind(
        LineAcquirer acquire,
        Action<string, HudTone, string, string> notice,
        ScreenBoxReader screenBox = null,
        Func<bool> showsWing = null,
        Func<bool> showsNotices = null)
    {
        acquirer = acquire;
        noticeSink = notice;
        screenBoxReader = screenBox;
        showsWingReader = showsWing;
        showsNoticesReader = showsNotices;

        if (noticeSink != null)
        {
            while (pending.Count > 0)
            {
                PendingNotice item = pending.Dequeue();
                noticeSink(item.Channel, item.Tone, item.Text, item.Detail);
            }
        }
    }

    public static void Unbind()
    {
        acquirer = null;
        noticeSink = null;
        screenBoxReader = null;
        showsWingReader = null;
        showsNoticesReader = null;
    }

    public static void Notice(string channel, HudTone tone, string text, string detail = null)
    {
        if (noticeSink != null)
        {
            noticeSink(channel, tone, text, detail);
            return;
        }
        if (pending.Count >= MaxPending) pending.Dequeue();
        pending.Enqueue(new PendingNotice(channel, tone, text, detail));
    }

    public static HudLineHandle Acquire(object owner, string channel, string key)
    {
        string ownerName = owner as string ?? owner?.GetType().Name ?? string.Empty;
        return acquirer != null ? acquirer(ownerName, channel, key) : new HudLineHandle(null, null);
    }

    public static bool TryGetScreenBox(out float left, out float top, out float right, out float bottom)
    {
        if (screenBoxReader != null)
            return screenBoxReader(out left, out top, out right, out bottom);
        left = top = right = bottom = 0f;
        return false;
    }

    public static void ResetForScene()
    {
        pending.Clear();
    }

    public static void ClearBindings()
    {
        Unbind();
        pending.Clear();
    }
}
