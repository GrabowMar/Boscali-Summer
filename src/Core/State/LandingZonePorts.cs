namespace BoscaliSummer.Core.State;

internal interface ILandingZonePort
{
    bool HasLocal { get; }
    bool TryGetLocal(out GlobalPosition point);
    void SetLocal(GlobalPosition point);
    void ClearLocal();
    float ReachM(bool halo, float heightAboveZone);
}
