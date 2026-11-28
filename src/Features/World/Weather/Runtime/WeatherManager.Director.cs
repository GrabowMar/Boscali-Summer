using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Runtime
{
    internal sealed partial class WeatherManager : IWeatherDirector
    {
        public bool Hold(string setPiece) => setPiece switch
        {
            "storm" => ApplyScenario(WeatherScenario.SquallAssault),
            "hurricane" => ApplyScenario(WeatherScenario.HurricaneEye),
            "front" => ApplyScenario(WeatherScenario.FrontalPassage),
            "fog" => ApplyScenario(WeatherScenario.SeaFog),
            "wave" => ApplyScenario(WeatherScenario.MountainWave),
            _ => false,
        };

        public void Resume() => ApplyScenario(WeatherScenario.ResetAll);

        public void OpenConsole()
        {
            if (console == null || !console.IsOpen) ToggleConsole();
        }
    }
}
