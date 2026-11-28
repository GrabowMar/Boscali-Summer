using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;

namespace BoscaliSummer.Core.Contracts
{
    internal enum AutopilotCommand : byte { Level, Heading, Altitude, VerticalSpeed, Speed, Off }

    internal interface IPlayerAutopilot
    {
        bool Engaged { get; }

        bool NavActive { get; }

        string Status { get; }

        void Command(AutopilotCommand command);

        bool EngageNav(NavPoint[] points, int count);

        bool LandingEngaged { get; }

        bool CanLand { get; }

        void ToggleLanding();
    }
}
