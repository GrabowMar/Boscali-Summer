using BoscaliSummer.Core.Ui;
using System;
using System.Collections.Generic;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    /// <summary>
    /// The part of the mission start screen that decides when it appears, hides the game's own join menu beneath it, switches
    /// Deploy and Systems pages, and joins a side, spectates or quits.
    /// </summary>
    internal sealed partial class MissionPrompt
    {
        internal static MissionPrompt Active { get; private set; }
        internal static bool DashboardVisible => Active != null && Active.window != null && Active.window.Root.gameObject.activeInHierarchy;
        private LeaderboardMenu nativeMenu, parkedMenu;
        private QuitMissionButton nativeQuit;
        private GameObject nativeQuitPanel;
        private CanvasGroup nativeGroup;
        private bool ownsNativeGroup, originalInteractable, originalRaycasts;
        private float originalAlpha;
        private Split systems, parkedSystems;
        private DashboardDeck deck, parkedDeck;
        private AvControl deployTab, systemsTab;
        private AvHit keyboardFocus;
        private bool systemsPage;
        private float nextDashboardTick;
        private readonly List<KeyBindControl> keyBindScratch = new List<KeyBindControl>(8);

        private void UpdateDashboard()
        {
            LeaderboardMenu menu = SceneSingleton<LeaderboardMenu>.i;
            bool join = menu != null && menu.gameObject.activeInHierarchy && menu.currentMode == MenuMode.Join;
            string name = join ? MissionManager.CurrentMission?.Name : BoscaliMission.PendingMission;

            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            bool taken = join && ui != null && ui.menuCanvas != null && !ui.menuCanvas.enabled;
            bool wanted = MissionManager.IsRunning && name != null && Cursor.lockState != CursorLockMode.Locked && !taken;
            if (window != null && (!wanted || mission != name || (join && nativeMenu != menu))) Close(destroy: mission != name);
            if (wanted && window == null)
            {
                nativeMenu = join ? menu : null;
                nativeQuit = join ? menu.GetComponentInChildren<QuitMissionButton>(true) : null;
                nativeQuitPanel = nativeQuit != null ? nativeQuit.confirmLeavePanel : null;
                Open(name);
                if (!join || QuickWanted) SelectPage(true);
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            }
            if (window == null) return;
            bool modal = NativeModal();
            AvBind.Active(window.Root, !modal);
            SetNativeHidden(!modal);
            if (modal) return;
            if (Time.unscaledTime >= nextDashboardTick)
            {
                nextDashboardTick = Time.unscaledTime + .25f;
                deck?.Refresh();
            }

            if (Input.anyKeyDown)
            {
                keyBindScratch.Clear();
                window.Root.GetComponentsInChildren(false, keyBindScratch);
                for (int i = 0; i < keyBindScratch.Count; i++)
                    if (keyBindScratch[i].ConsumingKeyboard) return;
            }
            if (Input.GetKeyDown(KeyCode.Tab)) MoveFocus(Input.GetKey(KeyCode.LeftShift) ? -1 : 1);
            if (Input.GetKeyDown(KeyCode.Return) && keyboardFocus != null && keyboardFocus.Interactable)
                keyboardFocus.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
            if (Input.GetKeyDown(KeyCode.Escape) && systemsPage) SelectPage(false);
        }

        private bool NativeModal()
        {
            if (nativeMenu == null) return false;
            if (nativeMenu.SettingsMenuOpen) return true;
            return nativeQuitPanel != null && nativeQuitPanel.activeSelf;
        }

        private void SetNativeHidden(bool hidden)
        {
            if (nativeMenu == null) return;
            if (nativeGroup == null)
            {
                nativeGroup = nativeMenu.GetComponent<CanvasGroup>();
                ownsNativeGroup = nativeGroup == null;
                if (ownsNativeGroup) nativeGroup = nativeMenu.gameObject.AddComponent<CanvasGroup>();
                originalAlpha = nativeGroup.alpha;
                originalInteractable = nativeGroup.interactable;
                originalRaycasts = nativeGroup.blocksRaycasts;
            }
            nativeGroup.alpha = hidden ? 0f : originalAlpha;
            nativeGroup.interactable = !hidden && originalInteractable;
            nativeGroup.blocksRaycasts = !hidden && originalRaycasts;
        }

        private void RestoreNative()
        {
            if (nativeGroup != null)
            {
                nativeGroup.alpha = originalAlpha;
                nativeGroup.interactable = originalInteractable;
                nativeGroup.blocksRaycasts = originalRaycasts;
                if (ownsNativeGroup) Destroy(nativeGroup);
            }
            nativeGroup = null;
            nativeQuit = null;
            nativeQuitPanel = null;
            keyboardFocus = null;
        }

        private void BuildDashboard()
        {
            systemsPage = false;
            var tabs = new AvButtons(window.Root, new[] {
                new AvControl.Spec(MfdStrings.Mission.Deploy, () => SelectPage(false), AvButtonStyle.Tab, AvIcon.Runway),
                new AvControl.Spec(MfdStrings.Mission.SystemsTab(0, Offered.Length), () => SelectPage(true), AvButtonStyle.Tab, AvIcon.AdjustmentsHorizontal) });
            tabs.MinHeight = 44f;
            tabs.Place(new AvSlot(26, 44, 460, 44));
            window.Ticker.Register(tabs);

            var scroll = window.Body.Content.GetComponentInParent<ScrollRect>(true);
            float bodyHeight = Height - 106 - AvGridTokens.Footer;
            AvLay.Place((RectTransform)scroll.transform, 0, 106, Width, bodyHeight);
            AvLay.Place(scroll.viewport, 0, 0, Width, bodyHeight);
            if (scroll.verticalScrollbar != null)
                ((RectTransform)scroll.verticalScrollbar.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, bodyHeight - 4);
            deployTab = tabs.Controls[0]; systemsTab = tabs.Controls[1];
            SizeControl(deployTab); SizeControl(systemsTab);
            deployTab.Accent = systemsTab.Accent = new Color(.72f, .85f, .93f);
            deployTab.Latched = true;
            // The deploy page is a full-window stage under the title bar, over the scroll body (empty on this page) and under the tabs and footer.
            RectTransform stage = AvLay.Child(window.Root, "DeployStage");
            stage.SetSiblingIndex(scroll.transform.GetSiblingIndex() + 1);
            AvLay.Place(stage, 0, DashboardDeck.Top, Width, DashboardDeck.H);
            deck = new DashboardDeck(this, stage);
            BuildQuick();
        }

        private void SelectPage(bool features)
        {
            systemsPage = features;
            if (keyboardFocus != null) keyboardFocus.Hover?.Invoke(false);
            keyboardFocus = null;
            deployTab.Latched = !features; systemsTab.Latched = features;
            bool first = features && QuickWanted;
            deck.Shown = !features; systems.SetShown(features && !first);
            quick.gameObject.SetActive(first);
            window.Body.Relayout();
            var scroll = window.Body.Content.GetComponentInParent<ScrollRect>(true);
            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 1;
        }

        private void MoveFocus(int direction)
        {
            var controls = new List<AvHit>();
            foreach (var control in window.Root.GetComponentsInChildren<AvHit>())
                if (control.Interactable && control.gameObject.activeInHierarchy) controls.Add(control);
            if (controls.Count == 0) return;
            int index = controls.IndexOf(keyboardFocus);
            if (keyboardFocus != null) keyboardFocus.Hover?.Invoke(false);
            keyboardFocus = controls[(index + direction + controls.Count) % controls.Count];
            keyboardFocus.Hover?.Invoke(true);
            var scroll = keyboardFocus.GetComponentInParent<ScrollRect>();
            if (scroll != null && scroll.content != null)
            {
                Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, keyboardFocus.transform);
                Rect visible = scroll.viewport.rect;
                float offset = bounds.max.y > visible.yMax ? visible.yMax - bounds.max.y :
                    bounds.min.y < visible.yMin ? visible.yMin - bounds.min.y : 0;
                scroll.StopMovement();
                scroll.content.anchoredPosition += new Vector2(0, offset);
            }
        }

        private void Join(FactionHQ faction)
        {
            if (nativeMenu == null || faction == null || faction.preventJoin) return;
            ApplyDeploymentSelection();
            LeaderboardMenu menu = nativeMenu;
            Close();
            menu.JoinFactionCallback(faction);
        }

        private void Spectate()
        {
            if (nativeMenu == null) { Done(false, false); return; }
            Button button = nativeMenu.primaryActionButton;
            if (button == null) return;
            ApplyDeploymentSelection();
            Close();
            button.onClick.Invoke();
        }

        private void OpenSettings()
        {
            if (nativeMenu != null && nativeMenu.settingsButton != null)
                nativeMenu.settingsButton.onClick.Invoke();
        }

        private void ApplyDeploymentSelection()
        {
            if (BoscaliMission.PendingMission != null || !off.SetEquals(initialOff))
                BoscaliMission.Confirm(mission, off, false, false);
        }

        private void QuitMission()
        {
            var button = nativeQuit != null ? nativeQuit.GetComponent<Button>() : null;
            if (button != null) button.onClick.Invoke();
        }

        private static void SizeControl(AvControl control)
        {
            var label = control.Rect.Find("Label").GetComponent<TMP_Text>();
            AvType.Apply(label, AvTextRole.Title);
            label.enableAutoSizing = true;
            label.fontSize = label.fontSizeMax = 17;
            label.fontSizeMin = 14;
            label.rectTransform.offsetMin = new Vector2(control.Glyph != null ? 48 : 16, 0);
            label.rectTransform.offsetMax = new Vector2(-16, 0);
            if (control.Glyph != null)
            {
                control.Glyph.fontSize = 19;
                control.Glyph.rectTransform.sizeDelta = new Vector2(24, 24);
                control.Glyph.rectTransform.anchoredPosition = new Vector2(16, 0);
            }
            control.Bracket = 6;
        }
    }
}
