using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Weather.Configuration;
using BoscaliSummer.Features.Weather.Domain;
using BoscaliSummer.Features.Weather.Presentation;
using BoscaliSummer.Features.Weather.Presentation.MetOffice;

namespace BoscaliSummer.Features.Weather.Runtime
{
    internal sealed partial class WeatherManager
    {
        internal WeatherKey LiveKey => fieldKey;
        internal WeatherSettings Settings => settings;

        internal Vector2 TheaterHalfSpan => fieldSpan * 0.5f;

        internal bool TryMissionSeconds(out float seconds) => MissionTimeSource.TryNow(out seconds);

        internal bool SetTapeMoves(bool moves)
        {
            if (!CanCommand || fieldKey == null || !TryMissionSeconds(out float now)) return false;
            TapeSwitchPlan plan = TapeSwitch.Plan(fieldKey, moves, now, TapePace.Speed(settings.Pace.Value, baselineWindSpeed));
            settings.TapeMoves.Value = plan.TapeMoves;
            consoleAuto = plan.ConsoleAuto;
            isManualOverride = plan.ManualOverride;
            fieldKey = TapeSwitch.Held(fieldKey, plan.Key);
            RekeyAndSync(now);
            NotifyPlayer(moves ? "TAPE RUNNING" : "TAPE HELD", forcedRainIntensity);
            return true;
        }

        internal bool SetPace(int pace)
        {
            if (!CanCommand || fieldKey == null || !TryMissionSeconds(out float now)) return false;
            pace = TapeSwitch.Step(pace, 0);
            settings.Pace.Value = pace;
            fieldKey = TapeSwitch.Held(fieldKey, TapeSwitch.Pace(fieldKey, now, TapePace.Speed(pace, baselineWindSpeed)));
            RekeyAndSync(now);
            NotifyPlayer("PACE " + pace, forcedRainIntensity);
            return true;
        }

        internal Dictionary<string, object> ConsoleAct(string action, MetControl? control)
        {
            bool settled = action == "settle" && SetTapeMoves(true) && SetPace(TapePace.DefaultPace);
            if (action == "open" && (console == null || !console.IsOpen)) ToggleConsole();
            else if (action == "close" && console != null && console.IsOpen) console.Close();

            bool pressed = action == "press" && console != null && control.HasValue && console.IsOpen && console.Press(control.Value);
            Dictionary<string, object> readout;
            if (console == null) { readout = MetOfficeWindow.InputState(); readout["open"] = 0; }
            else readout = console.Readout();
            if (action == "press") readout["pressed"] = pressed ? 1 : 0;
            if (action == "settle") readout["settled"] = settled ? 1 : 0;
            return readout;
        }
    }
}
