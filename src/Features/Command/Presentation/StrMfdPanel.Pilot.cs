using NuclearOption.Networking;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed partial class StrMfdPanel
{
    private const int TaskSlots = 4;
    private StrSectionBar taskSection;
    private readonly AvRow[] taskRows = new AvRow[TaskSlots];
    private readonly AvControl[] taskButtons = new AvControl[TaskSlots];
    private readonly WarContractView[] tasks = new WarContractView[TaskSlots];

    private void ComposePilotTasks(AvFlow page)
    {
        taskSection = Live(TabCommand, page.Add(new StrSectionBar(page.Content, "Pilot tasks", "", AvIcon.Plane)));
        for (int i = 0; i < TaskSlots; i++)
        {
            int slot = i;
            AvRow row = Live(TabCommand, page.Add(new AvRow(page.Content, () => LocateTask(slot)) { Dense = true }));
            taskRows[i] = row;
            taskButtons[i] = row.AddTrailing(new AvControl.Spec("TAKE", () => ToggleTask(slot), AvButtonStyle.Default));
            taskButtons[i].SingleLine();
        }
    }

    private void ClearPilotTasks()
    {
        taskSection = null;
        for (int i = 0; i < TaskSlots; i++)
        {
            tasks[i] = default;
            taskRows[i] = null;
            taskButtons[i] = null;
        }
    }

    private static ulong PilotId() =>
        GameManager.GetLocalPlayer(out Player player) && player != null ? PlayerIdentity.Of(player) : PlayerIdentity.None;

    private void BindPilotTasks(in WarSnapshotView snap, byte side)
    {
        ulong local = PilotId();
        int count = 0, active = 0;
        // Keep accepted tasks visible across front changes, followed by this front's offers.
        for (int pass = 0; pass < 3; pass++)
        for (int i = 0; i < snap.Contracts.Count; i++)
        {
            WarContractView task = snap.Contracts[i];
            if (task.Side != side || task.Status == WarContractStatus.Completed) continue;
            bool taken = task.Status == WarContractStatus.Active;
            if ((taken ? 0 : task.TargetFrontId == selectedFrontId ? 1 : 2) != pass) continue;
            if (taken) active++;
            if (count < TaskSlots) tasks[count++] = task;
        }
        taskSection.SetSummary(count == 0 ? "No current tasks" : $"{active}/2 active");
        for (int i = 0; i < TaskSlots; i++)
        {
            taskRows[i].SetShown(i < count);
            if (i >= count) { tasks[i] = default; continue; }
            WarContractView task = tasks[i];
            bool taken = task.Status == WarContractStatus.Active;
            bool mine = taken && local == task.AcceptedByPlayerId;
            string detail = taken ? $"{task.AcceptedByName} · {AvNum.PercentWhole(task.Progress)}"
                : task.TargetFrontId <= 0 ? "Theater" : task.TargetFrontId == selectedFrontId ? "This front" : $"Front {task.TargetFrontId}";
            if (task.Xp > 0) detail += $"   ·   +{task.Xp} alloc";
            taskRows[i].Set(task.Title, detail, task.Money > 0 ? AvNum.Money(task.Money) : "",
                mine ? AvState.Ready : taken ? AvState.Inert : AvState.Info);
            AvTip.Set(taskRows[i].Rect, task.Detail + "\nSelect to locate on the map.");
            AvTip.Set(taskButtons[i].Rect, mine ? "Release this task for another pilot."
                : taken ? "Accepted by " + task.AcceptedByName : active >= 2 ? "Two tasks are already active."
                : "Accept this task and locate it on the map.");
            taskButtons[i].Label = mine ? "DROP" : taken ? "HELD" : "TAKE";
            taskButtons[i].Interactable = mine || (!taken && active < 2);
        }
    }

    private void LocateTask(int slot)
    {
        WarContractView task = tasks[slot];
        if (task.Id == 0 || task.Side != WarState.LocalSide) return;
        CommandOverlayState.MapProjection.Focus(task.X, task.Z);
        AvUiSound.Play(AvUiCue.Press);
    }

    private void ToggleTask(int slot)
    {
        WarContractView task = tasks[slot];
        if (task.Id == 0 || task.Side != WarState.LocalSide) return;
        bool drop = task.Status == WarContractStatus.Active;
        if (drop && task.AcceptedByPlayerId != PilotId()) return;
        WarOrderResult result = drop ? WarState.CancelContract(task.Id) : WarState.AcceptContract(task.Id);
        Feedback(result, drop ? AvUiCue.Release : AvUiCue.Confirm);
        if (result.Accepted && !drop) LocateTask(slot);
        Refresh();
    }
}
