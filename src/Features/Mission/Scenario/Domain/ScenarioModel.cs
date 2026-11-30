using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Scenario.Domain
{
    internal enum ScenarioSide : byte { Any, Bdf, Pala, Pmc, Pirates }

    internal static class ScenarioSides
    {
        public static string Name(ScenarioSide side) =>
            side == ScenarioSide.Bdf ? SideNames.Bdf : side == ScenarioSide.Pala ? SideNames.Pala : side == ScenarioSide.Pmc ? SideNames.Pmc : side == ScenarioSide.Pirates ? SideNames.Pirates : "";
    }

    internal sealed class ScenarioCast
    {
        public string Id, Net = "command", Callsign, Role;
    }

    internal sealed class ScenarioUnit
    {
        public string Name, Like;

        public string Kind, Type;
        public string[] Loadout = Array.Empty<string>();
        public bool Sails;
        public float SailX, SailZ;
        public ScenarioSide Side;
        public float X, Y, Z, Heading;

        public float Speed = -1f;

        public readonly List<KeyValuePair<string, float>> Sets = new List<KeyValuePair<string, float>>();
        public int Line;
    }

    internal sealed class ScenarioCopy
    {
        public string Outcome, Prefix;

        public string[] Without = Array.Empty<string>();
        public int Line;
    }

    internal enum ObjectiveKind : byte { Existing, Wait, Reach, Destroy, Capture, After, Sortie }

    internal enum ThenKind : byte { Start, Stop, Finish, Spawn, Message, Victory }

    internal sealed class ScenarioThen
    {
        public ThenKind Kind;
        public string[] Names = Array.Empty<string>();
        public string Text;

        public bool SideOnly;

        public float Seconds = 10f;
        public int Line;
    }

    internal sealed class ScenarioObjective
    {
        public string Id, Display;
        public ScenarioSide Side;
        public ObjectiveKind Kind;
        public float Seconds, X, Y, Z, Range = 2500f, Score = 1f;

        public string Need = "all";
        public float Percent = 0.5f;
        public string[] Targets = Array.Empty<string>();
        public readonly List<ScenarioThen> Then = new List<ScenarioThen>();
        public int Line;
    }

    internal enum TriggerKind : byte { Start, Join, Spawn, Airborne, Landed, Time, Started, Done, Flag, Destroyed, Damaged, Near, Below, Above, Down }

    internal enum ActionKind : byte { Card, Say, Hint, Wait, Flag, Remember, Finish, Dip, Clock, Music, Enlist, Seat, Start, Complete, Countdown, Video, Leave, Reply, Orders }

    internal struct ScenarioAction
    {
        public ActionKind Kind;

        public string Name;
        public string Text;

        public string Title;

        public string Voice;
        public float Seconds;

        public float X, Y, Z, Heading, Speed;

        public string[] Names;

        public string Peacemaker, Profiteer, PeacemakerVoice, ProfiteerVoice;
    }

    internal sealed class ScenarioBeat
    {
        public string Id, Arg, If, Unless;
        public TriggerKind Trigger;

        public float Seconds;

        public float X, Z, Range = 2000f;
        public ScenarioSide Side;
        public bool Repeat;
        public readonly List<ScenarioAction> Actions = new List<ScenarioAction>();
        public int Line;
    }

    internal sealed class ScenarioDef
    {
        public const string MarkerOpen = "[Boscali Summer scenario: ";

        public string Source, Id, Title, Base, Group = "Scenarios", Campaign, About = "";
        public int Chapter;

        public float Time = -1f, Weather = -1f;

        public float Ending = -1f;

        public bool GameMusic = true;

        // Missiles that would have hit the pilot and miss instead; the hit after the last one kills. 0 = off.
        public int Luck;
        public readonly List<string> Without = new List<string>(), Hold = new List<string>(), Begin = new List<string>();

        public readonly List<ScenarioSide> Locked = new List<ScenarioSide>();

        public ScenarioSide Contract;

        public readonly List<KeyValuePair<ScenarioSide, ScenarioSide>> Peace = new List<KeyValuePair<ScenarioSide, ScenarioSide>>();

        public bool Uses(ScenarioSide side)
        {
            if (Locked.Contains(side)) return true;
            foreach (ScenarioUnit unit in Units) if (unit.Side == side) return true;
            foreach (ScenarioObjective objective in Objectives) if (objective.Side == side) return true;
            foreach (ScenarioBeat beat in Beats)
                foreach (ScenarioAction action in beat.Actions)
                    if (action.Kind == ActionKind.Enlist && ScenarioParser.Side(action.Name, out ScenarioSide enlisted) && enlisted == side) return true;
            return false;
        }
        public readonly Dictionary<string, ScenarioCast> Cast = new Dictionary<string, ScenarioCast>(StringComparer.Ordinal);
        public readonly List<ScenarioUnit> Units = new List<ScenarioUnit>();
        public readonly List<ScenarioCopy> Copies = new List<ScenarioCopy>();
        public readonly List<ScenarioObjective> Objectives = new List<ScenarioObjective>();
        public readonly List<ScenarioBeat> Beats = new List<ScenarioBeat>();
        public readonly List<string> Errors = new List<string>();

        public string Saga => string.IsNullOrEmpty(Campaign) ? Id : Campaign;

        public void Error(int line, string text) => Errors.Add((Source ?? "script") + ":" + line + ": " + text);

        public static string Marker(string id) => MarkerOpen + id + "]";

        public static string IdOf(string description)
        {
            if (string.IsNullOrEmpty(description) || description[description.Length - 1] != ']') return null;
            int open = description.LastIndexOf(MarkerOpen, StringComparison.Ordinal);
            if (open < 0) return null;
            string id = description.Substring(open + MarkerOpen.Length, description.Length - open - MarkerOpen.Length - 1);
            return IsId(id) ? id : null;
        }

        public static bool IsId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool word = c >= 'a' && c <= 'z' || c >= '0' && c <= '9';
                if (!word && (i == 0 || c != '-' && c != '_' && c != '.')) return false;
            }
            return true;
        }
    }
}
