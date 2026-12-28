using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// Short texts for the OPS page's FOB tab: where a base may be placed, and whether its branch slots are locked, free, full
/// or over the limit.
/// </summary>
internal static class OpsPanelText
{
    // The cockpit prose font has no greater-than-or-equal glyph.
    private const string Ground = "Open, level ground in friendly territory at least 2.5 km from airfields.";
    public static string PlacementHint(bool optional) => optional ? "FOB optional. " + Ground : Ground;

    public static string SlotTag(int used, int capacity) =>
        capacity <= 0 ? "LOCKED" : used > capacity ? "OVER" : used == capacity ? "FULL" : "USED";

    public static string DevelopmentCaption(int used, int capacity) =>
        capacity <= 0 ? "COMMAND REQUIRED" : used > capacity ? "OVER LIMIT" : used == capacity ? "SLOTS FULL" :
        AvNum.CountLabel(capacity - used, "FREE SLOT", "FREE SLOTS");
}
