namespace BoscaliSummer.Features.Command.Domain;

internal enum FieldFilter { All, Ready, Runway, Pad, Deck }
internal enum FieldStatus { Ready, Busy, Closed, Offline }

internal static class FieldDirectory
{
    // A field may accept a player into the hangar menu while its last bay is occupied.
    // The host checks aircraft compatibility and player priority at spawn time.
    internal static FieldStatus Status(bool disabled, bool selectable, int vacant) =>
        disabled ? FieldStatus.Offline : !selectable ? FieldStatus.Closed :
        vacant > 0 ? FieldStatus.Ready : FieldStatus.Busy;

    internal static bool Matches(FieldFilter filter, FieldStatus status, int runways, int pads, bool deck) =>
        filter switch
        {
            FieldFilter.Ready => status == FieldStatus.Ready,
            FieldFilter.Runway => runways > 0,
            FieldFilter.Pad => pads > 0,
            FieldFilter.Deck => deck,
            _ => true,
        };

    internal static bool CanEnter(FieldStatus status, bool choosing, bool blocked) =>
        choosing && !blocked && (status == FieldStatus.Ready || status == FieldStatus.Busy);
}
