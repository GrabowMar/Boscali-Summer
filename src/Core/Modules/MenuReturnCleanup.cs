using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Central registry of transient asset cleanup callbacks invoked once when returning to the Main Menu
/// (never during Encyclopedia or active play), followed by a single unused-asset sweep.
/// </summary>
internal static class MenuReturnCleanup
{
    private sealed class Entry
    {
        internal readonly string OwnerId;
        internal readonly Action Callback;
        internal readonly int Order;
        internal readonly long Sequence;

        internal Entry(string ownerId, Action callback, int order, long sequence)
        {
            OwnerId = ownerId;
            Callback = callback;
            Order = order;
            Sequence = sequence;
        }
    }

    private static readonly object Gate = new object();
    private static readonly List<Entry> Entries = new List<Entry>();
    private static long nextSequence;
    private static bool running;
    private static Func<bool> configuredIsAtMenu;
    private static Action configuredRunUnloadUnused;

    internal static int RegisteredCount
    {
        get
        {
            lock (Gate) return Entries.Count;
        }
    }

    internal static void Configure(Func<bool> isAtMenu, Action runUnloadUnused)
    {
        lock (Gate)
        {
            configuredIsAtMenu = isAtMenu;
            configuredRunUnloadUnused = runUnloadUnused;
        }
    }

    internal static void Register(string ownerId, Action onMenuReturn, int order = 50)
    {
        if (string.IsNullOrEmpty(ownerId) || onMenuReturn == null) return;
        lock (Gate)
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Entries[i].OwnerId, ownerId, StringComparison.Ordinal))
                    Entries.RemoveAt(i);
            }
            Entries.Add(new Entry(ownerId, onMenuReturn, order, ++nextSequence));
        }
    }

    internal static void Unregister(string ownerId)
    {
        if (string.IsNullOrEmpty(ownerId)) return;
        lock (Gate)
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Entries[i].OwnerId, ownerId, StringComparison.Ordinal))
                    Entries.RemoveAt(i);
            }
        }
    }

    internal static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            nextSequence = 0;
        }
    }

    internal static bool RunIfAtMainMenu()
    {
        Func<bool> isAtMenu;
        Action runUnloadUnused;
        lock (Gate)
        {
            isAtMenu = configuredIsAtMenu;
            runUnloadUnused = configuredRunUnloadUnused;
        }
        return RunIfAtMainMenu(isAtMenu, runUnloadUnused);
    }

    internal static bool RunIfAtMainMenu(Func<bool> isAtMenu, Action runUnloadUnused)
    {
        if (isAtMenu == null) return false;

        bool atMenu;
        try
        {
            atMenu = isAtMenu();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("MenuReturnCleanup.IsAtMenu", ex);
            return false;
        }
        if (!atMenu) return false;

        Entry[] snapshot;
        lock (Gate)
        {
            if (running) return false;
            running = true;
            snapshot = Entries.Count > 0 ? Entries.ToArray() : Array.Empty<Entry>();
        }

        try
        {
            Array.Sort(snapshot, CompareEntries);
            for (int i = 0; i < snapshot.Length; i++)
            {
                Entry entry = snapshot[i];
                try
                {
                    entry.Callback();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("MenuReturnCleanup." + entry.OwnerId, ex);
                }
            }

            if (runUnloadUnused != null)
            {
                try
                {
                    runUnloadUnused();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("MenuReturnCleanup.UnloadUnusedAssets", ex);
                }
            }
            return true;
        }
        finally
        {
            lock (Gate) running = false;
        }
    }

    private static int CompareEntries(Entry a, Entry b)
    {
        int cmp = a.Order.CompareTo(b.Order);
        return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
    }
}
