using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Networking.TheaterOps;

namespace BoscaliSummer.Features.Theater.Runtime.TheaterOps;

internal readonly struct GroundOperation
{
    internal readonly int Id;
    internal readonly string Key, Label;
    internal readonly TheaterOpKind Kind;
    internal readonly float X, Z, StartedAt;
    internal GroundOperation(int id, string key, string label, TheaterOpKind kind, float x, float z, float startedAt)
    { Id = id; Key = key; Label = label; Kind = kind; X = x; Z = z; StartedAt = startedAt; }
}

internal readonly struct GroundFront
{
    internal readonly string Key, Label;
    internal readonly float X, Z;
    internal GroundFront(string key, string label, float x, float z) { Key = key; Label = label; X = x; Z = z; }
}

internal sealed class TheaterPriorityService : MonoBehaviour, ISceneService
{
    internal static TheaterPriorityService Active { get; private set; }

    internal const int MaximumFactionLength = 64;

    private const float AuthorityInterval = 1f;

    private readonly PriorityTable table = new PriorityTable();

    private TheaterOpsSettings settings;
    private TheaterOpsNet network;
    private float nextAuthority;
    private bool authoritative;

    public void Configure(TheaterOpsSettings config, TheaterOpsNet net)
    {
        settings = config;
        network = net;
    }

    private void Awake() => Active = this;

    private void OnDestroy()
    {
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        table.Clear();
        if (network != null) network.ResetScene();
        nextAuthority = 0f;
        authoritative = false;
    }

    private void Update()
    {
        if (Time.unscaledTime < nextAuthority) return;
        nextAuthority = Time.unscaledTime + AuthorityInterval;
        authoritative = settings != null && settings.Enabled.Value &&
            MissionProfile.AllowsModule("theater-ops") && GameAccess.IsServer();
    }

    internal bool TryGetDirective(string faction, out PriorityDirective directive)
    {
        if (!authoritative || string.IsNullOrEmpty(faction))
        {
            directive = default;
            return false;
        }
        return table.TryGet(faction, out directive);
    }

    public bool TryGetMainEffort(string factionName, out string objectiveLabel)
    {
        objectiveLabel = null;
        if (!authoritative || string.IsNullOrEmpty(factionName) || !table.TryGet(factionName, out PriorityDirective directive)) return false;
        objectiveLabel = directive.Label;
        return !string.IsNullOrEmpty(objectiveLabel);
    }

    internal bool SetDirectedFix(FactionHQ hq, string key, string label, float x, float z)
    {
        if (!authoritative || hq == null || hq.faction == null ||
            string.IsNullOrEmpty(key) || key.Length > PriorityDirective.MaximumKeyLength ||
            float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z))
            return false;
        var directive = new PriorityDirective(key, label, x, 0f, z);
        if (!table.TrySet(hq.faction.factionName, directive)) return false;
        if (network != null) network.BroadcastState(hq.faction.factionName, directive);
        return true;
    }

    internal bool ClearDirective(FactionHQ hq)
    {
        if (!authoritative || hq == null || hq.faction == null) return false;
        if (!table.TryClear(hq.faction.factionName)) return false;

        if (network != null) network.BroadcastState(hq.faction.factionName, null);
        Plugin.Logger?.LogInfo("Theater priority cleared for " + hq.faction.factionName + ".");
        return true;
    }

    internal int CopyDirectives(List<KeyValuePair<string, PriorityDirective>> into) => table.CopyInto(into);

    internal void ApplyRemote(string faction, string key, string label, float x, float y, float z)
    {
        if (authoritative || string.IsNullOrEmpty(faction) || faction.Length > MaximumFactionLength)
            return;
        table.TrySet(faction, new PriorityDirective(key, label, x, y, z));
    }

    internal void ApplyRemoteClear(string faction)
    {
        if (authoritative || string.IsNullOrEmpty(faction) || faction.Length > MaximumFactionLength)
            return;
        table.TryClear(faction);
    }
}
