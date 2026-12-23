using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using HarmonyLib;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Ui;

/// <summary>A SAVE BATTLE button in the game's pause menu (single player), so saving does not take a trip through the map.</summary>
internal static class PauseMenuSaves
{
    private static GameObject saveButton;
    private static TMP_Text saveLabel;

    internal static void OnOpen(LeaderboardMenu menu, MenuMode mode)
    {
        bool show = mode == MenuMode.Leaderboard && BattleSaves.Blocked == null;
        if (saveButton == null)
        {
            if (!show || menu.restartButton == null) return;
            Build(menu.restartButton);
        }
        saveButton.SetActive(show);
        if (show && saveLabel != null) saveLabel.text = "SAVE BATTLE";
    }

    // The game's own Restart button, copied above it, so it looks and sounds like the rest of the menu.
    private static void Build(GameObject restart)
    {
        saveButton = Object.Instantiate(restart, restart.transform.parent);
        saveButton.name = "BoscaliSaveBattle";
        Object.DestroyImmediate(saveButton.GetComponent<RestartMissionButton>());
        Button button = saveButton.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent(); // drops the restart the copy would still run
        button.onClick.AddListener(Save);
        saveButton.transform.SetSiblingIndex(restart.transform.GetSiblingIndex());
        if (restart.transform.parent.GetComponent<LayoutGroup>() == null)
        {
            var rect = (RectTransform)saveButton.transform;
            rect.anchoredPosition += new Vector2(0f, rect.rect.height * 1.15f);
        }
        saveLabel = saveButton.GetComponentInChildren<TMP_Text>(true);
    }

    private static void Save()
    {
        bool ok = BattleSaves.Save(out string _);
        if (saveLabel != null) saveLabel.text = ok ? "BATTLE SAVED" : "SAVE FAILED";
        AvUiSound.Play(ok ? AvUiCue.Confirm : AvUiCue.Caution);
    }
}

[HarmonyPatch(typeof(LeaderboardMenu), nameof(LeaderboardMenu.Open))]
internal static class PauseSaveButtonPatch
{
    [HarmonyPostfix]
    private static void Postfix(LeaderboardMenu __instance, MenuMode mode)
    {
        try { PauseMenuSaves.OnOpen(__instance, mode); }
        catch (Exception e) { PatchGuard.Report("PauseMenu.Save", e); }
    }
}
