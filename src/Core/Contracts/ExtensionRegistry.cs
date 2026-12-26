using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts;

/// <summary>
/// Pure generic registry for extension-contributed UI tabs, pages, and ordered entries, replacing duplicated
/// per-contract static list + revision wrappers.
/// </summary>
internal sealed class ExtensionRegistry<T> where T : class
{
    private readonly List<T> items = new List<T>();
    private readonly Func<T, T, bool> sameKey;
    private readonly Comparison<T> order;

    public ExtensionRegistry(Func<T, T, bool> sameKey = null, Comparison<T> order = null)
    {
        this.sameKey = sameKey;
        this.order = order;
    }

    public IReadOnlyList<T> Items => items;
    public int Revision { get; private set; }

    public bool Add(T item)
    {
        if (item == null || Contains(item)) return false;
        if (order == null)
        {
            items.Add(item);
        }
        else
        {
            int at = items.Count;
            for (int i = 0; i < items.Count; i++)
            {
                if (order(items[i], item) > 0)
                {
                    at = i;
                    break;
                }
            }
            items.Insert(at, item);
        }
        Revision++;
        return true;
    }

    public Action Register(T item)
    {
        Add(item);
        return () => Remove(item);
    }

    public bool Remove(T item)
    {
        if (item == null || !items.Remove(item)) return false;
        Revision++;
        return true;
    }

    public void Clear()
    {
        if (items.Count == 0) return;
        items.Clear();
        Revision++;
    }

    private bool Contains(T candidate)
    {
        if (sameKey == null) return items.Contains(candidate);
        for (int i = 0; i < items.Count; i++)
            if (sameKey(items[i], candidate)) return true;
        return false;
    }
}
