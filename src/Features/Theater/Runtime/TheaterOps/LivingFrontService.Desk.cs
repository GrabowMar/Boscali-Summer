using UnityEngine;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.DynamicOperations;

namespace BoscaliSummer.Features.Theater.Runtime.TheaterOps;

internal sealed partial class LivingFrontService
{
    private readonly ReinforcementDesk desk = new ReinforcementDesk();
    private readonly FaultLedger deskFaults = new FaultLedger();
    private OperationsManager sorties;

    internal ReinforcementDesk Desk => desk;

    private static OperationFocus FocusOf(FactionWar war)
    {
        Operation op = war.Active;
        return op == null ? default : new OperationFocus(op.Id, LivingWarRules.RoleOf(op.Kind), op.Key, op.Name, op.X, op.Z, LivingWarRules.RadiusOf(op.Kind));
    }

    private void BindSorties()
    {
        OperationsManager source = OperationsManager.Active;
        if (ReferenceEquals(source, sorties)) return;
        if (sorties != null) sorties.Finished -= OnSortieFinished;
        sorties = source;
        desk.SortiesAvailable = source != null;
        if (source == null) return;
        source.Finished -= OnSortieFinished;
        source.Finished += OnSortieFinished;
    }

    private void UnbindSorties()
    {
        if (sorties != null) sorties.Finished -= OnSortieFinished;
        sorties = null;
        desk.ResetForScene();
    }

    private void OnSortieFinished(SortieOutcome outcome)
    {
        if (!Authoritative || MissionOver) return;
        FactionWar war = null;
        foreach (FactionWar candidate in wars.Values)
            if (candidate.HQ != null && candidate.HQ.GetInstanceID() == outcome.FactionId) { war = candidate; break; }
        if (war == null) return;
        float now = Time.timeSinceLevelLoad;
        OperationFocus live = FocusOf(war);
        Guard.Run(deskFaults, now, () =>
        {
            if (desk.OnSortieFinished(war.HQ, outcome, live, war.Log, now) && war.Published != null) Publish(war, now);
        }, LogFault, "sortie credit");
    }

    private void ReviewDesk(FactionWar war, float now)
    {
        OperationFocus live = FocusOf(war);
        Guard.Run(deskFaults, now, () => desk.Review(war.HQ, live, war.Log, now), LogFault, "reinforcement desk");
    }
}
