namespace BoscaliSummer.Core.State;

internal interface ISessionPort
{
    int Peers { get; }
    int PeersOnOtherVersion { get; }
    string HostVersion { get; }
    bool HostSilent { get; }
    int HostValues { get; }
}
