using BepInEx.Configuration;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    /// <summary>Saves the running battle every few minutes of game time (a paused game does not count), so a crash or a bad
    /// decision costs minutes and not the war. Each mission keeps its newest few autosaves.</summary>
    internal sealed class BattleAutosave : BoscaliSummer.Core.Lifecycle.ITickRunner
    {
        private const int Keep = 6;

        private ConfigEntry<int> minutes;
        private int configuredMinutes;
        private Mission mission;
        private int interval;
        private float due;

        internal void Configure(ConfigEntry<int> every)
        {
            if (minutes != null) minutes.SettingChanged -= OnMinutesChanged;
            minutes = every;
            if (minutes != null) minutes.SettingChanged += OnMinutesChanged;
            configuredMinutes = minutes != null ? minutes.Value : 0;
        }

        private void OnMinutesChanged(object sender, System.EventArgs e) =>
            configuredMinutes = minutes != null ? minutes.Value : 0;

        public void Tick(float dt)
        {
            int every = configuredMinutes;
            // A decided battle is not saved: flying on after victory or defeat would push the useful autosaves out.
            Mission running = every > 0 && BattleSaves.Blocked == null && GameManager.gameResolution == GameResolution.Ongoing
                ? MissionManager.CurrentMission : null;
            // A new mission (or a load, or another interval) starts the clock again.
            if (running == null || !ReferenceEquals(running, mission) || every != interval)
            {
                mission = running;
                interval = every;
                due = Time.time + every * 60f;
                return;
            }
            // Half an interval past due it saves even in flight, so a long sortie cannot go unsaved.
            if (Time.time < due || (!Quiet() && Time.time < due + every * 30f)) return;
            due = Time.time + every * 60f;
            bool saved = BattleSaves.Autosave(Keep, out string message);
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            if (ui != null) ui.GameMessage(saved ? "Battle autosaved" : message);
        }

        // A save stops the game for a moment, so it waits for one where that does not show.
        private static bool Quiet() =>
            DynamicMap.mapMaximized || GameplayUI.GameIsPaused || !GameManager.GetLocalAircraft(out Aircraft plane) ||
            plane == null || plane.disabled || (plane.IsLanded() && plane.speed < 1f);
    }
}
