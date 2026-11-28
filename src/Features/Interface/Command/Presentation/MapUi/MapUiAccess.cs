using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Ui.Fui;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MapUiAccess
    {
        public static bool MfdAvailable => GameAccess.MfdAvailable;
        public static List<Button> GetLeftButtons(VirtualMFD mfd) => GameAccess.GetLeftMfdButtons(mfd);
        public static List<Button> GetRightButtons(VirtualMFD mfd) => GameAccess.GetRightMfdButtons(mfd);
        public static List<MFDScreen> GetLeftScreens(VirtualMFD mfd) => GameAccess.GetLeftMfdScreens(mfd);
        public static List<MFDScreen> GetRightScreens(VirtualMFD mfd) => GameAccess.GetRightMfdScreens(mfd);
        public static RectTransform GetMfdTopInstruments(VirtualMFD mfd) =>
            mfd.speed != null ? mfd.speed.transform.parent as RectTransform : null;

        public static bool TryPosition(Unit unit, FactionHQ hq, out Vector3 position, FactionHQ owner = null)
        {
            GlobalPosition? at = hq == null || (owner != null ? owner : unit.NetworkHQ) == hq ? unit.GlobalPosition() : hq.GetKnownPosition(unit);
            position = at.HasValue ? at.Value.AsVector3() : default;
            return at.HasValue && float.IsFinite(position.x) && float.IsFinite(position.z);
        }

        public static void AttachInk(RectTransform rect, DynamicMap map)
        {
            Transform image = map.mapImage.transform;
            rect.SetParent(image, false);
            AvLay.Fill(rect);
            rect.localPosition = Vector3.zero;
            rect.SetSiblingIndex(image.childCount > 1 ? 1 : 0);
        }
        public static GameObject GetSelectAirbasePanel(GameplayUI ui) => ui == null ? null : ui.selectAirbasePanel;
        public static GameObject GetSpectatorPanel(GameplayUI ui) => ui == null ? null : ui.spectatorPanel;

        private static TextMeshProUGUI feedMessage, feedKill;
        private static bool feedHidden, messageWas, killWas;

        public static void HideNativeFeed()
        {
            MessageUI ui = SceneSingleton<MessageUI>.i;
            TextMeshProUGUI message = ui == null ? null : ui.messageText;
            TextMeshProUGUI kill = ui == null ? null : ui.killFeedText;
            if (feedHidden && (message != feedMessage || kill != feedKill)) RestoreNativeFeed();
            if (!feedHidden)
            {
                feedMessage = message; feedKill = kill;
                messageWas = message != null && message.enabled;
                killWas = kill != null && kill.enabled;
                feedHidden = true;
            }
            if (message != null) message.enabled = false;
            if (kill != null) kill.enabled = false;
        }

        public static void RestoreNativeFeed()
        {
            if (!feedHidden) return;
            if (feedMessage != null) feedMessage.enabled = messageWas;
            if (feedKill != null) feedKill.enabled = killWas;
            feedMessage = feedKill = null;
            feedHidden = false;
        }
    }
}
