using System;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Ui;

/// <summary>A SAVE BATTLE button in the game's pause menu (single player), so saving does not take a trip through the map.
/// Quitting or restarting a battle no save holds asks a second time.</summary>
internal static class PauseMenuSaves
{
    private const float AskAfterSeconds = 300f;

    private static GameObject saveButton;
    private static TMP_Text saveLabel;
    private static Component asked;
    private static TMP_Text askedLabel;
    private static string askedText;

    internal static void OnOpen(LeaderboardMenu menu, MenuMode mode)
    {
        Forget();
        bool show = mode == MenuMode.Leaderboard && BattleSaves.Blocked == null;
        if (saveButton == null)
        {
            if (!show || menu.restartButton == null) return;
            Build(menu.restartButton);
        }
        saveButton.SetActive(show);
        if (show && saveLabel != null) AvBind.Text(saveLabel, MfdStrings.Shell.SaveBattle);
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
        if (saveLabel != null) AvBind.Text(saveLabel, ok ? MfdStrings.Shell.BattleSaved : MfdStrings.Shell.SaveFailed);
        if (ok) Forget();
        AvUiSound.Play(ok ? AvUiCue.Confirm : AvUiCue.Caution);
    }

    /// <summary>False on the first press that would throw away a long unsaved battle: the button says so instead.</summary>
    internal static bool MayLeave(Component button)
    {
        if (button == asked) return true;
        // No question where there is nothing to lose: saves cannot be made, the war is over, an editor test, or no side yet.
        if (BattleSaves.Blocked != null || GameManager.gameResolution != GameResolution.Ongoing || GameManager.IsPlayingFromEditor ||
            BattleSaves.Unsaved < AskAfterSeconds || !GameManager.GetLocalPlayer(out Player player) || player.HQ == null) return true;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return true;
        Forget();
        asked = button;
        askedLabel = label;
        askedText = label.text;
        label.text = MfdStrings.Shell.LoseUnsavedMinutes((int)(BattleSaves.Unsaved / 60f)); // short: it has to fit the game's button
        AvUiSound.Play(AvUiCue.Caution);
        return false;
    }

    private static void Forget()
    {
        if (askedLabel != null) askedLabel.text = askedText;
        asked = null;
        askedLabel = null;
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

[HarmonyPatch(typeof(QuitMissionButton), nameof(QuitMissionButton.onClick))]
internal static class QuitUnsavedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(QuitMissionButton __instance)
    {
        try { return PauseMenuSaves.MayLeave(__instance); }
        catch (Exception e) { PatchGuard.Report("PauseMenu.Quit", e); return true; }
    }
}

[HarmonyPatch(typeof(RestartMissionButton), nameof(RestartMissionButton.onClick))]
internal static class RestartUnsavedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(RestartMissionButton __instance)
    {
        try { return PauseMenuSaves.MayLeave(__instance); }
        catch (Exception e) { PatchGuard.Report("PauseMenu.Restart", e); return true; }
    }
}
