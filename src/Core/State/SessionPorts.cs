namespace BoscaliSummer.Core.State;

/// <summary>
/// Facts about the multiplayer session for the settings page: connected players, version mismatches, host version, a host
/// without the mod and shared settings.
/// </summary>
internal interface ISessionPort
{
    int Peers { get; }
    int PeersOnOtherVersion { get; }
    string HostVersion { get; }
    bool HostSilent { get; }
    int HostValues { get; }
}
