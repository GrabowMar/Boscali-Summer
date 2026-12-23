using BepInEx.Configuration;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    /// <summary>Saves the running battle every few minutes of game time (a paused game does not count), so a crash or a bad
    /// decision costs minutes and not the war. Each mission keeps its newest few autosaves.</summary>
    internal sealed class BattleAutosave : MonoBehaviour
    {
        private const int Keep = 6;

        private ConfigEntry<int> minutes;
        private Mission mission;
        private float due;

        internal void Configure(ConfigEntry<int> every) => minutes = every;

        private void Update()
        {
            int every = minutes?.Value ?? 0;
            // A decided battle is not saved: flying on after victory or defeat would push the useful autosaves out.
            Mission running = every > 0 && BattleSaves.Blocked == null && GameManager.gameResolution == GameResolution.Ongoing
                ? MissionManager.CurrentMission : null;
            // A new mission (or a load, or switching autosave on) starts the clock again.
            if (running == null || !ReferenceEquals(running, mission))
            {
                mission = running;
                due = Time.time + every * 60f;
                return;
            }
            if (Time.time < due) return;
            due = Time.time + every * 60f;
            bool saved = BattleSaves.Autosave(Keep, out string message);
            if (SceneSingleton<GameplayUI>.i != null) SceneSingleton<GameplayUI>.i.GameMessage(saved ? "Battle autosaved" : message);
        }
    }
}
