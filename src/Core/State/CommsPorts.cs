namespace BoscaliSummer.Core.State;

internal interface ICommsPlotScreenPort
{
    bool On { get; }
    bool ShowOnMap { get; set; }
}

/// <summary>Contract through which the radial menu lists and sends the ready-made team radio calls, and learns whether the player may call now.</summary>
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
