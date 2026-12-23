using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

internal enum FieldFilter { All, Ready, Runway, Pad, Deck }

// A field may accept a player into the hangar menu while its last bay is occupied: the host checks aircraft
// compatibility and player priority at spawn time.
internal static class FieldDirectory
{
    internal static bool Matches(FieldFilter filter, AirfieldUse use, int runways, int pads, bool deck) =>
        filter switch
        {
            FieldFilter.Ready => use == AirfieldUse.Open,
            FieldFilter.Runway => runways > 0,
            FieldFilter.Pad => pads > 0,
            FieldFilter.Deck => deck,
            _ => true,
        };

    internal static bool CanEnter(AirfieldUse use, bool choosing, bool blocked) =>
        choosing && !blocked && AirfieldLook.Usable(use);

    /// <summary>The words of the HANGAR column.</summary>
    internal static string Label(AirfieldUse use) => use switch
    {
        AirfieldUse.Open => "READY",
        AirfieldUse.Busy => "BUSY",
        _ => AirfieldLook.Why(use).ToUpperInvariant()
    };
}
