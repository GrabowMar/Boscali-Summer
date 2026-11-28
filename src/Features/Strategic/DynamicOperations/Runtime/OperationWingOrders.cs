using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.DynamicOperations.Domain;

namespace BoscaliSummer.Features.DynamicOperations.Runtime
{
    internal sealed partial class OperationsManager
    {
        private static IWingSortieOrders Wing => ModuleServices.TryGet(out IWingSortieOrders found) ? found : null;

        private bool WingOnStation(Operation op) =>
            (op.Kind == OperationKind.Defend || op.Kind == OperationKind.Patrol) && Wing != null &&
            Wing.TryGetStatus(op.Id, out WingSortieStatus s) && s.State == WingSortieState.OnStation;

        private bool WingTasked(int id) => Wing != null && Wing.TryGetStatus(id, out WingSortieStatus s) &&
            (s.State == WingSortieState.Tasked || s.State == WingSortieState.OnStation || s.State == WingSortieState.Done);

        private void ReleaseWing(int id)
        {
            try { Wing?.Release(id); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Operations] Wing release failed: " + e.Message); }
        }
    }
}
