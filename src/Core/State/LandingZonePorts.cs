namespace BoscaliSummer.Core.State;

/// <summary>
/// Contract for the local player's marked landing zone: read, set or clear the point, and how far paratroopers or cargo can
/// glide to it from a height.
/// </summary>
internal interface ILandingZonePort
{
    bool HasLocal { get; }
    bool TryGetLocal(out GlobalPosition point);
    void SetLocal(GlobalPosition point);
    void ClearLocal();
    float ReachM(bool halo, float heightAboveZone);
}
