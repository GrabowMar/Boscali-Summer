namespace BoscaliSummer.Core.State;

internal interface ICommsPlotScreenPort
{
    bool On { get; }
    bool ShowOnMap { get; set; }
}

internal interface ICommsQuickCallsPort
{
    bool CanCall { get; }
    int CallCount { get; }
    string CallLabel(int index);
    void Call(int index);
}

internal interface ICommsPingsPort
{
    bool CanPing { get; }
    void SendWorldPing(string code, float gx, float gy, float gz);
}

internal interface ISessionPort
{
    int Peers { get; }
    int PeersOnOtherVersion { get; }
    string HostVersion { get; }
    bool HostSilent { get; }
    int HostValues { get; }
}
