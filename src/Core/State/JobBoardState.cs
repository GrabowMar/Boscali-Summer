using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum JobKind : byte { Contract, Sortie, StrikePackage }

internal struct JobRow
{
    public JobKind Kind;
    public int Id;
    public string Title, Detail, State;
    public string Act;
    public bool ActLive;
    public bool Mine;
    public int Pay;
    public string Currency;
    public bool HasSite;
    public float X, Z;
}

/// <summary>
/// Collects the job cards for the map's mission page from registered sources and routes accept and release clicks back; the
/// Theater war contracts supply them.
/// </summary>
internal static class JobBoardState
{
    internal sealed class Source
    {
        public string Id { get; }
        public Action<List<JobRow>> CopyJobs { get; }
        public Action<int> Act { get; }
        public Action<int> Release { get; }

        public Source(string id, Action<List<JobRow>> copyJobs, Action<int> act, Action<int> release)
        {
            Id = id;
            CopyJobs = copyJobs;
            Act = act;
            Release = release;
        }
    }

    private static readonly List<Source> sources = new List<Source>(4);
    private static readonly List<Func<FactionHQ, IReadOnlyList<JobRow>>> providers = new List<Func<FactionHQ, IReadOnlyList<JobRow>>>(4);

    public static bool HasSources => sources.Count > 0 || providers.Count > 0;

    public static void RegisterSource(Source source)
    {
        if (source == null) return;
        for (int i = sources.Count - 1; i >= 0; i--)
            if (string.Equals(sources[i].Id, source.Id, StringComparison.Ordinal))
                sources.RemoveAt(i);
        sources.Add(source);
    }

    public static void UnregisterSource(string id)
    {
        for (int i = sources.Count - 1; i >= 0; i--)
            if (string.Equals(sources[i].Id, id, StringComparison.Ordinal))
                sources.RemoveAt(i);
    }

    public static Source FindSource(string id)
    {
        for (int i = 0; i < sources.Count; i++)
            if (string.Equals(sources[i].Id, id, StringComparison.Ordinal))
                return sources[i];
        return null;
    }

    public static void CopyAllJobs(List<JobRow> into)
    {
        if (into == null) return;
        into.Clear();
        for (int i = 0; i < sources.Count; i++) sources[i].CopyJobs?.Invoke(into);
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        sources.Clear();
        providers.Clear();
    }
}
