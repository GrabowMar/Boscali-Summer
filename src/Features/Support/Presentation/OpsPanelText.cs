using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation;

internal static class OpsPanelText
{
    // The cockpit prose font has no greater-than-or-equal glyph.
    private const string Ground = "Choose open, level ground in friendly territory at least 2.5 km from airfields.";
    public static string PlacementHint(bool optional) => optional ? "FOB optional. " + Ground : Ground;

    public static string SlotTag(int used, int capacity) =>
        capacity <= 0 ? "LOCKED" : used > capacity ? "OVER" : used == capacity ? "FULL" : "USED";

    public static string DevelopmentCaption(int used, int capacity) =>
        capacity <= 0 ? "COMMAND REQUIRED" : used > capacity ? "OVER LIMIT" : used == capacity ? "SLOTS FULL" :
        AvNum.CountLabel(capacity - used, "FREE SLOT", "FREE SLOTS");
}
