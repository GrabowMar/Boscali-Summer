using System;
using BoscaliSummer.Features.Theater.Domain.DynamicOperations;
using UnityEngine;
using BoscaliSummer.Features.Theater.Networking.DynamicOperations;
using BoscaliSummer.Features.Theater.Runtime.HighCommand;

namespace BoscaliSummer.Features.Theater.Runtime.DynamicOperations;

internal sealed partial class OperationsManager
{
    private bool WingOnStation(Operation op) =>
        (op.Kind == OperationKind.Defend || op.Kind == OperationKind.Patrol) &&
        WingRosterState.SortieOrders.TryGetStatus(op.Id, out WingSortieStatus s) && s.State == WingSortieState.OnStation;

    private bool WingTasked(int id) => WingRosterState.SortieOrders.TryGetStatus(id, out WingSortieStatus s) &&
        (s.State == WingSortieState.Tasked || s.State == WingSortieState.OnStation || s.State == WingSortieState.Done);

    private void ReleaseWing(int id)
    {
        try { WingRosterState.SortieOrders.Release(id); }
        catch (Exception e) { Plugin.Logger?.LogWarning("[Operations] Wing release failed: " + e.Message); }
    }
}

internal sealed partial class OperationsManager
{
    private void AddStrikePost(FactionHQ hq, FactionBoard board, float now, float scale, int chainDepth)
    {
        HighCommandManager staff = HighCommandManager.Active;
        if (staff == null) return;

        float x = tie.IsLive ? tie.X : float.NaN, z = tie.IsLive ? tie.Z : float.NaN;
        float reach = tie.IsLive ? SortieFocusRules.ClampRadius(tie.Radius) : 60000f;
        if (!staff.TryPickStrikePost(hq, x, z, reach, id => board.Rules.WasIssued(OperationKind.StrikePost, id + 1), out CommandPostTarget post) ||
            post.Post == null || board.Rules.WasIssued(OperationKind.Interdict, post.Post.GetInstanceID())) return;
        DistanceToOwnedBase(new Vector3(post.X, 0f, post.Z), hq, out Airbase anchor);
        if (anchor == null) return;

        Target target = Add(board, now, OperationKind.StrikePost, anchor, post.Post, hq, OperationReward.None, 1200, 100, scale, chainDepth, post.Id + 1);
        if (target == null) return;
        target.Position = new Vector3(post.X, post.Y, post.Z);
        target.Radius = 0f;
        target.SubjectId = post.Id;
        target.Name = OperationsNet.Text(post.Rank + " " + post.Name + " · " + post.Site);
    }

    private static bool IsStrikePostUnit(FactionBoard board, Unit unit)
    {
        for (int i = 0; i < board.Targets.Count; i++)
            if (board.Targets[i].Mission.Kind == OperationKind.StrikePost && board.Targets[i].Mission.IsLive && ReferenceEquals(board.Targets[i].Unit, unit)) return true;
        return false;
    }
}
