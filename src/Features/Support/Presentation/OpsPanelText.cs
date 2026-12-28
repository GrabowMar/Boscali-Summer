using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// Short texts for the OPS page's FOB tab: where a base may be placed, and whether its branch slots are locked, free, full
/// or over the limit.
/// </summary>
internal static class OpsPanelText
{
    public static string PlacementHint(bool optional) => MfdStrings.OpsPanel.PlacementHint(optional);

    public static string SlotTag(int used, int capacity) =>
        capacity <= 0 ? MfdStrings.OpsPanel.SlotLocked
        : used > capacity ? MfdStrings.OpsPanel.SlotOver
        : used == capacity ? MfdStrings.OpsPanel.SlotFull
        : MfdStrings.OpsPanel.SlotUsed;

    public static string DevelopmentCaption(int used, int capacity) =>
        capacity <= 0 ? MfdStrings.OpsPanel.DevCommandRequired
        : used > capacity ? MfdStrings.OpsPanel.DevOverLimit
        : used == capacity ? MfdStrings.OpsPanel.DevSlotsFull
        : AvNum.CountLabel(capacity - used, MfdStrings.OpsPanel.DevFreeSlot, MfdStrings.OpsPanel.DevFreeSlots);
}
