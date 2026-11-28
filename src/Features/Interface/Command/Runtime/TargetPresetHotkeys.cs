using NuclearOption.MissionEditorScripts;
using NuclearOption.UI;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime
{
    internal sealed class TargetPresetHotkeys : MonoBehaviour, ISceneService
    {
        private CommandSettings settings;

        public void Configure(CommandSettings config) => settings = config;

        private void Update()
        {
            if (settings == null || SceneSingleton<RadialMenuMain>.i == null ||
                SceneSingleton<TargetListSelector>.i == null ||
                !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
            if (InputFieldChecker.InsideInputField || GameplayUI.GameIsPaused ||
                RadialMenuMain.IsInUse() || LeaderboardMenu.IsOpen()) return;

            ApplyKey(settings.TargetPresetKey1.Value, 0);
            ApplyKey(settings.TargetPresetKey2.Value, 1);
            ApplyKey(settings.TargetPresetKey3.Value, 2);
        }

        private static void ApplyKey(KeyCode key, int slot)
        {
            if (!BoscaliSummer.Core.Game.ForeignMods.KeyDown(key)) return;
            string name = TargetPresetRuntime.QuickSlotName(slot);
            if (name.Length == 0) return;
            TargetPresetRuntime.TryApplyByName(SceneSingleton<TargetListSelector>.i, name);
        }

        public void ResetForScene()
        {
        }
    }
}
