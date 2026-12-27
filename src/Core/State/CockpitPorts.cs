using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Guidance;

namespace BoscaliSummer.Core.State;

internal interface IAutopilotPort
{
    bool Engaged { get; }
    bool NavActive { get; }
    string Status { get; }
    bool LandingEngaged { get; }
    bool CanLand { get; }
    void Command(AutopilotCommand cmd);
    bool EngageNav(NavPoint[] points, int count);
    void ToggleLanding();
}

internal interface IKneeboardPort
{
    int Count { get; }
    int Selected { get; set; }
    string Name(int index);
    Sprite Preview(int index);
}

internal interface IMarkpointPort
{
    bool Active { get; }
    GlobalPosition GlobalPos { get; }
    string Label { get; }
    void DropBoresight();
    void Clear();
}

internal interface ILightingPort
{
    int Mode { get; }
    void CycleMode();
}
